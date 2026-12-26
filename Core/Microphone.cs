using System.Runtime.InteropServices;

namespace GhostDeck;

/// <summary>
/// Microphone mute (discussion #231): the mute flag of the default Windows recording device,
/// through the documented Core Audio API (MMDevice + IAudioEndpointVolume). It is the same
/// switch as the mute box in the Windows sound settings, so it holds for every application at
/// once and needs no EC - it works on any laptop.
///
/// Windows keeps two "default" recording roles, one for ordinary apps and one for calls, and
/// they can point at different devices (a headset for calls, the built-in array for the rest).
/// Both are switched together: a microphone that is "off" must be off for the call as well.
/// The state shown is the one of the ordinary default device.
/// </summary>
public static class Microphone
{
    private const int ECapture = 1, ERoleConsole = 0, ERoleCommunications = 2, ClsCtxAll = 23, StateActive = 1;
    private static readonly Guid IidEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        // the vtable order matters: the eleven methods before SetMute are declared only to hold their slots
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    /// <summary>
    /// Runs <paramref name="use"/> on the volume interface of each default recording device
    /// (ordinary role first, then the call role when it is a different device). Returns how
    /// many devices were visited.
    /// </summary>
    private static int ForEachDefault(Action<IAudioEndpointVolume> use) => ForEachDefault((_, v) => use(v), out _);

    // what Windows answers when no device has the role, as opposed to a device that does not answer
    private const int NotFound = unchecked((int)0x80070490);

    /// <param name="complete">False = a device is there, or may be, and could not be opened: what was visited is not all.</param>
    private static int ForEachDefault(Action<string?, IAudioEndpointVolume> use, out bool complete)
    {
        IMMDeviceEnumerator? en = null;
        int visited = 0;
        string? firstId = null;
        complete = true;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            foreach (int role in new[] { ERoleConsole, ERoleCommunications })
            {
                IMMDevice? dev = null;
                object? vol = null;
                try
                {
                    int hr = en.GetDefaultAudioEndpoint(ECapture, role, out dev);
                    if (hr != 0 || dev == null) { complete &= hr == NotFound; continue; }
                    dev.GetId(out string? id);
                    if (visited > 0 && id != null && id == firstId) continue;   // one device in both roles
                    firstId ??= id;
                    var iid = IidEndpointVolume;
                    if (dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out vol) != 0 || vol is not IAudioEndpointVolume v) { complete = false; continue; }
                    use(id, v);
                    visited++;
                }
                finally
                {
                    if (vol != null) Marshal.ReleaseComObject(vol);
                    if (dev != null) Marshal.ReleaseComObject(dev);
                }
            }
        }
        catch { complete = false; }
        finally { if (en != null) Marshal.ReleaseComObject(en); }
        return visited;
    }

    /// <summary>Whether Windows has a default recording device at all.</summary>
    public static bool Present() => State() >= 0;

    /// <summary>1 = on, 0 = muted, -1 = no recording device.</summary>
    public static int State()
    {
        if (_madeUp != null) return _madeUpAll?.State() ?? -1;   // a test never reaches the microphones of this computer
        int state = -1;
        ForEachDefault(v =>
        {
            if (state >= 0) return;   // the ordinary default device decides
            if (v.GetMute(out bool muted) == 0) state = muted ? 0 : 1;
        });
        return state;
    }

    /// <summary>Unmutes (<paramref name="on"/>) or mutes the default recording devices. Throws when there is none or Windows refuses.</summary>
    public static void Set(bool on)
    {
        if (_madeUp != null)
        {
            // a test never reaches the microphones of this computer
            if (_madeUpAll is not { } all) throw new InvalidOperationException("no recording device found");
            all.Set(on);
            return;
        }
        int failed = 0;
        int n = ForEachDefault(v =>
        {
            var ctx = Guid.Empty;
            if (v.SetMute(!on, ref ctx) < 0) failed++;
        });
        if (n == 0) throw new InvalidOperationException("no recording device found");
        if (failed > 0) throw new InvalidOperationException("Windows refused the microphone mute change");
    }

    // ---------------- each device on its own (a game's scene and the way back) ----------------

    /// <summary>One of the default recording devices and whether it is on (not muted).</summary>
    public sealed record Device(string Id, bool On);

    /// <summary>
    /// The default recording devices, the ordinary one first. Empty = there is none; null = one of
    /// them did not say, or could not be opened: what is known is not all there is.
    /// </summary>
    public static List<Device>? States()
    {
        if (_madeUp is { } test) return test.States();
        var list = new List<Device>();
        bool unread = false;
        ForEachDefault((id, v) =>
        {
            if (id != null && v.GetMute(out bool muted) == 0) list.Add(new Device(id, !muted));
            else unread = true;
        }, out bool complete);
        return unread || !complete ? null : list;
    }

    /// <summary>
    /// The devices that have to be switched for "on" or "off", as they are now. "Off" has to hold for
    /// calls too, so one device that is still on is enough; "on" is judged by the ordinary device, the
    /// one <see cref="State"/> shows.
    /// </summary>
    internal static List<Device> Targets(IReadOnlyList<Device> now, bool on) =>
        on && (now.Count == 0 || now[0].On) ? new() : now.Where(d => d.On != on).ToList();

    /// <summary>What came of <see cref="SetEach"/> for one device.</summary>
    public enum Outcome { Changed, AlreadySo, Gone, Refused }

    /// <summary>
    /// Switches each of these devices, by its id and to its own state, and no other one. A device that
    /// was unplugged is <see cref="Outcome.Gone"/>, one that is there and does not let itself be
    /// opened or switched is <see cref="Outcome.Refused"/>.
    /// </summary>
    public static List<(Device Device, Outcome Result)> SetEach(IReadOnlyList<Device> wanted)
    {
        var results = new List<(Device, Outcome)>();
        if (wanted.Count == 0) return results;
        if (_madeUp is { } test) { foreach (var d in wanted) results.Add((d, test.Set(d))); return results; }
        IMMDeviceEnumerator? en = null;
        try
        {
            try { en = (IMMDeviceEnumerator)new MMDeviceEnumerator(); } catch { }
            foreach (var d in wanted)
            {
                Outcome r;
                try { r = en == null ? Outcome.Refused : SetOne(en, d); } catch { r = Outcome.Refused; }
                results.Add((d, r));
            }
        }
        finally { if (en != null) Marshal.ReleaseComObject(en); }
        return results;
    }

    private static Outcome SetOne(IMMDeviceEnumerator en, Device d)
    {
        IMMDevice? dev = null;
        object? vol = null;
        try
        {
            int hr = en.GetDevice(d.Id, out dev);
            if (hr != 0 || dev == null) return hr == NotFound ? Outcome.Gone : Outcome.Refused;
            // Windows remembers a device that is not plugged in, so "there" is asked separately
            if (dev.GetState(out int state) != 0) return Outcome.Refused;
            if (state != StateActive) return Outcome.Gone;
            var iid = IidEndpointVolume;
            if (dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out vol) != 0 || vol is not IAudioEndpointVolume v) return Outcome.Refused;
            if (v.GetMute(out bool muted) == 0 && muted != d.On) return Outcome.AlreadySo;
            var ctx = Guid.Empty;
            return v.SetMute(!d.On, ref ctx) < 0 ? Outcome.Refused : Outcome.Changed;
        }
        finally
        {
            if (vol != null) Marshal.ReleaseComObject(vol);
            if (dev != null) Marshal.ReleaseComObject(dev);
        }
    }

    // Microphones that exist only in a test, so that it never touches the ones of this computer.
    private static (Func<List<Device>?> States, Func<Device, Outcome> Set)? _madeUp = null;
    // The two calls that take all default devices at once (State, Set), for the same test. Without
    // it a test that has made-up microphones finds no recording device there.
    private static (Func<int> State, Action<bool> Set)? _madeUpAll = null;
}
