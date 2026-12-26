using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GhostDeck;

/// <summary>
/// Knows when a game from the user's list starts and ends (roadmap #1, #120). Every two seconds a
/// worker asks Windows which program is in front; when it is a game from the list, the game has
/// started. It ends when its program exits - switching to the desktop does not end it, and neither
/// does closing another program of the same game (a mod manager from its folder). A game can consist
/// of two programs, a small one that starts the real one and exits: the real one then goes on as the
/// game, also when its window has not come up yet. When another game from the list comes to the
/// front, the first one ends for GhostDeck and the second starts: the settings follow the game in front.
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

    public interface IRunning : IDisposable
    {
        bool Alive { get; }
        /// <summary>When the program was started, in a unit that only has to grow; null = Windows does not say.</summary>
        long? Started { get; }
    }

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
    // Programs of a game that has ended which are still open (a mod manager): they do not start it again.
    private readonly List<Program> _left = new();
    private Program? _lost;                           // the game's main program has exited, and what follows is not settled yet
    private int _waited;                              // rounds since then
    private int _round;                               // counts the looks

    private sealed class Program(int pid, string process, string? path, GameMatcher.Match match, IRunning run)
    {
        public readonly int Pid = pid;
        public readonly string Process = process;
        public readonly string? Path = path;
        public readonly GameMatcher.Match Match = match;
        public readonly IRunning Run = run;
        public readonly long? Started = run.Started;
        public int Looks, First, Last;                // in how many rounds it was in front, and the first and last of them
    }

    private const int StarterLooks = 60;              // in front for less than two minutes: it can have been the starter of the game
    private const int BriefLooks = 15, WaitRounds = 10;   // in front for less than half a minute: the real game may still be loading, for 20 seconds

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
                var (now, by) = _lost != null ? default : _programs.OrderByDescending(p => p.Match).ThenByDescending(p => p.Looks)
                    .Select(p => (Rule: GameMatcher.Find(_rules, p.Process, p.Path), Program: p)).FirstOrDefault(x => x.Rule != null);
                if (now == null) End(was);
                else if (now.Id != was.Id || !now.SameTarget(was))
                {
                    End(was);
                    GameMatcher.Find(_rules, by.Process, by.Path, out var match);
                    var p = Start(now, by.Pid, (by.Process, by.Path), match);
                    (p.Looks, p.First, p.Last) = (by.Looks, by.First, by.Last);
                }
                else _active = now;   // the name or the return switch: kept for the end
            }
            // a program left over from a game can be on the list by itself now
            Drop(_left, p => GameMatcher.Find(_rules, p.Process, p.Path, out var match) != null && match == GameMatcher.Match.Program);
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
                Drop(_left, p => !p.Run.Alive);
                unknown = rules.Length > 0 && pid > 0 && pid != _own && pid != _seen && !_programs.Any(p => p.Pid == pid) && !_left.Any(p => p.Pid == pid);
            }
            var program = unknown ? _probe.Identify(pid) : null;
            // no answer from the disk yet: this program is looked at again in the next round
            bool unanswered = program is { } ask && !GameMatcher.Doubts(rules, ask.Process, ask.Path).All(f => GameFiles.Settled(f, FileWaitMs));
            lock (_gate) Look(pid, unanswered ? null : program, rules, unanswered);
        }
        catch (Exception ex) { AppLifecycle.Report(ex, "game-watch"); }
        finally { Volatile.Write(ref _looking, 0); }
    }

    // Inside the lock. program = the one in front when it has to be judged, null when there is nothing new about it.
    // unanswered = there is something new about it, and a disk has not answered yet.
    private void Look(int pid, (string Process, string? Path)? front, GameRule[] rules, bool unanswered)
    {
        if (_disposed) return;
        _round++;
        // the main program: the game's own one, or the one from its folder that was in front the most
        var main = _programs.OrderByDescending(p => p.Match).ThenByDescending(p => p.Looks).FirstOrDefault();
        var gone = _programs.Where(p => !p.Run.Alive).ToList();
        Drop(_programs, gone.Contains);
        if (main != null && gone.Contains(main) && _lost == null) { _lost = main; _waited = 0; }

        // the one in front is judged first: it can be the game that the program just gone has started
        if (_programs.FirstOrDefault(p => p.Pid == pid) is { } shown) Seen(shown);
        // The list changed while the program was looked at: the next round judges it by the new one.
        // The window of a program that has just gone can still be the one in front.
        else if (front is { } program && ReferenceEquals(rules, _rules) && _lost?.Pid != pid && !gone.Any(p => p.Pid == pid))
        {
            var rule = GameMatcher.Find(_rules, program.Process, program.Path, out var match);
            if (rule == null) _seen = pid;
            // two programs of one game (its launcher and the game, the game and a mod manager)
            else if (_active?.Id == rule.Id) Add(pid, program, match);
            else
            {
                if (_active is { } cur) End(cur);
                Start(rule, pid, program, match);
            }
        }

        if (_active is not { } was || _lost is not { } lost) return;
        if (_programs.Where(p => GoesOn(p, lost)).OrderByDescending(p => p.Match).ThenByDescending(p => p.Looks).FirstOrDefault() is { } next)
        {
            _lost = null;
            // what was open before the game is a tool: it does not keep the game going later
            Leave(p => p != next && p.Match != GameMatcher.Match.Program && !After(p, next));
            return;
        }
        if ((lost.Looks < BriefLooks || unanswered) && _waited++ < WaitRounds) return;
        Leave(_ => true);
        End(was);
    }

    /// <summary>
    /// The main program has exited; is this other one the game itself, or a tool that outlived it? The
    /// game is started by its starter, so it is the later of the two, and the starter was in front only
    /// briefly, or not at all since the game came up, or for less time than the game.
    /// </summary>
    private static bool GoesOn(Program p, Program lost) =>
        p.Match == GameMatcher.Match.Program ||
        After(p, lost) && (lost.Looks < StarterLooks || p.Looks >= lost.Looks || lost.Last < p.First);

    private static bool After(Program p, Program q) => p.Started is { } a && q.Started is { } b ? a > b : p.First > q.First;

    private Program Add(int pid, (string Process, string? Path) program, GameMatcher.Match match)
    {
        var p = new Program(pid, program.Process, program.Path, match, _probe.Open(pid)) { First = _round };
        _programs.Add(p);
        Seen(p);
        return p;
    }

    private void Seen(Program p) { p.Looks++; p.Last = _round; }

    private Program Start(GameRule rule, int pid, (string Process, string? Path) program, GameMatcher.Match match)
    {
        _active = rule;
        var p = Add(pid, program, match);
        _post(() => _started(rule));
        return p;
    }

    private void End(GameRule rule)
    {
        Drop(_programs, _ => true);
        _lost = null;
        _seen = 0;
        _active = null;
        _post(() => _ended(rule));
    }

    private void Leave(Predicate<Program> which)
    {
        _left.AddRange(_programs.FindAll(which));
        _programs.RemoveAll(which);
    }

    private static void Drop(List<Program> list, Predicate<Program> which)
    {
        foreach (var p in list.FindAll(which)) p.Run.Dispose();
        list.RemoveAll(p => which(p));
    }

    /// <summary>A game from the list runs now. True already when one game has just handed over to the next.</summary>
    public bool GameOn
    {
        get { lock (_gate) return _active != null; }
    }

    /// <summary>A program of the game that runs now, by its name (the FPS counter asks: did the game end, or only the measuring?).</summary>
    public bool Runs(string process)
    {
        lock (_gate) return _active != null && _programs.Any(p => p.Process.Equals(process, StringComparison.OrdinalIgnoreCase) && p.Run.Alive);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            Drop(_programs, _ => true);
            Drop(_left, _ => true);
        }
    }

    // ---------------- Windows ----------------

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);
    // the least Windows hands out: the file name, the start time and the exit code, nothing of the program's memory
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
        public long? Started => _h != IntPtr.Zero && GetProcessTimes(_h, out long created, out _, out _, out _) ? created : null;
        public void Dispose() { if (_h != IntPtr.Zero) CloseHandle(_h); _h = IntPtr.Zero; }
    }
}
