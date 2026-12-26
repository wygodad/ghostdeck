using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace GhostDeck;

/// <summary>
/// The firmware variable through Windows' own interface. Reading and writing firmware variables
/// needs a privilege that an elevated process holds but does not have switched on; it is
/// switched on here and the result is checked, because "administrator" alone does not say so.
/// </summary>
public sealed class GpuVarWindows : IGpuVarPort
{
    private const int ErrorInsufficientBuffer = 122;
    private const uint TokenAdjustPrivileges = 0x20, TokenQuery = 0x08, SePrivilegeEnabled = 0x02;

    private static readonly object Gate = new();
    private static bool _privilege;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivileges
    {
        public uint Count;
        public long Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFirmwareEnvironmentVariableExW(string name, string guid, byte[] buffer, uint size, out uint attributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFirmwareEnvironmentVariableExW(string name, string guid, byte[] value, uint size, uint attributes);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        ref TokenPrivileges state, uint length, IntPtr previous, IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    public GpuFirmwareVar? Read(out string? error)
    {
        if (!EnsurePrivilege(out error)) return null;
        for (int size = 1024; size <= 65536; size *= 4)
        {
            var buffer = new byte[size];
            uint length = GetFirmwareEnvironmentVariableExW(GpuSwitchCodec.VariableName, GpuSwitchCodec.VariableGuid,
                                                            buffer, (uint)buffer.Length, out uint attributes);
            int code = Marshal.GetLastWin32Error();
            if (length == 0)
            {
                if (code == ErrorInsufficientBuffer) continue;
                error = "Windows error " + code;
                return null;
            }
            error = null;
            return new GpuFirmwareVar(buffer.AsSpan(0, (int)length).ToArray(), attributes);
        }
        error = "the variable is larger than expected";
        return null;
    }

    public bool Write(GpuFirmwareVar value, out string? error)
    {
        if (!EnsurePrivilege(out error)) return false;
        if (SetFirmwareEnvironmentVariableExW(GpuSwitchCodec.VariableName, GpuSwitchCodec.VariableGuid,
                                              value.Data, (uint)value.Data.Length, value.Attributes))
        {
            error = null;
            return true;
        }
        error = "Windows error " + Marshal.GetLastWin32Error();
        return false;
    }

    private static bool EnsurePrivilege(out string? error)
    {
        lock (Gate)
        {
            error = null;
            if (_privilege) return true;
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out IntPtr token))
            {
                error = "the process token could not be opened (Windows error " + Marshal.GetLastWin32Error() + ")";
                return false;
            }
            try
            {
                if (!LookupPrivilegeValueW(null, "SeSystemEnvironmentPrivilege", out long luid))
                {
                    error = "the firmware-variable privilege is unknown to this Windows (error " + Marshal.GetLastWin32Error() + ")";
                    return false;
                }
                var state = new TokenPrivileges { Count = 1, Luid = luid, Attributes = SePrivilegeEnabled };
                bool called = AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero);
                int code = Marshal.GetLastWin32Error();   // 1300: the call succeeded and the privilege was not given
                if (!called || code != 0)
                {
                    error = "the firmware-variable privilege was not granted (Windows error " + code + "); administrator rights are needed";
                    return false;
                }
                _privilege = true;
                return true;
            }
            finally { CloseHandle(token); }
        }
    }
}

/// <summary>
/// The firmware's method interface for the graphics mode switch: a session of its own, apart
/// from the one in Ec, because the rules differ. Reads may be repeated once on a fresh session.
/// A write is sent exactly once and comes back as Confirmed, Refused or Unknown; Ec repeats a
/// failed write and does not read the answer, which is right for a fan byte and wrong for a
/// trigger. Every call runs under Ec's lock, so it never interleaves with other EC traffic.
/// </summary>
public sealed class GpuAcpiWmi : IGpuAcpiPort, IDisposable
{
    private ManagementObject? _inst;
    private ManagementClass? _pkg;
    private GpuEndpoint? _endpoint;

    public GpuEndpoint? Find(out string? error)
    {
        string? why = null;
        var endpoint = Ec.Hold(() => FindLocked(out why));
        error = why;
        return endpoint;
    }

    public GpuAcpiAnswer GetAp() => Read("Get_AP", 0);

    public GpuAcpiAnswer GetDevice() => Read("Get_Device", 1);

    public GpuWrite SetData(byte address, byte value, out string? detail)
    {
        string? why = null;
        var result = Ec.Hold(() =>
        {
            ManagementBaseObject? package = null, inParams = null;
            try
            {
                if (FindLocked(out why) == null) return GpuWrite.Refused;
                package = _pkg!.CreateInstance();
                var bytes = new byte[32];
                bytes[0] = address;
                bytes[1] = value;
                package["Bytes"] = bytes;
                inParams = _inst!.GetMethodParameters("Set_Data");
                inParams["Data"] = package;
            }
            catch (Exception ex)
            {
                // nothing has left this process yet
                why = "not sent: " + ex.Message;
                package?.Dispose();
                inParams?.Dispose();
                return GpuWrite.Refused;
            }
            try
            {
                byte[]? raw = Bytes(_inst!.InvokeMethod("Set_Data", inParams, null));
                if (raw == null || raw.Length == 0)
                {
                    why = "sent, the answer was empty";
                    return GpuWrite.Unknown;
                }
                if (raw[0] > 0) return GpuWrite.Confirmed;
                why = "the firmware answered that it did not do it";
                return GpuWrite.Refused;
            }
            catch (Exception ex)
            {
                why = "sent, no answer: " + ex.Message;
                DropLocked();
                return GpuWrite.Unknown;
            }
            finally
            {
                package?.Dispose();
                inParams?.Dispose();
            }
        });
        detail = why;
        return result;
    }

    public void Dispose() => Ec.Hold(() => { DropLocked(); return 0; });

    private GpuAcpiAnswer Read(string method, byte first) => Ec.Hold(() =>
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (FindLocked(out string? why) == null) return new GpuAcpiAnswer(false, null, why);
                using var package = _pkg!.CreateInstance();
                var bytes = new byte[32];
                bytes[0] = first;
                package["Bytes"] = bytes;
                using var inParams = _inst!.GetMethodParameters(method);
                inParams["Data"] = package;
                byte[]? raw = Bytes(_inst.InvokeMethod(method, inParams, null));
                return new GpuAcpiAnswer(raw != null, raw, raw == null ? method + " gave no answer" : null);
            }
            catch (Exception ex)
            {
                DropLocked();   // a session that just failed is never kept
                if (attempt >= 1) return new GpuAcpiAnswer(false, null, ex.Message);
            }
        }
    });

    // The instance this object chose first. A session that is made again after a failed read is
    // on the same instance or on none: one operation never moves from one instance to another.
    private string? _pinned;

    // Every instance is asked for its interface version. One that answers with 2 or later and
    // describes the two methods a switch needs is a candidate, and the first candidate that also
    // answers the state read is the one. The class being present says nothing: Windows can know a
    // class the firmware does not implement.
    private GpuEndpoint? FindLocked(out string? error)
    {
        error = null;
        if (_endpoint != null && _inst != null && _pkg != null) return _endpoint;
        string acpi = Ec.OnOwnClasses ? OwnSchema.AcpiClass : "MSI_ACPI";
        string package = Ec.OnOwnClasses ? OwnSchema.PackageClass : "Package_32";
        ManagementObject? spare = null;
        GpuEndpoint? spareEndpoint = null;
        ManagementClass? made = null;
        bool pkgKept = false;
        try
        {
            string? last = null;
            var pkg = made = new ManagementClass(@"root\wmi", package, null);
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM " + acpi);
            foreach (ManagementObject instance in searcher.Get())
            {
                bool kept = false;
                try
                {
                    string name = instance["InstanceName"] as string ?? instance.Path.RelativePath;
                    if (_pinned != null && !string.Equals(name, _pinned, StringComparison.OrdinalIgnoreCase))
                    {
                        last = "the instance in use is gone";
                        continue;
                    }
                    byte[]? raw = Bytes(instance.InvokeMethod("Get_WMI", null, null));
                    if (raw == null || raw.Length < 3 || raw[0] == 0) { last = "Get_WMI gave no answer"; continue; }
                    if (raw[1] < 2) { last = "interface version " + raw[1] + "." + raw[2]; continue; }
                    // Both signals of a switch go through Set_Data and the laptop's state is read
                    // through Get_AP. An instance whose description lacks either, or lacks their
                    // data argument, is no use, and that is found out here, before anything is
                    // written anywhere (a description is looked at, nothing is called).
                    if (!TakesData(instance, "Set_Data") || !TakesData(instance, "Get_AP"))
                    {
                        last = "the instance does not describe Set_Data and Get_AP with a data argument";
                        continue;
                    }
                    var endpoint = new GpuEndpoint(name, raw[1], raw[2]);
                    // The instance that is kept is one that answers the state read (a read, the one
                    // every switch begins with anyway). One that does not is kept only when no other
                    // does: a laptop without the three-mode switch is still read through it.
                    if (ApAnswers(instance, pkg))
                    {
                        _inst = instance; _pkg = pkg; _endpoint = endpoint; _pinned = name;
                        kept = pkgKept = true;
                        return _endpoint;
                    }
                    last = "Get_AP gave no answer";
                    if (spare == null)
                    {
                        spare = instance;
                        spareEndpoint = endpoint;
                        kept = true;
                    }
                }
                catch (Exception ex) { last = ex.Message; }
                finally { if (!kept) instance.Dispose(); }
            }
            if (spare != null && spareEndpoint != null)
            {
                _inst = spare; _pkg = pkg; _endpoint = spareEndpoint; _pinned = spareEndpoint.Instance;
                spare = null;
                pkgKept = true;
                return _endpoint;
            }
            error = last ?? "no instance of " + acpi;
            return null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            try { spare?.Dispose(); } catch { }
            if (!pkgKept) try { made?.Dispose(); } catch { }
        }
    }

    // Whether the instance's description of a method has the data argument the calls here fill in.
    private static bool TakesData(ManagementObject instance, string method)
    {
        using var parameters = instance.GetMethodParameters(method);
        if (parameters == null) return false;
        foreach (PropertyData property in parameters.Properties)
            if (string.Equals(property.Name, "Data", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // Get_AP(0) on this very instance: the same call Read makes.
    private static bool ApAnswers(ManagementObject instance, ManagementClass pkg)
    {
        try
        {
            using var package = pkg.CreateInstance();
            package["Bytes"] = new byte[32];
            using var inParams = instance.GetMethodParameters("Get_AP");
            inParams["Data"] = package;
            byte[]? raw = Bytes(instance.InvokeMethod("Get_AP", inParams, null));
            return raw != null && raw.Length >= 3 && raw[0] > 0;
        }
        catch { return false; }
    }

    private void DropLocked()
    {
        try { _inst?.Dispose(); } catch { }
        try { _pkg?.Dispose(); } catch { }
        _inst = null;
        _pkg = null;
        _endpoint = null;
    }

    private static byte[]? Bytes(ManagementBaseObject? outParams)
    {
        using (outParams)
            return (outParams?["Data"] as ManagementBaseObject)?["Bytes"] as byte[];
    }
}

public sealed class GpuPowerWindows : IGpuPowerPort
{
    public bool OnAc() => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;

    // A full shutdown, not a restart: the firmware changes the mode while the laptop is off and
    // then starts it again by itself. This is the command the vendor's software runs.
    public bool Shutdown(out string? error)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/f /s /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });
            if (process == null) { error = "shutdown.exe did not start"; return false; }
            // It ends at once whatever it does. One that has not ended after ten seconds, with this
            // program still running, has not shut Windows down as far as anyone can tell; a code
            // other than 0 means Windows refused the shutdown.
            if (!process.WaitForExit(10000))
            {
                error = GpuPower.NotFinished;
                return false;
            }
            if (process.ExitCode != 0)
            {
                error = "shutdown.exe ended with code " + process.ExitCode;
                return false;
            }
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
