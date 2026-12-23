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
    /// <summary>
    /// LifePerDay = the drive's own average of bytes written per day since LifeSince, the first time
    /// GhostDeck read its "written since new"; 0 until three days lie between that reading and the last.
    /// </summary>
    public sealed record DiskStat(int Number, string Model, double SizeGb, string Letters, double NowBytesPerSec,
        long Hour, long Today, long Week, double LifetimeTb, int WearPct, long[] Minutes, double LifePerDay, DateTime LifeSince);
    /// <summary>A file in the view: Value = what was written to it in the range asked for, Hour = in the last hour.</summary>
    public sealed record FileStat(string Path, string Program, int Disk, bool System, long Hour, long Value);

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
    private static volatile bool _stopping;   // "Exit" was chosen: the reading of a history file that is in use stops asking
    private static volatile bool _wantTracking;
    private static string _file = "";

    private sealed class DiskRec
    {
        public int Number; public IntPtr Handle; public string Model = ""; public double SizeGb; public string Letters = "";
        public long Prev = -1; public long PrevAt; public double NowBps; public double LifetimeTb = -1; public int Wear = -1;
        // What tells this drive from another under the same number: model, serial number, size.
        // "" = not known (a history file of the first test builds, a drive that does not say).
        public string Id = "";
        // The drive's own "written since new" in bytes, and the first reading GhostDeck took of it
        // (when, and how much it was then): the difference over the time between is the drive's
        // average per day, measured by the drive itself.
        public long LifeBytes, BaseTicks, BaseBytes;
        public readonly long[] Minutes = new long[60]; public long MinuteAt;      // ring, Minutes[59] = minute MinuteAt
        public readonly Dictionary<long, long> Hours = new();                     // local yyyyMMddHH -> bytes, seven days
        public readonly Dictionary<int, long> Days = new();                       // local yyyyMMdd -> bytes, thirty days (older days are in the archive)
    }

    private sealed class FileRec
    {
        public string Path = ""; public string Program = ""; public int Disk; public bool System;
        public readonly long[] Slots = new long[12]; public long SlotAt;          // 5-minute ring, Slots[11] = slot SlotAt
        public readonly Dictionary<int, long> Days = new();                       // local yyyyMMdd -> bytes
        public bool Gone;                                                         // left the list (Prune); a file key may still point here, see Live
        // The alert: this file was reported with its folder, before its program was known. ToldMin =
        // the minute of that report (0 = never), ToldDay = its day, ToldAt = what the file had
        // written that day by then, ToldBytes = how much of that the report was about: all of it
        // when the report was of the day, the last hour's part when it was of the last hour.
        // ToldHour = how much of the last hour the report was about: the whole hour when it was of
        // the last hour (also its part before midnight), only today's part when it was of the day.
        // Those bytes were news once; a program learned later is measured by the rest.
        public long ToldMin, ToldBytes, ToldAt, ToldHour; public int ToldDay;
    }

    private static readonly List<DiskRec> _disks = new();
    private static readonly Dictionary<string, FileRec> _files = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<ulong, FileRec> _keyRec = new();           // file key -> its record, while the file is open
    // Bytes written to a file whose name is not known yet. They are kept apart by time: every part
    // remembers the day and the five-minute cell it was written in, and is booked there when the
    // name arrives (a part that has left the last hour by then is booked on its day only).
    private sealed class Pend
    {
        public int Disk; public long Bytes;
        public readonly List<(int Day, long Slot, long Bytes)> Parts = new();
    }
    private static readonly Dictionary<ulong, Pend> _pending = new();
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
        _stopping = false;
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
        _stopping = true;
        _run = false;
        // the worker's way out is bounded: at most 2 s for the session's consumer, then the history
        // file; the kernel session itself is stopped first and by the exit handlers as well. A
        // worker still asking for a history file that is in use gives up at its next try.
        try { _worker?.Join(8000); } catch { }
    }

    private static void Worker()
    {
        // a session left behind is cleaned up only by a copy that may run one; the right is given back at once and taken again when tracking starts
        try { if (TakeOwnership()) { ControlStop(); ReleaseOwnership(); } } catch { }
        try { Load(); } catch { }
        // an app that was closed while the history file was read goes straight to its way out
        if (_run) try { OpenDisks(); } catch { }
        Tick(Clock.Now);
        if (_run) try { ArchiveOldDays(); } catch { }   // days that left the thirty while the app was not running; the pass saves the list itself
        int archivedOn = _dayKey;
        var clock = Stopwatch.StartNew();
        long lastSave = 0, lastHealth = -3600_000, lastTopology = 0, lastAlert = 0;
        while (_run)
        {
            try
            {
                long now = clock.ElapsedMilliseconds;
                Tick(Clock.Now);
                if (_dayKey != archivedOn)
                {
                    int ended = archivedOn;
                    archivedOn = _dayKey;
                    DayChanged(ended);
                }
                if (now - lastTopology >= 60_000) { lastTopology = now; OpenDisks(); }   // drives come and go; the letters with them
                if (now - lastHealth >= 3600_000 || _healthDue) { lastHealth = now; _healthDue = false; ReadHealth(); }
                SampleDisks();
                Steer(now);
                if (_alert.On && now - lastAlert >= 60_000)
                {
                    lastAlert = now;
                    if (_mode != Mode.Off) CheckAlert();   // programs are known only while files are tracked
                    CheckDiskLimit();                      // a whole disk's day comes from the disk's own counter
                }
                if (now - lastSave >= 600_000)
                {
                    lastSave = now;
                    ArchiveOldDays();   // nothing to do unless a month could not be written before: then it is tried again
                    if (!_passSaved) Save();   // a pass that had days to move saved the list itself
                }
                try { Changed?.Invoke(); } catch { }
            }
            catch { }
            for (int i = 0; i < SampleMs / 100 && _run; i++) Thread.Sleep(100);
            if (AppLifecycle.ShuttingDown) break;
        }
        try { EtwStop(2000); } catch { }
        // the stop named the files that were still open: what waited for those names is booked now, on the day it was written
        try { Save(); } catch { }
        foreach (var d in _disks) if (d.Handle != IntPtr.Zero) CloseHandle(d.Handle);
        ReleaseOwnership();
    }

    // the clock the event callback files bytes under; rings move on here so the callback never does
    // The first pass on a new date, before anything is booked on it. The limits are looked at once a
    // minute, so what was written after the day's last look is looked at now (not when the clock was
    // set back: that day is still ahead). Then the oldest of the thirty days moves to the archive.
    private static void DayChanged(int ended)
    {
        if (_alert.On && ended < _dayKey) try { CheckDiskLimit(ended); } catch { }
        ArchiveOldDays();
    }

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
    // back or the archive has all its days (thirty days on); it has no card meanwhile. Returns the handles to close.
    private static List<IntPtr> Reconcile(List<DiskRec> present)
    {
        var close = new List<IntPtr>();
        var known = _disks.ToList();
        var taken = new HashSet<DiskRec>();
        var result = new List<DiskRec>();
        var move = new Dictionary<int, int>();   // the files' disk number: old -> new
        foreach (var p in present)
        {
            // 1. the same identity under the same number;
            // 2. the same identity under another number, only when a serial number is part of it: a model
            //    and a size alone cannot tell two drives apart, and history must not go to the wrong one;
            // 3. the same number, when the history has no identity yet (a file of the first test builds),
            //    or when a drive that is open right now did not describe itself this time.
            var k = (p.Id.Length > 0 ? known.FirstOrDefault(x => !taken.Contains(x) && x.Id == p.Id && x.Number == p.Number) : null)
                ?? (StrongId(p.Id) ? known.FirstOrDefault(x => !taken.Contains(x) && x.Id == p.Id) : null)
                ?? known.FirstOrDefault(x => !taken.Contains(x) && x.Number == p.Number && (x.Id.Length == 0 || (p.Id.Length == 0 && x.Handle != IntPtr.Zero)));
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
                // a number nothing else holds: no known drive, no drive moving there, and no record left behind by a drive that is gone
                int n = DetachedFrom;
                while (known.Any(x => x.Number == n) || move.ContainsValue(n) || _files.Values.Any(f => f.Disk == n)) n++;
                move[k.Number] = n; k.Number = n;
            }
            result.Add(k);
        }
        if (move.Count > 0)
        {
            // Everything booked under a number follows its drive: the records of the list (their key
            // carries the number), the records that left the list but are still held by an open file
            // key, and the bytes still waiting for a name.
            var moved = new List<FileRec>();
            foreach (var kv in _files.ToList())
                if (move.ContainsKey(kv.Value.Disk)) { _files.Remove(kv.Key); moved.Add(kv.Value); }
            var done = new HashSet<FileRec>(moved);
            foreach (var rec in _keyRec.Values)
                if (done.Add(rec) && move.TryGetValue(rec.Disk, out int held)) rec.Disk = held;
            foreach (var f in moved)
            {
                f.Disk = move[f.Disk];
                string key = KeyOf(f.Path, f.Disk);
                if (_files.TryGetValue(key, out var into)) { Fold(f, into); f.Gone = true; } else _files[key] = f;
            }
            foreach (var p in _pending.Values)
                if (move.TryGetValue(p.Disk, out int waits)) p.Disk = waits;
            // a drive that is gone has no open files: its keys may be another drive's by the next event
            foreach (var kv in _keyRec.Where(kv => kv.Value.Disk >= DetachedFrom).ToList()) _keyRec.Remove(kv.Key);
            lock (_archLock) _archSums.Clear();   // the archive's sums are kept per disk number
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
        d.Id = Describe(d.Handle, d.Number, out string model, out double sizeGb);
        d.Model = model;
        if (sizeGb > 0) d.SizeGb = sizeGb;
    }

    // What the drive behind a handle says it is: its identity ("model|serial number|size", "" when
    // it says nothing), its model and its size.
    private static string Describe(IntPtr handle, int number, out string model, out double sizeGb)
    {
        model = ""; sizeGb = 0;
        const int size = 1024;
        byte* buf = stackalloc byte[size];
        new Span<byte>(buf, size).Clear();
        byte* q = stackalloc byte[12];
        new Span<byte>(q, 12).Clear();   // StorageDeviceProperty, PropertyStandardQuery
        string serial = "";
        // STORAGE_DEVICE_DESCRIPTOR: a 36-byte header with the offsets of the texts (vendor @12, product @16, serial number @24)
        if (DeviceIoControl(handle, 0x002D1400, (IntPtr)q, 12, (IntPtr)buf, size, out int got, IntPtr.Zero) && got >= 36)
        {
            got = Math.Min(got, size);
            string vendor = AnsiAt(buf, *(uint*)(buf + 12), got), product = AnsiAt(buf, *(uint*)(buf + 16), got);
            serial = AnsiAt(buf, *(uint*)(buf + 24), got);
            model = (vendor.Length > 0 && !product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? vendor + " " : "") + product;
        }
        long len = 0;
        IntPtr hr = CreateFileW($@"\\.\PhysicalDrive{number}", 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (hr != new IntPtr(-1))
        {
            if (DeviceIoControl(hr, 0x0007405C /* IOCTL_DISK_GET_LENGTH_INFO */, IntPtr.Zero, 0, (IntPtr)(&len), 8, out int gotLen, IntPtr.Zero) && gotLen >= 8) sizeGb = len / 1e9;
            else len = 0;
            CloseHandle(hr);
        }
        return model.Length == 0 && serial.Length == 0 ? "" : model + "|" + serial + "|" + len;
    }

    // An identity is "model|serial number|size". With a serial number it tells one drive from every
    // other; without one it only says "a drive of this model and size".
    private static bool StrongId(string id)
    {
        int a = id.IndexOf('|'), b = id.LastIndexOf('|');
        return a >= 0 && b > a + 1;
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

    // Bytes written to every connected drive together since this run of the engine began; -1 until
    // the drives' counters answered for the first time. It only grows, so the difference of two
    // readings is what was written between them (a game's report asks it at both ends of the game).
    private static long _writtenTotal = -1;
    /// <summary>A counter that only grows: what was written to all connected drives together since GhostDeck started; -1 = not measured. New every three seconds.</summary>
    public static long WrittenTotal => Interlocked.Read(ref _writtenTotal);

    private static double _writingNow = -1;
    /// <summary>
    /// What is being written right now to all connected drives together, bytes per second over the last three
    /// seconds; -1 = not measured. Published after every reading, so the overlay that asks once a second never
    /// waits for the engine: putting the history together for a save can hold its lock for tens of milliseconds.
    /// </summary>
    public static double WritingNow() => Volatile.Read(ref _writingNow);

    // caller holds _lock
    private static void PublishWritingNow()
    {
        double sum = 0;
        bool any = false;
        foreach (var d in _disks)
            if (d.Number < DetachedFrom) { any = true; sum += d.NowBps; }
        Volatile.Write(ref _writingNow, any ? sum : -1);
    }

    private static void SampleDisks()
    {
        bool read = false;
        long all = 0;
        long minute = Interlocked.Read(ref _minute);
        var local = Clock.Now;
        long hourKey = local.Year * 1000000L + local.Month * 10000 + local.Day * 100 + local.Hour;
        byte* buf = stackalloc byte[96];
        lock (_lock)
        {
            foreach (var d in _disks)
            {
                Advance(d.Minutes, ref d.MinuteAt, minute);
                if (d.Handle == IntPtr.Zero) continue;   // not connected
                // DISK_PERFORMANCE: BytesRead @0, BytesWritten @8. An answer shorter than that is no reading:
                // the rate shown goes to zero, and the next reading that works covers the time in between.
                if (!DeviceIoControl(d.Handle, 0x00070020 /* IOCTL_DISK_PERFORMANCE */, IntPtr.Zero, 0, (IntPtr)buf, 96, out int got, IntPtr.Zero) || got < 16) { d.NowBps = 0; continue; }
                long written = *(long*)(buf + 8);
                long delta = d.Prev < 0 ? 0 : Math.Max(0, written - d.Prev);
                d.Prev = written;
                // the rate is over the time that really passed since the last reading that worked: a tick can come late
                long at = Stopwatch.GetTimestamp();
                double seconds = d.PrevAt > 0 ? (at - d.PrevAt) / (double)Stopwatch.Frequency : SampleMs / 1000.0;
                d.PrevAt = at;
                d.NowBps = seconds > 0.05 ? delta / seconds : 0;
                read = true;
                all += delta;
                if (delta == 0) continue;
                d.Minutes[59] += delta;
                d.Hours[hourKey] = (d.Hours.TryGetValue(hourKey, out long v) ? v : 0) + delta;
                int dayKey = (int)(hourKey / 100);
                d.Days[dayKey] = (d.Days.TryGetValue(dayKey, out long dv) ? dv : 0) + delta;
            }
            PublishWritingNow();
            // seven days of hours is all the history there is: today and the six days before it
            long oldest = WeekFrom() * 100L;
            foreach (var d in _disks)
                if (d.Hours.Count > 168) foreach (var k in d.Hours.Keys.Where(k => k < oldest).ToList()) d.Hours.Remove(k);
            // a day goes once the archive has it: the marker has passed it
            int through = Through(), monthFrom = MonthFrom();
            foreach (var d in _disks)
                if (d.Days.Count > 0 && d.Days.Keys.Min() <= through) foreach (var k in d.Days.Keys.Where(k => Moved(k, through, monthFrom)).ToList()) d.Days.Remove(k);
            // A disk that is not connected leaves the list once the archive has every one of its days,
            // its own and its files': until then the list is the only place they are in. What was
            // booked under its number goes with it, and the number is free for another drive after that.
            // (by the same rule the days themselves go by: a day written with the clock set back is kept, and its drive with it)
            var over = _disks.Where(d => d.Handle == IntPtr.Zero && d.Number >= DetachedFrom && d.Days.Keys.All(k => Moved(k, through, monthFrom)) && d.Hours.Keys.All(k => k < oldest)
                && !_files.Values.Any(f => f.Disk == d.Number && f.Days.Keys.Any(k => !Moved(k, through, monthFrom)))).Select(d => d.Number).ToHashSet();
            if (over.Count > 0)
            {
                _disks.RemoveAll(d => over.Contains(d.Number));
                foreach (var kv in _files.Where(kv => over.Contains(kv.Value.Disk)).ToList()) { kv.Value.Gone = true; _files.Remove(kv.Key); }
                foreach (var kv in _keyRec.Where(kv => over.Contains(kv.Value.Disk)).ToList()) _keyRec.Remove(kv.Key);
            }
        }
        if (read) Interlocked.Exchange(ref _writtenTotal, Math.Max(0, Interlocked.Read(ref _writtenTotal)) + all);   // the worker is the only writer
    }

    private static long HourKey(DateTime t) => t.Year * 1000000L + t.Month * 10000 + t.Day * 100 + t.Hour;
    public static int DayKey(DateTime t) => t.Year * 10000 + t.Month * 100 + t.Day;
    // "Seven days" is today and the six days before it, for the disks' totals and the files' alike,
    // and the bars on a disk's card show the same seven.
    private static int WeekFrom() => DayKey(Clock.Today.AddDays(-6));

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
                // the number is opened anew here: when it has gone to another drive since the last look, this is not the drive's health
                if (own && d.Id.Length > 0 && Describe(h, d.Number, out _, out _) != d.Id) { CloseHandle(h); continue; }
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
                // "data units written" counts 1000 blocks of 512 bytes; the drive counts every write, also while GhostDeck is not running
                double units = *(ulong*)(page + 48);
                long bytes = units * 512000.0 >= long.MaxValue ? long.MaxValue : (long)(units * 512000.0);
                int wear = page[5];
                lock (_lock)
                {
                    // the two figures are published together, and the first reading of a drive is where its own average starts
                    d.LifetimeTb = bytes / 1e12;
                    d.Wear = wear;
                    d.LifeBytes = bytes;
                    if (d.BaseTicks == 0 || bytes < d.BaseBytes) { d.BaseTicks = Clock.Now.Ticks; d.BaseBytes = bytes; }
                }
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
                string seen = string.Join(" | ", _seenEvents.OrderByDescending(k => k.Value.Count).Take(24).Select(k => $"{(k.Key.Item1 == DiskIoGuid ? "disk" : k.Key.Item1 == FileIoGuid ? "file" : "reg")} {k.Key.Item2}:{k.Key.Item3} x{k.Value.Count} {k.Value.Sample}"));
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
        EtwStop(keepOwner: true);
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
            if (d.Handle != IntPtr.Zero && DeviceIoControl(d.Handle, 0x00070020 /* IOCTL_DISK_PERFORMANCE */, IntPtr.Zero, 0, (IntPtr)buf, 96, out int got, IntPtr.Zero) && got >= 16) res[d.Number] = *(long*)(buf + 8);
        return res;
    }

    /// <summary>Test builds (x.y.90 and up) keep a small log of what the session does, next to the history file.</summary>
    public static bool Verbose { get; set; }

    private const long LogMaxBytes = 2L << 20;

    // The log does not grow without end: at 2 MB it becomes "disk-writes.log.old" (replacing the
    // one before it) and a new log starts, so the two together stay under 4 MB.
    private static readonly object _noteLock = new();

    // One writer at a time (the worker and the window both note things). A log that cannot be
    // moved aside right now (open in another program) is tried again with a later line; the line
    // itself is still written.
    private static void Note(string line)
    {
        if (!Verbose) return;
        lock (_noteLock)
        {
            string path = Path.Combine(AppSettings.Dir, "disk-writes.log");
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length >= LogMaxBytes) File.Move(path, path + ".old", true);
            }
            catch { }
            try { File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}"); } catch { }
        }
    }

    // One GhostDeck at a time runs the kernel session. The app's own single-instance guard is per
    // Windows session (per signed-in user), and the session's name and identifier are the same for
    // every copy: a second user's GhostDeck would take the first one's running session for a
    // leftover and stop it. So the copy that tracks files holds a mutex that all sessions see;
    // another copy does not start tracking, does not stop a session by name, says why in the view
    // and tries again once a minute (the other user may sign out). The mutex is held only while a
    // session runs (and for the moment a leftover one is cleaned up at the start): a copy with
    // tracking switched off holds nothing, so the other user's copy can track. Taken and released
    // on the worker thread only: a mutex belongs to the thread that took it.
    private static Mutex? _owner;
    private static volatile bool _ownerHeld;

    private static bool TakeOwnership()
    {
        if (_ownerHeld) return true;
        try
        {
            _owner ??= new Mutex(false, @"Global\GhostDeck_DiskIo_Owner");
            try { _ownerHeld = _owner.WaitOne(0); }
            catch (AbandonedMutexException) { _ownerHeld = true; }   // the copy that held it is gone: it is ours now
        }
        catch { _ownerHeld = false; _owner = null; }   // cannot even be opened: it is someone else's
        return _ownerHeld;
    }

    private static void ReleaseOwnership()
    {
        if (!_ownerHeld) return;
        _ownerHeld = false;
        try { _owner?.ReleaseMutex(); } catch { }
    }

    private static bool EtwStart(Mode mode)
    {
        bool ok = StartSession(mode);
        if (!ok) ReleaseOwnership();   // no session runs: nothing to hold the right for
        return ok;
    }

    private static bool StartSession(Mode mode)
    {
        try
        {
            if (!TakeOwnership())
            {
                TrackingError = Lang.T("dw_err_other");
                _mode = Mode.Off;
                return false;
            }
            ControlStop();
            IntPtr props = AllocProps(mode == Mode.Full ? FlagsFull : FlagsLight);
            uint err;
            try { err = StartTraceW(out _session, SessionName, props); }
            finally { Marshal.FreeHGlobal(props); }
            if (err != 0)
            {
                // 183 = a session of this name already runs; when it is not GhostDeck's own it was left alone on purpose
                _session = 0;
                TrackingError = "StartTrace " + err + (err == 183 && _foreignSession.Length > 0 ? $" (a session named {SessionName} is already running and was not recognised as GhostDeck's own; identifier seen: {_foreignSession})" : "");
                return false;
            }
            int gen;
            lock (_lock) gen = ++_gen;   // the number moves on under the lock the callbacks check it under
            _consumerRc = 0;
            EventRecordCallbackDelegate cb = record => OnEvent(record, gen);
            _cb = cb;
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
                // the reading is over for good: a delegate kept alive for a late consumer can go now
                lock (_lateCallbacks) _lateCallbacks.Remove(cb);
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
    private static void EtwStop(int waitMs = 15000, bool keepOwner = false)
    {
        try { StopSession(waitMs); }
        finally { if (!keepOwner) ReleaseOwnership(); }   // a stop that is followed by a start at once (a restart) keeps the right
    }

    private static void StopSession(int waitMs)
    {
        if (_mode == Mode.Off && _consumer == ulong.MaxValue) return;
        lock (_lock) { _keep.Clear(); _rundown = true; }
        // Test builds, once per run: does a query by name answer with the identifier this session was
        // started with? Recognising a session an earlier run left behind rests on exactly that.
        if (Verbose && !_queryNoted && _session != 0)
        {
            _queryNoted = true;
            try { var (rc, seen) = QuerySession(); Note($"session query by name: result {rc}, identifier {(rc != 0 ? "not read" : seen == SessionGuid ? "is GhostDeck's own" : "differs: " + seen)}"); } catch { }
        }
        ControlStop();
        if (_stopNote.Length > 0) { Note(_stopNote); _stopNote = ""; }
        // the stop makes Windows list every open file with its name; let the consumer read that list to its end
        bool ended = true;
        try { ended = _etwThread?.Join(waitMs) ?? true; } catch { }
        if (!ended)
        {
            // Still reading after the wait. From here on its events are dropped (the session number
            // moves on), and the delegate Windows keeps calling stays referenced.
            lock (_lock) _gen++;   // under the lock: a callback waiting for it sees the new number once it gets in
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
            foreach (var kv in _pending) Settle(kv.Value, Rec("?", kv.Value.Disk));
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
            ulong session = _session;
            if (session != 0)
            {
                uint stop = Control(session, null, 1);
                if (stop == 0) return;
                // The handle was refused. The name is not proof of ownership (another session may
                // have taken it meanwhile), so the same question is asked as for an orphan below.
                _stopNote = $"stop by handle refused ({stop})";
            }
            // Whose is the session of our name, if there is one? Only one that answers with GhostDeck's own identifier is stopped,
            // and only by the copy that holds the right to run one: for any other copy that session is a living one of another user.
            if (!_ownerHeld) return;
            var (rc, seen) = QuerySession();
            if (rc != 0) return;   // 4201 = no such session; anything else: not ours to touch
            if (seen != SessionGuid) { _foreignSession = seen.ToString(); return; }
            Control(0, SessionName, 1);
        }
        catch { }
    }
    private static volatile string _foreignSession = "";   // the identifier of a session of our name that was not recognised as GhostDeck's own: seen and not stopped
    private static volatile string _stopNote = "";         // test log: the last stop by handle that was refused
    private static bool _queryNoted;

    // one ControlTrace call with a fresh properties block: 1 = stop, 0 = query
    private static uint Control(ulong session, string? name, uint code)
    {
        IntPtr props = AllocProps(0);
        try { return ControlTraceW(session, name, props, code); }
        finally { Marshal.FreeHGlobal(props); }
    }

    // asks Windows about the session of our name: the result code and the identifier it carries (the answer overwrites the one asked with)
    private static (uint Rc, Guid Seen) QuerySession()
    {
        IntPtr props = AllocProps(0);
        try
        {
            *(Guid*)((byte*)props + 24) = Guid.Empty;
            uint rc = ControlTraceW(0, SessionName, props, 0);
            return (rc, *(Guid*)((byte*)props + 24));
        }
        finally { Marshal.FreeHGlobal(props); }
    }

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
        try { Dispatch(record, gen); }
        catch (Exception ex)
        {
            if (Interlocked.Increment(ref _callbackErrors) == 1) _firstCallbackError = ex.GetType().Name + ": " + ex.Message;
        }
    }

    // The session number is looked at again inside every lock that changes the books: a callback
    // that passed the check above and then waited for the lock must not write after its session
    // was declared over (the number moves on under that same lock).
    private static void Dispatch(IntPtr record, int gen)
    {
        byte* r = (byte*)record;
        Guid* provider = (Guid*)(r + 24);
        byte version = *(r + 42), opcode = *(r + 45);
        int len = *(ushort*)(r + 86);
        byte* d = *(byte**)(r + 96);
        Interlocked.Increment(ref _events);
        bool disk = *provider == DiskIoGuid, registry = !disk && *provider == RegistryGuid, file = !disk && !registry && *provider == FileIoGuid;
        if (!disk && !registry && !file) return;
        // Only the layouts that were read from real events (Windows 11, build 26300) are decoded:
        // pointers in the data of 8 bytes, DiskIo and FileIo in versions 2 and 3, the registry in
        // version 2. Any other record of these three providers is counted and left alone, never
        // guessed at. A record that says its pointers are 4 bytes (EVENT_HEADER_FLAG_32_BIT_HEADER)
        // has every field after the first pointer elsewhere.
        if ((*(ushort*)(r + 4) & 0x0020) != 0) { Interlocked.Increment(ref _foreign); return; }
        if (Verbose && !registry && (disk ? opcode == 11 : opcode is 0 or 32 or 35 or 36 or 68)) Seen(*provider, opcode, version, d, len, gen);

        if (disk)
        {
            if (opcode != 11) return;   // 11 = write
            if (version is not (2 or 3) || len < 32) { Interlocked.Increment(ref _foreign); return; }
            int number = (int)*(uint*)d;
            long bytes = *(uint*)(d + 8);
            ulong key = *(ulong*)(d + 24);
            Interlocked.Increment(ref _diskEvents);
            lock (_lock)
            {
                if (gen != _gen) return;
                // no file behind the write: nothing to wait for, and writes of two disks must not meet under one key
                if (key == 0) { Credit(Rec("?", number), bytes); return; }
                // a key that points at a file of another disk is a mapping from before the drives changed
                if (_keyRec.TryGetValue(key, out var rec) && rec.Disk != number) { _keyRec.Remove(key); rec = null; }
                if (rec != null) Credit(Live(key, rec), bytes);
                else Wait(key, number, bytes);
            }
            return;
        }
        if (registry)
        {
            OnRegistryEvent(r, d, len, opcode, version, gen);
            return;
        }
        if (version is not (2 or 3)) { if (opcode is 0 or 32 or 35 or 36 or 68) Interlocked.Increment(ref _foreign); return; }

        switch (opcode)
        {
            case 0: case 32: case 35: case 36:   // a file key and its name: Name, FileCreate, FileDelete, FileRundown
            {
                if (len <= 10) return;
                ulong key = *(ulong*)d;
                lock (_lock)
                {
                    if (gen != _gen) return;
                    if (opcode == 32)
                    {
                        // a new file takes this key; bytes waiting under it belonged to a file that went unnamed
                        if (_pending.Remove(key, out var gone)) Settle(gone, Rec("?", gone.Disk));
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
                        var rec = Rec(ReadName(d + 8, len - 8), p!.Disk);
                        _pending.Remove(key);
                        Settle(p, rec);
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
                    if (gen != _gen) return;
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
    // Test builds: which events arrive (provider, opcode, version) with one sample of the data each, for the test log.
    private static void Seen(Guid provider, byte opcode, byte version, byte* d, int len, int gen)
    {
        lock (_lock)
        {
            if (gen != _gen) return;
            var k = (provider, opcode, version);
            if (_seenEvents.TryGetValue(k, out var s)) { _seenEvents[k] = (s.Count + 1, s.Sample); return; }
            int n = Math.Min(len, 48);
            var sb = new StringBuilder(n * 2);
            for (int i = 0; i < n; i++) sb.Append(d[i].ToString("X2"));
            _seenEvents[k] = (1, sb.ToString());
        }
    }

    private static void OnRegistryEvent(byte* r, byte* d, int len, byte opcode, byte version, int gen)
    {
        Interlocked.Increment(ref _regEvents);
        if (Verbose) Seen(RegistryGuid, opcode, version, d, len, gen);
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
                    if (gen != _gen) return;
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
                    if (gen != _gen) return;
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
                    if (gen != _gen) return;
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
    private static string KeyOf(string path, int disk) => disk + "|" + path;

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

    // caller holds _lock: bytes written now
    private static void Credit(FileRec rec, long bytes) => CreditAt(rec, bytes, _dayKey, Interlocked.Read(ref _slot5));

    // caller holds _lock: bytes written on `day`, in the five-minute cell `slot`. They count for the
    // last hour only while that cell is still inside it.
    private static void CreditAt(FileRec rec, long bytes, int day, long slot)
    {
        long now = Interlocked.Read(ref _slot5);
        Advance(rec.Slots, ref rec.SlotAt, now);
        long back = now - slot;
        if (back >= 0 && back < rec.Slots.Length) rec.Slots[rec.Slots.Length - 1 - back] += bytes;
        // A name that arrives late (after midnight, after a restart of the session) finds its day
        // still in the list: a day stays here for thirty days before it moves to the archive.
        rec.Days[day] = (rec.Days.TryGetValue(day, out long v) ? v : 0) + bytes;
    }

    // caller holds _lock: bytes of a write whose file has no name yet
    private static void Wait(ulong key, int disk, long bytes)
    {
        // The same key seen on another disk (the drives changed while the bytes waited): what waited
        // belongs to the first disk and is booked there as written under no name, so the name that
        // arrives later cannot carry it over to the second disk.
        if (_pending.TryGetValue(key, out var other) && other.Disk != disk && other.Bytes > 0)
        {
            _pending.Remove(key);
            Settle(other, Rec("?", other.Disk));
            _keyPid.Remove(key);
        }
        if (!_pending.TryGetValue(key, out var p)) _pending[key] = p = new Pend();
        p.Disk = disk; p.Bytes += bytes; _pendingBytes += bytes;
        int day = _dayKey; long slot = Interlocked.Read(ref _slot5);
        int last = p.Parts.Count - 1;
        if (last >= 0 && p.Parts[last].Day == day && p.Parts[last].Slot == slot) p.Parts[last] = (day, slot, p.Parts[last].Bytes + bytes);
        else p.Parts.Add((day, slot, bytes));
    }

    // caller holds _lock: the bytes that waited go to `rec`, each part where it was written; the caller takes the entry out of _pending
    private static void Settle(Pend p, FileRec rec)
    {
        foreach (var part in p.Parts) CreditAt(rec, part.Bytes, part.Day, part.Slot);
        _pendingBytes -= p.Bytes;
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
        // A day leaves the list only once the archive has it (the marker has passed it). A day whose
        // month cannot be written stays, and the archiver gives it up after sixty days.
        int through = Through(), monthFrom = MonthFrom();
        foreach (var d in _disks) foreach (var k in d.Days.Keys.Where(k => Moved(k, through, monthFrom)).ToList()) d.Days.Remove(k);
        foreach (var f in _files.Values) foreach (var k in f.Days.Keys.Where(k => Moved(k, through, monthFrom)).ToList()) f.Days.Remove(k);
        foreach (var kv in _files.Where(kv => kv.Value.Days.Count == 0).ToList()) { kv.Value.Gone = true; _files.Remove(kv.Key); }
        foreach (var r in _reg.Values) foreach (var k in r.Days.Keys.Where(k => Moved(k, through, monthFrom)).ToList()) r.Days.Remove(k);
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
    /// files. Files = how many are known by name, Top = the largest of them. Programs = the programs
    /// seen writing there, each with its share of ALL the folder's bytes; NoProgram = the share of
    /// the bytes no program is known for (a file's program is learned only once it has written
    /// enough, and a folder's sum of small files carries none).
    /// </summary>
    public sealed record GroupStat(string Key, string Folder, int Kind, long Value, long Hour, int Files,
        IReadOnlyList<(string Program, double Share)> Programs, double NoProgram, IReadOnlyList<FileStat> Top);

    /// <summary>
    /// One disk's writes for a range, taken in one look: its folders, largest first; the sum of
    /// files kept under no folder; and Total, what the disk's own counter says for the same range.
    /// What Total has beyond the folders and that sum was written to no file GhostDeck could name.
    /// </summary>
    public static (IReadOnlyList<GroupStat> Groups, long Small, long Total) View(int disk, int range, int filesPerGroup)
    {
        int today = DayKey(Clock.Today);
        // The list gives what it has of the range's days (with their files); the archive gives the
        // days up to its marker (folders, no single files), whenever the range reaches back that
        // far. That is always so for a year and "everything", and for a shorter range only after
        // the clock was set back. The list holds nothing of a day the archive has, except what
        // was written on such a day after the clock was set back, which is no copy: the two add up.
        int from = RangeFrom(range);
        var all = new List<FileStat>();
        long total = 0;
        int through;
        bool deep;
        lock (_lock)
        {
            through = Through();
            deep = Deep(range, from, through);
            // what the list has of this range
            long Listed(Dictionary<int, long> days) => days.Where(kv => kv.Key >= from).Sum(kv => kv.Value);
            foreach (var f in _files.Values)
            {
                if (f.Disk != disk) continue;
                long hour = HourOf(f), t = f.Days.TryGetValue(today, out long tv) ? tv : 0;
                long value = range == RangeHour ? hour : range == RangeToday ? t : Listed(f.Days);
                all.Add(new FileStat(f.Path, f.Program, f.Disk, f.System, hour, value));
            }
            // the disk's own figure under the same lock, so the two sides of the balance are of one moment
            if (_disks.FirstOrDefault(x => x.Number == disk) is { } dr)
                total = range == RangeHour ? dr.Minutes.Sum() : range == RangeToday ? (dr.Days.TryGetValue(today, out long dt) ? dt : 0) : Listed(dr.Days);
        }
        long small = 0;
        var groups = new Dictionary<string, ViewGroup>(StringComparer.OrdinalIgnoreCase);
        ViewGroup Group(string key) => groups.TryGetValue(key, out var g) ? g : groups[key] = new ViewGroup();
        foreach (var f in all)
        {
            if (f.Value <= 0) continue;
            if (f.Path == SmallPath) { small += f.Value; continue; }
            var g = Group(f.System ? "#sys" : HiveOfFile(f.Path).Length > 0 ? "#reg" : GroupOf(f.Path));
            g.Value += f.Value; g.Hour += f.Hour;
            if (!IsFolderSum(f.Path)) g.Named.Add(f);   // "?" (written under no name) is listed with the file system's files, like one of them
            if (f.Program.Length > 0) g.Programs[f.Program] = (g.Programs.TryGetValue(f.Program, out long pv) ? pv : 0) + f.Value;
        }
        if (deep)
        {
            var arch = ArchiveSum(disk, from, ArchTo(range, today, through));
            small += arch.Small;
            total += arch.Disk;
            foreach (var a in arch.Folders)
            {
                var g = Group(a.Key);
                g.Value += a.Value.Bytes;
                foreach (var p in a.Value.Programs) g.Programs[p.Key] = (g.Programs.TryGetValue(p.Key, out long pv) ? pv : 0) + p.Value;
            }
        }
        var res = new List<GroupStat>(groups.Count);
        foreach (var kv in groups)
        {
            var g = kv.Value;
            if (g.Value <= 0) continue;
            g.Named.Sort((a, b) => b.Value.CompareTo(a.Value));
            // shares of the whole folder, and how much of it has no program: a program seen on a tenth of
            // the bytes must not read as the author of all of them
            double whole = Math.Max(1, g.Value);
            var programs = g.Programs.OrderByDescending(p => p.Value).Take(3).Select(p => (Program: p.Key, Share: Math.Min(1, p.Value / whole))).ToList();
            double noProgram = Math.Clamp(1 - g.Programs.Values.Sum() / whole, 0, 1);
            res.Add(new GroupStat(kv.Key, kv.Key[0] == '#' ? "" : kv.Key, kv.Key == "#sys" ? 1 : kv.Key == "#reg" ? 2 : 0,
                g.Value, g.Hour, g.Named.Count(f => f.Path.Length > 1), programs, noProgram, g.Named.Take(filesPerGroup).ToList()));
        }
        res.Sort((a, b) => b.Value.CompareTo(a.Value));
        return (res, small, total);
    }

    private sealed class ViewGroup
    {
        public long Value, Hour;
        public readonly List<FileStat> Named = new();
        public readonly Dictionary<string, long> Programs = new(StringComparer.OrdinalIgnoreCase);
    }

    // ---------------- the ranges ----------------

    /// <summary>The ranges of the view: the last hour, today, seven days, thirty days (the current list), a year and everything (with the archive).</summary>
    public const int RangeHour = 0, RangeToday = 1, RangeWeek = 2, RangeMonth = 3, RangeYear = 4, RangeAll = 5;

    // Thirty days are kept in detail (files, folders, programs): today and the 29 days before it.
    private static int MonthFrom() => DayKey(Clock.Today.AddDays(-29));

    // the first day of a range (yyyymmdd); the last hour has no day of its own and reads its rings
    private static int RangeFrom(int range) => range switch
    {
        RangeHour or RangeToday => DayKey(Clock.Today),
        RangeWeek => WeekFrom(),
        RangeMonth => MonthFrom(),
        RangeYear => DayKey(Clock.Today.AddDays(-364)),
        _ => 0,
    };

    // Does a range take days from the archive as well: it starts on or before the archive's marker.
    // The last hour never does (it reads its rings).
    private static bool Deep(int range, int from, int through) => range != RangeHour && from <= through;
    // the last archived day a range takes: "today" is one day, every other range runs to the marker
    private static int ArchTo(int range, int today, int through) => range == RangeToday ? Math.Min(today, through) : through;

    /// <summary>What a disk's own counter says was written to it in a range: the figure its list is measured against.</summary>
    public static long Total(int disk, int range)
    {
        long sum = 0;
        int through, from = RangeFrom(range), today = DayKey(Clock.Today);
        lock (_lock)
        {
            var d = _disks.FirstOrDefault(x => x.Number == disk);
            if (d == null) return 0;
            if (range == RangeHour) return d.Minutes.Sum();
            through = Through();
            // what the list has of the range; the days up to the archive's marker are added from the archive
            sum = range == RangeToday ? (d.Days.TryGetValue(today, out long t) ? t : 0) : d.Days.Where(kv => kv.Key >= from).Sum(kv => kv.Value);
        }
        return Deep(range, from, through) ? sum + ArchiveSum(disk, from, ArchTo(range, today, through)).Disk : sum;
    }

    // ---------------- the programs ----------------

    /// <summary>
    /// One program in the list of programs: what it wrote in the range on all disks, in the last
    /// hour, and the folders it wrote to most ("#reg" = the registry's files).
    /// </summary>
    public sealed record ProgramStat(string Program, long Value, long Hour, IReadOnlyList<(int Disk, string Folder, long Value)> Where);

    private sealed class ProgSum
    {
        public long Value, Hour;
        public readonly Dictionary<(int Disk, string Folder), long> Where = new();
    }

    /// <summary>
    /// The programs that wrote most in a range, all disks together, largest first. Unknown = what
    /// was written to files whose program is not known (a file's program is learned only once it
    /// has written enough; a folder's sum of small files carries none). Total = what the disks' own
    /// counters say for the range. The file system's own files are in neither list: they are what
    /// every write drags along, whoever writes. A year and "everything" take the closed days from
    /// the archive, which keeps the three largest programs of a folder.
    /// </summary>
    public static (IReadOnlyList<ProgramStat> Programs, long Unknown, long Total) Programs(int range, int count)
    {
        int today = DayKey(Clock.Today);
        bool deep;
        int from = RangeFrom(range);
        var sums = new Dictionary<string, ProgSum>(StringComparer.OrdinalIgnoreCase);
        void Add(string program, long value, long hour, int disk, string folder)
        {
            if (!sums.TryGetValue(program, out var s)) sums[program] = s = new ProgSum();
            s.Value += value; s.Hour += hour;
            s.Where[(disk, folder)] = (s.Where.TryGetValue((disk, folder), out long v) ? v : 0) + value;
        }
        long unknown = 0, total = 0;
        List<(int Number, string Id)> disks;
        int through;
        lock (_lock)
        {
            through = Through();
            deep = Deep(range, from, through);
            // what the list has of this range; the days up to the archive's marker are added from the archive
            long Listed(Dictionary<int, long> days) => days.Where(kv => kv.Key >= from).Sum(kv => kv.Value);
            disks = _disks.Select(d => (d.Number, d.Id)).ToList();
            foreach (var f in _files.Values)
            {
                if (f.System) continue;
                long hour = HourOf(f), t = f.Days.TryGetValue(today, out long tv) ? tv : 0;
                long value = range == RangeHour ? hour : range == RangeToday ? t : Listed(f.Days);
                if (value <= 0) continue;
                if (f.Program.Length == 0) { unknown += value; continue; }
                Add(f.Program, value, hour, f.Disk, HiveOfFile(f.Path).Length > 0 ? "#reg" : GroupOf(f.Path));
            }
            foreach (var d in _disks)
                total += range == RangeHour ? d.Minutes.Sum() : range == RangeToday ? (d.Days.TryGetValue(today, out long dt) ? dt : 0) : Listed(d.Days);
        }
        if (deep)
        {
            void AddArch(ArchSum arch, int disk)
            {
                total += arch.Disk;
                unknown += arch.Small;
                foreach (var a in arch.Folders)
                {
                    if (a.Key == "#sys") continue;
                    long known = 0;
                    foreach (var p in a.Value.Programs) { Add(p.Key, p.Value, 0, disk, a.Key); known += p.Value; }
                    unknown += Math.Max(0, a.Value.Bytes - known);
                }
            }
            // One look at the archive for every drive: each archived number goes to the one known
            // drive it is, or to "a drive that is not connected", never to both and never to two drives.
            var (known, others) = ArchiveSums(disks, from, ArchTo(range, today, through));
            foreach (var kv in known) AddArch(kv.Value, kv.Key);
            foreach (var (_, sum) in others) AddArch(sum, -1);
        }
        var res = sums.OrderByDescending(s => s.Value.Value).Take(Math.Max(0, count))
            .Select(s => new ProgramStat(s.Key, s.Value.Value, s.Value.Hour,
                s.Value.Where.OrderByDescending(w => w.Value).Take(2).Select(w => (w.Key.Disk, w.Key.Folder, w.Value)).ToList()))
            .ToList();
        // "unknown" is only what no program is known for; what the programs beyond the list wrote belongs to neither figure
        return (res, unknown, total);
    }

    // ---------------- the alert ----------------

    /// <summary>
    /// A large write to one disk: Subject = the program, or (Folder) the folder written to by a
    /// program that is not known; Day = today's limit was passed, else the last hour's; Bytes = what
    /// it wrote to that disk in that time; Disk / Letters = the disk; Path = the file on that disk
    /// written to most in that time ("" = none known by name). Every figure is of one disk and one
    /// window, so the sentence made of them says what happened.
    /// </summary>
    public sealed record WriteAlert(string Subject, bool Folder, bool Day, long Bytes, int Disk, string Letters, string Path)
    {
        /// <summary>
        /// Above 0: the report is about a whole disk, everything written to it today by all programs
        /// together, and this is the limit it passed. Subject and Path are "" then, and Top has the
        /// programs that wrote most to it today (empty while files are not tracked).
        /// </summary>
        public long DiskLimit { get; init; }
        public IReadOnlyList<(string Program, long Bytes)> Top { get; init; } = Array.Empty<(string, long)>();
        /// <summary>Set when the report is about a day that has just ended (its limit was passed after the day's last check): the last minute of that day. null = now.</summary>
        public DateTime? At { get; init; }
    }

    /// <summary>Raised on the worker thread. Once a minute at most for a program or folder, and once a day for the same one; once a day for each disk whose own limit was passed.</summary>
    public static event Action<WriteAlert>? Alert;

    // the alert's settings as one object, swapped whole: a check never sees the new limit with the old list
    private sealed record AlertConfig(bool On, long Hour, long Day, string[] Skip, long WholeDisk);
    private static volatile AlertConfig _alert = new(false, 0, 0, Array.Empty<string>(), 0);
    private static readonly Dictionary<string, long> _alerted = new(StringComparer.OrdinalIgnoreCase);   // "P|program" / "F|folder" / "D|drive" -> the minute it was reported (local ticks / minute, like _minute)

    /// <summary>
    /// Turns the alert on or off and sets its limits (bytes, 0 = no such limit) and the programs and
    /// folders it leaves alone. <paramref name="wholeDiskBytes"/> = the limit for a disk's whole day,
    /// all programs together; it needs no file tracking and knows no exceptions.
    /// </summary>
    public static void SetAlert(bool on, long hourBytes, long dayBytes, IEnumerable<string> skip, long wholeDiskBytes = 0) =>
        _alert = new AlertConfig(on, Math.Max(0, hourBytes), Math.Max(0, dayBytes), skip.Select(s => s.Trim()).Where(s => s.Length > 0).ToArray(), Math.Max(0, wholeDiskBytes));

    /// <summary>
    /// Is this program or folder on the list the alert leaves alone. A program is matched by its
    /// name, with or without ".exe"; a folder by its path, and a folder on the list covers the
    /// folders under it.
    /// </summary>
    public static bool AlertSkipped(IEnumerable<string> skip, string subject, bool folder)
    {
        static string NoExe(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;
        foreach (var raw in skip)
        {
            string s = raw.Trim().Trim('"');
            if (s.Length == 0) continue;
            bool isPath = s.Contains('\\') || s.Contains(':');
            if (folder)
            {
                if (!isPath) continue;
                string f = s.TrimEnd('\\');
                if (subject.Equals(f, StringComparison.OrdinalIgnoreCase) || subject.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (!isPath && NoExe(subject).Equals(NoExe(s), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // one program (or folder) on one disk: the two windows are kept apart, each with its own largest file
    private sealed class AlertSum
    {
        public string Subject = ""; public int Disk;
        public long Hour, Day, TopHourBytes, TopDayBytes;
        public string TopHour = "", TopDay = "";
    }

    // The worker, once a minute while files are tracked: what every program wrote to each disk in
    // the last hour and today (a file with no known program counts for its folder), against the two
    // limits. A limit is about one program on one disk, like the levels of the view, so the report
    // can name a disk and be right. The one furthest above its limit is reported, and that program
    // or folder not again today, on any disk; the next one follows a minute later. Left out: the
    // file system's own files and the small files kept under no folder. A file that was reported
    // with its folder counts for its program, once that is known, only with what it wrote after
    // that report: the same bytes are not news twice, and what a program writes later still is.
    private static void CheckAlert()
    {
        var cfg = _alert;
        long hourLimit = cfg.Hour, dayLimit = cfg.Day;
        if (!cfg.On || (hourLimit <= 0 && dayLimit <= 0)) return;
        WriteAlert? hit = null;
        lock (_lock)
        {
            int today = _dayKey;
            long nowMin = Interlocked.Read(ref _minute);
            // A report is remembered with its minute. It counts for the day it was made in ("once a
            // day"), and for sixty minutes whatever the day: the last hour runs across midnight, and
            // what was reported at 23:50 is still in it at 00:10. Older entries are let go.
            static int DayOfMinute(long minute) => DayKey(new DateTime(minute * TimeSpan.TicksPerMinute));
            foreach (var k in _alerted.Where(kv => DayOfMinute(kv.Value) != today && nowMin - kv.Value >= 60).Select(kv => kv.Key).ToList()) _alerted.Remove(k);
            bool ReportedToday(string key) => _alerted.TryGetValue(key, out long at) && DayOfMinute(at) == today;
            bool ReportedThisHour(string key) => _alerted.TryGetValue(key, out long at) && nowMin - at < 60;
            static string FolderKey(FileRec f) => "F|" + GroupOf(f.Path).TrimEnd('\\');
            // one sum per disk and subject; a program's name is the same program however it is spelled, like in the list of reports and the exceptions
            var sums = new Dictionary<string, AlertSum>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in _files.Values)
            {
                if (f.System || f.Disk < 0 || f.Path == SmallPath) continue;
                long hour = HourOf(f), day = f.Days.TryGetValue(today, out long dv) ? dv : 0;
                if (f.Program.Length > 0 && f.ToldMin > 0)
                {
                    // Reported with its folder before its program was known. Today's figure loses what
                    // that report was about (the whole day by then, or only the last hour's part).
                    // The last hour loses the part of it that report was about, for as long as
                    // those bytes can still be inside it, and never counts less than what was
                    // written since the report. A report of the day made just after midnight was
                    // about today's bytes only: what was written before midnight is still in the
                    // hour and was never news, so it stays in the hour's figure.
                    if (f.ToldDay == today) day = Math.Max(0, day - f.ToldBytes);
                    if (nowMin - f.ToldMin < 60)
                    {
                        long since = Math.Max(0, f.Days.Where(kv => kv.Key >= f.ToldDay).Sum(kv => kv.Value) - f.ToldAt);
                        hour = Math.Min(hour, Math.Max(since, hour - f.ToldHour));
                    }
                }
                if (hour <= 0 && day <= 0) continue;
                string subject = f.Program.Length > 0 ? "P|" + f.Program : FolderKey(f);
                string key = f.Disk + "|" + subject;
                if (!sums.TryGetValue(key, out var s)) sums[key] = s = new AlertSum { Subject = subject, Disk = f.Disk };
                s.Hour += hour; s.Day += day;
                if (IsFolderSum(f.Path)) continue;
                if (hour > s.TopHourBytes) { s.TopHourBytes = hour; s.TopHour = f.Path; }
                if (day > s.TopDayBytes) { s.TopDayBytes = day; s.TopDay = f.Path; }
            }
            AlertSum? best = null; double bestOver = 0; bool bestDay = false;
            foreach (var s in sums.Values)
            {
                if (ReportedToday(s.Subject)) continue;
                // reported less than an hour ago, on the day before: its last hour is still that news; only today's own figure can be new
                bool lastHourTold = ReportedThisHour(s.Subject);
                double overHour = hourLimit > 0 && !lastHourTold ? s.Hour / (double)hourLimit : 0, overDay = dayLimit > 0 ? s.Day / (double)dayLimit : 0;
                double over = Math.Max(overHour, overDay);
                if (over < 1 || over <= bestOver) continue;
                if (AlertSkipped(cfg.Skip, s.Subject[2..], s.Subject[0] == 'F')) continue;
                best = s; bestOver = over; bestDay = overHour < 1;   // the hour's limit is the more urgent news when both are passed
            }
            if (best != null)
            {
                _alerted[best.Subject] = nowMin;
                if (best.Subject[0] == 'F')
                    // the files this report was made of: what each has written by now is told
                    foreach (var f in _files.Values)
                        if (f.Disk == best.Disk && f.Program.Length == 0 && !f.System && f.Path != SmallPath && FolderKey(f).Equals(best.Subject, StringComparison.OrdinalIgnoreCase))
                        {
                            f.ToldMin = nowMin; f.ToldDay = today;
                            f.ToldAt = f.Days.TryGetValue(today, out long sofar) ? sofar : 0;
                            long inHour = HourOf(f);
                            f.ToldBytes = bestDay ? f.ToldAt : Math.Min(f.ToldAt, inHour);   // a report of the last hour said nothing about what was written earlier today
                            f.ToldHour = bestDay ? Math.Min(f.ToldAt, inHour) : inHour;      // a report of the day said nothing about what was written before midnight
                        }
                string letters = _disks.FirstOrDefault(d => d.Number == best.Disk)?.Letters ?? "";
                hit = new WriteAlert(best.Subject[2..], best.Subject[0] == 'F', bestDay, bestDay ? best.Day : best.Hour, best.Disk, letters, bestDay ? best.TopDay : best.TopHour);
            }
        }
        if (hit == null) return;
        Note($"alert: {(hit.Folder ? "folder" : "program")} {hit.Subject}, {(hit.Day ? "today" : "last hour")} {hit.Bytes / 1048576} MB, disk {hit.Disk}");
        // "reported" goes into the history file at once, not with the next ten-minute save: an app that ends badly must not report the same thing again today
        try { Save(); } catch { }
        try { Alert?.Invoke(hit); } catch { }
    }

    // The worker, once a minute whether files are tracked or not: each connected disk's own day (its
    // counter, from midnight) against the limit for a whole disk. It catches what the limits for one
    // program cannot: ten programs that each write a little. A disk is reported once a day, by its
    // identity, so a drive that comes back under another number is not reported twice. An identity
    // without a serial number fits every drive of that model and size (two equal USB sticks), so
    // there the number is part of it, by the same rule the history is matched with (Reconcile).
    // ended: the day that is over, asked for once when the date changes; a disk reported on that day
    // stays told, and one reported only now is remembered under that day, so the new day has a
    // report of its own. 0 = today.
    private static void CheckDiskLimit(int ended = 0)
    {
        var cfg = _alert;
        if (!cfg.On || cfg.WholeDisk <= 0) return;
        var hits = new List<WriteAlert>();
        lock (_lock)
        {
            int today = ended > 0 ? ended : _dayKey;
            DateTime? at = ended > 0 ? new DateTime(ended / 10000, ended / 100 % 100, ended % 100, 23, 59, 0) : null;
            long nowMin = at is { } then ? then.Ticks / TimeSpan.TicksPerMinute : Interlocked.Read(ref _minute);
            foreach (var k in _alerted.Where(kv => kv.Key.StartsWith("D|", StringComparison.Ordinal) && DayKey(new DateTime(kv.Value * TimeSpan.TicksPerMinute)) != today).Select(kv => kv.Key).ToList()) _alerted.Remove(k);
            foreach (var d in _disks)
            {
                if (d.Number >= DetachedFrom || !d.Days.TryGetValue(today, out long bytes) || bytes < cfg.WholeDisk) continue;
                if (!_alerted.TryAdd("D|" + (StrongId(d.Id) ? d.Id : d.Number + "|" + d.Id), nowMin)) continue;
                var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                if (_mode != Mode.Off)
                    foreach (var f in _files.Values)
                        if (f.Disk == d.Number && !f.System && f.Program.Length > 0 && f.Days.TryGetValue(today, out long v) && v > 0)
                            sums[f.Program] = (sums.TryGetValue(f.Program, out long had) ? had : 0) + v;
                hits.Add(new WriteAlert("", false, true, bytes, d.Number, d.Letters, "")
                {
                    DiskLimit = cfg.WholeDisk, At = at,
                    Top = sums.OrderByDescending(kv => kv.Value).Take(3).Select(kv => (kv.Key, kv.Value)).ToList(),
                });
            }
        }
        if (hits.Count == 0) return;
        foreach (var h in hits) Note($"alert: whole disk {h.Disk}, {(ended > 0 ? "the day that ended" : "today")} {h.Bytes / 1048576} MB, limit {h.DiskLimit / 1048576} MB");
        try { Save(); } catch { }
        foreach (var h in hits)
            try { Alert?.Invoke(h); } catch { }
    }

    // ---------------- what the pages read ----------------

    public static IReadOnlyList<DiskStat> Disks()
    {
        int today = DayKey(Clock.Today), weekFrom = WeekFrom();
        lock (_lock)
            return _disks.Where(d => d.Number < DetachedFrom).Select(d => new DiskStat(d.Number, d.Model, d.SizeGb, d.Letters, d.NowBps,
                d.Minutes.Sum(),
                d.Days.TryGetValue(today, out long t) ? t : 0,
                d.Days.Where(kv => kv.Key >= weekFrom).Sum(kv => kv.Value),
                d.LifetimeTb, d.Wear, (long[])d.Minutes.Clone(), LifePerDay(d), d.BaseTicks > 0 ? new DateTime(d.BaseTicks) : default)).ToList();
    }

    // caller holds _lock. The drive's own average per day; needs three days between its first reading and now.
    private static double LifePerDay(DiskRec d)
    {
        if (d.BaseTicks <= 0 || d.LifeBytes <= d.BaseBytes) return 0;
        double days = (Clock.Now - new DateTime(d.BaseTicks)).TotalDays;
        return days >= LifeMinDays ? (d.LifeBytes - d.BaseBytes) / days : 0;
    }
    private const double LifeMinDays = 3;

    /// <summary>
    /// What a day's writes to one disk are measured against in the view: up to the first is
    /// ordinary use, above the second is a lot by any measure. Levels of "how much", not a verdict
    /// on the drive's health: that is the drive's own wear figure.
    /// </summary>
    public const long DayTypicalBytes = 30_000_000_000, DayHighBytes = 100_000_000_000;

    /// <summary>Bytes per calendar day for one disk, oldest first, today last (thirty days are kept by day).</summary>
    /// <remarks>
    /// <paramref name="back"/> moves the window into the past: the days end that many days before
    /// today. The days after the archive's marker come from the current list (the last thirty
    /// always do), the days up to it from the archive.
    /// </remarks>
    public static long[] Daily(int disk, int days, int back = 0)
    {
        var last = Clock.Today.AddDays(-Math.Max(0, back));
        var first = last.AddDays(-(days - 1));
        var res = new long[days];
        string id = "";
        int through;
        lock (_lock)
        {
            through = Through();
            foreach (var d in _disks)
            {
                if (d.Number != disk) continue;
                id = d.Id;
                for (int i = 0; i < days; i++)
                {
                    int key = DayKey(first.AddDays(i));
                    if (d.Days.TryGetValue(key, out long v)) res[i] = v;
                }
            }
        }
        if (DayKey(first) <= through)
            lock (_archLock)
                try
                {
                    foreach (var (day, num, data) in ArchivedDays(disk, id, DayKey(first), Math.Min(through, DayKey(last)), out _))
                    {
                        int i = (new DateTime(day / 10000, day / 100 % 100, day % 100) - first).Days;
                        if (i >= 0 && i < days && data.Disks.TryGetValue(num, out long v)) res[i] += v;   // added: the list has of such a day only what was written after the clock was set back
                    }
                }
                catch { }
        return res;
    }

    /// <summary>The first day anything was counted, in the current list or the archive (yyyymmdd; 0 = nothing yet).</summary>
    public static int FirstDay(int disk = -1)
    {
        int first = 0, through;
        string id = "";
        lock (_lock)
        {
            through = Through();
            foreach (var d in _disks)
            {
                if (disk >= 0 && d.Number != disk) continue;
                if (disk >= 0) id = d.Id;
                foreach (var kv in d.Days)
                    if (kv.Value > 0 && (first == 0 || kv.Key < first)) first = kv.Key;
            }
        }
        // the archive, oldest day first; a month that cannot be read is passed over, the next one is asked
        lock (_archLock)
            try
            {
                foreach (var (day, data) in ArchiveDaysIn(0, through, out _))
                {
                    if (first != 0 && day >= first) break;
                    if (disk >= 0 && !(NumberOn(data, disk, id) is { } num && data.Disks.TryGetValue(num, out long v) && v > 0)) continue;
                    first = day;
                    break;
                }
            }
            catch { }
        return first;
    }

    /// <summary>Bytes per hour for the last <paramref name="hours"/> hours, oldest first, all disks or one.</summary>
    public static long[] Hourly(int hours, int disk = -1) => HourlyOf(hours, disk < 0 ? null : new[] { disk }).Hours;

    /// <summary>
    /// The clock hours and the last sixty minutes of the same drives, taken in one look: Hours =
    /// bytes per clock hour for the last <paramref name="hours"/> hours, oldest first (the last one
    /// is the hour that is running, At = when the look was taken), LastHour = the sixty minutes up
    /// to now. <paramref name="disks"/> = the drive numbers to add up, null = every drive the engine
    /// knows, also one that is not connected now.
    /// </summary>
    public static (long[] Hours, long LastHour, DateTime At) HourlyOf(int hours, IReadOnlyCollection<int>? disks)
    {
        var now = Clock.Now;
        var res = new long[hours];
        long last = 0;
        lock (_lock)
            foreach (var d in _disks)
            {
                if (disks != null && !disks.Contains(d.Number)) continue;
                last += d.Minutes.Sum();
                for (int i = 0; i < hours; i++)
                    if (d.Hours.TryGetValue(HourKey(now.AddHours(-(hours - 1 - i))), out long v)) res[i] += v;
            }
        return (res, last, now);
    }

    /// <summary>
    /// What an average day looks like: for each clock hour (0-23) the bytes written in it on
    /// average, the drives that are connected now taken together. Days = how many days the figures
    /// come from: seven, or fewer while the history is younger; 0 = nothing counted yet. The hour
    /// that is running is left out (it is not over), an hour in which nothing was written counts
    /// as zero, also when the computer was off.
    /// </summary>
    public static (double[] Average, int Days) HourOfDay()
    {
        var hour = Clock.Today.AddHours(Clock.Now.Hour);
        var sum = new long[24];
        var seen = new int[24];
        lock (_lock)
        {
            // hours are kept from the first of the last seven days; a younger history starts at its first hour
            int week = WeekFrom();
            long first = long.MaxValue;
            bool older = false;
            var live = _disks.Where(d => d.Number < DetachedFrom).ToList();
            foreach (var d in live)
            {
                older |= d.Days.Any(kv => kv.Key < week && kv.Value > 0);
                foreach (var kv in d.Hours) if (kv.Value > 0 && kv.Key < first) first = kv.Key;
            }
            var from = Clock.Today.AddDays(-6);
            // no day before this week holds anything: the history is younger than a week and the
            // average starts at its first hour (the archive marker says nothing about that, it can
            // stand thirty days back before anything was archived)
            if (!older)
            {
                if (first == long.MaxValue) return (new double[24], 0);
                var start = new DateTime((int)(first / 1000000), (int)(first / 10000 % 100), (int)(first / 100 % 100)).AddHours(first % 100);
                if (start > from) from = start;
            }
            for (var t = from; t < hour; t = t.AddHours(1))
            {
                long key = HourKey(t);
                seen[t.Hour]++;
                foreach (var d in live) if (d.Hours.TryGetValue(key, out long v)) sum[t.Hour] += v;
            }
            return (sum.Select((v, h) => seen[h] > 0 ? v / (double)seen[h] : 0).ToArray(), from >= hour ? 0 : (Clock.Today - from.Date).Days + 1);
        }
    }

    /// <summary>
    /// One disk's last seven days hour by hour: [day, clock hour], the oldest day first, today last.
    /// 0 = nothing was counted in that hour (nothing written, or GhostDeck was not running),
    /// -1 = an hour of today that has not begun.
    /// </summary>
    public static long[,] WeekHours(int disk)
    {
        var res = new long[7, 24];
        var now = Clock.Now;
        lock (_lock)
        {
            var rec = _disks.FirstOrDefault(d => d.Number == disk);
            for (int day = 0; day < 7; day++)
                for (int h = 0; h < 24; h++)
                {
                    var t = now.Date.AddDays(day - 6).AddHours(h);
                    res[day, h] = t > now ? -1 : rec != null && rec.Hours.TryGetValue(HourKey(t), out long v) ? v : 0;
                }
        }
        return res;
    }

    /// <summary>The Monday of the last calendar week that is over.</summary>
    public static DateTime LastWeek()
    {
        var today = Clock.Today;
        return today.AddDays(-(((int)today.DayOfWeek + 6) % 7) - 7);
    }

    /// <summary>One disk in the summary of a week: Days = Monday to Sunday, Before = the week before it, -1 = this disk's history does not reach back that far.</summary>
    public sealed record WeekDisk(int Number, string Letters, string Model, long Bytes, long Before, long[] Days);

    /// <summary>
    /// A whole calendar week, Monday to Sunday: what was written to each connected disk, and the
    /// programs that wrote most to all of them together (none while no file was tracked). A disk
    /// with nothing written that week is left out; the others come by letter, like the cards in
    /// Status → Disks.
    /// </summary>
    public static (IReadOnlyList<WeekDisk> Disks, IReadOnlyList<(string Program, long Bytes)> Programs) Week(DateTime monday, int programs)
    {
        monday = monday.Date;
        int back = (Clock.Today - monday.AddDays(6)).Days, from = DayKey(monday), to = DayKey(monday.AddDays(6)), earlier = DayKey(monday.AddDays(-7));
        List<(int Number, string Letters, string Model)> disks;
        var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            disks = _disks.Where(d => d.Number < DetachedFrom).OrderBy(d => d.Letters.Length == 0).ThenBy(d => d.Letters, StringComparer.Ordinal).ThenBy(d => d.Number).Select(d => (d.Number, d.Letters, d.Model)).ToList();
            foreach (var f in _files.Values)
            {
                if (f.System || f.Program.Length == 0) continue;
                long v = f.Days.Where(kv => kv.Key >= from && kv.Key <= to).Sum(kv => kv.Value);
                if (v > 0) sums[f.Program] = (sums.TryGetValue(f.Program, out long had) ? had : 0) + v;
            }
        }
        var res = new List<WeekDisk>();
        foreach (var (number, letters, model) in disks)
        {
            var days = Daily(number, 7, back);
            if (days.Sum() <= 0) continue;
            int first = FirstDay(number);
            res.Add(new WeekDisk(number, letters, model, days.Sum(), first > 0 && first <= earlier ? Daily(number, 7, back + 7).Sum() : -1, days));
        }
        return (res, sums.OrderByDescending(kv => kv.Value).Take(Math.Max(0, programs)).Select(kv => (kv.Key, kv.Value)).ToList());
    }

    /// <summary>The day one disk was written to most, in the current list and the archive (Day = yyyymmdd, 0 = nothing yet).</summary>
    public static (int Day, long Bytes) BiggestDay(int disk)
    {
        var days = new Dictionary<int, long>();
        string id = "";
        int through;
        lock (_lock)
        {
            through = Through();
            if (_disks.FirstOrDefault(d => d.Number == disk) is { } rec)
            {
                id = rec.Id;
                foreach (var kv in rec.Days) days[kv.Key] = kv.Value;
            }
        }
        bool complete = true;
        lock (_archLock)
            try
            {
                foreach (var (day, num, data) in ArchivedDays(disk, id, 0, through, out complete))
                    if (data.Disks.TryGetValue(num, out long v)) days[day] = (days.TryGetValue(day, out long had) ? had : 0) + v;   // added, as in Daily
            }
            catch { complete = false; }
        // A month of the archive that could not be read (its file busy right now) may hold the
        // real record: nothing is shown rather than a lower day, and the next refresh tries again.
        if (!complete) return (0, 0);
        (int Day, long Bytes) best = (0, 0);
        foreach (var kv in days)
            if (kv.Value > best.Bytes || (kv.Value == best.Bytes && kv.Value > 0 && kv.Key < best.Day)) best = (kv.Key, kv.Value);
        return best;
    }

    /// <summary>
    /// The files written to most in the last seven days, one by one, on the drives connected now,
    /// largest first. Without the file system's own files (every write drags them along) and
    /// without the sums of files that are not kept by name.
    /// </summary>
    public static IReadOnlyList<FileStat> TopFiles(int count)
    {
        int from = WeekFrom();
        lock (_lock)
        {
            var live = _disks.Where(d => d.Number < DetachedFrom).Select(d => d.Number).ToHashSet();
            return _files.Values
                .Where(f => !f.System && f.Path.Length > 1 && !IsFolderSum(f.Path) && live.Contains(f.Disk))
                .Select(f => (File: f, Value: f.Days.Where(kv => kv.Key >= from).Sum(kv => kv.Value)))
                .Where(x => x.Value > 0)
                .OrderByDescending(x => x.Value).Take(Math.Max(0, count))
                .Select(x => new FileStat(x.File.Path, x.File.Program, x.File.Disk, x.File.System, HourOf(x.File), x.Value))
                .ToList();
        }
    }

    /// <summary>
    /// The programs of yesterday's list (the <paramref name="count"/> that wrote most, all disks
    /// together) and Least = what it took to be on it: the last one's figure, 0 while the list was
    /// not full. An empty list = yesterday has no programs to compare with.
    /// </summary>
    public static (IReadOnlySet<string> Programs, long Least) YesterdayTop(int count)
    {
        int day = DayKey(Clock.Today.AddDays(-1));
        var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        lock (_lock)
            foreach (var f in _files.Values)
                if (!f.System && f.Program.Length > 0 && f.Days.TryGetValue(day, out long v) && v > 0)
                    sums[f.Program] = (sums.TryGetValue(f.Program, out long had) ? had : 0) + v;
        var top = sums.OrderByDescending(kv => kv.Value).Take(Math.Max(0, count)).ToList();
        return (top.Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase), top.Count == count && count > 0 ? top[^1].Value : 0);
    }

    /// <summary>
    /// Who wrote to one disk in the last seven days, as three parts of what the disk's own counter
    /// says: Programs = files whose program is known; Windows = the file system's own files with
    /// the background copies, the registry's files, and what the system process wrote; Unknown =
    /// the rest, files whose program is not known and what no file accounts for. The three add up
    /// to Total (the counter, or the files when they run a little ahead of it).
    /// </summary>
    public static (long Programs, long Windows, long Unknown, long Total) Who(int disk)
    {
        int from = WeekFrom();
        long programs = 0, windows = 0, unknownFiles = 0, total;
        lock (_lock)
        {
            if (_disks.FirstOrDefault(d => d.Number == disk) is not { } rec) return default;
            total = rec.Days.Where(kv => kv.Key >= from).Sum(kv => kv.Value);
            foreach (var f in _files.Values)
            {
                if (f.Disk != disk) continue;
                bool own = f.System || HiveOfFile(f.Path).Length > 0 || f.Program is "System" or "Registry";
                long v = f.Days.Where(kv => kv.Key >= from).Sum(kv => kv.Value);
                if (own) windows += v;
                else if (f.Program.Length > 0) programs += v;
                else unknownFiles += v;
            }
        }
        // when the files run ahead of the counter, all of them count, those without a program too
        total = Math.Max(total, programs + windows + unknownFiles);
        return (programs, windows, total - programs - windows, total);
    }

    // ---------------- the archive: older days, kept without a time limit ----------------
    // The current file is written whole every ten minutes, so it holds thirty days and no more.
    // A day that leaves the thirty is written once into its month's file
    // ("disk-writes-archive\2026-11.json"): each disk's total and, per disk, its largest folders
    // with the programs behind them. No single files. A year and "everything" in the view read
    // these files for the days up to the marker and the current list for the days after it.

    private sealed class ArchFolder
    {
        public int D { get; set; } public string F { get; set; } = ""; public long B { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, long>? P { get; set; }
    }
    private sealed class ArchDay
    {
        public Dictionary<string, long> Disks { get; set; } = new();      // disk number -> bytes written that day
        public Dictionary<string, string> Ids { get; set; } = new();      // disk number -> what drive that was
        public List<ArchFolder> Folders { get; set; } = new();            // F: a folder, "#sys", "#reg", or "*" (everything smaller and the files without names)
    }
    private sealed class ArchFile
    {
        public int V { get; set; } = 1;
        public Dictionary<string, ArchDay> Days { get; set; } = new();
    }
    private sealed class ArchSum
    {
        public long Disk, Small;
        public readonly Dictionary<string, (long Bytes, Dictionary<string, long> Programs)> Folders = new(StringComparer.OrdinalIgnoreCase);
    }

    private const int ArchiveFolders = 60;   // folders kept per disk and day; the rest of the day is one sum
    private const int ArchiveOwedDays = 60;  // how long the current list keeps a day the archive could not take
    // A day is in one place. The current list has every day after this marker (yyyymmdd; 0 = the
    // archive has nothing yet), the archive every day up to it. A day moves when it is older than
    // the thirty days kept in detail: it is written into its month's file, and only when that
    // worked does the marker pass it and the list let it go. Nothing is written to a day after it
    // has moved, so there are never two copies of a day to keep alike.
    private static int _archivedThrough;
    // One step at a time for everything that has to agree between the list's file and the months'
    // files: a pass of the archiver from its first look to the save of the list with the moved
    // marker, and a "Delete" from the emptying to the last file gone. So a "Delete" never runs
    // between the writing of a month and the save that says the list has let its days go.
    // The order of the locks is this one, then _saveLock, then _lock, never the other way round.
    private static readonly object _archIoLock = new();
    // The marker the list's file on the disk carries (-1 = not known: nothing read or written yet).
    // Caller holds _saveLock to write it.
    private static int _savedMarker = -1;
    // Counts "Delete" of the current history (under _lock). The reading at the start looks at it
    // before the file is opened and again before the file's content goes into the list: a file read
    // before a "Delete" must not bring back what was deleted.
    private static int _clears;
    private static readonly HashSet<string> _archNoted = new(StringComparer.OrdinalIgnoreCase);   // months whose file could not be read: noted once in the test log
    // _archLock is taken after _lock or alone, never the other way round
    private static readonly object _archLock = new();
    private static readonly Dictionary<string, (DateTime Stamp, ArchFile Data)> _archFiles = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(int Disk, int From, int Through), ArchSum> _archSums = new();

    // Caller holds _lock. The last day the archive speaks for: every reader takes the days after it
    // from the current list and the days up to it from the archive, so a day is counted once. It
    // is the marker as it stands, whatever today's date is: a day that has moved stays the
    // archive's when the clock is set back (a time zone, a correction), and is still shown.
    private static int Through() => _archivedThrough;

    // Caller holds _lock. May the list let this day go: the archive has it (the marker has passed
    // it) and it is not one of the thirty days kept in detail by today's clock. The second half
    // matters only with a clock set far back: what is written then is kept, not thrown away.
    private static bool Moved(int day, int through, int monthFrom) => day <= through && day < monthFrom;
    private static string ArchiveDir => _file.Length == 0 ? "" : Path.Combine(Path.GetDirectoryName(_file) ?? "", "disk-writes-archive");

    private static int DayBefore(int day) => DayKey(new DateTime(day / 10000, day / 100 % 100, day % 100).AddDays(-1));

    /// <summary>The tests only (never set by the app): called between the writing of the months' files and the moving of the marker, the moment a late booking has to be caught.</summary>
    internal static Action? ArchiveWritten { get; set; }

    // Caller holds _lock. What the list holds of each day after `after` and before `before`, as one
    // number per day made of everything the archive is written from: each drive's figure with the
    // drive's identity, each file's bytes with its path and its program. A day that was booked on
    // between two looks, or whose file got its program meanwhile, shows as a different number.
    // The numbers are compared within one run only.
    private static Dictionary<int, long> DayMarks(int after, int before)
    {
        var res = new Dictionary<int, long>();
        void Add(int day, int a, int b)
        {
            if (day > after && day < before) res[day] = unchecked((res.TryGetValue(day, out long v) ? v : 0) + (((long)a << 32) | (uint)b));
        }
        foreach (var d in _disks)
            foreach (var kv in d.Days) Add(kv.Key, HashCode.Combine(1, d.Number, d.Id, kv.Value), HashCode.Combine(kv.Value, d.Id, d.Number, 7));
        foreach (var f in _files.Values)
            foreach (var kv in f.Days) Add(kv.Key, HashCode.Combine(2, f.Disk, f.Path, f.Program, kv.Value), HashCode.Combine(kv.Value, f.Program, f.Path, f.Disk, 11));
        return res;
    }

    // Caller holds _lock. The picture of the days after `since` and before `first`, as the archive
    // keeps them: per day, each drive's figure and identity and its folders with their programs.
    private static SortedDictionary<int, ArchDay> Picture(int since, int first)
    {
        var days = new SortedDictionary<int, ArchDay>();
        ArchDay Day(int k) => days.TryGetValue(k, out var a) ? a : days[k] = new ArchDay();
        bool Due(int k) => k > since && k < first;
        var ids = new Dictionary<int, string>();
        foreach (var d in _disks)
        {
            if (d.Id.Length > 0) ids[d.Number] = d.Id;
            foreach (var kv in d.Days)
                if (Due(kv.Key) && kv.Value > 0)
                {
                    var a = Day(kv.Key);
                    a.Disks[d.Number.ToString()] = kv.Value;
                    if (d.Id.Length > 0) a.Ids[d.Number.ToString()] = d.Id;
                }
        }
        var sums = new Dictionary<(int Day, int Disk, string Key), ArchFolder>();
        foreach (var f in _files.Values)
        {
            if (f.Disk < 0) continue;   // a sum of the first test builds: its disk is not known
            string key = f.Path == SmallPath ? "*" : f.System ? "#sys" : HiveOfFile(f.Path).Length > 0 ? "#reg" : GroupOf(f.Path);
            foreach (var kv in f.Days)
            {
                if (!Due(kv.Key) || kv.Value <= 0) continue;
                if (!sums.TryGetValue((kv.Key, f.Disk, key), out var s)) sums[(kv.Key, f.Disk, key)] = s = new ArchFolder { D = f.Disk, F = key };
                s.B += kv.Value;
                if (f.Program.Length > 0) { s.P ??= new(); s.P[f.Program] = (s.P.TryGetValue(f.Program, out long pv) ? pv : 0) + kv.Value; }
            }
        }
        foreach (var g in sums.GroupBy(s => (s.Key.Day, s.Key.Disk)))
        {
            var a = Day(g.Key.Day);
            // the drive's identity goes with every drive the day has anything of, also when the drive's own counter showed nothing that day
            if (ids.TryGetValue(g.Key.Disk, out var driveId)) a.Ids[g.Key.Disk.ToString()] = driveId;
            var ordered = g.Select(s => s.Value).Where(s => s.F != "*").OrderByDescending(s => s.B).ToList();
            long rest = g.Where(s => s.Value.F == "*").Sum(s => s.Value.B) + ordered.Skip(ArchiveFolders).Sum(s => s.B);
            foreach (var s in ordered.Take(ArchiveFolders))
            {
                if (s.P is { Count: > 3 }) s.P = s.P.OrderByDescending(p => p.Value).Take(3).ToDictionary(p => p.Key, p => p.Value);   // three programs, as the list shows them
                a.Folders.Add(s);
            }
            if (rest > 0) a.Folders.Add(new ArchFolder { D = g.Key.Disk, F = "*", B = rest });
        }
        return days;
    }

    // Did the last pass of the archiver save the list itself (the worker does not save it again then).
    private static bool _passSaved;

    // Moves the days that have left the thirty kept in detail into the archive. On the worker: at
    // the start, when the day changes, and with every save (a month that could not be written is
    // tried again then). Returns true when the marker moved.
    //
    // The order of a pass, all of it in one step no "Delete" can run into:
    // 1. the list is saved as it is, and the picture of the days to move is taken in the same look.
    //    So the list's file never says less of a day than the month's file written from that
    //    picture: after an interruption the pass is done again from the list's file and writes the
    //    same day, never an older one over a newer one. A list that cannot be saved moves nothing;
    // 2. the months' files are written;
    // 3. the marker passes the days and the list lets them go;
    // 4. the list is saved again, now without those days.
    private static bool ArchiveOldDays()
    {
        _passSaved = false;
        string dir = ArchiveDir;
        if (dir.Length == 0 || _historyHold.Length > 0) return false;   // a list that was not read from its file moves nothing
        var date = Clock.Today;   // one look at the date for all three days, also a moment before midnight
        int first = DayKey(date.AddDays(-29)), target = DayKey(date.AddDays(-30)), giveUp = DayKey(date.AddDays(-ArchiveOwedDays - 1));
        var days = new SortedDictionary<int, ArchDay>();
        var pictured = new Dictionary<int, long>();
        int since, reached = target, written = 0;
        bool moved = false;
        lock (_archIoLock)
        {
            bool due;
            lock (_lock)
            {
                since = Through();
                if (since >= target) return false;
                bool Due(int k) => k > since && k < first;
                due = _disks.Any(d => d.Days.Keys.Any(Due)) || _files.Values.Any(f => f.Days.Keys.Any(Due));
            }
            if (due)
            {
                // The marker stays where it is until the files are written: every reader goes on
                // taking these days from the list, and takes them from the archive from the moment
                // the marker passes them.
                try
                {
                    lock (_saveLock)
                        if (!SaveNow(picture: () => { days = Picture(since, first); pictured = DayMarks(since, first); }, spareNow: true)) return false;
                    _passSaved = true;
                }
                catch (Exception ex)
                {
                    Note("archive: put off, the list could not be saved first: " + ex.GetType().Name);
                    return false;
                }
            }
            // Month by month, oldest first. A month whose file is there but cannot be read (in use,
            // damaged, written by a newer version) is left exactly as it is, and the pass ends there:
            // its days and the days after them stay in the list and are tried again with the next save.
            // Only a month that is not there yet starts from an empty file.
            foreach (var month in days.GroupBy(d => d.Key / 100))
            {
                string path = Path.Combine(dir, $"{month.Key / 100:0000}-{month.Key % 100:00}.json");
                bool ok = false;
                try
                {
                    Directory.CreateDirectory(dir);
                    var (state, file) = ReadArchive(path);
                    if (state == ArchRead.Failed)
                    {
                        if (_archNoted.Add(path)) Note("archive: " + Path.GetFileName(path) + " is there but cannot be read; it is left as it is and its days stay in the list");
                    }
                    else
                    {
                        file ??= new ArchFile();
                        foreach (var d in month)
                        {
                            if (file.Days.TryGetValue(d.Key.ToString(), out var old)) KeepOthers(old, d.Value);
                            if (d.Value.Disks.Count > 0 || d.Value.Folders.Count > 0) file.Days[d.Key.ToString()] = d.Value;
                        }
                        WriteWhole(path, JsonSerializer.Serialize(file));
                        _archNoted.Remove(path);
                        written += month.Count();
                        ok = true;
                    }
                }
                catch (Exception ex) { Note("archive: " + Path.GetFileName(path) + " not written: " + ex.GetType().Name); }
                if (ok) continue;
                reached = Math.Max(since, DayBefore(month.Min(d => d.Key)));
                break;
            }
            if (reached < giveUp)
            {
                // sixty days of trying: the list must not grow without end, the days are let go
                Note($"archive: the days up to {giveUp} could not be written for {ArchiveOwedDays} days and are given up");
                reached = giveUp;
            }
            // The marker moves with the write: from here on these days are the archive's, and the
            // list lets them go in the same step. A day the list holds something else of than the
            // picture did (bytes were booked on it, or a file of it got its program, while the
            // files were written) does not move: the marker stops before it, and the next pass
            // writes it again as it is then.
            try { ArchiveWritten?.Invoke(); } catch { }
            lock (_lock)
            {
                var now = DayMarks(since, first);
                foreach (int day in pictured.Keys.Union(now.Keys).Where(k => k <= reached).OrderBy(k => k))
                    if ((pictured.TryGetValue(day, out long a) ? a : 0) != (now.TryGetValue(day, out long b) ? b : 0))
                    {
                        reached = Math.Max(since, DayBefore(day));
                        Note($"archive: day {day} changed while it was written; it stays in the list for the next pass");
                        break;
                    }
                if (reached > _archivedThrough) { _archivedThrough = reached; moved = true; Prune(); }
            }
            // The list without the moved days goes to the disk before this step ends. If that save
            // fails, the list's file still has the days and the old marker: the next save puts it
            // right, a start from it does the pass again with the same days, and a "Delete" of a
            // month saves the list first (see Clear).
            if (moved)
                try { lock (_saveLock) SaveNow(); _passSaved = true; }
                catch (Exception ex) { _passSaved = false; Note("archive: the list was not saved after the move: " + ex.GetType().Name); }
        }
        lock (_archLock) { _archFiles.Clear(); _archSums.Clear(); }
        if (written > 0 || moved) Note($"archive: {written} day(s) written, the archive has every day through {reached}" + (reached < target ? ", later days wait in the list" : ""));
        return moved;
    }

    // A day that is in its month's file already (the write was not followed by a save of the list,
    // or the file is of an earlier build that copied a day the next morning) is replaced drive by
    // drive. What the picture has of a drive takes the place of what stood there for that drive:
    // under the same number, or, for a drive with a serial number, under whatever number it had.
    // A drive the picture has nothing of keeps what was stored, and when its number is another
    // drive's in the picture it keeps it under a number of its own.
    private static void KeepOthers(ArchDay old, ArchDay now)
    {
        var nums = new HashSet<string>(now.Disks.Keys.Concat(now.Folders.Select(f => f.D.ToString())));
        var strong = new HashSet<string>(now.Ids.Values.Where(StrongId));
        var oldNums = old.Disks.Keys.Concat(old.Folders.Select(f => f.D.ToString())).Concat(old.Ids.Keys).Distinct().ToList();
        int spare = DetachedFrom;
        // what a day holds under one number, to the byte: the drive's figure and every folder with its bytes
        static string Held(ArchDay day, string num) =>
            (day.Disks.TryGetValue(num, out long b) ? b : -1) + "|" + string.Join("|", day.Folders.Where(f => f.D.ToString() == num).Select(f => f.F + ":" + f.B).OrderBy(s => s, StringComparer.Ordinal));
        foreach (string num in oldNums)
        {
            string oid = old.Ids.TryGetValue(num, out var o) ? o ?? "" : "", nid = now.Ids.TryGetValue(num, out var n) ? n ?? "" : "";
            // The same drive under the same number: both say the same of themselves, or the stored
            // day says nothing (written before identities were kept: the number decides, as it did
            // then). A stored drive that named itself is not replaced by one that says nothing,
            // unless that one holds the very same figures: then it is the same day of the same
            // drive written once more (the drive did not describe itself this time), and it keeps
            // the name it had.
            bool again = nums.Contains(num) && oid.Length > 0 && nid.Length == 0 && Held(old, num) == Held(now, num);
            if (again) now.Ids[num] = oid;
            bool same = again || (nums.Contains(num) && (oid.Length == 0 || oid == nid));
            if (same || (StrongId(oid) && strong.Contains(oid))) continue;   // the picture speaks for this drive
            string to = num;
            if (nums.Contains(num) || !int.TryParse(num, out _))
            {
                while (nums.Contains(spare.ToString()) || oldNums.Contains(spare.ToString())) spare++;
                to = spare.ToString();
                nums.Add(to);
            }
            if (old.Disks.TryGetValue(num, out long bytes)) now.Disks[to] = bytes;
            if (oid.Length > 0) now.Ids[to] = oid;
            int toNumber = int.Parse(to);
            foreach (var f in old.Folders.Where(f => f.D.ToString() == num)) { f.D = toNumber; now.Folders.Add(f); }
        }
    }

    // A whole file, written beside its place and moved into it, with the bytes on the disk before
    // the move: after a power cut the file is the old one or the new one, never half of one.
    private static void WriteWhole(string path, string text)
    {
        string tmp = path + ".tmp";
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true);
        }
        File.Move(tmp, path, true);
    }

    private enum ArchRead { Missing, Ok, Failed }

    // A month's file: not there, read, or there but not readable (in use, damaged, another version).
    // The three are told apart because only "not there" may be answered with a new file.
    private static (ArchRead State, ArchFile? File) ReadArchive(string path)
    {
        // "not there" is what the opening itself says: a check beforehand answers "no" also for a
        // file that is there and could not be looked at
        try
        {
            var f = JsonSerializer.Deserialize<ArchFile>(File.ReadAllText(path));
            return f is { V: 1 } ? (ArchRead.Ok, f) : (ArchRead.Failed, null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return (ArchRead.Missing, null); }
        catch { return (ArchRead.Failed, null); }
    }

    // Caller holds _archLock. The archived days from `from` through `through` (the archive's
    // marker: a month's file may hold later days, written by an earlier build or by a pass whose
    // save did not follow; the list speaks for those). `complete` = every month's file in the range
    // was read; a file that is there but could not be read (in use, damaged) makes the answer
    // partial, and the caller must not keep it as the truth.
    private static List<(int Day, ArchDay Data)> ArchiveDaysIn(int from, int through, out bool complete)
    {
        complete = true;
        var res = new List<(int, ArchDay)>();
        string dir = ArchiveDir;
        if (dir.Length == 0 || !Directory.Exists(dir)) return res;
        foreach (string path in Directory.GetFiles(dir, "????-??.json"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(path).Replace("-", ""), out int month) || month < from / 100 || month > through / 100) continue;
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (!_archFiles.TryGetValue(path, out var cached) || cached.Stamp != stamp)
            {
                var (state, read) = ReadArchive(path);
                if (state != ArchRead.Ok || read == null) { if (state == ArchRead.Failed) complete = false; continue; }
                _archFiles[path] = cached = (stamp, read);
            }
            foreach (var kv in cached.Data.Days)
                if (int.TryParse(kv.Key, out int day) && day >= from && day <= through) res.Add((day, kv.Value));
        }
        res.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return res;
    }

    // The number a drive had on an archived day, null = the day has nothing that is surely this
    // drive's. A number of the day is given to one drive at most:
    // - a drive with a serial number is found by its identity, under whatever number it had; on
    //   its number alone only in a day written before identities were kept;
    // - a drive without a serial number says only "this model, this size", and two such drives
    //   say the same: it is found under its own number, and only when the day does not name
    //   another drive there. Under another number it is not looked for;
    // - a drive that tells nothing about itself takes its own number when the day names no drive there.
    private static string? NumberOn(ArchDay day, int disk, string id)
    {
        string own = disk.ToString();
        bool named = day.Ids.TryGetValue(own, out var there) && !string.IsNullOrEmpty(there);
        if (id.Length == 0) return named ? null : own;
        if (!StrongId(id)) return !named || there == id ? own : null;
        foreach (var i in day.Ids) if (i.Value == id) return i.Key;
        return !named && day.Ids.Count == 0 ? own : null;
    }

    // Caller holds _archLock. Which number of an archived day each known drive had: every number
    // goes to one drive at most, so two drives never count the same figures.
    private static Dictionary<int, string> Claims(ArchDay day, IReadOnlyList<(int Number, string Id)> known)
    {
        var res = new Dictionary<int, string>();
        var taken = new HashSet<string>();
        foreach (var (number, id) in known)
            if (NumberOn(day, number, id) is { } num && taken.Add(num)) res[number] = num;
        return res;
    }

    // Caller holds _archLock. One drive's archived days, each with the number the drive had that day.
    private static List<(int Day, string Num, ArchDay Data)> ArchivedDays(int disk, string id, int from, int through, out bool complete)
    {
        var res = new List<(int, string, ArchDay)>();
        foreach (var (day, data) in ArchiveDaysIn(from, through, out complete))
            if (NumberOn(data, disk, id) is { } num) res.Add((day, num, data));
        return res;
    }

    // caller holds _archLock: one drive's part of a day added to a sum
    private static void AddDay(ArchSum sum, ArchDay data, string num)
    {
        if (data.Disks.TryGetValue(num, out long bytes)) sum.Disk += bytes;
        foreach (var f in data.Folders)
        {
            if (f.D.ToString() != num) continue;
            if (f.F == "*") { sum.Small += f.B; continue; }
            if (!sum.Folders.TryGetValue(f.F, out var cur)) cur = (0, new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
            if (f.P != null) foreach (var p in f.P) cur.Programs[p.Key] = (cur.Programs.TryGetValue(p.Key, out long pv) ? pv : 0) + p.Value;
            sum.Folders[f.F] = (cur.Bytes + f.B, cur.Programs);
        }
    }

    // One disk's archived days summed, from `from` through the archive's marker; kept until the
    // archive or the drives' numbers change (the marker is part of the key). A sum made while a
    // month's file could not be read is given, but not kept: the next question reads again.
    private static ArchSum ArchiveSum(int disk, int from, int through)
    {
        string id;
        lock (_lock) id = _disks.FirstOrDefault(d => d.Number == disk)?.Id ?? "";
        lock (_archLock)
        {
            if (_archSums.TryGetValue((disk, from, through), out var hit)) return hit;
            var sum = new ArchSum();
            bool complete = false;
            try
            {
                foreach (var (_, num, data) in ArchivedDays(disk, id, from, through, out complete)) AddDay(sum, data, num);
            }
            catch { complete = false; }
            if (complete) _archSums[(disk, from, through)] = sum;
            return sum;
        }
    }

    /// <summary>
    /// The archive in one look, for all drives: Known = each known drive's sum (by its number
    /// now), Others = what the archive holds of drives that are not known now (unplugged long
    /// enough for their last days to leave the current list), per drive: what tells it apart (its
    /// identity, or "disk N" where the day kept none) and its sum. The programs count both, so
    /// "everything" is everything that was counted, not only what is plugged in today, and every
    /// archived figure is counted once.
    /// </summary>
    private static (Dictionary<int, ArchSum> Known, List<(string Label, ArchSum Sum)> Others) ArchiveSums(IReadOnlyList<(int Number, string Id)> known, int from, int through)
    {
        var mine = new Dictionary<int, ArchSum>();
        var others = new Dictionary<string, ArchSum>(StringComparer.Ordinal);
        lock (_archLock)
            try
            {
                foreach (var (_, data) in ArchiveDaysIn(from, through, out _))
                {
                    var claims = Claims(data, known);
                    var claimed = new HashSet<string>(claims.Values);
                    foreach (var c in claims)
                    {
                        if (!mine.TryGetValue(c.Key, out var own)) mine[c.Key] = own = new ArchSum();
                        AddDay(own, data, c.Value);
                    }
                    foreach (string num in data.Disks.Keys.Concat(data.Folders.Select(f => f.D.ToString())).Distinct().ToList())
                    {
                        if (claimed.Contains(num)) continue;
                        string label = data.Ids.TryGetValue(num, out var did) && !string.IsNullOrEmpty(did) ? did : "disk " + num;
                        if (!others.TryGetValue(label, out var sum)) others[label] = sum = new ArchSum();
                        AddDay(sum, data, num);
                    }
                }
            }
            catch { }
        return (mine, others.Select(kv => (kv.Key, kv.Value)).ToList());
    }

    // ---------------- export and clearing ----------------

    /// <summary>
    /// Writes a range as a CSV file (the system's list separator, UTF-8): one row per day, disk,
    /// folder and file with the program and the bytes, and a "(disk total)" row per day and disk.
    /// Days older than thirty days come from the archive and have folders only. Returns the rows written.
    /// </summary>
    public static int Export(int range, string path)
    {
        string sep = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        var sb = new StringBuilder();
        int rows = 0;
        string Q(string s) => s.Contains(sep) || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        string Date(int day) => $"{day / 10000:0000}-{day / 100 % 100:00}-{day % 100:00}";
        string Folder(string key) => key == "#sys" ? "(file system)" : key == "#reg" ? "(registry)" : key == "*" ? "(small files)" : key;
        void Row(string period, string day, string disk, string folder, string file, string program, long bytes)
        {
            sb.Append(period).Append(sep).Append(day).Append(sep).Append(Q(disk)).Append(sep).Append(Q(folder)).Append(sep).Append(Q(file)).Append(sep).Append(Q(program)).Append(sep).Append(bytes).Append("\r\n");
            rows++;
        }
        sb.Append(string.Join(sep, "period", "day", "disk", "folder", "file", "program", "bytes")).Append("\r\n");
        int today = DayKey(Clock.Today);
        bool deep;
        // The list gives what it has of the range's days, with their files; the days up to the
        // archive's marker come from the archive below (folders only), whenever the range reaches
        // back that far: the same days the view and the programs count.
        int from = RangeFrom(range), through;
        var names = new Dictionary<int, (string Name, string Id)>();
        // a drive that is not connected has no letter: it goes by its model, and says so
        static string Unplugged(string model) => (model.Length > 0 ? model : "disk") + " (not connected)";
        lock (_lock)
        {
            through = Through();
            deep = Deep(range, from, through);
            bool Listed(int day) => range == RangeToday ? day == today : day >= from;
            foreach (var d in _disks)
            {
                names[d.Number] = (d.Number >= DetachedFrom ? Unplugged(d.Model) : d.Letters.Length > 0 ? d.Letters : "disk " + d.Number, d.Id);
                if (range == RangeHour) { if (d.Minutes.Sum() > 0) Row("hour", Date(today), names[d.Number].Name, "(disk total)", "", "", d.Minutes.Sum()); }
                else foreach (var kv in d.Days.Where(kv => Listed(kv.Key)).OrderBy(kv => kv.Key)) Row("day", Date(kv.Key), names[d.Number].Name, "(disk total)", "", "", kv.Value);
            }
            foreach (var f in _files.Values.OrderBy(f => f.Disk).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            {
                if (!names.TryGetValue(f.Disk, out var disk)) continue;
                string folder = Folder(f.Path == SmallPath ? "*" : f.System ? "#sys" : HiveOfFile(f.Path).Length > 0 ? "#reg" : GroupOf(f.Path));
                string file = f.Path.Length == 1 || IsFolderSum(f.Path) ? "" : f.Path;
                string program = f.Program == "System" ? "Windows" : f.Program;
                if (range == RangeHour) { long h = HourOf(f); if (h > 0) Row("hour", Date(today), disk.Name, folder, file, program, h); }
                else foreach (var kv in f.Days.Where(kv => Listed(kv.Key)).OrderBy(kv => kv.Key)) Row("day", Date(kv.Key), disk.Name, folder, file, program, kv.Value);
            }
        }
        if (deep)
        {
            void ArchRows(int day, string name, ArchDay data, string num)
            {
                if (data.Disks.TryGetValue(num, out long total)) Row("day", Date(day), name, "(disk total)", "", "", total);
                foreach (var f in data.Folders)
                    if (f.D.ToString() == num)
                        Row("day", Date(day), name, Folder(f.F), "", f.P == null ? "" : string.Join(", ", f.P.OrderByDescending(p => p.Value).Select(p => p.Key == "System" ? "Windows" : p.Key)), f.B);
            }
            var known = names.Select(n => (n.Key, n.Value.Id)).ToList();
            lock (_archLock)
                foreach (var (day, data) in ArchiveDaysIn(from, ArchTo(range, today, through), out _))
                {
                    var claims = Claims(data, known);
                    foreach (var c in claims) ArchRows(day, names[c.Key].Name, data, c.Value);
                    // drives the archive knows and the current list does not (unplugged long ago): they are part of "everything" too
                    var claimed = new HashSet<string>(claims.Values);
                    foreach (string num in data.Disks.Keys.Concat(data.Folders.Select(f => f.D.ToString())).Distinct().ToList())
                        if (!claimed.Contains(num))
                            ArchRows(day, Unplugged(data.Ids.TryGetValue(num, out var did) && !string.IsNullOrEmpty(did) ? did.Split('|')[0] : ""), data, num);
                }
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return rows;
    }

    /// <summary>
    /// What the history takes on the disk: "current" = the last thirty days in detail (the file
    /// written every ten minutes), then one entry per month of the archive ("2026-10"), newest first.
    /// </summary>
    public static IReadOnlyList<(string Key, long Bytes)> Stored()
    {
        var res = new List<(string, long)>();
        // the current file with its daily spare copy (and a damaged file set aside, if there is one): "Delete" takes all of them
        long current = 0;
        foreach (string path in new[] { _file, BackupFile, DamagedFile, _file + ".tmp", BackupFile + ".tmp" })
            try { if (path.Length > 4 && File.Exists(path)) current += new FileInfo(path).Length; } catch { }
        res.Add(("current", current));
        try
        {
            string dir = ArchiveDir;
            if (dir.Length > 0 && Directory.Exists(dir))
            {
                // a month is its file and what an interrupted write left beside it ("2026-10.json.tmp"), also when only that is there
                var months = new SortedDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in new DirectoryInfo(dir).GetFiles("????-??.json").Concat(new DirectoryInfo(dir).GetFiles("????-??.json.tmp")))
                {
                    string name = f.Name[..7];
                    months[name] = (months.TryGetValue(name, out long v) ? v : 0) + f.Length;
                }
                foreach (var m in months.Reverse()) res.Add((m.Key, m.Value));
            }
        }
        catch { }
        return res;
    }

    /// <summary>
    /// Deletes stored history: "current" = the last thirty days in detail (counting goes on from
    /// zero), a month of the archive ("2026-10"), or "all". The drive's own figures (written since
    /// new, wear) are the drive's and stay. Returns what could not be deleted (a file's name and
    /// why; empty = everything asked for is gone), so the view can say so instead of showing a
    /// deletion that did not happen.
    /// </summary>
    public static IReadOnlyList<string> Clear(string key)
    {
        var failed = new List<string>();
        if (key is "current" or "all")
        {
            // One step from the emptying of the list to its file on the disk: no pass of the
            // archiver, no other save and no reading of the file at the start runs in between.
            lock (_archIoLock)
            lock (_saveLock)
            {
                lock (_lock)
                {
                    _clears++;
                    foreach (var f in _files.Values) f.Gone = true;   // a file still open starts again with its next write (Live)
                    _files.Clear(); _reg.Clear();
                    _pending.Clear(); _pendingBytes = 0; _keyPid.Clear();
                    foreach (var d in _disks)
                    {
                        d.Hours.Clear(); d.Days.Clear(); Array.Clear(d.Minutes);
                        // "everything" also starts the drive's own average anew, from its reading of now
                        if (key == "all") { d.BaseTicks = d.LifeBytes > 0 ? Clock.Now.Ticks : 0; d.BaseBytes = d.LifeBytes; }
                    }
                    _disks.RemoveAll(d => d.Number >= DetachedFrom);   // a drive that is not connected had nothing but its history
                    _regWait.Clear();      // registry writes that waited for their key's name belonged to the history that is gone
                }
                // The emptied list is written, and the spare copy and a damaged file set aside go with
                // it: deleted history is in no file after this. A history file this run would not
                // write over (see Load) is replaced now, deleting it is what was asked for; the hold
                // ends only when that write worked, so a write that failed leaves the file as safe as it was.
                try { SaveNow(evenHeld: true); _historyHold = ""; failed.AddRange(DropSpares()); }
                catch (Exception ex) { failed.Add(Path.GetFileName(_file) + ": " + ex.Message); }
            }
        }
        if (key != "current")
        {
            // What a month's file held is gone for good: nothing in the list can write it again.
            // For that the list goes first. The days of that month the list still has from before
            // the last thirty (days the archive could not take yet) are part of the month and go
            // with it, and when the list's file on the disk may still have days of the month (the
            // save after a move did not happen), the list is saved before the month's file is
            // deleted. If that save fails, the month is not deleted and the view says so. (Days of
            // that month inside the last thirty are part of "current" and move when their time comes.)
            lock (_archIoLock)
            {
                bool listSaved = true;
                if (key != "all" && key.Length == 7 && int.TryParse(key.Replace("-", ""), out int month))
                {
                    bool dropped = false;
                    lock (_lock)
                    {
                        int monthFrom = MonthFrom();
                        bool Of(int day) => day / 100 == month && day < monthFrom;
                        void Drop(Dictionary<int, long> days) { foreach (int k in days.Keys.Where(Of).ToList()) { days.Remove(k); dropped = true; } }
                        foreach (var d in _disks) Drop(d.Days);
                        foreach (var f in _files.Values) Drop(f.Days);
                        foreach (var r in _reg.Values) Drop(r.Days);
                    }
                    try
                    {
                        lock (_saveLock)
                        {
                            bool behind;
                            lock (_lock) behind = _savedMarker != _archivedThrough;
                            if (dropped || behind) SaveNow();
                        }
                    }
                    catch (Exception ex) { listSaved = false; failed.Add(Path.GetFileName(_file) + ": " + ex.Message); }
                }
                if (listSaved)
                    try
                    {
                        string dir = ArchiveDir;
                        if (dir.Length > 0 && Directory.Exists(dir))
                        {
                            // a month is its file and what an interrupted write left beside it, also when only that is there
                            var paths = Directory.GetFiles(dir, "????-??.json").Concat(Directory.GetFiles(dir, "????-??.json.tmp").Select(t => t[..^4]))
                                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                            foreach (string path in paths)
                            {
                                if (key != "all" && !Path.GetFileNameWithoutExtension(path).Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                                foreach (string file in new[] { path, path + ".tmp" })
                                    try { File.Delete(file); }   // a file that is not there is no error
                                    catch (Exception ex) { failed.Add(Path.GetFileName(file) + ": " + ex.Message); }
                            }
                        }
                    }
                    catch (Exception ex) { failed.Add(ex.Message); }
            }
        }
        lock (_archLock) { _archFiles.Clear(); _archSums.Clear(); }
        Note("history cleared: " + key + (failed.Count > 0 ? ", not deleted: " + string.Join("; ", failed) : ""));
        return failed;
    }

    /// <summary>
    /// The preview tool only: fills the view with the figures of the measurement of 26.11.2026
    /// (two disks, the files written to most), without a worker thread, hardware or a session.
    /// </summary>
    internal static void SeedForPreview()
    {
        var now = Clock.Now;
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
            d.Hours[HourKey(now.Date.AddHours(Math.Max(0, now.Hour - 3)))] = 23_000_000_000;   // the game was downloaded three hours ago
            // the six days before today, so the seven-day bars show all three levels
            long[] earlier = { 96, 41, 22, 157, 18, 27 };
            // each spread over the hours of a day the way a day goes: little at night, most around midday (the parts are of 100)
            int[] ofDay = { 3, 2, 1, 0, 0, 0, 0, 1, 3, 6, 9, 8, 7, 11, 9, 6, 5, 4, 4, 5, 5, 5, 3, 3 };
            // and no two days alike, so the week map has something to show; a day's hours still add up to its bar
            for (int i = 0; i < earlier.Length; i++)
            {
                var part = ofDay.Select((v, h) => v * (0.25 + (h * 7 + i * 13) % 10 / 6.0) + (i == 3 && h >= 20 ? 14 : i == 1 && h < 9 ? -v : 0)).ToArray();
                for (int h = 0; h < 24; h++)
                    if (part[h] > 0) c.Hours[HourKey(now.Date.AddDays(-(i + 1)).AddHours(h))] = (long)(earlier[i] * 1e9 * part[h] / part.Sum());
            }
            d.Hours[HourKey(now.Date.AddDays(-2).AddHours(12))] = 3_000_000_000;
            foreach (var disk in new[] { c, d })
                foreach (var h in disk.Hours) { int dk = (int)(h.Key / 100); disk.Days[dk] = (disk.Days.TryGetValue(dk, out long dv) ? dv : 0) + h.Value; }
            // two more weeks of days, so the bars can be moved back
            for (int i = 7; i <= 20; i++) c.Days[DayKey(now.Date.AddDays(-i))] = (i == 9 ? 236 : 12 + i * 37 % 110) * 1_000_000_000L;
            // the drive's own average: first read twelve days ago, about 60 GB a day since
            c.LifeBytes = (long)(168.7e12); c.BaseTicks = now.AddDays(-12).Ticks; c.BaseBytes = c.LifeBytes - 12 * 60_000_000_000L;
            _disks.Add(d); _disks.Add(c);
            Perf.DiskTempsForTest = new() { [c.Number] = 47, [d.Number] = 38 };
            void F(string path, string program, double hourGb, double todayGb, int disk = 1)
            {
                var r = new FileRec { Path = path, Program = program, Disk = disk, System = IsSystemFile(path), SlotAt = Interlocked.Read(ref _slot5) };
                r.Slots[11] = (long)(hourGb * 1e9);
                r.Days[_dayKey] = (long)(todayGb * 1e9);
                // the same files wrote on the days before, in step with the disk's own days; the game on D: is of today only
                for (int i = 0; disk == 1 && i < 13; i++) r.Days[DayKey(now.Date.AddDays(-(i + 1)))] = (long)(todayGb * (i < earlier.Length ? earlier[i] : 12 + (i + 1) * 37 % 110) / 118 * 1e9);
                _files[KeyOf(path, r.Disk)] = r;
            }
            F(@"C:\Users\Alex\AppData\Local\Packages\MicrosoftWindows.CrossDevice_cw5n1h2txyewy\LocalCache\Indexed\System\Database\8f850e3a\device.phone_files_metadata_cache.db", "CrossDeviceService", 6.1, 15.8);
            F(@"C:\Windows\System32\config\SOFTWARE.LOG1", "System", 0.9, 9.4);
            F(@"C:\ProgramData\NVIDIA Corporation\nvtopps\nct\nvlog.nvlgstg", "NVDisplay.Container", 0.4, 9.6);
            F(@"C:\ProgramData\NVIDIA Corporation\Drs\nvdrsdb0.bin", "nvcontainer", 0.15, 2.8);
            F(@"C:\ProgramData\NVIDIA Corporation\Drs\nvdrsdb1.bin", "nvcontainer", 0.15, 2.8);
            F(@"C:\ProgramData\RivetNetworks\Killer\ConfigurationFiles\user.xml", "KillerNetworkService", 0.4, 3.7);
            F(@"C:\Windows\System32\config\SOFTWARE.LOG2", "System", 0.2, 2.2);
            F(@"C:\Users\Alex\AppData\Local\Docker\wsl\disk\docker_data.vhdx", "vmmemWSL", 0.1, 0.8);
            F(@"C:\Users\Alex\AppData\Roaming\Opera Software\Opera Stable\Default\Favicons", "", 0.05, 0.4);
            F(@"C:\$LogFile", "", 0.9, 12.1);
            F(@"C:\$Mft", "", 0.2, 2.3);
            F(@"C:\System Volume Information\{6738a87d-e8b4-11f1-b959-70d8231d3f16}", "", 0.4, 9.6);
            F(@"C:\Users\Alex\AppData\Roaming\Opera Software\Opera Stable\Default\Favicons-journal", "opera", 0.02, 0.3);
            F(@"C:\Users\Alex\AppData\Local\Opera Software\Opera Stable\Default\Cache\Cache_Data\data_1", "opera", 0.03, 0.25);
            F(@"C:\ProgramData\Windows Master Store\Common\disk_analysis.db-journal", "MSPCManagerCore", 0.01, 0.2);
            F(@"C:\Users\Alex\ntuser.dat.LOG1", "System", 0.01, 0.12);
            F(@"C:\Users\Alex\AppData\Roaming\Opera Software\*", "", 0.04, 0.5);
            F(SmallPath, "", 0.1, 3.4);
            // disk D: a game that was downloaded, most of its files no longer kept one by one
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\362890\bms\bms_maps_016.vpk", "steam", 0.006, 0.80, 0);
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\362890\bms\bms_maps_015.vpk", "steam", 0.005, 0.64, 0);
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\362890\bms\bms_maps_002.vpk", "steam", 0.004, 0.59, 0);
            F(@"D:\Gry\SteamLibrary\steamapps\downloading\*", "", 0, 20.5, 0);
            F(@"D:\$LogFile", "", 0.005, 0.03, 0);
            F(@"D:\$Mft", "", 0.003, 0.02, 0);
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
        // disk number -> day (yyyymmdd) -> bytes, every day after the archive's marker; and the marker: the last day the archive speaks for
        public Dictionary<string, Dictionary<string, long>> DiskDays { get; set; } = new();
        public int ArchThrough { get; set; }
        // disk number -> [when GhostDeck first read the drive's "written since new" (ticks), how many bytes it was then]
        public Dictionary<string, long[]> Life { get; set; } = new();
        // the alert: "P|program" / "F|folder" -> the day (yyyymmdd) it was reported, so a restart does not report it twice a day
        public Dictionary<string, int> Alerted { get; set; } = new();       // read only (the first builds with the alert kept the day); written as AlertedAt
        // "P|program" / "F|folder" -> the minute it was reported (local ticks / minute)
        public Dictionary<string, long> AlertedAt { get; set; } = new();
        // 2 = the marker means "a day up to it is in the archive and nowhere else". A file without it
        // is of the test builds that copied a day to the archive the morning after and kept it in
        // the list as well: see Fill.
        public int ArchV { get; set; }
        // Read only, never written: those test builds kept here the days the archive still had to take.
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<int>? ArchDirty { get; set; }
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
        // the alert: [minute, day, bytes told, the day's bytes at that minute, the hour's bytes told] of the report this file was part of with its folder (FileRec.ToldMin); left out when there was none today
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public long[]? A { get; set; }
    }

    private sealed class SavedSum
    {
        public readonly Dictionary<string, long> Days = new();
        public readonly long[] Slots = new long[12];
    }

    private static readonly object _saveLock = new();   // the worker saves every ten minutes, clearing the history saves at once

    private static void Save()
    {
        lock (_saveLock) SaveNow();
    }

    // Caller holds _saveLock. Returns false when nothing was written because the history is held
    // (see Load); a write that fails throws. `evenHeld` = write also then ("Delete" of the current
    // history: replacing the file is what was asked for). `picture` runs in the same look at the
    // list the file is made from (the archiver takes its picture of the days there). `spareNow` =
    // the spare copy is made anew whatever its day.
    private static bool SaveNow(bool evenHeld = false, Action? picture = null, bool spareNow = false)
    {
        if (_historyHold.Length > 0 && !evenHeld) return false;   // the file on the disk was not read in this run: it is not written over
        var sf = new SaveFile { PerDisk = true };
        lock (_lock)
        {
            Prune();
            long minute = Interlocked.Read(ref _minute), slot = Interlocked.Read(ref _slot5);
            sf.MinAt = minute; sf.SlotAt = slot;
            sf.ArchThrough = _archivedThrough; sf.ArchV = 2;
            foreach (var a in _alerted) sf.AlertedAt[a.Key] = a.Value;
            foreach (var d in _disks)
            {
                sf.Disks[d.Number.ToString()] = d.Hours.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
                sf.DiskDays[d.Number.ToString()] = d.Days.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
                Advance(d.Minutes, ref d.MinuteAt, minute);
                if (d.Minutes.Any(v => v != 0)) sf.Min[d.Number.ToString()] = (long[])d.Minutes.Clone();
                if (d.Id.Length > 0) sf.Ids[d.Number.ToString()] = d.Id;
                if (d.BaseTicks > 0) sf.Life[d.Number.ToString()] = new[] { d.BaseTicks, d.BaseBytes };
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
                        S = f.Slots.Any(v => v != 0) ? (long[])f.Slots.Clone() : null,
                        A = f.ToldMin > 0 && (f.ToldDay == _dayKey || minute - f.ToldMin < 60) ? new[] { f.ToldMin, f.ToldDay, f.ToldBytes, f.ToldAt, f.ToldHour } : null });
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
                    // three keys per pair: the view shows the one written to most, and a value's name is often unique and long
                    Keys = r.Value.Keys.OrderByDescending(k => k.Value).Take(3).ToDictionary(k => k.Key, k => k.Value) });
            picture?.Invoke();
        }
        WriteWhole(_file, JsonSerializer.Serialize(sf));
        _savedMarker = sf.ArchThrough;
        SpareCopy(spareNow);
        return true;
    }

    // The current file is the only place the last thirty days are in, so it has a spare copy, and
    // a file that cannot be read at the start is set aside, not written over.
    // "disk-writes.backup.json" and "disk-writes.damaged.json", beside "disk-writes.json"
    private static string BackupFile => _file.Length == 0 ? "" : Path.ChangeExtension(_file, null) + ".backup.json";
    private static string DamagedFile => _file.Length == 0 ? "" : Path.ChangeExtension(_file, null) + ".damaged.json";
    // What is known of the spare copy (caller holds _saveLock): the file it was looked at for, the
    // day it was made and the archive's marker it carries.
    private static string _spareFor = "";
    private static int _spareDay, _spareMarker;

    // Caller holds _saveLock, right after the current file was written. The spare copy is made anew
    // when it is not of today, and whenever its marker is not the current one: a copy from before
    // days moved to the archive still has those days in its list, and reading it back would write
    // them into the archive once more, over what is there or over a month deleted since. So the
    // copy never lags behind a move, and it is made anew before days are written to the archive
    // (`now`), so it says the same of them as the list's file. The file just written is read back
    // from the disk and copied only when it reads as a history file; when it does not read back,
    // the copy of before is left alone, whatever its marker: it may be the only history that reads.
    // A copy that is behind and cannot be made anew from a file that did read back is deleted: none
    // is better than one that would undo the archive.
    private static void SpareCopy(bool now = false)
    {
        string spare = BackupFile;
        if (spare.Length == 0) return;
        int today = DayKey(Clock.Today), marker;
        lock (_lock) marker = _archivedThrough;
        bool readBack = false;
        try
        {
            if (_spareFor != spare)
            {
                _spareFor = spare; _spareDay = 0; _spareMarker = -1;
                if (File.Exists(spare) && Parse(File.ReadAllText(spare), out var have) == 1)
                {
                    _spareDay = DayKey(File.GetLastWriteTime(spare));
                    _spareMarker = have!.ArchThrough;
                }
            }
            if (!now && _spareDay == today && _spareMarker == marker) return;
            string text = File.ReadAllText(_file);
            if (Parse(text, out var written) != 1) throw new InvalidDataException("the history file did not read back");
            readBack = true;
            WriteWhole(spare, text);
            _spareDay = today; _spareMarker = written!.ArchThrough;
            Note("spare copy of the history file written");
        }
        catch (Exception ex)
        {
            Note("spare copy not written: " + ex.GetType().Name);
            if (_spareMarker == marker || !readBack) return;   // the copy of before is of the same marker, or the file just written cannot be read: it stays
            try { File.Delete(spare); Note("the spare copy was behind the archive and is deleted"); } catch { }
            _spareFor = "";
        }
    }

    // Caller holds _saveLock. Deletes the spare copy, a damaged file set aside and what an
    // interrupted write left beside them ("Delete" in the view: deleted history must not stay in a
    // file). Returns what could not be deleted.
    private static List<string> DropSpares()
    {
        var failed = new List<string>();
        foreach (string path in new[] { BackupFile, DamagedFile, _file + ".tmp", BackupFile + ".tmp" })
            try { if (path.Length > 4 && File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { failed.Add(Path.GetFileName(path) + ": " + ex.Message); }
        _spareFor = "";   // the next save makes a copy of the list as it is after the deletion
        return failed;
    }

    /// <summary>
    /// Why nothing is written to the history in this run: "" = it is written as usual; "busy" = the
    /// history file was there at the start and could not be opened (another program held it);
    /// "version" = it was written by a GhostDeck that keeps it another way. In both cases the file
    /// on the disk is good and this run did not read it, so writing would replace it with less.
    /// The counting goes on in memory and the view says why it will not be kept. Deleting the
    /// current history in the view ends the hold: that is a wish to replace the file.
    /// </summary>
    public static string HistoryHold => _historyHold;
    private static volatile string _historyHold = "";
    private static int _busyWaitMs = 30_000;   // how long a history file that is in use is asked for again at the start

    private enum Loaded { Missing, Ok, Other, Busy, Damaged }

    // Is this text a history file: 1 = yes, and of this version (sf is set); 0 = one of another
    // version; -1 = not a history file (cut off, empty, an object without the fields). The version
    // and the list of disks have to be there: an empty object is not an empty history.
    private static int Parse(string text, out SaveFile? sf)
    {
        sf = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("V", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version)) return -1;
            if (version != 1) return 0;
            if (!root.TryGetProperty("Disks", out var disks) || disks.ValueKind != JsonValueKind.Object) return -1;
            sf = JsonSerializer.Deserialize<SaveFile>(text);
            return sf == null ? -1 : 1;
        }
        catch { sf = null; return -1; }
    }

    // The history file at the start.
    // - Read: fine.
    // - Not a history file (cut off, empty): set aside under its own name (one such file is kept),
    //   and the spare copy is read in its place; so is the spare copy when the file is not there.
    // - In use by another program, or of another version: it is a good file this run cannot read.
    //   Nothing is read in its place and nothing is written in this run (HistoryHold), so it is
    //   still there, whole, for the next start.
    private static void Load()
    {
        _historyHold = "";
        _savedMarker = -1;
        // A "Delete" of the current history that runs while the file is read (the view is there
        // before the reading ends) wins: what was read before it is not put into the list. The
        // count is taken when no "Delete" is half done, so the file opened after it is the one
        // that "Delete" left.
        int clears;
        lock (_saveLock) lock (_lock) clears = _clears;
        var state = LoadFrom(_file, clears);
        if (state == Loaded.Ok) return;
        if (state is Loaded.Busy or Loaded.Other) { Hold(state, Path.GetFileName(_file)); return; }
        if (state == Loaded.Damaged)
        {
            try { File.Move(_file, DamagedFile, true); }
            catch
            {
                // it cannot be moved either: whatever holds it, it is not this run's to write over
                Hold(Loaded.Busy, Path.GetFileName(_file));
                return;
            }
            Note("the history file could not be read as one; it was set aside as " + Path.GetFileName(DamagedFile));
        }
        string spare = BackupFile;
        var second = LoadFrom(spare, clears);
        if (second == Loaded.Ok)
        {
            string made = "";
            try { made = File.GetLastWriteTime(spare).ToString("yyyy-MM-dd HH:mm"); } catch { }
            Note("history read from the spare copy of " + made);
        }
        else if (second is Loaded.Busy or Loaded.Other) Hold(second, Path.GetFileName(spare));   // a save would make a new spare copy over this one
        else if (second == Loaded.Damaged) Note("the spare copy could not be read either; the history starts empty");
    }

    private static void Hold(Loaded why, string file)
    {
        _historyHold = why == Loaded.Other ? "version" : "busy";
        Note($"{file} is {(why == Loaded.Other ? "of another version" : "in use by another program")}: it is left as it is and the history is not written in this run");
    }

    /// <summary>The tests only (never set by the app): called when a history file's text was read and is not in the list yet.</summary>
    internal static Action? HistoryRead { get; set; }

    private static Loaded LoadFrom(string path, int clears)
    {
        if (path.Length == 0) return Loaded.Missing;
        string text;
        // A file another program holds for a moment (a virus scanner, a backup tool) is not a damaged
        // file. It is asked for again for up to thirty seconds; this is the worker's first step, so
        // nothing else waits for it but the view, which is empty meanwhile. "Not there" is what the
        // opening itself says: a check beforehand answers "no" also for a file that could not be looked at.
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try { text = File.ReadAllText(path); break; }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return Loaded.Missing; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // an app that is closing does not wait, whether Windows ends it or "Exit" was chosen
                if (waited.ElapsedMilliseconds >= _busyWaitMs || AppLifecycle.ShuttingDown || _stopping) return Loaded.Busy;
                Thread.Sleep(300);
            }
            catch { return Loaded.Damaged; }
        }
        try { HistoryRead?.Invoke(); } catch { }
        int kind = Parse(text, out var sf);
        if (kind == 0) return Loaded.Other;
        if (kind < 0 || sf == null) return Loaded.Damaged;
        lock (_saveLock)
        {
            bool cleared;
            lock (_lock) cleared = _clears != clears;
            if (cleared)
            {
                Note("the history was deleted while its file was being read: what was read is not used");
                return Loaded.Ok;
            }
            try { Fill(sf); _savedMarker = sf.ArchV >= 2 ? sf.ArchThrough : -1; return Loaded.Ok; }
            catch
            {
                // half read: nothing of it stays
                lock (_lock) { _disks.Clear(); _files.Clear(); _reg.Clear(); _alerted.Clear(); _archivedThrough = 0; }
                return Loaded.Damaged;
            }
        }
    }

    private static void Fill(SaveFile sf)
    {
        lock (_lock)
        {
            _archivedThrough = sf.ArchThrough;
            // A file of the test builds that copied a day to the archive the morning after: the list
            // has every day of the last thirty too, and it is the list that is right (a name that
            // arrived late went there). The marker steps back to the last day before the thirty, so
            // each of those days is written from the list when its time comes, over the early copy.
            // Those builds also kept a list of days the archive still had to take (ArchDirty): such a
            // day can be older than the thirty and be in the list alone, so the marker steps back
            // before the first of them too.
            if (sf.ArchV < 2)
            {
                _archivedThrough = Math.Min(_archivedThrough, DayKey(Clock.Today.AddDays(-30)));
                if (sf.ArchDirty is { Count: > 0 }) _archivedThrough = Math.Min(_archivedThrough, DayBefore(sf.ArchDirty.Min()));
            }
            if (sf.AlertedAt != null) foreach (var a in sf.AlertedAt) _alerted[a.Key] = a.Value;
            // a file of the first builds with the alert: a report of today stays a report of today
            long loadMinute = Clock.Now.Ticks / TimeSpan.TicksPerMinute;
            if (sf.Alerted != null) foreach (var a in sf.Alerted) if (a.Value == DayKey(Clock.Today) && !_alerted.ContainsKey(a.Key)) _alerted[a.Key] = loadMinute;
            foreach (var kv in sf.Disks)
            {
                if (!int.TryParse(kv.Key, out int n)) continue;
                var d = new DiskRec { Number = n, Id = sf.Ids != null && sf.Ids.TryGetValue(kv.Key, out var id) ? id ?? "" : "" };
                if (sf.Life != null && sf.Life.TryGetValue(kv.Key, out var life) && life is { Length: 2 }) { d.BaseTicks = life[0]; d.BaseBytes = life[1]; }
                foreach (var h in kv.Value) if (long.TryParse(h.Key, out long hk)) d.Hours[hk] = h.Value;
                // the days: as saved, or (a file of the builds before the thirty days) added up from the hours
                if (sf.DiskDays != null && sf.DiskDays.TryGetValue(kv.Key, out var saved) && saved.Count > 0)
                    foreach (var dd in saved) { if (int.TryParse(dd.Key, out int dk)) d.Days[dk] = dd.Value; }
                else
                    foreach (var h in d.Hours) { int dk = (int)(h.Key / 100); d.Days[dk] = (d.Days.TryGetValue(dk, out long dv) ? dv : 0) + h.Value; }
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
                // a file of the builds that did not keep the hour's part: everything in the hour then counts as told, as it did
                if (f.A is { Length: >= 3 } told) { rec.ToldMin = told[0]; rec.ToldDay = (int)told[1]; rec.ToldBytes = told[2]; rec.ToldAt = told.Length > 3 ? told[3] : told[2]; rec.ToldHour = told.Length > 4 ? told[4] : long.MaxValue; }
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
            // a day the archive has is not kept in the list as well (a file of an earlier build may hold such days)
            Prune();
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
