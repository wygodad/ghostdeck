using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace GhostDeck;

public readonly record struct HwSnapshot(
    int CpuTemp, int GpuTemp, int CpuFan, int GpuFan, int ChargeLimit, string Firmware,
    int CpuRpm = 0, int GpuRpm = 0);

/// <summary>
/// Verdict of the startup firmware identification. Success only says the firmware STRING was
/// read - whether the model database knows it is decided by the caller (Devices.Detect).
/// </summary>
public enum FirmwareProbeStatus
{
    Success,
    ClassMissing,     // MSI_ACPI schema not registered - fresh Windows install (discussion #56)
    InstanceMissing,  // class registered but no instance behind it
    NotSupported,     // interface present, firmware refuses the call (issue #48)
    AccessDenied,
    EmptyPayload,     // Get_EC answered but carried no firmware string
    TransientFailure, // WMI momentarily out, failed twice on a fresh session - retry later
    Other,
}

public readonly record struct FirmwareProbe(FirmwareProbeStatus Status, string Firmware, Exception? Error);

/// <summary>
/// EC access via MSI WMI (root\wmi MSI_ACPI): Get_Data / Set_Data, Package_32 buffer.
/// Bytes[0]=address; write Bytes[1]=value; read -> result in Bytes[1]. Requires admin.
/// </summary>
public static class Ec
{
    private static string? _firmwareCache;

    // ---------------- shared WMI session ----------------
    // Every EC call used to open its own session - a WQL query for MSI_ACPI plus a fresh
    // Package_32 class - and the 3 s poll did that several times per tick for the life of the
    // process. One session is reused instead. A cached COM object goes stale whenever the WMI
    // provider host recycles (that happens during normal work, and on resume from sleep), so EVERY
    // operation drops the session on any error and retries once on a fresh one: a caller can never
    // get stuck talking to a dead session.
    private static ManagementObject? _inst;
    private static ManagementClass? _pkg;
    // Monitor is re-entrant, so an operation that must not be cut in half (a profile recipe, a
    // curve write, a read-modify-write, one poll sample) holds it for its whole run while the
    // per-byte primitives below take it again harmlessly. The long read loops - DumpAll, ReadMany,
    // ReadFanCurve, RpmScan - deliberately do NOT: they take it per byte, so a 256-byte dump on a
    // background thread cannot block a UI-thread read for a second.
    private static readonly object _wmiLock = new();

    /// <summary>
    /// Runs <paramref name="body"/> while no other EC call of this process is in flight. For the
    /// graphics mode switch (Core/GpuSwitch), which talks to the same firmware interface through
    /// a session of its own and must not interleave with the calls made here.
    /// </summary>
    public static T Hold<T>(Func<T> body) { lock (_wmiLock) return body(); }

    // Which pair of classes the session talks through. The vendor's (MSI_ACPI and Package_32,
    // from the description their software brings) is the rule. On a Windows that has no such
    // description the same firmware interface is reached through GhostDeck's own description of
    // it (OwnSchema): other names, the same GUIDs, the same calls.
    private static bool _own;

    /// <summary>True while EC calls go through GhostDeck's own classes instead of the vendor's.</summary>
    public static bool OnOwnClasses => _own;

    /// <summary>
    /// Switch the pair of classes. The session is dropped and the firmware string forgotten, so
    /// the next probe is a real call through the pair just chosen, not an answer kept from the other.
    /// </summary>
    public static void UseOwnClasses(bool on)
    {
        lock (_wmiLock)
        {
            if (_own == on) return;
            _own = on;
            DropLocked();
            _firmwareCache = null;
        }
    }

    /// <summary>
    /// Switch to GhostDeck's own classes and make a real call through them. Null = they do not
    /// answer, and the session is back on the vendor's names; an answer that only failed for the
    /// moment is returned as it is, so a retry goes on through our classes.
    /// </summary>
    public static FirmwareProbe? ThroughOwnClasses()
    {
        UseOwnClasses(true);
        var p = ProbeFirmware();
        if (p.Status is FirmwareProbeStatus.Success or FirmwareProbeStatus.TransientFailure or FirmwareProbeStatus.EmptyPayload) return p;
        UseOwnClasses(false);
        return null;
    }

    /// <summary>
    /// The probe of a process that only uses what is in Windows already (a one-shot command, the
    /// diagnostic package): the vendor's classes, and where Windows has none of them, GhostDeck's
    /// own when they were added earlier. Nothing is added here.
    /// </summary>
    public static FirmwareProbe ProbeFirmwareWithOwn()
    {
        var probe = ProbeFirmware();
        if (probe.Status != FirmwareProbeStatus.ClassMissing || _own) return probe;
        return OwnSchema.TryState() == OwnSchemaState.Present && ThroughOwnClasses() is { } own ? own : probe;
    }

    private static (ManagementObject inst, ManagementClass pkg) SessionLocked()
    {
        if (_madeUp != null) return (null!, null!);   // the test program's controller, see below
        if (_inst != null && _pkg != null) return (_inst, _pkg);
        string acpi = _own ? OwnSchema.AcpiClass : "MSI_ACPI", package = _own ? OwnSchema.PackageClass : "Package_32";
        using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM " + acpi);
        foreach (ManagementObject mo in searcher.Get()) { _inst = mo; break; }
        if (_inst == null) throw new InvalidOperationException(acpi + " WMI interface not found.");
        _pkg = new ManagementClass(@"root\wmi", package, null);
        return (_inst, _pkg);
    }

    // Set only by the test program (reflection): a controller made of two functions instead of the
    // laptop's one, so everything above the single byte (retries, refusals, a profile, a curve, Fan
    // Boost) runs as it is without touching the hardware. Never assigned by the app.
    private static (Func<byte, byte> Read, Action<byte, byte> Write)? _madeUp = null;
    // The same for the probe of the start: what the firmware answers through the vendor's classes
    // (false) or GhostDeck's own (true). Never assigned by the app.
    private static Func<bool, FirmwareProbe>? _madeUpProbe = null;

    private static void DropLocked()
    {
        _inst?.Dispose(); _inst = null;
        _pkg?.Dispose(); _pkg = null;
        ForgetLocked();
    }

    // ---------------- one read, many readers ----------------
    // Every EC byte is one WMI call. On the machine this was measured on (Windows 11 26H2,
    // build 26300) each call into a WMI provider was followed by a value set and deleted under
    // HKLM\SOFTWARE\Microsoft\Wbem\Tracing\Providers, and with the app closed those changes
    // stopped; how many bytes of registry log that costs was not isolated. Fewer calls is the
    // part the app controls.
    // The tray poll, the overlay, the Status page, the Dashboard and the live fan view ask for
    // the same bytes within the same seconds. A reader that only SHOWS or FOLLOWS a value opens
    // a Shared scope; inside it a byte read from the hardware less than the scope's age ago is
    // answered from memory. Everything else reads the hardware as before: a read-modify-write,
    // a test that watches a fan answer, a dump. Any write through this class forgets all of it,
    // so a read-back after a write is never an old value.
    public const int SharedMs = 2500;
    private static readonly long[] _seenAt = new long[256];   // Environment.TickCount64 of the last hardware read; 0 = none
    private static readonly byte[] _seenVal = new byte[256];
    [ThreadStatic] private static int _sharedMs;               // > 0 on this thread: inside a Shared scope of that age
    // The hardware sample (ReadHw) has three kinds of bytes, and a scope may give each its own
    // age: temperatures (the scope's age), the fans' duty and speed, and the bytes that only
    // change when something is switched (the charge limit). 0 = the scope's age.
    [ThreadStatic] private static int _sharedFansMs, _sharedStateMs;
    // A wide tachometer is one number in two bytes. It is remembered as a pair, published only
    // by the read that fetched both halves one after the other; a single-byte read elsewhere (a
    // dump, a byte view) never refreshes half of it.
    private static readonly long[] _pairAt = new long[256];
    private static readonly int[] _pairVal = new int[256];
    private static long _sent, _saved;

    // caller holds _wmiLock: nothing read so far may be handed out again
    private static void ForgetLocked()
    {
        Array.Clear(_seenAt);
        Array.Clear(_pairAt);
    }

    /// <summary>Until disposed, reads on this thread go to the hardware, also inside a Shared scope.</summary>
    public static SharedScope Fresh() => Shared(0, 0, 0);

    /// <summary>Hardware reads sent (WMI calls) and reads answered from memory since the start.</summary>
    public static (long Sent, long Saved) ReadCounters => (Interlocked.Read(ref _sent), Interlocked.Read(ref _saved));

    /// <summary>
    /// For a reader that shows or follows values: until the scope is disposed, reads on this
    /// thread may be answered from a hardware read at most <paramref name="maxAgeMs"/> old.
    /// </summary>
    public static SharedScope Shared(int maxAgeMs = SharedMs) => Shared(maxAgeMs, 0, 0);

    /// <summary>
    /// The same, with separate ages for the parts of the hardware sample: used while nothing of
    /// the app is on screen, where the fans and the switched states are asked for less often
    /// than the temperatures.
    /// </summary>
    public static SharedScope Shared(int maxAgeMs, int fansAgeMs, int stateAgeMs)
    {
        var scope = new SharedScope(_sharedMs, _sharedFansMs, _sharedStateMs);
        _sharedMs = maxAgeMs;
        _sharedFansMs = fansAgeMs;
        _sharedStateMs = stateAgeMs;
        return scope;
    }

    public readonly struct SharedScope : IDisposable
    {
        private readonly int _before, _fans, _state;
        internal SharedScope(int before, int fans, int state) { _before = before; _fans = fans; _state = state; }
        public void Dispose() { _sharedMs = _before; _sharedFansMs = _fans; _sharedStateMs = _state; }
    }

    /// <summary>The read of a read-modify-write: always the hardware, also inside a Shared scope.</summary>
    private static byte ReadFresh(byte addr)
    {
        int before = _sharedMs;
        _sharedMs = 0;
        try { return ReadRaw(addr); }
        finally { _sharedMs = before; }
    }

    // caller holds _wmiLock
    private static bool SeenLocked(byte addr, int maxAgeMs) =>
        _seenAt[addr] != 0 && Environment.TickCount64 - _seenAt[addr] < maxAgeMs;

    /// <summary>Force a reconnect on the next EC call (used after sleep/resume).</summary>
    public static void DropSession() { lock (_wmiLock) DropLocked(); EcBlocks.DropCache(); }

    /// <summary>Run one EC operation on the shared session, healing a stale one exactly once.</summary>
    private static T WithSession<T>(Func<ManagementObject, ManagementClass, T> body)
    {
        lock (_wmiLock)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    var (inst, pkg) = SessionLocked();
                    return body(inst, pkg);
                }
                catch
                {
                    DropLocked();               // never keep a session that just failed
                    if (attempt >= 1) throw;    // one rebuild+retry, then it is a real failure
                }
            }
        }
    }

    private static void WithSession(Action<ManagementObject, ManagementClass> body) =>
        WithSession<object?>((i, p) => { body(i, p); return null; });

    /// <summary>Read one EC byte (own session handling).</summary>
    private static byte ReadRaw(byte addr)
    {
        if (_backup is { } b) return BackupRead(b, addr);
        int age = _sharedMs;
        if (age > 0)
        {
            lock (_wmiLock)
            {
                if (SeenLocked(addr, age)) { _saved++; return _seenVal[addr]; }
            }
        }
        return WithSession((inst, pkg) => ReadWith(inst, pkg, addr));
    }

    /// <summary>Write one EC byte (own session handling).</summary>
    private static void WriteRaw(byte addr, byte val)
    {
        // the write and its count are one step under the lock every write takes, so a count read
        // under that lock is the count of the writes that have gone through, no more and no less
        lock (_wmiLock)
        {
            if (_backup is { } b)
            {
                if (!b.Slots.TryGetValue(addr, out var slot))
                    throw new EcPathException($"Register 0x{addr:X2} is not available on the backup WMI path.");
                BackupWrite(slot, val);
            }
            else WithSession((inst, pkg) => WriteWith(inst, pkg, addr, val));
            _writesTo[addr]++;
            _lastWrite[addr] = val;
        }
    }

    // How many writes to each register went through in this run, whoever asked for them (a
    // profile's recipe, the curve editor, a switch). A write that is still owed to a register (the
    // fan mode after Fan Boost) is out of date once this number has moved: something set it since.
    private static readonly int[] _writesTo = new int[256];
    public static int WritesTo(byte addr) { lock (_wmiLock) return _writesTo[addr]; }

    // The value of the newest of those writes. Means something only when WritesTo has moved.
    private static readonly byte[] _lastWrite = new byte[256];
    public static byte LastWriteTo(byte addr) { lock (_wmiLock) return _lastWrite[addr]; }

    /// <summary>
    /// Writes a fan mode that was owed, but only when nothing has written the fan mode register
    /// since <paramref name="mark"/> (its <see cref="WritesTo"/> then). The look at the count and
    /// the write are one step, so a newer setting cannot slip in between and be written over.
    /// False = something set the fan mode since: nothing was written.
    /// </summary>
    public static bool SetFanModeIfUnchanged(DeviceProfile dev, byte value, int mark)
    {
        lock (_wmiLock)
        {
            if (_writesTo[dev.FanMode] != mark) return false;
            SetFanMode(dev, value);
            return true;
        }
    }

    // ---------------- backup WMI path (data blocks) ----------------
    // On firmware that refuses the MSI_ACPI methods (0x8004100C on every call - TECHNICAL §81)
    // the same registers are still served through the device's data blocks. When a model has
    // that layout on record (DeviceProfile.BlockPath), reads are routed there: the rest of the
    // app keeps asking for "this model's shift register" by the address in its entry, and the
    // table below turns exactly those named registers into class[index] slots. Any other
    // address has no slot and is refused.
    //
    // Writes pass three checks, all here and nowhere else (BackupWrite):
    //  1. the gate is open - it opens for the duration of the path test and stays open on a
    //     machine where that test has passed (the caller keeps that fact, see OpenBackupWrites);
    //  2. the slot is on the allow-list - the shift-mode and fan-mode slots from the start, a
    //     fan-curve speed slot only while the path test has registered it;
    //  3. the value is on that slot's list - the values the model's own profile recipes carry,
    //     plus what the path test registers: the original value it has to put back, and for a
    //     curve slot one value the table already contains.

    private sealed record BackupState(DeviceProfile Dev, BlockPathSpec Spec, Dictionary<byte, BlockRef> Slots,
                                      Dictionary<BlockRef, HashSet<byte>> Allowed);
    private static volatile BackupState? _backup;
    private static volatile bool _backupWritesOpen;

    /// <summary>Open or close the write gate of the backup path. Closed until someone opens it.</summary>
    public static void OpenBackupWrites(bool open) => _backupWritesOpen = open;
    public static bool BackupWritesOpen => _backupWritesOpen;

    /// <summary>The layout in effect while the backup path is active, for the path test.</summary>
    public static BlockPathSpec? BackupSpec => _backup?.Spec;

    /// <summary>Put values on a slot's allow-list (path test only: originals to restore, one curve value).</summary>
    internal static void BackupAllow(BlockRef slot, params byte[] values)
    {
        if (_backup is not { } b) return;
        lock (b.Allowed)
        {
            if (!b.Allowed.TryGetValue(slot, out var set)) b.Allowed[slot] = set = new HashSet<byte>();
            foreach (var v in values) set.Add(v);
        }
    }

    /// <summary>The one place a byte is written on the backup path.</summary>
    internal static void BackupWrite(BlockRef slot, byte value)
    {
        if (_backup is not { } b) throw new EcPathException("The backup WMI path is not active.");
        if (!_backupWritesOpen) throw new EcPathException("Writes on the backup WMI path are locked until the path test has passed on this machine.");
        bool ok;
        lock (b.Allowed) ok = b.Allowed.TryGetValue(slot, out var set) && set.Contains(value);
        if (!ok) throw new EcPathException($"{slot} = 0x{value:X2} is not on the list of values this path may write.");
        lock (_wmiLock) EcBlocks.Write(slot, value);
    }

    /// <summary>True while EC reads go through the data blocks instead of the MSI_ACPI methods.</summary>
    public static bool OnBackupPath => _backup != null;

    /// <summary>True when the active backup path serves this EC register (it has a slot there).</summary>
    public static bool BackupHasRegister(byte addr) => _backup is { } b && b.Slots.ContainsKey(addr);

    /// <summary>Outcome of the backup-path check, kept for the diagnostic package.</summary>
    public sealed record BackupProbe(bool Active, string Firmware, DeviceProfile? Device, string Bios, string Detail);
    public static BackupProbe? LastBackupProbe { get; private set; }

    /// <summary>The EC version read from the MSI_Software block by the last probe ("17G1EMS1.102"), else "".</summary>
    public static string BackupEcVersion { get; private set; } = "";

    private static BackupState BuildBackup(DeviceProfile dev, BlockPathSpec spec)
    {
        var slots = new Dictionary<byte, BlockRef> { [dev.ShiftMode] = spec.ShiftMode, [dev.FanMode] = spec.FanMode, [dev.CpuTemp] = spec.CpuTemp };
        if (spec.GpuTemp != null) slots[dev.GpuTemp] = spec.GpuTemp;
        if (spec.CpuDuty != null) slots[dev.CpuFan] = spec.CpuDuty;
        if (spec.GpuDuty != null) slots[dev.GpuFan] = spec.GpuDuty;
        // What the profile recipes of this model write to its shift-mode and fan-mode registers.
        // A recipe byte for any other register has no slot and never gets this far.
        var allowed = new Dictionary<BlockRef, HashSet<byte>>
        {
            [spec.ShiftMode] = new(dev.Recipes.Values.SelectMany(r => r).Where(p => p.addr == dev.ShiftMode).Select(p => p.val)),
            [spec.FanMode] = new(dev.Recipes.Values.SelectMany(r => r).Where(p => p.addr == dev.FanMode).Select(p => p.val)),
        };
        // A model with a curve on record may also put the fan into Advanced mode.
        if (dev.FanCurve is { } fc) allowed[spec.FanMode].Add(fc.AdvancedModeValue);
        // Keyboard backlight (#230): only where the layout records the slot AND the model's
        // backlight register is the EC address that MSI_System slot stands for (0xEB + index),
        // with the four values the register takes (0x80 | level 0-3).
        if (spec.KbdBacklight is { } kb && dev.FirmwarePrefixes.Length > 0
            && Devices.KbdBacklightFor(dev.FirmwarePrefixes[0]) is var kbdAddr && kbdAddr != 0
            && kb.Class == "MSI_System" && kbdAddr == 0xEB + kb.Index)
        {
            slots[kbdAddr] = kb;
            allowed[kb] = new HashSet<byte> { 0x80, 0x81, 0x82, 0x83 };
        }
        return new BackupState(dev, spec, slots, allowed);
    }

    private static byte BackupRead(BackupState b, byte addr) =>
        b.Slots.TryGetValue(addr, out var slot)
            ? (byte)EcBlocks.Read(slot)
            : throw new EcPathException($"Register 0x{addr:X2} is not available on the backup WMI path.");

    /// <summary>
    /// Called once the method interface has answered "not supported": can this machine be
    /// read through its data blocks instead? Three things must hold. The BIOS version names a
    /// board code that maps to exactly ONE EC firmware line in the database (the EC version
    /// is read from the MSI_Software block when it is there; without it a board with two lines
    /// is told apart by the laptop's own model name, and stays unidentified if that names
    /// neither); that model has a
    /// block layout on record; and the live values in those slots look like what the layout
    /// says they are - a shift-mode byte in the 0xC0 range, a fan-mode byte ending in 0xD, a
    /// plausible CPU temperature. On success the path is switched over and the firmware string
    /// is the EC prefix with the BIOS version: that exact string is what the passed path test
    /// and the firmware guard are stored under, so the EC version stays in BackupEcVersion.
    /// </summary>
    public static BackupProbe TryBackupPath()
    {
        BackupProbe Done(bool ok, string fw, DeviceProfile? dev, string bios, string detail)
        {
            var p = new BackupProbe(ok, fw, dev, bios, detail);
            LastBackupProbe = p;
            return p;
        }

        // the test switch stands for a Windows without the vendor's description: no data blocks either
        if (OwnSchema.OnlyOwn) return Done(false, "", null, "", "test switch: the vendor's classes are not used");
        string bios = EcBlocks.BiosVersion();
        if (bios.Length == 0) return Done(false, "", null, bios, "BIOS version could not be read");
        if (EcBlocks.BoardFromBios(bios) is not { } board)
            return Done(false, "", null, bios, "BIOS version has an unrecognised shape");
        string ec = EcBlocks.ReadEcVersion();
        BackupEcVersion = ec.StartsWith(board, StringComparison.OrdinalIgnoreCase) ? ec : "";
        string ecNote = BackupEcVersion.Length > 0 ? $" (EC version {BackupEcVersion})" : "";
        var hits = Devices.PrefixesForBoard(board);
        if (hits.Count == 0) return Done(false, "", null, bios, $"no model with board code {board} in the database{ecNote}");
        // The block's EC version settles which line this is. If it names none of the lines on
        // record the board code decides as before, so nobody on this path loses their model.
        if (BackupEcVersion.Length > 0)
        {
            var exact = hits.Where(h => BackupEcVersion.StartsWith(h.Prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) hits = exact;
        }
        if (hits.Count > 1 && Devices.PickByProductName(hits, Smbios.ProductName()) is { } named)
            hits = new() { named };   // the laptop's own model name says which of the two lines it is
        if (hits.Count > 1)
            return Done(false, "", null, bios, $"board code {board} maps to several EC lines ({string.Join(", ", hits.Select(h => h.Prefix))}) and the model name \"{Smbios.ProductName()}\" names none of them");
        var (dev, prefix) = hits[0];
        if (Devices.BlockPathOf(dev) is not { } spec)
            return Done(false, "", null, bios, $"{prefix}: no backup-path layout on record for this model");

        try
        {
            // The model is settled by three independent things above (BIOS version, the EC
            // version in MSI_Software, the Windows model name); the blocks only have to prove
            // that they answer and that the temperature slot reads like a temperature. The shift
            // and fan slots are read but not judged: after a cold boot with no vendor software
            // started they hold whatever the firmware boots with, not the C?/?D pair Dragon
            // Center leaves behind, and judging them made such a laptop "unsupported" until
            // Dragon Center had run once (#230). Nothing is written here; the path test keeps
            // its own gate and puts the values it found back, whatever they were.
            int shift = EcBlocks.Read(spec.ShiftMode), fan = EcBlocks.Read(spec.FanMode), temp = EcBlocks.Read(spec.CpuTemp);
            if (temp is <= 0 or >= 120)
                return Done(false, "", null, bios,
                    $"{prefix}: the temperature slot does not read like a temperature ({spec.ShiftMode}=0x{shift:X2}, {spec.FanMode}=0x{fan:X2}, {spec.CpuTemp}={temp})");
        }
        catch (Exception ex)
        {
            return Done(false, "", null, bios, $"{prefix}: data blocks did not answer ({ex.GetType().Name}: {ex.Message.Trim()})");
        }

        string fw = $"{prefix} (BIOS {bios})";
        lock (_wmiLock)
        {
            _backup = BuildBackup(dev, spec);
            _firmwareCache = fw;
        }
        return Done(true, fw, dev, bios, $"{prefix}: active{ecNote}");
    }

    /// <summary>
    /// Keep the backup path pointed at the entry now in effect after a model-database swap.
    /// Leaves the path when the model (or its layout) is gone from the new tables.
    /// </summary>
    public static void RebindBackupPath(DeviceProfile? dev)
    {
        if (_backup == null) return;
        _backup = dev != null && Devices.BlockPathOf(dev) is { } spec ? BuildBackup(dev, spec) : null;
    }

    private static void WriteWith(ManagementObject inst, ManagementClass pkg, byte addr, byte val)
    {
        if (_madeUp is { } made)
        {
            ForgetLocked();
            try { made.Write(addr, val); } finally { ForgetLocked(); }
            return;
        }
        using var p = pkg.CreateInstance();   // COM-backed, dispose instead of leaving it to the finalizer
        var bytes = new byte[32];
        bytes[0] = addr;
        bytes[1] = val;
        p["Bytes"] = bytes;
        using var inParams = inst.GetMethodParameters("Set_Data");
        inParams["Data"] = p;
        // a write changes what the controller holds, and not only at this address (a mode byte
        // moves the fans): nothing read before it may be handed out again, also when it fails half-way
        ForgetLocked();
        try { inst.InvokeMethod("Set_Data", inParams, null); }
        finally { ForgetLocked(); }
    }

    private static byte ReadWith(ManagementObject inst, ManagementClass pkg, byte addr)
    {
        if (_madeUp is { } made)
        {
            _sent++;
            byte got = made.Read(addr);
            _seenVal[addr] = got;
            _seenAt[addr] = Environment.TickCount64;
            return got;
        }
        using var p = pkg.CreateInstance();   // COM-backed, dispose instead of leaving it to the finalizer
        var bytes = new byte[32];
        bytes[0] = addr;
        p["Bytes"] = bytes;
        using var inParams = inst.GetMethodParameters("Get_Data");
        inParams["Data"] = p;
        // every caller is inside WithSession, so _wmiLock is held here
        _sent++;   // counted when the call is made: a call that throws was still sent
        using var outParams = inst.InvokeMethod("Get_Data", inParams, null);
        var outPkg = (ManagementBaseObject)outParams["Data"];
        byte v = ((byte[])outPkg["Bytes"])[1];
        _seenVal[addr] = v;
        _seenAt[addr] = Environment.TickCount64;
        return v;
    }

    public static string ReadFirmware() => _backup != null ? _firmwareCache ?? "" : ProbeFirmware().Firmware;

    /// <summary>
    /// Firmware identification with an explicit verdict instead of a swallowed "".
    /// Classification runs on the exception that escapes WithSession AFTER its one
    /// rebuild+retry, so TransientFailure means "failed twice on a fresh session" - the
    /// right trigger for a delayed retry, while single blips never surface at all.
    /// </summary>
    public static FirmwareProbe ProbeFirmware()
    {
        if (_madeUpProbe is { } test) return test(_own);
        // MSIPS_BLOCKS_FILE replay: the saved dump stands in for a machine whose method
        // interface refuses the call, so the probe answers the way that machine does.
        if (EcBlocks.Replaying) return new FirmwareProbe(FirmwareProbeStatus.NotSupported, "", null);
        // the test switch: a Windows without the vendor's description, so their classes are not called
        if (OwnSchema.OnlyOwn && !_own) return new FirmwareProbe(FirmwareProbeStatus.ClassMissing, "", null);
        try
        {
            string s = WithSession((inst, _) => ReadFirmware(inst));
            return new FirmwareProbe(
                s.Length > 0 ? FirmwareProbeStatus.Success : FirmwareProbeStatus.EmptyPayload, s, null);
        }
        catch (Exception ex)
        {
            var status = ex switch
            {
                ManagementException { ErrorCode: ManagementStatus.InvalidClass or ManagementStatus.NotFound }
                    => FirmwareProbeStatus.ClassMissing,
                InvalidOperationException => FirmwareProbeStatus.InstanceMissing,
                ManagementException { ErrorCode: ManagementStatus.NotSupported } => FirmwareProbeStatus.NotSupported,
                ManagementException { ErrorCode: ManagementStatus.AccessDenied } => FirmwareProbeStatus.AccessDenied,
                COMException com when (uint)com.HResult == 0x80070005 => FirmwareProbeStatus.AccessDenied,
                _ when AppLifecycle.IsTransient(ex) => FirmwareProbeStatus.TransientFailure,
                _ => FirmwareProbeStatus.Other,
            };
            return new FirmwareProbe(status, "", ex);
        }
    }

    private static string ReadFirmware(ManagementObject inst)
    {
        if (_firmwareCache != null) return _firmwareCache;
        using var outParams = inst.InvokeMethod("Get_EC", null, null);
        var pkg = (ManagementBaseObject)outParams["Data"];
        var b = (byte[])pkg["Bytes"];
        var sb = new StringBuilder();
        for (int i = 2; i < b.Length && b[i] != 0; i++)
            if (b[i] is >= 32 and < 127) sb.Append((char)b[i]);
        var s = sb.ToString();
        if (s.Length > 12) s = s[..12];
        // cache only a non-empty answer: an empty payload stays retryable (the probe reports
        // it as EmptyPayload), and a call that threw leaves the cache unset so a later tick
        // can still fill it. Exceptions escape to the caller - the probe classifies them and
        // the per-tick path (TryReadHw) already swallows them.
        if (s.Length > 0) _firmwareCache = s;
        return s;
    }

    /// <summary>
    /// READ-ONLY dump of the whole EC (0x00..0xFF) in a single WMI session.
    /// Used by the in-app "Report my model" wizard — same data the diagnostic
    /// scripts produce, no writes.
    /// </summary>
    public static byte[] DumpAll(Action<int>? onByte = null)
    {
        var dump = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            dump[i] = ReadRaw((byte)i);
            onByte?.Invoke(i);
        }
        return dump;
    }

    public static byte ReadByte(byte addr) => ReadRaw(addr);

    // READ-ONLY: read several EC addresses in one WMI session (for the Status byte matrix).
    public static byte[] ReadMany(byte[] addrs)
    {
        var r = new byte[addrs.Length];
        for (int i = 0; i < addrs.Length; i++) r[i] = ReadRaw(addrs[i]);
        return r;
    }

    // READ-ONLY: current fan-curve point tables (temps + speeds) for CPU (Fan 1) and GPU (Fan 2).
    public static (int[] cpuTemp, int[] cpuSpeed, int[] gpuTemp, int[] gpuSpeed)? ReadFanCurve(DeviceProfile dev)
    {
        if (dev.FanCurve is not { } fc) return null;
        // Backup path: the tables live in block slots (BlockCurveSpec), the same pairs the
        // editor shows on every other board (anchor + thresholds / speeds).
        if (_backup is { } bk && bk.Spec.CpuCurve is { } cc)
        {
            int[] Slots(BlockCurveSpec? c, Func<BlockCurveSpec, int, BlockRef> pick)
            {
                var arr = new int[fc.Points];
                if (c == null) return arr;
                for (int i = 0; i < fc.Points && i < c.Count; i++) arr[i] = EcBlocks.Read(pick(c, i));
                return arr;
            }
            return (Slots(cc, (c, i) => c.Temp(i)), Slots(cc, (c, i) => c.Speed(i)),
                    Slots(bk.Spec.GpuCurve, (c, i) => c.Temp(i)), Slots(bk.Spec.GpuCurve, (c, i) => c.Speed(i)));
        }
        int[] Read(byte baseAddr)
        {
            var arr = new int[fc.Points];
            for (int i = 0; i < fc.Points; i++) arr[i] = ReadRaw((byte)(baseAddr + i));
            return arr;
        }
        return (Read(fc.CpuTempBase), Read(fc.CpuSpeedBase), Read(fc.GpuTempBase), Read(fc.GpuSpeedBase));
    }

    // Write the fan-curve point tables (temps + speeds) for CPU (Fan 1) and GPU (Fan 2).
    // On a single-fan board the editor and the sweep write the Fan 1 tables only, the way the
    // vendor's one-slider software does (issue #293: MSI Center 2.0.74 leaves the Fan 2 tables
    // at their factory values). bothTables = true writes the Fan 2 tables regardless: the
    // two-table test needs them, and so does its restore.
    /// <summary>
    /// (#293) The owner's opt-in on a single-fan board: when it answers true for the model, every
    /// normal curve write (Apply, presets, CLI, the sweep) puts the Fan 1 curve into the Fan 2
    /// tables as well, so the fan - which follows the higher of the two tables - follows the one
    /// curve alone. Set by the tray context and the CLI from AppSettings.BothTablesFw; null = off.
    /// </summary>
    public static Func<DeviceProfile, bool>? MirrorToFan2 { get; set; }

    public static void WriteFanCurve(DeviceProfile dev, int[] cpuTemp, int[] cpuSpeed, int[] gpuTemp, int[] gpuSpeed, bool bothTables = false)
    {
        if (dev.FanCurve is not { } fc) return;
        bool fan2 = bothTables || !fc.SingleFan;
        if (!bothTables && fc.SingleFan && (MirrorToFan2?.Invoke(dev) ?? false))
        {
            gpuTemp = cpuTemp; gpuSpeed = cpuSpeed; fan2 = true;
        }
        // Backup path: every value is range-checked and put on its slot's allow-list right
        // before the write; the gate in BackupWrite does the rest (locked until the path test
        // has passed on this machine).
        Interlocked.Increment(ref _curveGen);
        if (_backup is { } bk && bk.Spec.CpuCurve is { } cc)
        {
            byte[] T(int[] v, int n) => Enumerable.Range(0, n).Select(i => (byte)Math.Clamp(i < v.Length ? v[i] : 0, 0, 110)).ToArray();
            byte[] S(int[] v, int n) => Enumerable.Range(0, n).Select(i => (byte)Math.Clamp(i < v.Length ? v[i] : 0, 0, fc.MaxFanPct)).ToArray();
            int nc = Math.Min(fc.Points, cc.Count);
            var gc = fan2 ? bk.Spec.GpuCurve : null;
            int ng = gc == null ? 0 : Math.Min(fc.Points, gc.Count);
            var want = new BackupCurveIntent(T(cpuTemp, nc), S(cpuSpeed, nc),
                gc == null ? null : T(gpuTemp, ng), gc == null ? null : S(gpuSpeed, ng));
            lock (_wmiLock)
            {
                WriteBackupTables(bk, want);
                _backupCurve = want;
            }
            return;
        }
        void W(byte baseAddr, int[] vals)
        {
            for (int i = 0; i < fc.Points && i < vals.Length; i++)
                WriteRaw((byte)(baseAddr + i), (byte)Math.Clamp(vals[i], 0, 255));
        }
        lock (_wmiLock)
        {
            W(fc.CpuTempBase, cpuTemp); W(fc.CpuSpeedBase, cpuSpeed);
            if (fan2) { W(fc.GpuTempBase, gpuTemp); W(fc.GpuSpeedBase, gpuSpeed); }
        }
    }

    public static void SetFanMode(DeviceProfile dev, byte value)
    {
        Interlocked.Increment(ref _curveGen);
        WriteRaw(dev.FanMode, value);
    }

    // ---------------- backup path: is the curve still there? (#48, #352) ----------------
    // On a Delta 15 the diagnostic package of #352 caught the controller holding its factory
    // tables seconds after GhostDeck had written the owner's curve and the fan mode 0x8D, while
    // the path test and the two-table test, which write the tables many seconds after the mode,
    // saw their tables kept. So after a curve is applied on this path the tables are read back
    // once, and written again if they differ: at 2 s, 2 s and 4 s, at most two more writes, on a
    // worker. Anything else written in between (another curve, a fan mode, a profile) supersedes
    // the check, and so does a fan mode that is no longer the curve mode. A curve that had to be
    // written again, or that the controller would not keep, is noted in the change history.

    private sealed record BackupCurveIntent(byte[] CpuT, byte[] CpuS, byte[]? GpuT, byte[]? GpuS);
    private static BackupCurveIntent? _backupCurve;
    private static int _curveGen;
    public static int[] CurveCheckDelaysMs { get; set; } = { 2000, 2000, 4000 };

    private static void WriteBackupTables(BackupState bk, BackupCurveIntent want)
    {
        void Table(BlockCurveSpec? c, byte[]? temps, byte[]? speeds)
        {
            if (c == null || temps == null || speeds == null) return;
            for (int i = 0; i < temps.Length && i < speeds.Length && i < c.Count; i++)
            {
                BackupAllow(c.Temp(i), temps[i]); BackupWrite(c.Temp(i), temps[i]);
                BackupAllow(c.Speed(i), speeds[i]); BackupWrite(c.Speed(i), speeds[i]);
            }
        }
        Table(bk.Spec.CpuCurve, want.CpuT, want.CpuS);
        Table(bk.Spec.GpuCurve, want.GpuT, want.GpuS);
    }

    /// <summary>Reads both tables fresh: whether they equal <paramref name="want"/>, and the speed slots held, for the history entry.</summary>
    private static (bool Same, string Held) ReadBackBackupTables(BackupState bk, BackupCurveIntent want)
    {
        bool Same(BlockCurveSpec? c, byte[]? temps, byte[]? speeds, out int[] heldSpeeds)
        {
            heldSpeeds = Array.Empty<int>();
            if (c == null || temps == null || speeds == null) return true;
            EcBlocks.ReadFresh(c.Temp(0));   // the rest of the block comes from this fresh read
            heldSpeeds = Enumerable.Range(0, speeds.Length).Select(i => EcBlocks.Read(c.Speed(i))).ToArray();
            for (int i = 0; i < temps.Length; i++)
                if (EcBlocks.Read(c.Temp(i)) != temps[i] || heldSpeeds[i] != speeds[i]) return false;
            return true;
        }
        bool cpu = Same(bk.Spec.CpuCurve, want.CpuT, want.CpuS, out var cs);
        bool gpu = Same(bk.Spec.GpuCurve, want.GpuT, want.GpuS, out var gs);
        string held = "CPU " + string.Join("/", cs) + (gs.Length > 0 ? " · GPU " + string.Join("/", gs) : "");
        return (cpu && gpu, held);
    }

    /// <summary>
    /// After a curve was applied (tables + curve fan mode) on the backup path: check on a worker
    /// that the controller kept it, and write it again when it did not. No-op on every other path.
    /// </summary>
    public static void VerifyBackupCurveLater(DeviceProfile dev)
    {
        if (_backup is not { } bk || bk.Spec.CpuCurve == null || dev.FanCurve is not { } fc || _backupCurve is not { } want) return;
        int gen = Volatile.Read(ref _curveGen);
        var delays = CurveCheckDelaysMs;
        Task.Run(() =>
        {
            int rewrites = 0;
            try
            {
                for (int attempt = 0; attempt < delays.Length; attempt++)
                {
                    Thread.Sleep(delays[attempt]);
                    lock (_wmiLock)
                    {
                        if (Volatile.Read(ref _curveGen) != gen || !ReferenceEquals(_backup, bk)) return;   // superseded
                        if (EcBlocks.ReadFresh(bk.Spec.FanMode) != fc.AdvancedModeValue) return;           // no longer the curve mode
                        var (same, held) = ReadBackBackupTables(bk, want);
                        if (same)
                        {
                            if (rewrites > 0) ChangeLog.Add(ChangeSource.FanCurve, string.Format(Lang.T("log_curve_rewritten"), rewrites), held);
                            return;
                        }
                        if (attempt == delays.Length - 1)
                        {
                            ChangeLog.Add(ChangeSource.FanCurve, string.Format(Lang.T("log_curve_not_kept"), rewrites), held);
                            return;
                        }
                        WriteBackupTables(bk, want);
                        rewrites++;
                    }
                }
            }
            catch { }   // a refused read or write ends the check; the curve itself was applied by the caller
        });
    }

    // Super Battery limiter: msi-ec drives 0xEB with a 0x0F MASK - the kernel driver changes
    // only the low nibble and preserves the top bits. The Modern 14 B11MOU (issue #170) shows
    // why that matters: its firmware keeps bit 7 of 0xEB set at all times, so a full-byte
    // write of 00/0F would clear a flag that is not ours. Recipes still carry plain
    // "0xEB=0x0F" values; the write path applies them through the mask. On every other board
    // on record the high nibble reads 0, so the written byte is identical to before.
    private const byte SuperBattAddr = 0xEB, SuperBattMask = 0x0F;

    public static void Apply(IEnumerable<(byte addr, byte val)> recipe)
    {
        Interlocked.Increment(ref _curveGen);
        lock (_wmiLock)
            foreach (var (addr, val) in recipe)
            {
                if (addr == SuperBattAddr)
                {
                    byte cur = ReadFresh(addr);
                    WriteRaw(addr, (byte)((cur & ~SuperBattMask) | (val & SuperBattMask)));
                }
                else WriteRaw(addr, val);
            }
    }

    public static void SetChargeLimit(DeviceProfile dev, int percent)
    {
        if (percent < 10 || percent > 100) return;
        WriteRaw(dev.ChargeCtrl, (byte)(0x80 | percent));
    }

    // Cooler Boost (max fans) — msi-ec bit 7 of 0x98. Read-modify-write so we touch only that bit.
    public static bool GetCoolerBoost(DeviceProfile dev) =>
        (ReadRaw(dev.CoolerBoost) & dev.CoolerBoostMask) != 0;

    /// <summary>
    /// Reads the bit and writes it in one step. True = this call changed it. False = it was in the
    /// asked state already and nothing was written: for "off" that means Fan Boost ended somewhere
    /// else (the fan key, the vendor's app), and whatever belongs to "my boost is over" (putting the
    /// fan mode back) is not the caller's to do.
    /// </summary>
    public static bool SetCoolerBoost(DeviceProfile dev, bool on)
    {
        lock (_wmiLock)
        {
            byte cur = ReadFresh(dev.CoolerBoost);
            if (((cur & dev.CoolerBoostMask) != 0) == on) return false;
            byte next = on ? (byte)(cur | dev.CoolerBoostMask) : (byte)(cur & ~dev.CoolerBoostMask);
            WriteRaw(dev.CoolerBoost, next);
            return true;
        }
    }

    // (#26) Keyboard-backlight level, 0-3 = off/low/mid/high. msi-ec kbd_bl: the register holds
    // 0x80 | level (state_base_value 0x80); the level itself lives in the low 2 bits. The address
    // is per-family (0xF3 / 0xD3), resolved by Devices.KbdBacklightFor.
    public static int GetKbdBacklight(byte addr) => ReadByte(addr) & 0x03;

    public static void SetKbdBacklight(byte addr, int level) =>
        WriteRaw(addr, (byte)(0x80 | Math.Clamp(level, 0, 3)));

    // (#27) Webcam switch + block, msi-ec 0x2E / 0x2F bit 1 (identical across every conf).
    // 0x2E is the same switch the Fn camera key flips: bit set = camera on the USB bus.
    // 0x2F is a lock ABOVE that switch and is INVERTED: bit set = switching allowed,
    // bit clear = camera stays off and the Fn key / soft switch stop working.
    private const byte WebcamAddr = 0x2E, WebcamBlockAddr = 0x2F, WebcamMask = 0x02;

    public static bool GetWebcam() => (ReadByte(WebcamAddr) & WebcamMask) != 0;
    public static void SetWebcam(bool on) => SetMaskedBit(WebcamAddr, WebcamMask, on);
    public static bool GetWebcamBlock() => (ReadByte(WebcamBlockAddr) & WebcamMask) == 0;
    public static void SetWebcamBlock(bool blocked) => SetMaskedBit(WebcamBlockAddr, WebcamMask, !blocked);

    // Panel OverDrive: 0x2E bit 4 = on, bit 5 = which of the two strengths the panel takes;
    // 0x2F bit 4 = the laptop can do it. 0x2E is the byte of the camera switch, so only these
    // two bits ever change. Which panels: PanelOverDrive.
    private const byte OverDriveAddr = 0x2E, OverDriveCapAddr = 0x2F, OverDriveMask = 0x10, OverDriveHighMask = 0x20;

    // 0xFF is not a state of either byte but a read that found nothing: null, neither yes nor no
    public static bool? GetOverDriveSupported() => Bit4(ReadByte(OverDriveCapAddr));
    public static bool? GetOverDrive() => Bit4(ReadByte(OverDriveAddr));
    private static bool? Bit4(byte v) => v == 0xFF ? null : (v & OverDriveMask) != 0;

    /// <summary>Writes the switch and reads it back. False = the controller did not take it. Switching on
    /// also sets the panel group's strength bit, as MSI's software does; switching off leaves it.</summary>
    public static bool SetOverDrive(bool on, bool high)
    {
        lock (_wmiLock)
        {
            byte cur = ReadFresh(OverDriveAddr);
            if (cur == 0xFF) return false;   // a read that found nothing
            byte touched = on ? (byte)(OverDriveMask | OverDriveHighMask) : OverDriveMask;
            byte bits = on ? (byte)(OverDriveMask | (high ? OverDriveHighMask : 0)) : (byte)0;
            byte next = (byte)((cur & ~touched) | bits);
            if (next != cur) WriteRaw(OverDriveAddr, next);
            byte back = ReadFresh(OverDriveAddr);
            return back != 0xFF && ((back ^ next) & touched) == 0;
        }
    }

    // Fn/Windows key swap, msi-ec fn_win_swap: bit 4 at a per-family address with a per-family
    // direction invert (Devices.FnWinSwapFor). Normalized like msi-ec's fn_key attribute:
    // fn-left = !(raw bit ^ invert). Persisted by the EC itself, survives reboots.
    private const byte FnWinSwapMask = 0x10;

    public static bool GetFnLeft((byte Addr, bool Invert) fs) =>
        !(((ReadByte(fs.Addr) & FnWinSwapMask) != 0) ^ fs.Invert);

    /// <summary>Puts the Fn key on the named side and reads the bit back. False = the controller did not take it.</summary>
    public static bool SetFnLeft((byte Addr, bool Invert) fs, bool left)
    {
        bool bit = !left ^ fs.Invert;
        lock (_wmiLock)
        {
            SetMaskedBit(fs.Addr, FnWinSwapMask, bit);
            return ((ReadFresh(fs.Addr) & FnWinSwapMask) != 0) == bit;
        }
    }

    /// <summary>Fn and Windows change places, whichever side each is on now: flips the bit and reads it
    /// back. False = the register did not take it (a board that has no such switch).</summary>
    public static bool SwapFnWin(byte addr)
    {
        lock (_wmiLock)
        {
            byte next = (byte)(ReadFresh(addr) ^ FnWinSwapMask);
            WriteRaw(addr, next);
            return ((ReadFresh(addr) ^ next) & FnWinSwapMask) == 0;
        }
    }

    private static void SetMaskedBit(byte addr, byte mask, bool set)
    {
        lock (_wmiLock)
        {
            byte cur = ReadFresh(addr);
            byte next = set ? (byte)(cur | mask) : (byte)(cur & ~mask);
            WriteRaw(addr, next);
        }
    }

    public static ProfileId GetCurrent(DeviceProfile dev)
    {
        try
        {
            var shift = ReadRaw(dev.ShiftMode);
            // comfort shift -> Silent vs Balanced is told apart ONLY by the fan byte (0x34 is the
            // same in both). 0x1D = Silent; anything else (0x0D auto, or 0x8D custom curve) = Balanced.
            // This is correct by design: a custom curve overwrites 0x1D, which really does drop the
            // Silent power policy, so the machine genuinely becomes Balanced + custom fans.
            return ByShift(dev, shift) ?? (ReadRaw(dev.FanMode) == dev.FanSilentValue ? ProfileId.Silent : ProfileId.Balanced);
        }
        catch { return ProfileId.Balanced; }
    }

    // The profiles the shift byte names by itself; null = comfort shift (Silent or Balanced).
    private static ProfileId? ByShift(DeviceProfile dev, byte shift)
    {
        if (shift == dev.ShiftTurboValue) return ProfileId.Extreme;
        // A board's fourth shift value sits on top of the turbo state rather than beside it, so
        // it reports as Extreme. Without this the comfort branch would claim it, and the
        // 3 s poll would log a profile change every time the vendor software set that mode.
        if (dev.FourthMode is { } fm && shift == fm.ShiftValue) return ProfileId.Extreme;
        if (shift == dev.ShiftEcoValue) return ProfileId.SuperBattery;
        return null;
    }

    /// <summary>
    /// The profile and the fan-mode byte it was told from, both read in this call. False when a
    /// read failed: <see cref="GetCurrent"/> answers Balanced then, which a caller that acts on a
    /// CHANGE of profile must not take for one.
    /// </summary>
    public static bool TryGetCurrent(DeviceProfile dev, out ProfileId id, out byte fanMode)
    {
        id = ProfileId.Balanced; fanMode = 0;
        try
        {
            fanMode = ReadRaw(dev.FanMode);
            id = ByShift(dev, ReadRaw(dev.ShiftMode)) ?? (fanMode == dev.FanSilentValue ? ProfileId.Silent : ProfileId.Balanced);
            return true;
        }
        catch { return false; }
    }

    // "Hardware readings unavailable": when the current run of refused reads began (UTC ticks),
    // 0 while reads succeed. A single refused read is normal (sleep/resume, the WMI provider host
    // recycling); only a run longer than ReadsLostAfter means the numbers on screen would freeze,
    // so that is when the tray icons, the overlay and Status show "--" and a note (TECHNICAL §83).
    private static long _failSince;
    public static readonly TimeSpan ReadsLostAfter = TimeSpan.FromSeconds(10);
    public static bool ReadsLost
    {
        get
        {
            long t = Interlocked.Read(ref _failSince);
            return t != 0 && DateTime.UtcNow.Ticks - t >= ReadsLostAfter.Ticks;
        }
    }

    /// <summary>
    /// The one entry point for periodic hardware sampling. A WMI call can be refused for reasons
    /// unrelated to the EC (provider host recycling, sleep/resume, service restart, system
    /// shutdown); that is a missing sample, not an app error, so the failure is absorbed HERE -
    /// callers get false, keep their last good data and simply try again on their next tick.
    /// </summary>
    public static bool TryReadHw(DeviceProfile dev, out HwSnapshot hw)
    {
        try
        {
            hw = ReadHw(dev);
            Interlocked.Exchange(ref _failSince, 0);
            return true;
        }
        catch (Exception ex) when (ex is ManagementException or COMException
            or ObjectDisposedException or InvalidOperationException)
        {
            AppLifecycle.Report(ex, "ec");   // transient codes are dropped there; oddities land in errors.log
            Interlocked.CompareExchange(ref _failSince, DateTime.UtcNow.Ticks, 0);   // start of the run
            hw = default;
            return false;
        }
    }

    private static HwSnapshot ReadHw(DeviceProfile dev)
    {
        // Backup path: temperatures, fan duty and the tachometers come from their block slots.
        // The charge-limit register has no slot there, so it reads as 0 (= not managed).
        if (_backup is { } b)
        {
            int Slot(BlockRef? r) => r != null ? EcBlocks.Read(r) : 0;
            // The tachometers are byte pairs on this path too, the high byte in the next instance
            // (MSI_AP[3]:[2], [5]:[4]) - the vendor's own read (EcBlocks.ReadPair).
            int Tach(BlockRef? r) => r != null ? EcBlocks.ReadPair(r) : 0;
            int dutyCap = dev.FanCurve?.MaxFanPct ?? 100;
            int cpuT = Slot(b.Spec.CpuTemp), gpuT = Slot(b.Spec.GpuTemp);
            return new HwSnapshot(
                cpuT is > 0 and < 120 ? cpuT : 0, gpuT is > 0 and < 120 ? gpuT : 0,
                Math.Min(dutyCap, Slot(b.Spec.CpuDuty)), Math.Min(dutyCap, Slot(b.Spec.GpuDuty)),
                0, _firmwareCache ?? "",
                RpmFromRaw(Tach(b.Spec.CpuRpm), dev.RpmConst), RpmFromRaw(Tach(b.Spec.GpuRpm), dev.RpmConst));
        }
        // One lock for the whole sample: these reads belong to the same tick, and holding it keeps
        // a scene/profile write from landing in the middle of them.
        lock (_wmiLock)
        {
            int cpuT = ReadRaw(dev.CpuTemp);
            int gpuT = ReadRaw(dev.GpuTemp);
            // Fan duty is a raw PWM value; the ceiling for display is the model's own speed scale
            // (boards with a curve honour values above 100 - MSI Center's sliders go to 150).
            int dutyCap = dev.FanCurve?.MaxFanPct ?? 100;
            // inside a Shared scope the fans and the charge limit may have their own, longer ages
            int live = _sharedMs;
            int fansAge = live > 0 && _sharedFansMs > live ? _sharedFansMs : live;
            int stateAge = live > 0 && _sharedStateMs > live ? _sharedStateMs : live;
            int cpuF, gpuF, chg, cpuRpm, gpuRpm;
            try
            {
                _sharedMs = fansAge;
                cpuF = Math.Min(dutyCap, (int)ReadRaw(dev.CpuFan));
                gpuF = Math.Min(dutyCap, (int)ReadRaw(dev.GpuFan));
                cpuRpm = dev.CpuRpmAddr16 != 0 ? RpmFromWide(dev.CpuRpmAddr16, dev.RpmConst)
                                               : RpmFrom(dev.CpuRpmAddr, dev.RpmConst);
                gpuRpm = dev.GpuRpmAddr16 != 0 ? RpmFromWide(dev.GpuRpmAddr16, dev.RpmConst)
                                               : RpmFrom(dev.GpuRpmAddr, dev.RpmConst);
                _sharedMs = stateAge;
                chg = ReadRaw(dev.ChargeCtrl) & 0x7F;
            }
            finally { _sharedMs = live; }
            string fw = WithSession((inst, _) => ReadFirmware(inst));
            return new HwSnapshot(cpuT, gpuT, cpuF, gpuF, chg, fw, cpuRpm, gpuRpm);
        }
    }

    // MSI EC stores fan tach as a divisor: RPM = const / raw (raw 0 -> stopped). A raw value in the
    // low single digits is not a fan speed, it is the register caught between updates: raw 2 reads
    // as 239000 RPM, and that lands in Status, the overlay and a power-test report as if it meant
    // something. Past what a laptop fan can physically do we report nothing instead.
    //
    // The ceiling is 8000, not the arbitrary 12000 it started as (issue #92). Two measurements
    // set it: read as a single byte - how every tachometer was read before the pairs - the LOWEST
    // speed the register could express was 478000/255 = 1874 RPM, so a slower fan came out as
    // ~9958 RPM, which passed 12000 and reached Status as a number; and the fastest fan we have
    // ever logged on any model is 7206 RPM (GE66 under load with Fan Boost). With the pair that
    // floor is gone; the ceiling still catches a value torn between EC updates. No reading beats
    // a wrong one.
    private const int MaxPlausibleRpm = 8000;

    private static int RpmFrom(byte addr, int rpmConst) => addr == 0 ? 0 : RpmFromRaw(ReadRaw(addr), rpmConst);

    /// <summary>
    /// A fan tachometer is on record for the path in use: the EC registers on the method
    /// interface, the MSI_AP slots on the backup path, where EC addresses play no part. The fan
    /// sweep and the two-table test ask this before they judge a fan by its speed.
    /// </summary>
    public static bool HasTach(DeviceProfile dev) => _backup is { } b
        ? b.Spec.CpuRpm != null || b.Spec.GpuRpm != null
        : dev.CpuRpmAddr != 0 || dev.GpuRpmAddr != 0 || dev.CpuRpmAddr16 != 0 || dev.GpuRpmAddr16 != 0;

    /// <summary>The tachometer as a report names it: "0xC8:C9 (16-bit)", "0xC9", "MSI_AP[3]:[2]" or "-".</summary>
    public static string TachName(DeviceProfile dev, bool gpuFan)
    {
        if (_backup is { } b)
        {
            var r = gpuFan ? b.Spec.GpuRpm : b.Spec.CpuRpm;
            return r == null ? "-" : $"{r.Class}[{r.Index + 1}]:[{r.Index}]";
        }
        byte wide = gpuFan ? dev.GpuRpmAddr16 : dev.CpuRpmAddr16, single = gpuFan ? dev.GpuRpmAddr : dev.CpuRpmAddr;
        return wide != 0 ? $"0x{wide:X2}:{wide + 1:X2} (16-bit)" : single != 0 ? $"0x{single:X2}" : "-";
    }

    internal static int RpmFromRaw(int raw, int rpmConst)
    {
        if (raw == 0) return 0;
        int rpm = rpmConst / raw;
        return rpm <= MaxPlausibleRpm ? rpm : 0;
    }

    // Wide-tach variant: the divisor is a big-endian byte pair at addr (high) : addr+1 (low).
    // The two reads are not atomic, so a value torn between EC updates can occur; like the
    // single-byte mid-update case it lands outside the plausibility window and is dropped.
    private static int RpmFromWide(byte addr, int rpmConst)
    {
        if (addr == 0) return 0;
        int raw;
        lock (_wmiLock)
        {
            // The pair is one number, remembered as one (_pairVal): it is answered from memory only
            // when THIS reader fetched both halves, one right after the other, recently enough.
            // The per-byte memory is not used for it: another reader may have refreshed one half.
            int age = _sharedMs;
            if (_backup == null && age > 0 && _pairAt[addr] != 0 && Environment.TickCount64 - _pairAt[addr] < age)
            {
                _saved += 2;
                raw = _pairVal[addr];
            }
            else
            {
                int before = _sharedMs;
                _sharedMs = 0;
                try { raw = (ReadRaw(addr) << 8) | ReadRaw((byte)(addr + 1)); }
                finally { _sharedMs = before; }
                if (_backup == null) { _pairVal[addr] = raw; _pairAt[addr] = Environment.TickCount64; }
            }
        }
        if (raw == 0) return 0;
        int rpm = rpmConst / raw;
        return rpm <= MaxPlausibleRpm ? rpm : 0;
    }

    /// <summary>
    /// READ-ONLY scan to locate the fan tach registers: returns every address whose byte PAIR
    /// (addr = high byte, addr+1 = low byte) gives a plausible fan speed, so it can be matched
    /// against the RPM that MSI Center shows. A pair that starts on the low byte of a real pair
    /// reads as a huge divisor and drops out by itself. Used by the test/discovery dialog.
    /// </summary>
    public static List<(byte addr, int rpm)> RpmScan(int rpmConst = DeviceProfile.DefaultRpmConst)
    {
        var dump = DumpAll();
        var hits = new List<(byte, int)>();
        for (int a = 0; a < 255; a++)
        {
            int raw = (dump[a] << 8) | dump[a + 1];
            if (raw == 0) continue;
            int rpm = rpmConst / raw;
            if (rpm is >= 1500 and <= 6500) hits.Add(((byte)a, rpm));
        }
        return hits;
    }
}
