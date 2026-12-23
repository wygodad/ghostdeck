using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GhostDeck;

/// <summary>
/// Extra hardware metrics that don't come from the MSI EC: GPU utilisation %, VRAM used, the
/// integrated GPU's load and shared memory on a two-card laptop, and an approximate CPU clock. All read via Windows PDH performance counters using the *English* counter
/// API (PdhAddEnglishCounter), so the counter paths work regardless of the OS display language
/// (Polish etc.). This is the deliberate "no kernel driver" path (see TECHNICAL §21): PDH is the same
/// source Task Manager uses — no WinRing0/MSR, no anti-cheat risk. Everything is guarded: on any
/// failure the getters return -1 and the UI shows "—".
/// </summary>
internal static class Perf
{
    private const uint PDH_FMT_DOUBLE = 0x00000200, PDH_FMT_NOCAP100 = 0x00008000;
    private const uint PDH_MORE_DATA = 0x800007D2;

    [StructLayout(LayoutKind.Explicit)]
    private struct FmtValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double doubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FmtItem { public IntPtr szName; public FmtValue value; }

    [DllImport("pdh.dll")] private static extern uint PdhOpenQuery(string? src, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint fmt, out uint type, out FmtValue value);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint fmt, ref uint size, out uint count, IntPtr buffer);

    private static readonly object _lock = new();
    private static bool _init, _ok;
    private static IntPtr _query, _cpuPerf, _gpu3d, _vram, _shared, _energy;
    private static int _baseMhz;
    private static DateTime _lastTick = DateTime.MinValue;

    // last sampled values (-1 = unavailable)
    private static int _gpuUsage = -1, _vramMb = -1, _cpuClock = -1, _igpuUsage = -1, _igpuSharedMb = -1;
    // Processor package power in watts (-1 = the processor exposes no energy counters). Windows'
    // "Energy Meter" counters publish the processor's own energy accounting (RAPL on Intel) as
    // Power per domain, in milliwatts: on the GE78HX the RAPL_Package0_PKG instance reads ~22 800
    // at a light load (22.8 W), PP0 (the cores) a little less, PP1 (the integrated graphics) ~7,
    // DRAM 0. The package domain is the whole chip, which is what a power profile caps. Roadmap
    // #116; TECHNICAL 89.
    private static double _cpuWatts = -1;
    // The counter set has a package instance on this machine. Sticky once seen: the first sample
    // after start carries no value yet (a rate counter needs two collections), and the Status box
    // must not come and go with that - it shows "-" for that second instead.
    private static bool _energyPresent;
    // The last half hour of package power, one point per tick that had a value (up to ~2500
    // points): the "trail" look of the Dashboard's CPU power widget draws 2 to 30 minutes of it,
    // and its "auto" scale is the peak of the window in view. In memory only, never on disk.
    private static readonly List<(DateTime At, double W)> _wattsTrail = new();
    private static readonly TimeSpan TrailKeep = TimeSpan.FromSeconds(30 * 60 + 5);

    // Counter instance names carry the adapter as "luid_0x<high>_0x<low>" (the same identifier
    // DXGI reports), so each card's readings are picked out by that prefix. Null keys = the
    // roles are unknown, and the readings fall back to adding every adapter up.
    private static string? _mainKey, _igpuKey;
    private static HashSet<string> _knownKeys = new();
    private static DateTime _rolesAt = DateTime.MinValue;

    private static void Init()
    {
        _init = true;
        try
        {
            _baseMhz = (int)(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0) ?? 0);
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) return;
            // % Processor Performance can exceed 100 on boost — that's what makes the clock estimate useful.
            if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _cpuPerf) != 0)
                PdhAddEnglishCounter(_query, @"\Processor(_Total)\% Processor Performance", IntPtr.Zero, out _cpuPerf);
            PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpu3d);
            PdhAddEnglishCounter(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _vram);
            PdhAddEnglishCounter(_query, @"\GPU Adapter Memory(*)\Shared Usage", IntPtr.Zero, out _shared);
            // absent on processors without the counters (the add fails and the handle stays zero)
            PdhAddEnglishCounter(_query, @"\Energy Meter(*)\Power", IntPtr.Zero, out _energy);
            LoadRoles();
            PdhCollectQueryData(_query);   // prime (rate counters need two samples)
            _ok = true;
        }
        catch { _ok = false; }
    }

    /// <summary>Refresh the sampled values (throttled to ~700 ms). Safe to call from any poll.</summary>
    public static void Tick()
    {
        lock (_lock)
        {
            if (!_init) Init();
            if (!_ok) return;
            if ((DateTime.UtcNow - _lastTick).TotalMilliseconds < 700) return;
            _lastTick = DateTime.UtcNow;
            try
            {
                if (PdhCollectQueryData(_query) != 0) return;

                if (_cpuPerf != IntPtr.Zero && PdhGetFormattedCounterValue(_cpuPerf, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out _, out var cv) == 0 && cv.CStatus == 0)
                    _cpuClock = _baseMhz > 0 ? (int)Math.Round(_baseMhz * cv.doubleValue / 100.0) : -1;

                bool unknownAdapter = false;
                var load = EngineLoadByAdapter(_gpu3d, ref unknownAdapter);
                var dedicated = SumByAdapter(_vram, ref unknownAdapter);
                var shared = SumByAdapter(_shared, ref unknownAdapter);

                _gpuUsage = load == null ? -1 : Pct(_mainKey == null ? load.Values.Sum() : load.GetValueOrDefault(_mainKey));
                _igpuUsage = load == null || _igpuKey == null ? -1 : Pct(load.GetValueOrDefault(_igpuKey));
                _vramMb = dedicated == null ? -1 : Mb(_mainKey == null ? dedicated.Values.Sum() : dedicated.GetValueOrDefault(_mainKey));
                _igpuSharedMb = shared == null || _igpuKey == null ? -1 : Mb(shared.GetValueOrDefault(_igpuKey));
                var (present, watts) = ReadPackagePower();
                if (present) _energyPresent = true;
                _cpuWatts = watts;
                if (watts >= 0)
                {
                    var now = DateTime.UtcNow;
                    _wattsTrail.Add((now, watts));
                    int drop = 0;
                    while (drop < _wattsTrail.Count && now - _wattsTrail[drop].At > TrailKeep) drop++;
                    if (drop > 0) _wattsTrail.RemoveRange(0, drop);
                }

                // An identifier we have not seen means the adapters changed under us (driver
                // update, a card disabled and enabled); read the roles again, at most every 30 s.
                if (unknownAdapter && (DateTime.UtcNow - _rolesAt).TotalSeconds > 30)
                {
                    GpuTelemetry.ForgetRoles();
                    LoadRoles();
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// The package domains of the Energy Meter counters: whether the set has one at all, and their
    /// sum in watts (-1 while no value is ready, or when the sum is not a processor's). The
    /// instance names are the firmware's ("RAPL_Package0_PKG"), compared ordinally - no interface
    /// language involved; the core, graphics and memory domains (PP0, PP1, DRAM) are parts of the
    /// package and are left out so nothing counts twice, as are _Total and PSYS (the platform
    /// domain, where a firmware exposes it). A reading outside 0.5-1000 W is dropped.
    /// </summary>
    private static (bool Present, double Watts) ReadPackagePower()
    {
        if (_energy == IntPtr.Zero) return (false, -1);
        uint size = 0, count = 0;
        uint first = PdhGetFormattedCounterArray(_energy, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
        if (first != PDH_MORE_DATA || size == 0) return (false, -1);
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_energy, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return (false, -1);
            int stride = Marshal.SizeOf<FmtItem>();
            bool present = false, any = false; double mw = 0;
            for (int i = 0; i < count; i++)
            {
                var it = Marshal.PtrToStructure<FmtItem>(buf + i * stride);
                string name = Marshal.PtrToStringUni(it.szName) ?? "";
                bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
                if (name.Equals("_Total", StringComparison.OrdinalIgnoreCase) || Has("DRAM") || Has("PP0") || Has("PP1") || Has("PSYS")) continue;
                if (!(Has("PKG") || Has("Package"))) continue;
                present = true;
                if (it.value.CStatus == 0) { mw += it.value.doubleValue; any = true; }
            }
            double w = mw / 1000.0;
            return (present, any && w is >= 0.5 and <= 1000 ? Math.Round(w, 1) : -1);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static int Pct(double v) => (int)Math.Clamp(Math.Round(v), 0, 100);
    private static int Mb(double bytes) => (int)Math.Round(bytes / (1024.0 * 1024.0));

    private static string LuidKey(long luid) => $"luid_0x{(uint)(luid >> 32):X8}_0x{(uint)luid:X8}";

    private static void LoadRoles()
    {
        _rolesAt = DateTime.UtcNow;
        var r = GpuTelemetry.GetRoles();
        _mainKey = r.Main is { } m ? LuidKey(m.Luid) : null;
        _igpuKey = r.Integrated is { } i ? LuidKey(i.Luid) : null;
        _knownKeys = r.KnownLuids.Select(LuidKey).ToHashSet();
    }

    /// <summary>
    /// Busy % per adapter, counted the way Task Manager counts it: the processes on one engine
    /// add up, and the adapter shows its busiest engine. Adding all engines together would count
    /// a card with two 3D engines twice. Null = the counter could not be read.
    /// </summary>
    private static Dictionary<string, double>? EngineLoadByAdapter(IntPtr counter, ref bool unknownAdapter)
    {
        var items = ReadArray(counter);
        if (items == null) return null;
        var perEngine = new Dictionary<string, double>();
        foreach (var (name, v) in items)
        {
            // pid_1234_luid_0x00000000_0x00017FEE_phys_0_eng_0_engtype_3D
            int a = name.IndexOf("luid_", StringComparison.Ordinal);
            int e = name.IndexOf("_engtype", StringComparison.Ordinal);
            if (a < 0 || e < a + 26) continue;
            string key = name.Substring(a, e - a);   // adapter + physical index + engine
            perEngine[key] = perEngine.GetValueOrDefault(key) + v;
        }
        var perAdapter = new Dictionary<string, double>();
        foreach (var (key, v) in perEngine)
        {
            string adapter = key[..26];
            if (_knownKeys.Count > 0 && !_knownKeys.Contains(adapter)) unknownAdapter = true;
            perAdapter[adapter] = Math.Max(perAdapter.GetValueOrDefault(adapter), v);
        }
        return perAdapter;
    }

    /// <summary>A per-adapter memory counter (one instance per adapter) keyed by adapter. Null = unreadable.</summary>
    private static Dictionary<string, double>? SumByAdapter(IntPtr counter, ref bool unknownAdapter)
    {
        var items = ReadArray(counter);
        if (items == null) return null;
        var perAdapter = new Dictionary<string, double>();
        foreach (var (name, v) in items)
        {
            int a = name.IndexOf("luid_", StringComparison.Ordinal);
            if (a < 0 || name.Length < a + 26) continue;
            string adapter = name.Substring(a, 26);
            if (_knownKeys.Count > 0 && !_knownKeys.Contains(adapter)) unknownAdapter = true;
            perAdapter[adapter] = perAdapter.GetValueOrDefault(adapter) + v;
        }
        return perAdapter;
    }

    // A wildcard counter's instances as (instance name, value); null when the counter is unreadable.
    private static List<(string Name, double Value)>? ReadArray(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return null;
        uint size = 0, count = 0;
        uint first = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
        if (first == 0 && count == 0) return new();           // no instances right now: nothing is busy
        if (first != PDH_MORE_DATA || size == 0) return null;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return null;
            var list = new List<(string, double)>((int)count);
            int stride = Marshal.SizeOf<FmtItem>();
            for (int i = 0; i < count; i++)
            {
                var it = Marshal.PtrToStructure<FmtItem>(buf + i * stride);
                if (it.value.CStatus == 0) list.Add((Marshal.PtrToStringUni(it.szName) ?? "", it.value.doubleValue));
            }
            return list;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Load % of the card the app calls "GPU" (the discrete one on a two-card laptop).</summary>
    public static int GpuUsage() { Tick(); return _gpuUsage; }
    /// <summary>Memory in use on that card, in MB.</summary>
    public static int VramUsedMb() { Tick(); return _vramMb; }
    public static int CpuClockMhz() { Tick(); return _cpuClock; }
    /// <summary>Processor package power in watts from Windows' Energy Meter counters; -1 = none, or no value yet.</summary>
    public static double CpuWatts() { Tick(); return _cpuWatts; }
    /// <summary>The processor exposes the package energy counter: the places that show it exist, even while the value is still "-".</summary>
    public static bool HasCpuWatts { get { Tick(); return _energyPresent; } }
    /// <summary>The last half hour of package power, oldest first (a copy; empty without the counter).</summary>
    public static IReadOnlyList<(DateTime At, double W)> CpuWattsTrail() { Tick(); lock (_lock) return _wattsTrail.ToArray(); }
    /// <summary>Load % of the integrated card; -1 when the laptop has none (or it cannot be read).</summary>
    public static int IgpuUsage() { Tick(); return _igpuUsage; }
    /// <summary>System memory the integrated card is using, in MB (it has no memory of its own); -1 = none.</summary>
    public static int IgpuSharedMb() { Tick(); return _igpuSharedMb; }
    /// <summary>True on a two-card laptop whose integrated card Windows currently lists.</summary>
    public static bool HasIgpu => GpuTelemetry.GetRoles().Integrated != null;

    // Total dedicated VRAM in MB (-1 = unknown), read once and cached - the total never changes at
    // runtime. It is the memory of the same card the load and VRAM-used readings describe, as DXGI
    // reports it; the display-adapter registry keys (HardwareInformation.qwMemorySize, largest
    // adapter) are the fallback when the roles are unknown. Same "no kernel driver" spirit as the
    // rest of Perf; on any failure we return -1 and the UI hides the bar.
    private static int _vramTotalMb = -2;   // -2 = not yet probed, -1 = unavailable
    public static int VramTotalMb()
    {
        if (_vramTotalMb != -2) return _vramTotalMb;
        if (GpuTelemetry.GetRoles().Main is { DedicatedBytes: > 0 } main)
            return _vramTotalMb = (int)(main.DedicatedBytes / (1024 * 1024));
        long maxBytes = 0;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls != null)
                foreach (var sub in cls.GetSubKeyNames())
                {
                    if (!int.TryParse(sub, out _)) continue;   // only the 0000/0001/... adapter keys
                    using var k = cls.OpenSubKey(sub);
                    var v = k?.GetValue("HardwareInformation.qwMemorySize");
                    long bytes = v switch
                    {
                        long l => l,
                        int i => i,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                        _ => 0,
                    };
                    if (bytes > maxBytes) maxBytes = bytes;
                }
        }
        catch { }
        _vramTotalMb = maxBytes > 0 ? (int)(maxBytes / (1024 * 1024)) : -1;
        return _vramTotalMb;
    }

    // ---- Physical disks with S.M.A.R.T. temperature (roadmap #17) ----
    // Names/sizes come from MSFT_PhysicalDisk; the temperature from the associated
    // MSFT_StorageReliabilityCounter. The counter class often cannot be enumerated directly
    // (returns nothing on many systems - PowerShell's Get-StorageReliabilityCounter also
    // requires piping a disk in), so each disk's counter is fetched via an ASSOCIATORS query.
    // Admin only, no kernel driver. Cached for 5 s (Status + overlay poll every second).
    // UsedGb/VolGb are summed over the disk's mounted volumes (MSI Center shows the same
    // numbers); VolGb <= SizeGb because unpartitioned space carries no volume.
    public readonly record struct DiskInfo(int Index, string Name, double SizeGb, int TempC, double UsedGb, double VolGb)
    {
        /// <summary>
        /// What tells this drive from any other: Windows' own object id of the physical disk. ""
        /// when Windows gave none; a reader that follows one drive over time then has only the
        /// number, the name and the size to go by.
        /// </summary>
        public string Uid { get; init; } = "";
    }

    /// <summary>One reading of the drives: the list and when it was taken (UTC), handed out as one
    /// object so a reader never pairs a list with the time of another reading. Ok = the storage
    /// query answered (an empty list of a failed query is not "no drives").</summary>
    public sealed record DiskReading(IReadOnlyList<DiskInfo> List, DateTime At, bool Ok);

    private static volatile DiskReading _reading = new(Array.Empty<DiskInfo>(), DateTime.MinValue, false);
    private static DateTime _disksAt = DateTime.MinValue;

    /// <summary>
    /// Set by the tray poll: neither the window nor the overlay is on screen. The disk list (WMI
    /// queries) is then refreshed every 20 s instead of 10; the SSD alert needs its temperature
    /// to stay high for 30 s, so it still sees two readings in a row within a minute.
    /// </summary>
    public static bool NothingShown { get; set; }
    private static int DisksEverySeconds => NothingShown ? 20 : 10;

    /// <summary>The disk list with the time it was read (refreshes it when stale, like <see cref="Disks"/>).</summary>
    public static DiskReading DisksReading() { Disks(); return _reading; }

    /// <summary>
    /// Everything here that queries Windows and waits: call from a worker so that the cached
    /// getters below have an answer when the window thread asks.
    /// </summary>
    public static void Warm()
    {
        try { Tick(); } catch { }
        try { Disks(); } catch { }
        try { BatteryMinutesLeft(); } catch { }
        try { GpuTelemetry.Read(); } catch { }
    }

    private static int _disksBusy, _battBusy;

    /// <summary>
    /// The disk list for the window thread: the last known answer at once, never a WMI query
    /// (0.35-0.4 s, measured). A stale answer starts a refresh on a worker.
    /// </summary>
    public static IReadOnlyList<DiskInfo> DisksCached()
    {
        if ((DateTime.UtcNow - _disksAt).TotalSeconds >= DisksEverySeconds && Interlocked.Exchange(ref _disksBusy, 1) == 0)
            Task.Run(() => { try { Disks(); } catch { } finally { _disksBusy = 0; } });
        return _reading.List;
    }

    /// <summary>The preview tool: temperatures by drive number instead of this computer's own; null = read them.</summary>
    internal static Dictionary<int, int>? DiskTempsForTest { get; set; }

    /// <summary>One drive's temperature in °C by the number Windows gives it (PhysicalDrive n), -1 = the drive reports none. For the window thread: never waits.</summary>
    public static int DiskTemp(int number)
    {
        if (DiskTempsForTest is { } given) return given.TryGetValue(number, out int t) ? t : -1;
        foreach (var d in DisksCached())
            if (d.Index == number) return d.TempC;
        return -1;
    }

    /// <summary>Battery time left for the window thread - same rule as <see cref="DisksCached"/>.</summary>
    public static int BatteryMinutesLeftCached()
    {
        // on the charger there is no time left to show, and the last estimate is not kept for the next unplugging
        if (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online) { _battMin = -1; _battMinAt = default; return -1; }
        if ((DateTime.UtcNow - _battMinAt).TotalSeconds >= 15 && Interlocked.Exchange(ref _battBusy, 1) == 0)
            Task.Run(() => { try { BatteryMinutesLeft(); } catch { } finally { _battBusy = 0; } });
        return _battMin;
    }

    public static IReadOnlyList<DiskInfo> Disks()
    {
        if ((DateTime.UtcNow - _disksAt).TotalSeconds < DisksEverySeconds) return _reading.List;
        _disksAt = DateTime.UtcNow;
        var list = new List<DiskInfo>();
        bool ok = false;
        try
        {
            const string ns = @"root\microsoft\windows\storage";

            // bulk read first - cheap when it works
            var temps = new Dictionary<string, int>();
            try
            {
                using var rc = new System.Management.ManagementObjectSearcher(
                    ns, "SELECT DeviceId, Temperature FROM MSFT_StorageReliabilityCounter");
                foreach (var o in rc.Get())
                {
                    string id = o["DeviceId"]?.ToString() ?? "";
                    if (id.Length > 0 && o["Temperature"] != null) temps[id] = Convert.ToInt32(o["Temperature"]);
                }
            }
            catch { }

            var rows = new List<(string Id, string Name, double Gb, string? ObjectId)>();
            using (var pd = new System.Management.ManagementObjectSearcher(
                ns, "SELECT ObjectId, DeviceId, FriendlyName, Size FROM MSFT_PhysicalDisk"))
                foreach (var o in pd.Get())
                {
                    string rid = o["DeviceId"]?.ToString() ?? "";
                    string rname = o["FriendlyName"]?.ToString() is { Length: > 0 } n ? n : "Disk " + rid;
                    double rgb = o["Size"] != null ? Convert.ToUInt64(o["Size"]) / 1e9 : 0;
                    rows.Add((rid, rname, rgb, o["ObjectId"]?.ToString()));
                }

            // Used space is remembered for a minute, but only for the same set of disks: a disk
            // number handed to another drive must not show the previous drive's numbers. The set
            // is named by each drive's own object id (two drives of one model and size differ in
            // it), in disk order so the order of the answer does not matter.
            var usage = VolumeUsageByDiskIndex(string.Join("|", rows
                .Select(r => r.Id + ":" + (r.ObjectId is { Length: > 0 } oid ? oid : r.Name + ":" + r.Gb.ToString("F0")))
                .OrderBy(k => k, StringComparer.Ordinal)));

            foreach (var (id, name, gb, objectId) in rows)
            {
                int idx = int.TryParse(id, out int pi) ? pi : -1;
                if (!temps.TryGetValue(id, out int t) || t <= 0)
                    t = TempViaAssociation(ns, objectId);
                if (t <= 0 && idx >= 0)
                    t = TempViaIoctl(idx);       // WMI counter absent on many systems - ask the device itself
                if (t <= 0 && idx >= 0)
                    t = TempViaNvmeSmart(idx);   // some drives skip the temperature property - read the NVMe SMART log

                (double used, double vol) = idx >= 0 && usage.TryGetValue(idx, out var u) ? u : (0, 0);
                list.Add(new DiskInfo(idx, name, gb, t is > 0 and < 120 ? t : -1, used, vol) { Uid = objectId ?? "" });
            }
            ok = true;
        }
        catch { }
        // Windows disk order (Disk 0, Disk 1…); the list and its time replaced as one object
        var reading = new DiskReading(list.OrderBy(d => d.Index).ToList(), DateTime.UtcNow, ok);
        _reading = reading;
        return reading.List;
    }

    // Last-resort temperature source: IOCTL_STORAGE_QUERY_PROPERTY with
    // StorageDeviceTemperatureProperty (= 52; value, 24-byte descriptor header and 16-byte
    // STORAGE_TEMPERATURE_INFO stride all verified against winioctl.h 10.0.19041, not recalled
    // from memory). Plain user-mode DeviceIoControl - elevation is enough, desiredAccess 0
    // suffices for property queries, no kernel driver involved.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h,
        uint code, byte[] inBuf, int inLen, byte[] outBuf, int outLen, out int ret, IntPtr ov);

    // Deepest fallback: the NVMe SMART/health log (LID 0x02) via a protocol-specific query -
    // the same route CrystalDiskInfo takes, supported by practically every NVMe drive even when
    // the simpler temperature property is not (e.g. Kingston SKC3000). Composite Temperature
    // sits at bytes 1-2 of the log, little-endian, in Kelvin. Struct layout verified against
    // winioctl.h / nvme.h 10.0.19041: STORAGE_PROTOCOL_SPECIFIC_DATA = 10 DWORDs (40 B),
    // ProtocolTypeNvme = 3, NVMeDataTypeLogPage = 2, NVME_LOG_PAGE_HEALTH_INFO = 0x02;
    // response payload starts at 8 (descriptor header) + ProtocolDataOffset.
    private static int TempViaNvmeSmart(int driveIndex)
    {
        const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
        try
        {
            using var h = CreateFileW($@"\\.\PhysicalDrive{driveIndex}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return -1;
            foreach (int propId in new[] { 49, 50 })   // StorageAdapterProtocolSpecificProperty, then the device variant
            {
                var buf = new byte[8 + 40 + 512];      // STORAGE_PROPERTY_QUERY header + protocol data + log payload
                BitConverter.GetBytes(propId).CopyTo(buf, 0);
                // STORAGE_PROTOCOL_SPECIFIC_DATA at AdditionalParameters (offset 8):
                BitConverter.GetBytes(3).CopyTo(buf, 8);        // ProtocolType = Nvme
                BitConverter.GetBytes(2).CopyTo(buf, 12);       // DataType = LogPage
                BitConverter.GetBytes(0x02).CopyTo(buf, 16);    // RequestValue = health-info log
                BitConverter.GetBytes(40).CopyTo(buf, 24);      // ProtocolDataOffset = sizeof(specific data)
                BitConverter.GetBytes(512).CopyTo(buf, 28);     // ProtocolDataLength
                var outBuf = new byte[8 + 40 + 512];
                if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buf, buf.Length, outBuf, outBuf.Length, out int ret, IntPtr.Zero))
                    continue;
                int dataOff = 8 + BitConverter.ToInt32(outBuf, 8 + 16);   // 8 + returned ProtocolDataOffset
                if (dataOff + 3 > ret) continue;
                int kelvin = outBuf[dataOff + 1] | (outBuf[dataOff + 2] << 8);
                int c = kelvin - 273;
                if (c is > 0 and < 120) return c;
            }
        }
        catch { }
        return -1;
    }

    private static int TempViaIoctl(int driveIndex)
    {
        const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
        try
        {
            using var h = CreateFileW($@"\\.\PhysicalDrive{driveIndex}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return -1;
            var inBuf = new byte[16];
            inBuf[0] = 52;   // STORAGE_PROPERTY_QUERY.PropertyId = StorageDeviceTemperatureProperty
            var outBuf = new byte[512];
            if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, inBuf, inBuf.Length, outBuf, outBuf.Length, out int ret, IntPtr.Zero)
                || ret < 24 + 16)
                return -1;
            int count = BitConverter.ToUInt16(outBuf, 12);   // InfoCount
            int best = -1;
            for (int i = 0; i < count && 24 + i * 16 + 4 <= ret; i++)
            {
                int t = BitConverter.ToInt16(outBuf, 24 + i * 16 + 2);   // Temperature, °C, signed
                if (t > best) best = t;
            }
            return best;
        }
        catch { return -1; }
    }

    // Used/total volume space per physical-disk index (MSFT_PhysicalDisk.DeviceId == the
    // Win32_DiskDrive index): partition -> logical-disk associations in root\cimv2.
    // Used space moves slowly and costs one WMI query per partition (each of them a registry
    // write on Windows 11 26H2, see Ec.Shared): asked once a minute, not with every disk refresh.
    // One snapshot: the map, when it was read and for which set of disks. Replaced as a whole, so
    // a reader on another thread sees the old one or the new one, never a mix.
    private sealed record UsageSnapshot(Dictionary<int, (double used, double vol)> Map, DateTime At, string Disks);
    private static volatile UsageSnapshot? _usage;

    private static Dictionary<int, (double used, double vol)> VolumeUsageByDiskIndex(string disks)
    {
        if (_usage is { } known && known.Disks == disks && (DateTime.UtcNow - known.At).TotalSeconds < 60) return known.Map;
        var map = new Dictionary<int, (double, double)>();
        try
        {
            using var parts = new System.Management.ManagementObjectSearcher(
                "SELECT DeviceID, DiskIndex FROM Win32_DiskPartition");
            foreach (var p in parts.Get())
            {
                int idx = Convert.ToInt32(p["DiskIndex"]);
                string pid = p["DeviceID"]?.ToString() ?? "";
                if (pid.Length == 0) continue;
                using var ld = new System.Management.ManagementObjectSearcher(
                    $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{pid}'}} WHERE AssocClass = Win32_LogicalDiskToPartition");
                foreach (var l in ld.Get())
                {
                    double size = l["Size"] != null ? Convert.ToUInt64(l["Size"]) / 1e9 : 0;
                    double free = l["FreeSpace"] != null ? Convert.ToUInt64(l["FreeSpace"]) / 1e9 : 0;
                    var cur = map.TryGetValue(idx, out var v) ? v : (0d, 0d);
                    map[idx] = (cur.Item1 + Math.Max(0, size - free), cur.Item2 + size);
                }
            }
            _usage = new UsageSnapshot(map, DateTime.UtcNow, disks);   // also when it is empty: an answer, not a failure
        }
        catch { }
        return map;
    }

    private static int TempViaAssociation(string ns, string? objectId)
    {
        if (string.IsNullOrEmpty(objectId)) return -1;
        try
        {
            // ObjectId contains backslashes and quotes - escape for the WQL object path
            string esc = objectId.Replace("\\", "\\\\").Replace("\"", "\\\"");
            using var s = new System.Management.ManagementObjectSearcher(
                new System.Management.ManagementScope(ns),
                new System.Management.RelatedObjectQuery(
                    $"ASSOCIATORS OF {{MSFT_PhysicalDisk.ObjectId=\"{esc}\"}} WHERE ResultClass = MSFT_StorageReliabilityCounter"));
            foreach (var o in s.Get())
                if (o["Temperature"] != null)
                    return Convert.ToInt32(o["Temperature"]);
        }
        catch { }
        return -1;
    }

    /// <summary>
    /// Temperatures of the first two disks in Windows order (-1 = not reporting) - the overlay's
    /// SSD metric. The overlay samples on the window thread once a second, so this reads the
    /// cached list (<see cref="DisksCached"/>) and never waits for the storage query.
    /// </summary>
    public static (int First, int Second) DiskTemps2()
    {
        var d = DisksCached();
        return (d.Count > 0 ? d[0].TempC : -1, d.Count > 1 ? d[1].TempC : -1);
    }

    // ---- Estimated battery time left (roadmap #15): Windows' own estimate via Win32_Battery. ----
    // EstimatedRunTime is in minutes; the API returns huge sentinel values (e.g. 0x44444444) when
    // charging or unknown. -1 = no estimate (on AC, no battery, or query failed). Cached for 15 s.
    private static int _battMin = -1;
    private static DateTime _battMinAt = DateTime.MinValue;

    public static int BatteryMinutesLeft()
    {
        if (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online) { _battMin = -1; _battMinAt = default; return -1; }
        if ((DateTime.UtcNow - _battMinAt).TotalSeconds < 15) return _battMin;
        _battMinAt = DateTime.UtcNow;
        int min = -1;
        try
        {
            if (SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online)
            {
                using var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT EstimatedRunTime FROM Win32_Battery");
                foreach (var o in searcher.Get())
                {
                    var t = o["EstimatedRunTime"];
                    if (t != null)
                    {
                        int m = Convert.ToInt32(Convert.ToUInt32(t));
                        if (m > 0 && m < 6000) min = m;   // sentinel/garbage guard (100 h cap)
                    }
                }
            }
        }
        catch { }
        _battMin = min;
        return _battMin;
    }
}
