using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GhostDeck;

/// <summary>
/// Knows when a game from the user's list starts and ends (roadmap #1, #120). Every two seconds a
/// worker asks Windows which program is in front; when it is a game from the list, the game has
/// started. It ends when its program exits - switching to the desktop does not end it. When
/// another game from the list comes to the front, the first one ends for GhostDeck and the
/// second starts: the settings follow the game in front.
///
/// The FPS counter, the overlay and the crosshair can all be off: two calls to Windows per tick
/// are the whole cost, nothing is read from the laptop's controller. With an empty list nothing
/// runs at all.
/// </summary>
public sealed class GameWatch : IDisposable
{
    public const int PeriodMs = 2000;

    /// <summary>What the watcher asks Windows; a test brings its own answers.</summary>
    public interface IProbe
    {
        /// <summary>The program in front, 0 when there is none.</summary>
        int Foreground();
        (string Process, string? Path)? Identify(int pid);
        /// <summary>A hold on a running program that can say whether it still runs.</summary>
        IRunning Open(int pid);
    }

    public interface IRunning : IDisposable { bool Alive { get; } }

    private readonly Action<Action> _post;            // runs a callback on the window thread, in order
    private readonly Action<GameRule> _started, _ended;
    private readonly IProbe _probe;
    private readonly object _gate = new();
    private readonly int _own = Environment.ProcessId;

    private GameRule[] _rules = Array.Empty<GameRule>();
    private System.Threading.Timer? _timer;
    private bool _disposed;
    private int _seen;                                // the last program looked at that is no game: not asked about again
    private GameRule? _active;
    private int _activePid;
    private (string Process, string? Path) _activeProgram;
    private IRunning? _running;

    public GameWatch(Action<Action> post, Action<GameRule> started, Action<GameRule> ended, IProbe? probe = null)
    {
        _post = post;
        _started = started;
        _ended = ended;
        _probe = probe ?? new WindowsProbe();
    }

    /// <summary>
    /// Takes the list over (at start and after every change to it). A game that runs right now
    /// follows its new setting at once: a removed game ends, a new choice replaces the old one.
    /// </summary>
    public void Refresh(IEnumerable<GameRule> rules)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _rules = rules.Where(r => r.IsSet).Select(r => r.Clone()).ToArray();
            _seen = 0;
            if (_active is { } was)
            {
                var now = GameMatcher.Find(_rules, _activeProgram.Process, _activeProgram.Path);
                if (now == null) End(was);
                else if (now.Id != was.Id || !now.SameTarget(was))
                {
                    int pid = _activePid;
                    var program = _activeProgram;
                    End(was);
                    Start(now, pid, program);
                }
                else _active = now;   // the name or the return switch: kept for the end
            }
            bool need = _rules.Length > 0 || _active != null;
            if (need && _timer == null) _timer = new System.Threading.Timer(_ => Tick(), null, 0, PeriodMs);
            else if (!need) { _timer?.Dispose(); _timer = null; }
        }
    }

    /// <summary>One look at the program in front. Runs on a worker; a look that takes long is not doubled.</summary>
    public void Tick()
    {
        if (!Monitor.TryEnter(_gate)) return;
        try
        {
            if (_disposed) return;
            int over = 0;   // the game that has just ended: its window can still be the one in front
            if (_active is { } was && _running is { Alive: false }) { over = _activePid; End(was); _seen = 0; }
            if (_rules.Length == 0) return;
            int pid = _probe.Foreground();
            if (pid <= 0 || pid == _own || pid == _activePid || pid == _seen || pid == over) return;
            if (_probe.Identify(pid) is not { } program) return;
            var rule = GameMatcher.Find(_rules, program.Process, program.Path);
            if (rule == null) { _seen = pid; return; }
            if (_active is { } cur)
            {
                if (cur.Id == rule.Id)
                {
                    // two programs of one game (its launcher, then the game): stay with the one in front
                    _running?.Dispose();
                    _running = _probe.Open(pid);
                    _activePid = pid;
                    _activeProgram = program;
                    return;
                }
                End(cur);
            }
            Start(rule, pid, program);
        }
        catch (Exception ex) { AppLifecycle.Report(ex, "game-watch"); }
        finally { Monitor.Exit(_gate); }
    }

    private void Start(GameRule rule, int pid, (string Process, string? Path) program)
    {
        _active = rule;
        _activePid = pid;
        _activeProgram = program;
        _running = _probe.Open(pid);
        _post(() => _started(rule));
    }

    private void End(GameRule rule)
    {
        _running?.Dispose();
        _running = null;
        _active = null;
        _activePid = 0;
        _post(() => _ended(rule));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            _running?.Dispose();
            _running = null;
        }
    }

    // ---------------- Windows ----------------

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);
    // the least Windows hands out: the file name and the exit code, nothing of the program's memory
    private const uint ProcessQueryLimited = 0x1000;
    private const uint StillActive = 259;

    /// <summary>Full path of a running program, null when Windows does not say.</summary>
    public static string? PathOf(int pid)
    {
        IntPtr h = OpenProcess(ProcessQueryLimited, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint n = (uint)sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) && n > 0 ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    private sealed class WindowsProbe : IProbe
    {
        public int Foreground()
        {
            IntPtr w = GetForegroundWindow();
            if (w == IntPtr.Zero) return 0;
            GetWindowThreadProcessId(w, out uint pid);
            return (int)pid;
        }

        public (string, string?)? Identify(int pid)
        {
            if (PathOf(pid) is { } path) return (GameRule.ProcessOf(path), path);
            try { using var p = Process.GetProcessById(pid); return (p.ProcessName, null); }
            catch { return null; }   // gone in the meantime
        }

        public IRunning Open(int pid) => new Running(pid);
    }

    // The open handle keeps the process number from being given to another program while the game
    // is watched. A program that hands out no handle is looked up by its number instead.
    private sealed class Running : IRunning
    {
        private IntPtr _h;
        private readonly int _pid;
        public Running(int pid) { _pid = pid; _h = OpenProcess(ProcessQueryLimited, false, (uint)pid); }
        public bool Alive
        {
            get
            {
                if (_h != IntPtr.Zero) return !GetExitCodeProcess(_h, out uint code) || code == StillActive;
                try { using var p = Process.GetProcessById(_pid); return true; }
                catch { return false; }
            }
        }
        public void Dispose() { if (_h != IntPtr.Zero) CloseHandle(_h); _h = IntPtr.Zero; }
    }
}
