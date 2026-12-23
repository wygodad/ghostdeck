using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GhostDeck;

/// <summary>
/// Knows when a game from the user's list starts and ends (roadmap #1, #120). Every two seconds a
/// worker asks Windows which program is in front; when it is a game from the list, the game has
/// started. It ends when its program exits - switching to the desktop does not end it, and neither
/// does closing another program of the same game (a mod manager from its folder). When another game
/// from the list comes to the front, the first one ends for GhostDeck and the second starts: the
/// settings follow the game in front.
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
    private int _looking;                             // 1 while a look runs
    private int _seen;                                // the last program looked at that is no game: not asked about again
    private GameRule? _active;
    // Every program of that game seen in front and still running: its starter, the game itself, a tool from its folder.
    private readonly List<Program> _programs = new();
    private sealed record Program(int Pid, string Process, string? Path, GameMatcher.Match Match, IRunning Run);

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
                var (now, by) = _programs.OrderByDescending(p => p.Match)
                    .Select(p => (Rule: GameMatcher.Find(_rules, p.Process, p.Path), Program: p)).FirstOrDefault(x => x.Rule != null);
                if (now == null) End(was);
                else if (now.Id != was.Id || !now.SameTarget(was))
                {
                    End(was);
                    GameMatcher.Find(_rules, by.Process, by.Path, out var match);
                    Start(now, by.Pid, (by.Process, by.Path), match);
                }
                else _active = now;   // the name or the return switch: kept for the end
            }
            bool need = _rules.Length > 0 || _active != null;
            if (need && _timer == null) _timer = new System.Threading.Timer(_ => Tick(), null, 0, PeriodMs);
            else if (!need) { _timer?.Dispose(); _timer = null; }
        }
    }

    private const int FileWaitMs = 500;

    /// <summary>
    /// One look at the program in front. Runs on a worker; a look that takes long is not doubled.
    /// Windows and the disks are asked outside the lock: the window thread takes the same lock after
    /// every change to the list, and a network share may answer late or not at all.
    /// </summary>
    public void Tick()
    {
        if (Interlocked.Exchange(ref _looking, 1) == 1) return;
        try
        {
            int pid = _probe.Foreground();
            GameRule[] rules;
            bool unknown;
            lock (_gate)
            {
                if (_disposed) return;
                rules = _rules;
                unknown = rules.Length > 0 && pid > 0 && pid != _own && !_programs.Any(p => p.Pid == pid)
                          && (pid != _seen || _programs.Any(p => !p.Run.Alive));
            }
            var program = unknown ? _probe.Identify(pid) : null;
            // no answer from the disk yet: this program is looked at again in the next round
            if (program is { } ask && !GameMatcher.Doubts(rules, ask.Process, ask.Path).All(f => GameFiles.Settled(f, FileWaitMs))) program = null;
            lock (_gate) Look(pid, program, rules);
        }
        catch (Exception ex) { AppLifecycle.Report(ex, "game-watch"); }
        finally { Volatile.Write(ref _looking, 0); }
    }

    // Inside the lock. program = the one in front when it has to be judged, null when there is nothing new about it.
    private void Look(int pid, (string Process, string? Path)? front, GameRule[] rules)
    {
        if (_disposed) return;
        var gone = _programs.Where(p => !p.Run.Alive).ToList();
        if (_active is { } was && gone.Count > 0)
        {
            var surest = _programs.Max(p => p.Match);
            foreach (var p in gone) { p.Run.Dispose(); _programs.Remove(p); }
            // The game's own program has exited and only programs from its folder are left. The one in
            // front is the game itself, started by the program that has just gone; one in the
            // background is a tool that outlived the game.
            bool over = _programs.Count == 0 || _programs.Max(p => p.Match) < surest && !_programs.Any(p => p.Pid == pid);
            if (over) { End(was); _seen = 0; }
        }
        // the list changed while the program was looked at: the next round judges it by the new one
        if (front is not { } program || !ReferenceEquals(rules, _rules)) return;
        // the window of a program that has just gone can still be the one in front
        if (pid == _seen || _programs.Any(p => p.Pid == pid) || gone.Any(p => p.Pid == pid)) return;
        var rule = GameMatcher.Find(_rules, program.Process, program.Path, out var match);
        if (rule == null) { _seen = pid; return; }
        if (_active is { } cur)
        {
            if (cur.Id == rule.Id)
            {
                // two programs of one game (its launcher and the game, the game and a mod manager)
                _programs.Add(new(pid, program.Process, program.Path, match, _probe.Open(pid)));
                return;
            }
            End(cur);
        }
        Start(rule, pid, program, match);
    }

    private void Start(GameRule rule, int pid, (string Process, string? Path) program, GameMatcher.Match match)
    {
        _active = rule;
        _programs.Add(new(pid, program.Process, program.Path, match, _probe.Open(pid)));
        _post(() => _started(rule));
    }

    private void End(GameRule rule)
    {
        LetGo();
        _active = null;
        _post(() => _ended(rule));
    }

    private void LetGo()
    {
        foreach (var p in _programs) p.Run.Dispose();
        _programs.Clear();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            LetGo();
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
