using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GhostDeck;

/// <summary>
/// What is being written to the disks: how much per disk, and - when the user turns file
/// tracking on - to which files and by which programs. Read-only towards the system: it never
/// stops a program and writes nothing but its own small history file.
///
/// Two layers (measured on the reference machine, DOC/GhostDeck-zapis-na-dysk-pomiar.md):
///
/// 1. ALWAYS: the per-disk counter (IOCTL_DISK_PERFORMANCE, exact, free) every 3 s, and the
///    drive's own health log (NVMe: data written since new, percentage used) once an hour.
///
/// 2. FILE TRACKING (a switch, off by default): a kernel ETW session of our own. The measure is
///    always "bytes that reached the disk" (DiskIo write events), never what a program asked to
///    write: the per-process I/O counter mixes disk with network and misses memory-mapped
///    files, and file-level write events count cached data twice.
///      - light mode, the normal state: DISK_IO | DISK_FILE_IO, a few hundred events a second;
///      - full mode, for 30 s at most once in 5 minutes: + FILE_IO_INIT, to learn WHICH
///        PROGRAM writes a file that has grown large and has no program yet.
///    A disk write names its file by a key, and Windows hands a key to another file once the
///    first is gone. So a name is never looked up later: bytes of a key without a name wait
///    ("pending") until the file says its name on the way out (event 35) or the session is
///    stopped and Windows lists every open file (event 36). The session is therefore restarted
///    now and then - at most every minute, at least every ten - to get those names.
/// </summary>
internal static unsafe class DiskWrites
{
    public sealed record DiskStat(int Number, string Model, double SizeGb, string Letters, double NowBytesPerSec,
        long Hour, long Today, long Week, double LifetimeTb, int WearPct, long[] Minutes);
    public sealed record FileStat(string Path, string Program, int Disk, bool System, long Hour, long Today, long Week);

    private const int SampleMs = 3000;
    private const string SessionName = "GhostDeck-DiskIo";
    private static readonly Guid SessionGuid = new("B1D0C3A5-7E2F-4A6B-9C41-2F8E5D7A0C63");
    private static readonly Guid DiskIoGuid = new("3d6fa8d4-fe05-11d0-9dda-00c04fd7ba7c");
    private static readonly Guid FileIoGuid = new("90cbdc39-4a3e-11d1-84f4-0000f80464e3");
    private const uint FlagsLight = 0x00000100 | 0x00000200;                 // DISK_IO | DISK_FILE_IO
    private const uint FlagsFull = FlagsLight | 0x04000000 | 0x00020000;     // + FILE_IO_INIT + REGISTRY
    private static readonly Guid RegistryGuid = new("ae53722e-c863-11d2-8659-00c04fa321a1");
    private const long PendingRestartBytes = 8L << 20;
    private const long AttributeFromBytes = 16L << 20;
    private const int MaxFiles = 4000;

    // ---------------- state ----------------
    private static readonly object _lock = new();
    private static Thread? _worker;
    private static volatile bool _run;
    private static volatile bool _wantTracking;
    private static string _file = "";

    private sealed class DiskRec
    {
        public int Number; public IntPtr Handle; public string Model = ""; public double SizeGb; public string Letters = "";
        public long Prev = -1; public long PrevAt; public double NowBps; public double LifetimeTb = -1; public int Wear = -1;
        // What tells this drive from another under the same number: model, serial number, size.
        // "" = not known (a history file of the first test builds, a drive that does not say).
        public string Id = "";
        public readonly long[] Minutes = new long[60]; public long MinuteAt;      // ring, Minutes[59] = minute MinuteAt
        public readonly Dictionary<long, long> Hours = new();                     // local yyyyMMddHH -> bytes
    }

    private sealed class FileRec
    {
        public string Path = ""; public string Program = ""; public int Disk; public bool System;
        public readonly long[] Slots = new long[12]; public long SlotAt;          // 5-minute ring, Slots[11] = slot SlotAt
        public readonly Dictionary<int, long> Days = new();                       // local yyyyMMdd -> bytes
        public bool Gone;                                                         // left the list (Prune); a file key may still point here, see Live
    }

    private static readonly List<DiskRec> _disks = new();
    private static readonly Dictionary<string, FileRec> _files = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<ulong, FileRec> _keyRec = new();           // file key -> its record, while the file is open
    private static readonly Dictionary<ulong, (long Bytes, int Disk, int Day)> _pending = new();   // Day: when the first of these bytes was written
    private static readonly Dictionary<ulong, uint> _keyPid = new();              // full mode: who wrote to a key that has no name yet
    private static readonly Dictionary<uint, string> _pidName = new();
    private static readonly Dictionary<string, string> _devToDos = new(StringComparer.OrdinalIgnoreCase);
    // Who writes to the registry. A hive's log file (SOFTWARE.LOG1 ...) is written by Windows on
    // behalf of whoever changes the registry, so the file events never name the cause. In the
    // full-mode window the registry's own events do: every write (set value, delete) with its
    // process and key. They are counted per hive and program; the shares are from those samples.
    private sealed class RegRec
    {
        public readonly Dictionary<int, long> Days = new();                       // local yyyyMMdd -> write operations seen
        public readonly Dictionary<string, long> Keys = new(StringComparer.OrdinalIgnoreCase);
    }
    private static readonly Dictionary<(string Hive, string Program), RegRec> _reg = new();
    private static readonly Dictionary<ulong, string> _kcb = new();               // full mode only: key handle -> full key path
    private static long _regEvents, _regWrites, _regFailed, _nextRegMs;
    private static long _foreign;   // records in a layout that is not decoded (another version or pointer width)
    // full mode only: writes through a key handle whose name has not arrived yet (key handle -> program -> count).
    // Windows names the keys that were open before the window in its list at the stop.
    private static readonly Dictionary<ulong, Dictionary<string, long>> _regWait = new();
    private static readonly Dictionary<string, long> _regSetInfo = new();        // test log only: set-information calls per program in a window
    private static long _callbackErrors;
    private static string _firstCallbackError = "";
    private static readonly Dictionary<(Guid, byte, byte), (long Count, string Sample)> _seenEvents = new();   // test builds: what arrives in a full window
    private static long _pendingBytes;
    private static bool _rundown;                                                // a stop is in progress: Windows is listing the open files
    private static readonly HashSet<ulong> _keep = new();                         // keys that list named
    private static bool _firstRefresh;
    private static volatile int _dayKey;
    private static long _slot5, _minute;

    // ---------------- ETW ----------------
    private enum Mode { Off, Light, Full }
    private static Mode _mode = Mode.Off;
    private static ulong _session, _consumer = ulong.MaxValue;
    private static Thread? _etwThread;
    private static EventRecordCallbackDelegate? _cb;
    // Every session has a number. A consumer that did not end within the stop's wait keeps
    // delivering buffered events for a while: its callbacks carry the old number and are dropped,
    // so they cannot touch what the next session is counting. Its delegate is kept alive here
    // (Windows still calls it), and the count goes into the test log.
    private static int _gen;
    private static readonly List<EventRecordCallbackDelegate> _lateCallbacks = new();
    private static int _lateConsumers;
    private static volatile uint _consumerRc;   // what ProcessTrace returned when the consumer ended (0 = at our stop)
    private static long _events, _diskEvents;
    private static long _lastRestartMs, _fullUntilMs, _nextFullMs;

    /// <summary>Raised on the worker thread after every sample (every 3 s).</summary>
    public static event Action? Changed;
    /// <summary>File tracking is running.</summary>
    public static bool Tracking => _mode != Mode.Off;
    /// <summary>Why file tracking could not start ("" = no error).</summary>
    public static string TrackingError { get; private set; } = "";
    /// <summary>One line for diagnostics: mode, events, names waiting.</summary>
    public static string Diag
    {
        get { lock (_lock) return $"{_mode}, {Interlocked.Read(ref _events):N0} events ({Interlocked.Read(ref _diskEvents):N0} disk writes), {_keyRec.Count} files known by key, {_pending.Count} waiting for a name ({_pendingBytes / 1048576} MB), {_files.Count} files in the list"; }
    }

    // ---------------- lifecycle ----------------

    public static void Start(bool trackFiles)
    {
        if (_run) return;
        _file = Path.Combine(AppSettings.Dir, "disk-writes.json");
        _wantTracking = trackFiles;
        _run = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ControlStop();          // the kernel session must never outlive the app
        AppDomain.CurrentDomain.UnhandledException += (_, _) => ControlStop();
        _worker = new Thread(Worker) { IsBackground = true, Name = "GhostDeckDiskWrites", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    public static void SetTracking(bool on) => _wantTracking = on;

    public static void Stop()
    {
        if (!_run) return;
        _run = false;
        // the worker's way out is bounded: at most 2 s for the session's consumer, then the history
        // file; the kernel session itself is stopped first and by the exit handlers as well
        try { _worker?.Join(8000); } catch { }
    }

    private static void Worker()
    {
        try { ControlStop(); } catch { }
        try { Load(); } catch { }
        try { OpenDisks(); } catch { }
        var clock = Stopwatch.StartNew();
        long lastSave = 0, lastHealth = -3600_000, lastTopology = 0;
        while (_run)
        {
            try
            {
                long now = clock.ElapsedMilliseconds;
                Tick(DateTime.Now);
                if (now - lastTopology >= 60_000) { lastTopology = now; OpenDisks(); }   // drives come and go; the letters with them
                if (now - lastHealth >= 3600_000 || _healthDue) { lastHealth = now; _healthDue = false; ReadHealth(); }
                SampleDisks();
                Steer(now);
                if (now - lastSave >= 600_000) { lastSave = now; Save(); }
                try { Changed?.Invoke(); } catch { }
            }
            catch { }
            for (int i = 0; i < SampleMs / 100 && _run; i++) Thread.Sleep(100);
            if (AppLifecycle.ShuttingDown) break;
        }
        try { EtwStop(2000); } catch { }
        try { Save(); } catch { }
        foreach (var d in _disks) if (d.Handle != IntPtr.Zero) CloseHandle(d.Handle);
    }

    // the clock the event callback files bytes under; rings move on here so the callback never does
    private static void Tick(DateTime local)
    {
        long minute = local.Ticks / TimeSpan.TicksPerMinute;
        Interlocked.Exchange(ref _minute, minute);
        Interlocked.Exchange(ref _slot5, minute / 5);
        _dayKey = local.Year * 10000 + local.Month * 100 + local.Day;
    }

    // ---------------- the disks ----------------

    // Opens the disks that are there and gives each the history that is its own. Runs at the start
    // and once a minute: a drive plugged in later gets its card, one that is gone stops being read.
    private static void OpenDisks()
    {
        var present = new List<DiskRec>();
        for (int i = 0; i < 16; i++)
        {
            IntPtr h = CreateFileW($@"\\.\PhysicalDrive{i}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) continue;
            var d = new DiskRec { Number = i, Handle = h };
            DescribeDisk(d);
            present.Add(d);
        }
        List<IntPtr> close;
        lock (_lock) close = Reconcile(present);
        foreach (var h in close) CloseHandle(h);
        RefreshLetters();
    }

    /// <summary>Numbers from here up are GhostDeck's own, for drives that are not connected: Windows numbers the connected ones from 0.</summary>
    private const int DetachedFrom = 1000;
    private static volatile bool _healthDue;   // a drive appeared: read its health now, not at the next full hour

    // Caller holds _lock. The drives found now against the ones known (open, or from the history
    // file). Windows numbers drives anew at every start, and a USB drive's number goes to the next
    // one plugged in, so a known drive is "the same" by its identity (model, serial number, size)
    // and by its number only when one side has no identity (a history file of the first test
    // builds). A known drive under a new number takes its history and its files along. A known
    // drive that is not there keeps its history under a number of GhostDeck's own until it comes
    // back or its seven days are over; it has no card meanwhile. Returns the handles to close.
    private static List<IntPtr> Reconcile(List<DiskRec> present)
    {
        var close = new List<IntPtr>();
        var known = _disks.ToList();
        var taken = new HashSet<DiskRec>();
        var result = new List<DiskRec>();
        var move = new Dictionary<int, int>();   // the files' disk number: old -> new
        foreach (var p in present)
        {
            // same identity under the same number first: two drives of one model that give no serial number stay apart
            var k = (p.Id.Length > 0 ? known.FirstOrDefault(x => !taken.Contains(x) && x.Id == p.Id && x.Number == p.Number)
                                       ?? known.FirstOrDefault(x => !taken.Contains(x) && x.Id == p.Id) : null)
                ?? known.FirstOrDefault(x => !taken.Contains(x) && x.Number == p.Number && (x.Id.Length == 0 || p.Id.Length == 0));
            if (k == null) { result.Add(p); _healthDue = true; continue; }   // a drive not seen before
            taken.Add(k);
            if (k.Handle == IntPtr.Zero) _healthDue = true;
            else close.Add(k.Handle);
            k.Handle = p.Handle;   // the fresh handle: one kept from before may point at a drive that was pulled out
            k.Model = p.Model; k.SizeGb = p.SizeGb;
            if (p.Id.Length > 0) k.Id = p.Id;
            if (k.Number != p.Number) { move[k.Number] = p.Number; k.Number = p.Number; }
            result.Add(k);
        }
        foreach (var k in known)
        {
            if (taken.Contains(k)) continue;
            if (k.Handle != IntPtr.Zero) { close.Add(k.Handle); k.Handle = IntPtr.Zero; }
            k.NowBps = 0; k.Letters = ""; k.Prev = -1; k.PrevAt = 0;
            if (k.Number < DetachedFrom)
            {
                int n = DetachedFrom;
                while (known.Any(x => x.Number == n) || move.ContainsValue(n)) n++;
                move[k.Number] = n; k.Number = n;
            }
            result.Add(k);
        }
        if (move.Count > 0)
        {
            // every file follows its drive; the per-disk sums change their key with it
            var sums = new List<FileRec>();
            foreach (var kv in _files.ToList())
            {
                if (!move.TryGetValue(kv.Value.Disk, out int n)) continue;
                if (kv.Value.Path.Length == 1) { _files.Remove(kv.Key); sums.Add(kv.Value); }
                kv.Value.Disk = n;
            }
            foreach (var f in sums)
            {
                string key = KeyOf(f.Path, f.Disk);
                if (_files.TryGetValue(key, out var into)) Fold(f, into); else _files[key] = f;
            }
        }
        _disks.Clear();
        _disks.AddRange(result);
        _disks.Sort((a, b) => a.Number.CompareTo(b.Number));
        return close;
    }

    // Model, serial number and size. Every offset the driver reports is checked against the
    // number of bytes it really returned before anything is read from there.
    private static void DescribeDisk(DiskRec d)
    {
        const int size = 1024;
        byte* buf = stackalloc byte[size];
        new Span<byte>(buf, size).Clear();
        byte* q = stackalloc byte[12];
        new Span<byte>(q, 12).Clear();   // StorageDeviceProperty, PropertyStandardQuery
        string serial = "";
        // STORAGE_DEVICE_DESCRIPTOR: a 36-byte header with the offsets of the texts (vendor @12, product @16, serial number @24)
        if (DeviceIoControl(d.Handle, 0x002D1400, (IntPtr)q, 12, (IntPtr)buf, size, out int got, IntPtr.Zero) && got >= 36)
        {
            got = Math.Min(got, size);
            string vendor = AnsiAt(buf, *(uint*)(buf + 12), got), product = AnsiAt(buf, *(uint*)(buf + 16), got);
            serial = AnsiAt(buf, *(uint*)(buf + 24), got);
            d.Model = (vendor.Length > 0 && !product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? vendor + " " : "") + product;
        }
        long len = 0;
        IntPtr hr = CreateFileW($@"\\.\PhysicalDrive{d.Number}", 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (hr != new IntPtr(-1))
        {
            if (DeviceIoControl(hr, 0x0007405C /* IOCTL_DISK_GET_LENGTH_INFO */, IntPtr.Zero, 0, (IntPtr)(&len), 8, out int gotLen, IntPtr.Zero) && gotLen >= 8) d.SizeGb = len / 1e9;
            else len = 0;
            CloseHandle(hr);
        }
        d.Id = d.Model.Length == 0 && serial.Length == 0 ? "" : d.Model + "|" + serial + "|" + len;
    }

    // a text of the driver's answer: from its offset to the first zero byte, never past the bytes returned
    private static string AnsiAt(byte* buf, uint at, int got)
    {
        if (at == 0 || at >= got) return "";
        int end = (int)at;
        while (end < got && buf[end] != 0) end++;
        return Encoding.ASCII.GetString(buf + at, end - (int)at).Trim();
    }

    // drive letters per disk, and "\Device\HarddiskVolumeN" -> "C:" for the file paths
    private static void RefreshLetters()
    {
        var letters = new Dictionary<int, string>();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        char* target = stackalloc char[512];
        byte* sdn = stackalloc byte[12];
        for (char c = 'A'; c <= 'Z'; c++)
        {
            string drive = c + ":";
            uint n = QueryDosDeviceW(drive, target, 512);
            if (n == 0) continue;
            map[new string(target)] = drive;
            IntPtr h = CreateFileW(@"\\.\" + drive, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) continue;
            if (DeviceIoControl(h, 0x002D1080 /* IOCTL_STORAGE_GET_DEVICE_NUMBER */, IntPtr.Zero, 0, (IntPtr)sdn, 12, out _, IntPtr.Zero) && *(uint*)sdn == 7 /* FILE_DEVICE_DISK */)
            {
                int disk = (int)*(uint*)(sdn + 4);
                letters[disk] = letters.TryGetValue(disk, out var s) ? s + " " + drive : drive;
            }
            CloseHandle(h);
        }
        lock (_lock)
        {
            _devToDos.Clear();
            foreach (var kv in map) _devToDos[kv.Key] = kv.Value;
            foreach (var d in _disks) d.Letters = letters.TryGetValue(d.Number, out var s) ? s : "";
        }
    }

    private static void SampleDisks()
    {
        long minute = Interlocked.Read(ref _minute);
        var local = DateTime.Now;
        long hourKey = local.Year * 1000000L + local.Month * 10000 + local.Day * 100 + local.Hour;
        byte* buf = stackalloc byte[96];
        lock (_lock)
        {
            foreach (var d in _disks)
            {
                Advance(d.Minutes, ref d.MinuteAt, minute);
                if (!DeviceIoControl(d.Handle, 0x00070020 /* IOCTL_DISK_PERFORMANCE */, IntPtr.Zero, 0, (IntPtr)buf, 96, out _, IntPtr.Zero)) continue;
                long written = *(long*)(buf + 8);
                long delta = d.Prev < 0 ? 0 : Math.Max(0, written - d.Prev);
                d.Prev = written;
                // the rate is over the time that really passed since the last reading that worked: a tick can come late
                long at = Stopwatch.GetTimestamp();
                double seconds = d.PrevAt > 0 ? (at - d.PrevAt) / (double)Stopwatch.Frequency : SampleMs / 1000.0;
                d.PrevAt = at;
                d.NowBps = seconds > 0.05 ? delta / seconds : 0;
                if (delta == 0) continue;
                d.Minutes[59] += delta;
                d.Hours[hourKey] = (d.Hours.TryGetValue(hourKey, out long v) ? v : 0) + delta;
            }
            // seven days of hours is all the history there is: today and the six days before it
            long oldest = WeekFrom() * 100L;
            foreach (var d in _disks)
                if (d.Hours.Count > 168) foreach (var k in d.Hours.Keys.Where(k => k < oldest).ToList()) d.Hours.Remove(k);
            // a disk that is not connected leaves the list once its seven days are over
            _disks.RemoveAll(d => d.Handle == IntPtr.Zero && d.Hours.Keys.All(k => k < oldest));
        }
    }

    private static long HourKey(DateTime t) => t.Year * 1000000L + t.Month * 10000 + t.Day * 100 + t.Hour;
    private static int DayKey(DateTime t) => t.Year * 10000 + t.Month * 100 + t.Day;
    // "Seven days" is today and the six days before it, for the disks' totals and the files' alike,
    // and the bars on a disk's card show the same seven.
    private static int WeekFrom() => DayKey(DateTime.Today.AddDays(-6));

    // moves a ring whose last cell is `at` forward to `now`
    private static void Advance(long[] ring, ref long at, long now)
    {
        if (at == now) return;
        long shift = at == 0 ? ring.Length : Math.Min(ring.Length, Math.Max(0, now - at));
        if (shift >= ring.Length) Array.Clear(ring);
        else if (shift > 0)
        {
            Array.Copy(ring, shift, ring, 0, ring.Length - shift);
            Array.Clear(ring, (int)(ring.Length - shift), (int)shift);
        }
        at = now;
    }

    // NVMe health log: data written since new and the drive's own "percentage used"
    private static void ReadHealth()
    {
        const int size = 8 + 40 + 512;
        byte* buf = stackalloc byte[size];
        List<DiskRec> disks;
        lock (_lock) disks = _disks.ToList();
        foreach (var d in disks)
        {
            if (d.Handle == IntPtr.Zero || d.Number >= DetachedFrom) continue;   // not connected
            try
            {
                new Span<byte>(buf, size).Clear();
                *(uint*)(buf + 0) = 50; *(uint*)(buf + 8) = 3; *(uint*)(buf + 12) = 2; *(uint*)(buf + 16) = 2;
                *(uint*)(buf + 24) = 40; *(uint*)(buf + 28) = 512;
                IntPtr h = CreateFileW($@"\\.\PhysicalDrive{d.Number}", 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                bool own = h != new IntPtr(-1);
                if (!own) h = d.Handle;
                bool ok = DeviceIoControl(h, 0x002D1400, (IntPtr)buf, size, (IntPtr)buf, size, out int got, IntPtr.Zero);
                if (own) CloseHandle(h);
                if (!ok) continue;
                // The answer: an 8-byte head, then STORAGE_PROTOCOL_SPECIFIC_DATA, whose ProtocolDataOffset (+16)
                // and ProtocolDataLength (+20) say where the health page is. It is read only when the page's
                // first 64 bytes lie inside what the driver returned.
                uint pageAt = *(uint*)(buf + 8 + 16), pageLen = *(uint*)(buf + 8 + 20);
                if (got < 8 + 40 || pageAt < 40 || pageLen < 64 || 8 + (long)pageAt + 64 > Math.Min(got, size)) continue;
                byte* page = buf + 8 + pageAt;
                d.LifetimeTb = *(ulong*)(page + 48) * 512000.0 / 1e12;
                d.Wear = page[5];
            }
            catch { }
        }
    }

    // ---------------- the kernel session: when it runs and in which mode ----------------

    private static void Steer(long now)
    {
        if (!_wantTracking)
        {
            if (_mode != Mode.Off) { EtwStop(); Note("tracking stopped by the switch; " + Diag); }
            return;
        }
        if (_mode == Mode.Off)
        {
            if (TrackingError.Length > 0 && now - _lastRestartMs < 60_000) return;   // a refused start is tried again a minute later
            _lastRestartMs = now;
            bool started = EtwStart(Mode.Light);
            if (started) { _nextFullMs = now + 45_000; _firstRefresh = true; }
            Note($"tracking start: {(started ? "ok" : TrackingError)}");
            return;
        }
        // fifteen seconds in, one stop-and-start: files that were open before tracking began get their names
        if (_firstRefresh && _mode == Mode.Light && now - _lastRestartMs >= 15_000) { _firstRefresh = false; Restart(Mode.Light, now); return; }
        if (_mode == Mode.Full)
        {
            if (now < _fullUntilMs) return;
            // the stop comes first: on the way Windows lists the keys that were open before the window,
            // and the writes that waited for a key's name get it from that list
            Restart(Mode.Light, now);
            string line;
            lock (_lock)
            {
                long unnamed = 0;
                foreach (var waiters in _regWait.Values)
                    foreach (var w in waiters) { CreditRegistry("", "", w.Key[..w.Key.IndexOf('\u0001')], w.Value); unnamed += w.Value; }
                _regWait.Clear();
                string setInfo = string.Join(", ", _regSetInfo.OrderByDescending(k => k.Value).Take(6).Select(k => $"{k.Key}={k.Value}"));
                _regSetInfo.Clear();
                string seen = string.Join(" | ", _seenEvents.OrderByDescending(k => k.Value.Count).Take(24).Select(k => $"{k.Key.Item2}:{k.Key.Item3} x{k.Value.Count} {k.Value.Sample}"));
                int day = _dayKey;
                string top = string.Join(", ", _reg.Where(k => k.Value.Days.ContainsKey(day)).OrderByDescending(k => k.Value.Days[day]).Take(8).Select(k =>
                    $"{k.Key.Program}@{HiveDisplay(k.Key.Hive)}={k.Value.Days[day]} [{string.Join(" ; ", k.Value.Keys.OrderByDescending(x => x.Value).Take(3).Select(x => HiveDisplay(x.Key) + " x" + x.Value))}]"));
                line = $"full window: registry events {Interlocked.Read(ref _regEvents):N0}, changes counted (set value, delete value, delete key) {Interlocked.Read(ref _regWrites):N0} (key never named: {unnamed:N0}; refused or without effect, not counted: {Interlocked.Read(ref _regFailed):N0}), records in a layout that is not decoded {Interlocked.Read(ref _foreign):N0}, key names {_kcb.Count:N0}, callback errors {Interlocked.Read(ref _callbackErrors)} {_firstCallbackError}; set-information calls, not counted: {setInfo}; changes since this build started: {top}; seen (opcode:version): {seen}";
                _kcb.Clear();
            }
            Note(line);
            return;
        }
        bool wantsProgram, wantsRegistry;
        long pending;
        lock (_lock)
        {
            pending = _pendingBytes;
            wantsProgram = now >= _nextFullMs && _files.Values.Any(f => f.Program.Length == 0 && !f.System && f.Path.Length > 1 && !IsFolderSum(f.Path) && HourOf(f) >= AttributeFromBytes);
            // a registry log that keeps growing: sample who writes to that hive, at most every 15 minutes
            wantsRegistry = now >= _nextRegMs && now >= _nextFullMs - 240_000 && _files.Values.Any(f => HiveOfFile(f.Path).Length > 0 && HourOf(f) >= AttributeFromBytes);
        }
        if (wantsProgram || wantsRegistry)
        {
            lock (_lock) { _pidName.Clear(); _keyPid.Clear(); _kcb.Clear(); _regWait.Clear(); _seenEvents.Clear(); }
            Interlocked.Exchange(ref _regEvents, 0); Interlocked.Exchange(ref _regWrites, 0); Interlocked.Exchange(ref _regFailed, 0);
            Restart(Mode.Full, now);
            _fullUntilMs = now + 30_000;
            _nextFullMs = now + 300_000;
            _nextRegMs = now + 900_000;
        }
        // names are refreshed when a lot waits for one (64 MB: a minute apart at most), a little (five minutes), or every ten minutes
        else if ((pending >= PendingRestartBytes * 8 && now - _lastRestartMs >= 60_000) || (pending >= PendingRestartBytes && now - _lastRestartMs >= 300_000) || now - _lastRestartMs >= 600_000)
            Restart(Mode.Light, now);
        // the consumer ended on its own (ProcessTrace returned): nothing is being counted; start again, a minute apart at most
        else if (_consumerRc != 0 && now - _lastRestartMs >= 60_000)
        {
            Note($"the consumer ended on its own (ProcessTrace returned {_consumerRc}); starting the session again");
            Restart(Mode.Light, now);
        }
    }

    // stop (Windows names every open file on the way) and start again in the wanted mode
    private static void Restart(Mode mode, long now)
    {
        long pendingBefore; int pendingFiles;
        lock (_lock) { pendingBefore = _pendingBytes; pendingFiles = _pending.Count; }
        var sw = Stopwatch.StartNew();
        var before = WrittenNow();
        EtwStop();
        _lastRestartMs = now;
        bool ok = EtwStart(mode);
        // Between the stop and the start nobody is listening. The disks' own counters say roughly
        // how much was written meanwhile (the test log shows it); it is not booked anywhere: part of
        // it reached the old or the new session, and the disk's total, which the list is measured
        // against, has all of it.
        var after = WrittenNow();
        long gap = 0;
        foreach (var b in before)
            if (b.Value > 0 && after.TryGetValue(b.Key, out long a) && a > b.Value) gap += a - b.Value;
        Note($"restart -> {mode} ({(ok ? "ok" : TrackingError)}), stop+start {sw.ElapsedMilliseconds} ms, written meanwhile {gap / 1048576} MB, names waited for: {pendingFiles} files / {pendingBefore / 1048576} MB; EC reads sent {Ec.ReadCounters.Sent:N0}, answered from memory {Ec.ReadCounters.Saved:N0}; {Diag}");
    }

    // every disk's "bytes written" counter, read right now (the sampling keeps its own previous values)
    private static Dictionary<int, long> WrittenNow()
    {
        byte* buf = stackalloc byte[96];
        List<DiskRec> disks;
        lock (_lock) disks = _disks.ToList();
        var res = new Dictionary<int, long>();
        foreach (var d in disks)
            if (DeviceIoControl(d.Handle, 0x00070020 /* IOCTL_DISK_PERFORMANCE */, IntPtr.Zero, 0, (IntPtr)buf, 96, out _, IntPtr.Zero)) res[d.Number] = *(long*)(buf + 8);
        return res;
    }

    /// <summary>Test builds (x.y.90 and up) keep a small log of what the session does, next to the history file.</summary>
    public static bool Verbose { get; set; }

    private static void Note(string line)
    {
        if (!Verbose) return;
        try { File.AppendAllText(Path.Combine(AppSettings.Dir, "disk-writes.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}"); } catch { }
    }

    private static bool EtwStart(Mode mode)
    {
        try
        {
            ControlStop();
            IntPtr props = AllocProps(mode == Mode.Full ? FlagsFull : FlagsLight);
            uint err;
            try { err = StartTraceW(out _session, SessionName, props); }
            finally { Marshal.FreeHGlobal(props); }
            if (err != 0)
            {
                // 183 = a session of this name already runs; when it is not GhostDeck's own it was left alone on purpose
                _session = 0;
                TrackingError = "StartTrace " + err + (err == 183 && _foreignSession.Length > 0 ? $" (another program runs a session named {SessionName}, identifier {_foreignSession})" : "");
                return false;
            }
            int gen = Interlocked.Increment(ref _gen);
            _consumerRc = 0;
            _cb = record => OnEvent(record, gen);
            var log = new EVENT_TRACE_LOGFILEW { LoggerName = SessionName, ProcessTraceMode = 0x00000100 | 0x10000000, EventRecordCallback = _cb };
            log.LogfileHeader.TimeZone.StandardName = new ushort[32];
            log.LogfileHeader.TimeZone.DaylightName = new ushort[32];
            _consumer = OpenTraceW(ref log);
            if (_consumer == ulong.MaxValue) { TrackingError = "OpenTrace " + Marshal.GetLastWin32Error(); ControlStop(); return false; }
            ulong consumer = _consumer;
            _etwThread = new Thread(() =>
            {
                uint rc = 1;
                try { rc = ProcessTrace(new[] { consumer }, 1, IntPtr.Zero, IntPtr.Zero); } catch { }
                // ended while its session is still the current one and nobody asked for a stop:
                // nothing arrives any more. The worker sees the dead thread and starts again.
                if (gen == Volatile.Read(ref _gen) && !_rundown) { _consumerRc = rc == 0 ? 1 : rc; TrackingError = "ProcessTrace " + rc; }
            })
            { IsBackground = true, Name = "GhostDeckDiskEtw" };
            _etwThread.Start();
            _mode = mode;
            TrackingError = "";
            return true;
        }
        catch (Exception ex) { TrackingError = ex.Message; return false; }
    }

    // waitMs: how long the consumer may take to read the list of open files Windows sends at the
    // stop. 15 s while the app runs (the names are what the stop is for); 2 s when the app is
    // closing, so leaving never hangs on it: bytes still unnamed then go to "written under no name".
    private static void EtwStop(int waitMs = 15000)
    {
        if (_mode == Mode.Off && _consumer == ulong.MaxValue) return;
        lock (_lock) { _keep.Clear(); _rundown = true; }
        ControlStop();
        // the stop makes Windows list every open file with its name; let the consumer read that list to its end
        bool ended = true;
        try { ended = _etwThread?.Join(waitMs) ?? true; } catch { }
        if (!ended)
        {
            // Still reading after the wait. From here on its events are dropped (the session number
            // moves on), and the delegate Windows keeps calling stays referenced.
            Interlocked.Increment(ref _gen);
            if (_cb is { } late) lock (_lateCallbacks) _lateCallbacks.Add(late);
            _lateConsumers++;
            Note($"the consumer did not end within {waitMs / 1000} s of the stop (so far {_lateConsumers}); its remaining events are dropped");
        }
        try { if (_consumer != ulong.MaxValue) { CloseTrace(_consumer); _consumer = ulong.MaxValue; } } catch { }
        _etwThread = null;
        _consumerRc = 0;
        _session = 0;
        _mode = Mode.Off;
        lock (_lock)
        {
            _rundown = false;
            // whatever still has no name after the list has no file behind it any more
            foreach (var kv in _pending) Credit(Rec("?", kv.Value.Disk), kv.Value.Bytes, kv.Value.Day);
            _pending.Clear(); _pendingBytes = 0;
            // a key stays known only if the list of open files named it: every other file was closed,
            // and Windows may give its key to another file while no session is watching
            foreach (var k in _keyRec.Keys.Where(k => !_keep.Contains(k)).ToList()) _keyRec.Remove(k);
            _keep.Clear();
            _keyPid.Clear();   // the bytes it spoke for are booked; a key may be another file's by the next session
            Prune();
        }
    }

    // Stops the kernel session. The one this run started is stopped by its handle. By name only
    // a session that carries GhostDeck's own identifier is stopped: that is one an earlier run
    // left behind (it ended without cleaning up). A session of that name with another identifier
    // is somebody else's and is left alone; the start then fails and the page says so.
    private static void ControlStop()
    {
        try
        {
            IntPtr props = AllocProps(0);
            try
            {
                ulong session = _session;
                if (session != 0)
                {
                    if (ControlTraceW(session, null, props, 1) == 0) return;
                    // the handle was refused: the session is still the one this run started under this name
                    Marshal.FreeHGlobal(props);
                    props = AllocProps(0);
                    ControlTraceW(0, SessionName, props, 1);
                    return;
                }
                // No session of this run. Whose is the one of our name, if there is one?
                // (0 = query; the answer overwrites the identifier asked with)
                *(Guid*)((byte*)props + 24) = Guid.Empty;
                uint rc = ControlTraceW(0, SessionName, props, 0);
                if (rc != 0) return;   // 4201 = no such session; anything else: not ours to touch
                Guid seen = *(Guid*)((byte*)props + 24);
                if (seen != SessionGuid) { _foreignSession = seen.ToString(); return; }
                Marshal.FreeHGlobal(props);
                props = AllocProps(0);
                ControlTraceW(0, SessionName, props, 1);
            }
            finally { Marshal.FreeHGlobal(props); }
        }
        catch { }
    }
    private static volatile string _foreignSession = "";   // the identifier of a session of our name that is not ours: seen and not stopped

    private static IntPtr AllocProps(uint flags)
    {
        int structSize = Marshal.SizeOf<EVENT_TRACE_PROPERTIES>();
        int size = structSize + 2048;
        IntPtr p = Marshal.AllocHGlobal(size);
        new Span<byte>((void*)p, size).Clear();
        var props = new EVENT_TRACE_PROPERTIES();
        props.Wnode.BufferSize = (uint)size;
        props.Wnode.Guid = SessionGuid;
        props.Wnode.ClientContext = 1;
        props.Wnode.Flags = 0x00020000;
        props.BufferSize = 256;
        props.LogFileMode = 0x00000100 | 0x02000000;   // real time, kernel events in a session of our own
        props.FlushTimer = 1;
        props.EnableFlags = flags;
        props.LoggerNameOffset = (uint)structSize;
        Marshal.StructureToPtr(props, p, false);
        return p;
    }

    // ---------------- the event callback (hot path) ----------------
    // Layouts read from real events on Windows 11 (DOC, par. 5.7): EVENT_HEADER 80 bytes, process id at 12,
    // provider at 24, version at 42, opcode at 45, data length at 86, data pointer at 96.

    // An exception must never leave the callback: it would unwind the reading call and end the
    // session's reading thread without a word, and nothing more would arrive until the next start.
    private static void OnEvent(IntPtr record, int gen)
    {
        if (gen != Volatile.Read(ref _gen)) return;   // a consumer of a session that is over
        try { Dispatch(record); }
        catch (Exception ex)
        {
            if (Interlocked.Increment(ref _callbackErrors) == 1) _firstCallbackError = ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static void Dispatch(IntPtr record)
    {
        byte* r = (byte*)record;
        Guid* provider = (Guid*)(r + 24);
        byte version = *(r + 42), opcode = *(r + 45);
        int len = *(ushort*)(r + 86);
        byte* d = *(byte**)(r + 96);
        Interlocked.Increment(ref _events);
        // Only the layouts that were read from real events are decoded: pointers in the data of
        // 8 bytes, DiskIo and FileIo from version 2, the registry in version 2. Anything else is
        // counted and left alone, never guessed at. A record that says its pointers are 4 bytes
        // (EVENT_HEADER_FLAG_32_BIT_HEADER) has every field after the first pointer elsewhere.
        if ((*(ushort*)(r + 4) & 0x0020) != 0) { Interlocked.Increment(ref _foreign); return; }

        if (*provider == DiskIoGuid)
        {
            if (opcode != 11) return;   // 11 = write
            if (version < 2 || len < 32) { Interlocked.Increment(ref _foreign); return; }
            int disk = (int)*(uint*)d;
            long bytes = *(uint*)(d + 8);
            ulong key = *(ulong*)(d + 24);
            Interlocked.Increment(ref _diskEvents);
            lock (_lock)
            {
                if (_keyRec.TryGetValue(key, out var rec)) Credit(Live(key, rec), bytes);
                else
                {
                    _pending[key] = _pending.TryGetValue(key, out var p) ? (p.Bytes + bytes, disk, p.Day) : (bytes, disk, _dayKey);
                    _pendingBytes += bytes;
                }
            }
            return;
        }
        if (*provider == RegistryGuid)
        {
            OnRegistryEvent(r, d, len, opcode, version);
            return;
        }
        if (*provider != FileIoGuid) return;
        if (version < 2) { if (opcode is 0 or 32 or 35 or 36 or 68) Interlocked.Increment(ref _foreign); return; }

        switch (opcode)
        {
            case 0: case 32: case 35: case 36:   // a file key and its name: Name, FileCreate, FileDelete, FileRundown
            {
                if (len <= 10) return;
                ulong key = *(ulong*)d;
                lock (_lock)
                {
                    if (opcode == 32)
                    {
                        // a new file takes this key; bytes waiting under it belonged to a file that went unnamed
                        if (_pending.Remove(key, out var gone)) { _pendingBytes -= gone.Bytes; Credit(Rec("?", gone.Disk), gone.Bytes, gone.Day); }
                        _keyPid.Remove(key);   // who wrote to the file that had this key says nothing about the next one
                        _keyRec.Remove(key);
                        return;
                    }
                    bool waiting = _pending.TryGetValue(key, out var p);
                    if (opcode != 35 && _rundown && _keyRec.TryGetValue(key, out var known))
                    {
                        // the list of open files at the stop: this key is still open, and still (or now) this file
                        _keep.Add(key);
                        string path = ToDos(ReadName(d + 8, len - 8));
                        if (!known.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) _keyRec[key] = Rec(path, known.Disk);
                    }
                    if (!waiting && opcode != 35) return;                 // a name nobody is waiting for is not kept
                    if (waiting)
                    {
                        var rec = Rec(ReadName(d + 8, len - 8), p.Disk);
                        _pending.Remove(key); _pendingBytes -= p.Bytes;
                        Credit(rec, p.Bytes, p.Day);
                        if (_keyPid.Remove(key, out uint pid)) Attribute(rec, pid);
                        if (opcode != 35)
                        {
                            _keyRec[key] = rec;                           // still open: the next write finds it at once
                            if (_rundown) _keep.Add(key);                 // named by the list of open files: known in the next session too
                        }
                    }
                    if (opcode == 35) _keyRec.Remove(key);                // the file is gone, the key is free for another
                }
                return;
            }
            case 68:   // full mode: a program asks to write; this is where the program's name comes from
            {
                if (len < 40) return;
                ulong key = version >= 3 ? *(ulong*)(d + 24) : *(ulong*)(d + 32);
                uint pid = *(uint*)(r + 12);
                if (pid == uint.MaxValue || key == 0) return;
                lock (_lock)
                {
                    if (_keyRec.TryGetValue(key, out var rec)) Attribute(rec, pid);
                    else if (_pending.ContainsKey(key) && (pid != 4 || !_keyPid.ContainsKey(key))) _keyPid[key] = pid;
                }
                return;
            }
        }
    }

    // Registry events (full mode only). Layout v2: InitialTime @0 (8), Status @8 (4), Index @12 (4),
    // KeyHandle @16 (8), KeyName @24 (text). 22 / 24 / 25 name a key handle (KCB create, the list of
    // existing keys at the start and the end of a session), 23 retires it; 14 = set value,
    // 15 = delete value, 12 = delete key, 20 = set information are the writes. Reads are ignored
    // before any lock is taken: they are the bulk of the events.
    private static void OnRegistryEvent(byte* r, byte* d, int len, byte opcode, byte version)
    {
        Interlocked.Increment(ref _regEvents);
        if (Verbose)
        {
            lock (_lock)
            {
                var k = (RegistryGuid, opcode, version);
                if (_seenEvents.TryGetValue(k, out var s)) _seenEvents[k] = (s.Count + 1, s.Sample);
                else
                {
                    int n = Math.Min(len, 48);
                    var sb = new StringBuilder(n * 2);
                    for (int i = 0; i < n; i++) sb.Append(d[i].ToString("X2"));
                    _seenEvents[k] = (1, sb.ToString());
                }
            }
        }
        if (version != 2) { Interlocked.Increment(ref _foreign); return; }
        if (len < 26) return;
        ulong handle = *(ulong*)(d + 16);
        switch (opcode)
        {
            case 22: case 23: case 24: case 25:
            {
                string name = ReadName(d + 24, len - 24);
                lock (_lock)
                {
                    // writes that waited for this key's name
                    if (_regWait.Remove(handle, out var waiters))
                        foreach (var w in waiters) { int cut = w.Key.IndexOf('\u0001'); CreditRegistry(name, w.Key[(cut + 1)..], w.Key[..cut], w.Value); }
                    if (opcode == 23) _kcb.Remove(handle);
                    else if (_kcb.Count < 400_000) _kcb[handle] = name;
                }
                return;
            }
            // Only what changes the content of a hive counts as a write: set value, delete value,
            // delete key. 20 (set key information) is asked for on plain opens too and changes nothing
            // that is stored, so it is only tallied for the test log.
            case 20:
            {
                if (!Verbose) return;
                uint pid = *(uint*)(r + 12);
                if (pid == uint.MaxValue) return;
                lock (_lock)
                {
                    string prog = ProgramOf(pid);
                    _regSetInfo[prog] = (_regSetInfo.TryGetValue(prog, out long n) ? n : 0) + 1;
                }
                return;
            }
            case 12: case 14: case 15:
            {
                uint pid = *(uint*)(r + 12);
                if (pid == uint.MaxValue) return;
                // a change that Windows refused or that found nothing to delete changed nothing: Status is an NTSTATUS, negative = failed
                if (*(int*)(d + 8) < 0) { Interlocked.Increment(ref _regFailed); return; }
                Interlocked.Increment(ref _regWrites);
                lock (_lock)
                {
                    string prog = ProgramOf(pid);
                    string own = ReadName(d + 24, len - 24);
                    // set value / delete value carry the value's name; the key comes from the handle
                    string value = opcode == 12 ? "" : own;
                    if (_kcb.TryGetValue(handle, out var key)) { CreditRegistry(key, value, prog, 1); return; }
                    // without a known handle the event may carry the whole path itself
                    if (own.StartsWith(@"\REGISTRY\", StringComparison.OrdinalIgnoreCase)) { CreditRegistry(own, "", prog, 1); return; }
                    if (handle == 0 || _regWait.Count >= 200_000) { CreditRegistry("", "", prog, 1); return; }
                    if (!_regWait.TryGetValue(handle, out var waiters)) _regWait[handle] = waiters = new Dictionary<string, long>();
                    string who = prog + "\u0001" + value;
                    waiters[who] = (waiters.TryGetValue(who, out long n) ? n : 0) + 1;
                }
                return;
            }
        }
    }

    // caller holds _lock
    private static string ProgramOf(uint pid)
    {
        if (!_pidName.TryGetValue(pid, out var prog))
        {
            try { using var p = Process.GetProcessById((int)pid); prog = p.ProcessName; }
            catch { prog = ""; }
            _pidName[pid] = prog;
        }
        return prog.Length == 0 ? "pid " + pid : prog;
    }

    // caller holds _lock. One or more changes by a program to a key ("" = key unknown); value = the
    // value's name when the change was to a value.
    private static void CreditRegistry(string key, string value, string prog, long count)
    {
        string hive = HiveOfKey(key);
        if (!_reg.TryGetValue((hive, prog), out var rec)) _reg[(hive, prog)] = rec = new RegRec();
        int day = _dayKey;
        rec.Days[day] = (rec.Days.TryGetValue(day, out long v) ? v : 0) + count;
        if (key.Length == 0) return;
        string where = value.Length > 0 ? KeyPrefix(key, 14) + " | " + value : KeyPrefix(key, 14);
        if (rec.Keys.TryGetValue(where, out long kc)) rec.Keys[where] = kc + count;
        else if (rec.Keys.Count < 60) rec.Keys[where] = count;
    }

    // "\REGISTRY\MACHINE\SOFTWARE\x\y" -> "\REGISTRY\MACHINE\SOFTWARE"; a user's hive is "\REGISTRY\USER\<sid>"
    private static string HiveOfKey(string key)
    {
        if (key.Length == 0) return "?";
        string p = KeyPrefix(key, 3);
        return p.Length == 0 ? "?" : p;
    }

    // the first n segments of a "\A\B\C..." path
    private static string KeyPrefix(string key, int segments)
    {
        if (key.Length == 0) return key;
        int at = 0;
        for (int i = 0; i < segments; i++)
        {
            at = key.IndexOf('\\', at + 1);
            if (at < 0) return key;
        }
        return key[..at];
    }

    private static readonly string[] MachineHives = { "SOFTWARE", "SYSTEM", "SAM", "SECURITY", "COMPONENTS", "DRIVERS" };

    /// <summary>The registry hive this file belongs to ("" = not a registry file): SOFTWARE.LOG1 -> \REGISTRY\MACHINE\SOFTWARE.</summary>
    public static string HiveOfFile(string path)
    {
        int slash = path.LastIndexOf('\\');
        string name = slash >= 0 ? path[(slash + 1)..] : path;
        int log = name.IndexOf(".LOG", StringComparison.OrdinalIgnoreCase);
        string hive = log > 0 ? name[..log] : name;                       // the hive file itself, or one of its logs
        bool Is(string s) => hive.Equals(s, StringComparison.OrdinalIgnoreCase);
        if (path.Contains(@"\System32\config\", StringComparison.OrdinalIgnoreCase))
        {
            if (Is("DEFAULT")) return @"\REGISTRY\USER\.DEFAULT";
            foreach (var h in MachineHives) if (Is(h)) return @"\REGISTRY\MACHINE\" + h;
            return "";
        }
        if (Is("NTUSER.DAT")) return @"\REGISTRY\USER\S-";               // matched by prefix: the signed-in user's hive
        if (Is("USRCLASS.DAT")) return @"\REGISTRY\USER\S-*_CLASSES";
        return "";
    }

    /// <summary>"\REGISTRY\MACHINE\SOFTWARE\x" as people write it: "HKLM\SOFTWARE\x".</summary>
    public static string HiveDisplay(string key)
    {
        if (key.StartsWith(@"\REGISTRY\MACHINE", StringComparison.OrdinalIgnoreCase)) return "HKLM" + key[17..];
        if (key.StartsWith(@"\REGISTRY\USER", StringComparison.OrdinalIgnoreCase)) return "HKU" + key[14..];
        return key;
    }

    /// <summary>
    /// Who writes to a hive, from the samples of the last seven days: program, share of the write
    /// operations seen, and the key it wrote to most. Empty until a full-mode window has run.
    /// </summary>
    public static IReadOnlyList<(string Program, double Share, string TopKey)> RegistryWriters(string hive, int count)
    {
        lock (_lock)
        {
            bool Match(string h) =>
                hive.EndsWith("*_CLASSES", StringComparison.Ordinal) ? h.StartsWith(@"\REGISTRY\USER\S-", StringComparison.OrdinalIgnoreCase) && h.EndsWith("_CLASSES", StringComparison.OrdinalIgnoreCase)
                : hive == @"\REGISTRY\USER\S-" ? h.StartsWith(hive, StringComparison.OrdinalIgnoreCase) && !h.EndsWith("_CLASSES", StringComparison.OrdinalIgnoreCase)
                : h.Equals(hive, StringComparison.OrdinalIgnoreCase);
            var rows = _reg.Where(k => Match(k.Key.Hive)).GroupBy(k => k.Key.Program)
                .Select(g => (Program: g.Key, Ops: g.Sum(x => x.Value.Days.Values.Sum()),
                    Key: g.SelectMany(x => x.Value.Keys).OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault() ?? ""))
                .OrderByDescending(x => x.Ops).ToList();
            double total = Math.Max(1, rows.Sum(x => (double)x.Ops));
            return rows.Take(count).Select(x => (x.Program, x.Ops / total, HiveDisplay(x.Key))).ToList();
        }
    }

    private static string ReadName(byte* p, int maxBytes)
    {
        int chars = 0, max = Math.Min(maxBytes / 2, 520);
        char* c = (char*)p;
        while (chars < max && c[chars] != '\0') chars++;
        return new string(c, 0, chars);
    }

    // caller holds _lock. Process 4 is Windows itself flushing someone else's data: it names a
    // file only when nobody else does.
    private static void Attribute(FileRec rec, uint pid)
    {
        if (rec.System) return;
        if (pid == 4) { if (rec.Program.Length == 0) rec.Program = "System"; return; }
        if (rec.Program.Length > 0 && rec.Program != "System") return;
        if (!_pidName.TryGetValue(pid, out var name))
        {
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
            catch { name = ""; }
            _pidName[pid] = name;
        }
        if (name.Length > 0) rec.Program = name;
    }

    // caller holds _lock
    private static FileRec Rec(string devicePath, int disk)
    {
        string path = devicePath.Length == 1 ? devicePath : ToDos(devicePath);   // "?", "*", "~": the three sums that are not a file
        string key = KeyOf(path, disk);
        if (_files.TryGetValue(key, out var rec)) return rec;
        rec = new FileRec { Path = path, Disk = disk, System = IsSystemFile(path) };
        _files[key] = rec;
        return rec;
    }

    // A file is known by its path. The three sums that are not a file ("?", "*", "~") are kept
    // once per disk, so each disk's list adds up to that disk's own counter.
    private static string KeyOf(string path, int disk) => path.Length == 1 ? path + "|" + disk : path;

    /// <summary>
    /// The folder a file is listed under. Three folders below the drive as a rule
    /// (C:\ProgramData\NVIDIA Corporation\nvtopps); a user's AppData goes down to the program's
    /// own folder (...\AppData\Roaming\Opera Software), a Store app to its package, a Steam
    /// library to the folder under "steamapps" and, for installed games, to the game.
    /// </summary>
    public static string GroupOf(string path)
    {
        var parts = path.Split('\\');
        int folders = parts.Length - 1;                      // the last part is the file's own name
        if (folders <= 0) return path;
        int root = parts[0].Length == 0 ? Math.Min(3, folders) : 1;   // "C:" is one part, "\Device\HarddiskVolume7" three
        bool Is(int i, string s) => i < folders && parts[i].Equals(s, StringComparison.OrdinalIgnoreCase);
        int depth = 3;
        if (Is(root, "Users") && Is(root + 2, "AppData")) depth = Is(root + 4, "Packages") ? 6 : 5;
        int steam = Array.FindIndex(parts, 0, folders, p => p.Equals("steamapps", StringComparison.OrdinalIgnoreCase));
        if (steam >= root) depth = Math.Max(depth, steam - root + (Is(steam + 1, "common") ? 3 : 2));
        int take = Math.Min(folders, root + depth);
        return take == 1 && root == 1 ? parts[0] + "\\" : string.Join('\\', parts, 0, take);
    }

    /// <summary>A folder's files that are no longer kept one by one live on as one sum: "folder\*".</summary>
    public static bool IsFolderSum(string path) => path.Length > 2 && path.EndsWith(@"\*", StringComparison.Ordinal);
    private static string FolderSum(string path) => GroupOf(path).TrimEnd('\\') + @"\*";

    // caller holds _lock. A record can leave the list (Prune) while its file is still open and its
    // key still points at it: the next write brings the file back into the list under the same
    // path, so those bytes are counted instead of landing in a record nothing sums any more.
    private static FileRec Live(ulong key, FileRec rec)
    {
        if (!rec.Gone) return rec;
        var back = Rec(rec.Path, rec.Disk);
        if (back.Program.Length == 0) back.Program = rec.Program;
        _keyRec[key] = back;
        return back;
    }

    // caller holds _lock: everything `from` holds (days and the last hour) is added to `into`
    private static void Fold(FileRec from, FileRec into)
    {
        foreach (var d in from.Days) into.Days[d.Key] = (into.Days.TryGetValue(d.Key, out long v) ? v : 0) + d.Value;
        long now = Interlocked.Read(ref _slot5);
        Advance(from.Slots, ref from.SlotAt, now);
        Advance(into.Slots, ref into.SlotAt, now);
        for (int i = 0; i < from.Slots.Length; i++) into.Slots[i] += from.Slots[i];
    }

    // caller holds _lock. `day` is given for bytes that waited for their file's name: they belong
    // to the day they were written on, also when the name arrives after midnight.
    private static void Credit(FileRec rec, long bytes, int day = 0)
    {
        Advance(rec.Slots, ref rec.SlotAt, Interlocked.Read(ref _slot5));
        rec.Slots[11] += bytes;
        if (day == 0) day = _dayKey;
        rec.Days[day] = (rec.Days.TryGetValue(day, out long v) ? v : 0) + bytes;
    }

    private static long HourOf(FileRec f)
    {
        long slot = Interlocked.Read(ref _slot5);
        long gap = slot - f.SlotAt;
        if (gap >= 12) return 0;
        long sum = 0;
        for (int i = (int)Math.Max(0, gap); i < 12; i++) sum += f.Slots[i];
        return sum;
    }

    // "\Device\HarddiskVolume5\Users\x" -> "C:\Users\x"
    private static string ToDos(string devicePath)
    {
        if (!devicePath.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase)) return devicePath;
        int cut = devicePath.IndexOf('\\', 8);
        string dev = cut < 0 ? devicePath : devicePath[..cut];
        return _devToDos.TryGetValue(dev, out var drive) ? drive + (cut < 0 ? "\\" : devicePath[cut..]) : devicePath;
    }

    // what every write on the volume drags along: the file system's own books, the page file, shadow copies
    private static bool IsSystemFile(string path)
    {
        if (path == "?") return true;
        int slash = path.LastIndexOf('\\');
        string name = slash >= 0 ? path[(slash + 1)..] : path;
        return name.StartsWith('$') || path.Contains(@"\System Volume Information\", StringComparison.OrdinalIgnoreCase)
            || name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) || name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase)
            || name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase);
    }

    // caller holds _lock: the list keeps the files that matter; small ones from days ago go first
    private static void Prune()
    {
        int oldest = WeekFrom();
        foreach (var f in _files.Values) foreach (var k in f.Days.Keys.Where(k => k < oldest).ToList()) f.Days.Remove(k);
        foreach (var kv in _files.Where(kv => kv.Value.Days.Count == 0).ToList()) { kv.Value.Gone = true; _files.Remove(kv.Key); }
        foreach (var r in _reg.Values) foreach (var k in r.Days.Keys.Where(k => k < oldest).ToList()) r.Days.Remove(k);
        foreach (var k in _reg.Where(kv => kv.Value.Days.Count == 0).Select(kv => kv.Key).ToList()) _reg.Remove(k);
        if (_files.Count <= MaxFiles) return;
        // the smallest files leave the list, their bytes stay: they move into their folder's sum, so the folder's total holds
        foreach (var kv in _files.Where(kv => kv.Value.Path.Length > 1 && !IsFolderSum(kv.Value.Path)).OrderBy(kv => kv.Value.Days.Values.Sum()).Take(_files.Count - MaxFiles * 3 / 4).ToList())
        {
            var f = kv.Value;
            Fold(f, f.System ? Rec("?", f.Disk) : Rec(FolderSum(f.Path), f.Disk));
            f.Gone = true;   // a file still open comes back with its next write (Live)
            _files.Remove(kv.Key);
        }
        if (_files.Count <= MaxFiles) return;
        // more folders than the list holds: the smallest folder sums join their disk's one sum of small files
        foreach (var kv in _files.Where(kv => IsFolderSum(kv.Value.Path)).OrderBy(kv => kv.Value.Days.Values.Sum()).Take(_files.Count - MaxFiles * 3 / 4).ToList())
        {
            Fold(kv.Value, Rec(SmallPath, kv.Value.Disk));
            kv.Value.Gone = true;
            _files.Remove(kv.Key);
        }
    }

    /// <summary>"*" = files too small to be kept even as a folder's sum. "~" was a sum of the first test builds (written while the list of names was being refreshed); it is not kept any more.</summary>
    private const string SmallPath = "*", GapPath = "~";

    /// <summary>
    /// One row of a disk's list: a folder with everything written under it. Kind 0 = a folder,
    /// 1 = the file system's own files (with what was written under no name), 2 = the registry's
    /// files. Files = how many are known by name, Top = the largest of them, Programs = who wrote,
    /// by share of the bytes whose program is known (a file's program is learned only once it
    /// has written enough, and a folder's sum of small files carries none).
    /// </summary>
    public sealed record GroupStat(string Key, string Folder, int Kind, long Value, long Hour, int Files,
        IReadOnlyList<(string Program, double Share)> Programs, IReadOnlyList<FileStat> Top);

    /// <summary>
    /// One disk's writes by folder, largest first, for a range (0 = last hour, 1 = today,
    /// 2 = seven days), and the disk's sum of files kept under no folder. What the disk's own
    /// counter has beyond these two was written to no file GhostDeck could name.
    /// </summary>
    public static (IReadOnlyList<GroupStat> Groups, long Small) View(int disk, int range, int filesPerGroup)
    {
        int today = DayKey(DateTime.Now), weekFrom = WeekFrom();
        List<FileStat> all;
        lock (_lock)
            all = _files.Values.Where(f => f.Disk == disk).Select(f => new FileStat(f.Path, f.Program, f.Disk, f.System, HourOf(f),
                f.Days.TryGetValue(today, out long t) ? t : 0, f.Days.Where(kv => kv.Key >= weekFrom).Sum(kv => kv.Value))).ToList();
        Func<FileStat, long> by = range == 0 ? f => f.Hour : range == 1 ? f => f.Today : f => f.Week;
        long small = 0;
        var groups = new Dictionary<string, List<FileStat>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in all)
        {
            if (by(f) <= 0) continue;
            if (f.Path == SmallPath) { small += by(f); continue; }
            string key = f.System ? "#sys" : HiveOfFile(f.Path).Length > 0 ? "#reg" : GroupOf(f.Path);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<FileStat>();
            list.Add(f);
        }
        var res = new List<GroupStat>(groups.Count);
        foreach (var g in groups)
        {
            long value = g.Value.Sum(by);
            // "?" (written under no name) is listed with the file system's files, like one of them
            var named = g.Value.Where(f => !IsFolderSum(f.Path)).OrderByDescending(by).ToList();
            long known = named.Where(f => f.Program.Length > 0).Sum(by);
            var programs = named.Where(f => f.Program.Length > 0).GroupBy(f => f.Program, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Program: p.Key, Share: p.Sum(by) / (double)Math.Max(1, known))).OrderByDescending(p => p.Share).Take(3).ToList();
            res.Add(new GroupStat(g.Key, g.Key[0] == '#' ? "" : g.Key, g.Key == "#sys" ? 1 : g.Key == "#reg" ? 2 : 0,
                value, g.Value.Sum(f => f.Hour), named.Count(f => f.Path.Length > 1), programs, named.Take(filesPerGroup).ToList()));
        }
        res.Sort((a, b) => b.Value.CompareTo(a.Value));
        return (res, small);
    }

    // ---------------- what the pages read ----------------

    public static IReadOnlyList<DiskStat> Disks()
    {
        var now = DateTime.Now;
        long dayStart = now.Year * 1000000L + now.Month * 10000 + now.Day * 100, weekStart = WeekFrom() * 100L;
        lock (_lock)
            return _disks.Where(d => d.Number < DetachedFrom).Select(d => new DiskStat(d.Number, d.Model, d.SizeGb, d.Letters, d.NowBps,
                d.Minutes.Sum(),
                d.Hours.Where(kv => kv.Key >= dayStart).Sum(kv => kv.Value),
                d.Hours.Where(kv => kv.Key >= weekStart).Sum(kv => kv.Value),
                d.LifetimeTb, d.Wear, (long[])d.Minutes.Clone())).ToList();
    }

    /// <summary>
    /// What a day's writes to one disk are measured against in the view: up to the first is
    /// ordinary use, above the second is a lot by any measure. Levels of "how much", not a verdict
    /// on the drive's health: that is the drive's own wear figure.
    /// </summary>
    public const long DayTypicalBytes = 30_000_000_000, DayHighBytes = 100_000_000_000;

    /// <summary>Bytes per calendar day for one disk, oldest first, today last (seven days of history is all there is).</summary>
    public static long[] Daily(int disk, int days)
    {
        var today = DateTime.Today;
        var res = new long[days];
        lock (_lock)
            foreach (var d in _disks)
            {
                if (d.Number != disk) continue;
                foreach (var kv in d.Hours)
                {
                    long day = kv.Key / 100;
                    int y = (int)(day / 10000), m = (int)(day / 100 % 100), dd = (int)(day % 100);
                    if (y < 2000 || y > 9000 || m < 1 || m > 12 || dd < 1 || dd > DateTime.DaysInMonth(y, m)) continue;   // a damaged key in the history file
                    int back = (today - new DateTime(y, m, dd)).Days;
                    if (back >= 0 && back < days) res[days - 1 - back] += kv.Value;
                }
            }
        return res;
    }

    /// <summary>Bytes per hour for the last <paramref name="hours"/> hours, oldest first, all disks or one.</summary>
    public static long[] Hourly(int hours, int disk = -1)
    {
        var now = DateTime.Now;
        var res = new long[hours];
        lock (_lock)
            for (int i = 0; i < hours; i++)
            {
                long key = HourKey(now.AddHours(-(hours - 1 - i)));
                foreach (var d in _disks) if ((disk < 0 || d.Number == disk) && d.Hours.TryGetValue(key, out long v)) res[i] += v;
            }
        return res;
    }

    /// <summary>
    /// The preview tool only: fills the view with the figures of the measurement of 26.11.2026
    /// (two disks, the files written to most), without a worker thread, hardware or a session.
    /// </summary>
    internal static void SeedForPreview()
    {
        var now = DateTime.Now;
        Tick(now);
        lock (_lock)
        {
            _disks.Clear(); _files.Clear();
            var c = new DiskRec { Number = 1, Model = "SAMSUNG MZVL22T0HBLB-00B00", SizeGb = 2048, Letters = "C:", NowBps = 3.4e6, LifetimeTb = 168.7, Wear = 13, MinuteAt = Interlocked.Read(ref _minute) };
            var d = new DiskRec { Number = 0, Model = "KINGSTON SKC3000D2048G", SizeGb = 2048, Letters = "D:", NowBps = 0, LifetimeTb = 19.7, Wear = 1, MinuteAt = c.MinuteAt };
            for (int i = 0; i < 60; i++) c.Minutes[i] = (long)((90 + 70 * Math.Sin(i / 4.0) + (i is > 14 and < 22 || i is > 40 and < 46 ? 520 : 0)) * 1e6);
            d.Minutes[12] = 9_000_000; d.Minutes[44] = 14_000_000;
            long[] hours = { 11_000, 13_700, 7_100, 14_900, 9_400, 6_200, 12_300, 8_200, 7_000, 18_700, 4_600, 4_700 };
            for (int i = 0; i < hours.Length; i++) c.Hours[HourKey(now.AddHours(-(hours.Length - 1 - i)))] = hours[i] * 1_000_000L;
            d.Hours[HourKey(now)] = 23_000_000_000;
            // the six days before today, so the seven-day bars show all three levels
            long[] earlier = { 96, 41, 22, 157, 18, 27 };
            for (int i = 0; i < earlier.Length; i++) c.Hours[HourKey(now.Date.AddDays(-(i + 1)).AddHours(12))] = earlier[i] * 1_000_000_000L;
            d.Hours[HourKey(now.Date.AddDays(-2).AddHours(12))] = 3_000_000_000;
            _disks.Add(d); _disks.Add(c);
            void F(string path, string program, double hourGb, double todayGb, int disk = 1)
            {
                var r = new FileRec { Path = path, Program = program, Disk = disk, System = IsSystemFile(path), SlotAt = Interlocked.Read(ref _slot5) };
                r.Slots[11] = (long)(hourGb * 1e9);
                r.Days[_dayKey] = (long)(todayGb * 1e9);
                _files[KeyOf(path, r.Disk)] = r;
            }
            F(@"C:\Users\dawid\AppData\Local\Packages\MicrosoftWindows.CrossDevice_cw5n1h2txyewy\LocalCache\Indexed\System\Database\8f850e3a\device.phone_files_metadata_cache.db", "CrossDeviceService", 6.1, 15.8);
            F(@"C:\Windows\System32\config\SOFTWARE.LOG1", "System", 0.9, 9.4);
            F(@"C:\ProgramData\NVIDIA Corporation\nvtopps\nct\nvlog.nvlgstg", "NVDisplay.Container", 0.4, 9.6);
            F(@"C:\ProgramData\NVIDIA Corporation\Drs\nvdrsdb0.bin", "nvcontainer", 0.15, 2.8);
            F(@"C:\ProgramData\NVIDIA Corporation\Drs\nvdrsdb1.bin", "nvcontainer", 0.15, 2.8);
            F(@"C:\ProgramData\RivetNetworks\Killer\ConfigurationFiles\user.xml", "KillerNetworkService", 0.4, 3.7);
            F(@"C:\Windows\System32\config\SOFTWARE.LOG2", "System", 0.2, 2.2);
            F(@"C:\Users\dawid\AppData\Local\Docker\wsl\disk\docker_data.vhdx", "vmmemWSL", 0.1, 0.8);
            F(@"C:\Users\dawid\AppData\Roaming\Opera Software\Opera Stable\Default\Favicons", "", 0.05, 0.4);
            F(@"C:\$LogFile", "", 0.9, 12.1);
            F(@"C:\$Mft", "", 0.2, 2.3);
            F(@"C:\System Volume Information\{6738a87d-e8b4-11f1-b959-70d8231d3f16}", "", 0.4, 9.6);
            F(@"C:\Users\dawid\AppData\Roaming\Opera Software\Opera Stable\Default\Favicons-journal", "opera", 0.02, 0.3);
            F(@"C:\Users\dawid\AppData\Local\Opera Software\Opera Stable\Default\Cache\Cache_Data\data_1", "opera", 0.03, 0.25);
            F(@"C:\ProgramData\Windows Master Store\Common\disk_analysis.db-journal", "MSPCManagerCore", 0.01, 0.2);
            F(@"C:\Users\dawid\ntuser.dat.LOG1", "System", 0.01, 0.12);
            F(@"C:\Users\dawid\AppData\Roaming\Opera Software\*", "", 0.04, 0.5);
            F(SmallPath, "", 0.1, 3.4);
            // disk D: a game being downloaded, most of its files no longer kept one by one
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\362890\bms\bms_maps_016.vpk", "steam", 0.80, 0.80, 0);
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\362890\bms\bms_maps_015.vpk", "steam", 0.64, 0.64, 0);
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\362890\bms\bms_maps_002.vpk", "steam", 0.59, 0.59, 0);
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\*", "", 20.5, 20.5, 0);
            F(@"D:\$LogFile", "", 0.03, 0.03, 0);
            F(@"D:\$Mft", "", 0.02, 0.02, 0);
            _reg.Clear();
            void R(string hive, string program, long ops, string key)
            {
                var r = new RegRec();
                r.Days[_dayKey] = ops;
                r.Keys[key] = ops;
                _reg[(hive, program)] = r;
            }
            if (Environment.GetEnvironmentVariable("DISKDEMO") != "noreg")
            {
                R(@"\REGISTRY\MACHINE\SOFTWARE", "MsMpEng", 41_200, @"\REGISTRY\MACHINE\SOFTWARE\Microsoft\Windows Defender\Scan");
                R(@"\REGISTRY\MACHINE\SOFTWARE", "svchost", 18_900, @"\REGISTRY\MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache");
                R(@"\REGISTRY\MACHINE\SOFTWARE", "KillerNetworkService", 7_300, @"\REGISTRY\MACHINE\SOFTWARE\RivetNetworks\Killer");
                R(@"\REGISTRY\MACHINE\SOFTWARE", "explorer", 1_100, @"\REGISTRY\MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer");
                R(@"\REGISTRY\USER\S-1-5-21-1-2-3-1001", "opera", 2_400, @"\REGISTRY\USER\S-1-5-21-1-2-3-1001\Software\Opera Software");
            }
        }
    }

    // ---------------- the history file ----------------

    private sealed class SaveFile
    {
        public int V { get; set; } = 1;
        public Dictionary<string, Dictionary<string, long>> Disks { get; set; } = new();
        public List<SavedFile> Files { get; set; } = new();
        // "Reg2": the first test builds counted set-information calls as writes under "Reg"; that list is not read any more
        public List<SavedReg> Reg2 { get; set; } = new();
        // true: the sums that are not a file ("?", "*", "~") carry their disk. The first test builds
        // kept one sum for all disks and saved it under disk 0; such a sum is loaded as "disk not known".
        public bool PerDisk { get; set; }
        // The last hour, so a restart of the app does not empty it: each disk's minutes (the line
        // on its card, "Last hour") and, in Files, each file's five-minute cells. MinAt / SlotAt
        // say which minute / cell the last entry of those rings is; what is older than an hour
        // by the time the file is read falls off by itself.
        public Dictionary<string, long[]> Min { get; set; } = new();
        // disk number -> what tells that drive from another (model, serial number, size): Windows
        // numbers drives anew at every start, the history follows the drive
        public Dictionary<string, string> Ids { get; set; } = new();
        public long MinAt { get; set; }
        public long SlotAt { get; set; }
    }
    private sealed class SavedReg
    {
        public string H { get; set; } = ""; public string G { get; set; } = "";
        public Dictionary<string, long> Days { get; set; } = new();
        public Dictionary<string, long> Keys { get; set; } = new();
    }
    private sealed class SavedFile
    {
        public string P { get; set; } = ""; public string G { get; set; } = ""; public int D { get; set; }
        public Dictionary<string, long> Days { get; set; } = new();
        // the last hour in five-minute cells (the last one is SaveFile.SlotAt); left out when nothing was written in it
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public long[]? S { get; set; }
    }

    private sealed class SavedSum
    {
        public readonly Dictionary<string, long> Days = new();
        public readonly long[] Slots = new long[12];
    }

    private static void Save()
    {
        var sf = new SaveFile { PerDisk = true };
        lock (_lock)
        {
            Prune();
            long minute = Interlocked.Read(ref _minute), slot = Interlocked.Read(ref _slot5);
            sf.MinAt = minute; sf.SlotAt = slot;
            foreach (var d in _disks)
            {
                sf.Disks[d.Number.ToString()] = d.Hours.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
                Advance(d.Minutes, ref d.MinuteAt, minute);
                if (d.Minutes.Any(v => v != 0)) sf.Min[d.Number.ToString()] = (long[])d.Minutes.Clone();
                if (d.Id.Length > 0) sf.Ids[d.Number.ToString()] = d.Id;
            }
            // The 600 largest files go in one by one. The bytes of the others stay with their folder
            // ("folder\*") and, for the file system's own files, in the disk's "?"; the sums are per disk.
            var sums = new Dictionary<(string P, int D), SavedSum>();
            void Sum(string p, int disk, FileRec f)
            {
                if (!sums.TryGetValue((p, disk), out var sum)) sums[(p, disk)] = sum = new();
                foreach (var d in f.Days) { string k = d.Key.ToString(); sum.Days[k] = (sum.Days.TryGetValue(k, out long v) ? v : 0) + d.Value; }
                for (int i = 0; i < sum.Slots.Length; i++) sum.Slots[i] += f.Slots[i];
            }
            int kept = 0;
            foreach (var f in _files.Values.OrderByDescending(f => f.Days.Values.Sum()))
            {
                Advance(f.Slots, ref f.SlotAt, slot);   // every ring ends at the same cell, the one the file names
                bool isSum = f.Path.Length == 1 || IsFolderSum(f.Path);
                if (!isSum && kept < 600)
                {
                    kept++;
                    sf.Files.Add(new SavedFile { P = f.Path, G = f.Program, D = f.Disk, Days = f.Days.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                        S = f.Slots.Any(v => v != 0) ? (long[])f.Slots.Clone() : null });
                    continue;
                }
                Sum(isSum ? f.Path : f.System ? "?" : FolderSum(f.Path), f.Disk, f);
            }
            // at most 300 folder sums; the smallest beyond that join their disk's one sum of small files
            int folders = 0;
            foreach (var s in sums.Where(s => s.Key.P.Length > 1).OrderByDescending(s => s.Value.Days.Values.Sum()).ToList())
            {
                if (++folders <= 300) continue;
                if (!sums.TryGetValue((SmallPath, s.Key.D), out var small)) sums[(SmallPath, s.Key.D)] = small = new();
                foreach (var d in s.Value.Days) small.Days[d.Key] = (small.Days.TryGetValue(d.Key, out long v) ? v : 0) + d.Value;
                for (int i = 0; i < small.Slots.Length; i++) small.Slots[i] += s.Value.Slots[i];
                sums.Remove(s.Key);
            }
            foreach (var s in sums.Where(s => s.Value.Days.Count > 0))
                sf.Files.Add(new SavedFile { P = s.Key.P, D = s.Key.D, Days = s.Value.Days, S = s.Value.Slots.Any(v => v != 0) ? s.Value.Slots : null });
            foreach (var r in _reg.OrderByDescending(r => r.Value.Days.Values.Sum()).Take(200))
                sf.Reg2.Add(new SavedReg { H = r.Key.Hive, G = r.Key.Program, Days = r.Value.Days.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                    Keys = r.Value.Keys.OrderByDescending(k => k.Value).Take(12).ToDictionary(k => k.Key, k => k.Value) });
        }
        string tmp = _file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(sf), new UTF8Encoding(false));
        File.Move(tmp, _file, true);
    }

    private static void Load()
    {
        if (!File.Exists(_file)) return;
        var sf = JsonSerializer.Deserialize<SaveFile>(File.ReadAllText(_file));
        if (sf == null || sf.V != 1) return;
        lock (_lock)
        {
            foreach (var kv in sf.Disks)
            {
                if (!int.TryParse(kv.Key, out int n)) continue;
                var d = new DiskRec { Number = n, Id = sf.Ids != null && sf.Ids.TryGetValue(kv.Key, out var id) ? id ?? "" : "" };
                foreach (var h in kv.Value) if (long.TryParse(h.Key, out long hk)) d.Hours[hk] = h.Value;
                // the minutes of the last hour, as they were when the file was written; the first sample moves them on to now
                if (sf.MinAt > 0 && sf.Min != null && sf.Min.TryGetValue(kv.Key, out var min) && min.Length == d.Minutes.Length)
                {
                    Array.Copy(min, d.Minutes, min.Length);
                    d.MinuteAt = sf.MinAt;
                }
                _disks.Add(d);
            }
            foreach (var f in sf.Files)
            {
                if (string.IsNullOrEmpty(f.P) || f.P == GapPath) continue;
                var rec = new FileRec { Path = f.P, Program = f.G ?? "", Disk = !sf.PerDisk && f.P.Length == 1 ? -1 : f.D, System = IsSystemFile(f.P) };
                foreach (var dd in f.Days) if (int.TryParse(dd.Key, out int dk)) rec.Days[dk] = dd.Value;
                if (sf.SlotAt > 0 && f.S is { } cells && cells.Length == rec.Slots.Length)
                {
                    Array.Copy(cells, rec.Slots, cells.Length);
                    rec.SlotAt = sf.SlotAt;
                }
                _files[KeyOf(rec.Path, rec.Disk)] = rec;
            }
            foreach (var r in sf.Reg2 ?? new())
            {
                if (string.IsNullOrEmpty(r.H) || string.IsNullOrEmpty(r.G)) continue;
                var rec = new RegRec();
                foreach (var dd in r.Days) if (int.TryParse(dd.Key, out int dk)) rec.Days[dk] = dd.Value;
                foreach (var k in r.Keys) rec.Keys[k.Key] = k.Value;
                _reg[(r.H, r.G)] = rec;
            }
        }
    }

    // ---------------- P/Invoke ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct WNODE_HEADER { public uint BufferSize, ProviderId; public ulong HistoricalContext; public long TimeStamp; public Guid Guid; public uint ClientContext, Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_PROPERTIES
    {
        public WNODE_HEADER Wnode;
        public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset, LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_HEADER { public ushort Size; public byte HeaderType, MarkerFlags; public uint Version, ThreadId, ProcessId; public long TimeStamp; public Guid Guid; public ulong ProcessorTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE { public EVENT_TRACE_HEADER Header; public uint InstanceId, ParentInstanceId; public Guid ParentGuid; public IntPtr MofData; public uint MofLength, ClientContext; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TIME_ZONE_INFORMATION
    {
        public int Bias;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public ushort[] StandardName;
        public SYSTEMTIME StandardDate;
        public int StandardBias;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public ushort[] DaylightName;
        public SYSTEMTIME DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACE_LOGFILE_HEADER
    {
        public uint BufferSize, Version, ProviderVersion, NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution, MaximumFileSize, LogFileMode, BuffersWritten;
        public Guid LogInstanceGuid;
        public IntPtr LoggerName, LogFileName;
        public TIME_ZONE_INFORMATION TimeZone;
        public long BootTime, PerfFreq, StartTime;
        public uint ReservedFlags, BuffersLost;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventRecordCallbackDelegate(IntPtr eventRecord);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EVENT_TRACE_LOGFILEW
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? LogFileName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? LoggerName;
        public long CurrentTime;
        public uint BuffersRead, ProcessTraceMode;
        public EVENT_TRACE CurrentEvent;
        public TRACE_LOGFILE_HEADER LogfileHeader;
        public IntPtr BufferCallback;
        public uint BufferSize, Filled, EventsLost;
        public EventRecordCallbackDelegate? EventRecordCallback;
        public uint IsKernelTrace;
        public IntPtr Context;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ControlTraceW(ulong sessionHandle, string? sessionName, IntPtr properties, uint controlCode);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logfile);
    [DllImport("advapi32.dll")]
    private static extern uint ProcessTrace(ulong[] handles, uint handleCount, IntPtr startTime, IntPtr endTime);
    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong traceHandle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint code, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint QueryDosDeviceW(string device, char* target, uint max);
}
