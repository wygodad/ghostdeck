namespace GhostDeck;

/// <summary>
/// Is a game's program still where it was? A network share that does not answer, or a disk that sleeps, can
/// hold this question for many seconds. It goes out on a worker and the answer is kept, so the window and
/// the lock of <see cref="GameWatch"/> only read what is known.
/// </summary>
internal static class GameFiles
{
    private sealed class Answer
    {
        public bool There = true;      // until the disk has answered: a program of the same name is another game's
        public long At = -1;           // when it answered, -1 = not yet
        public Task? Asking;
        public readonly Dictionary<Action, Action> Waiting = new();   // who asked → the call on their thread
    }

    private const int FreshMs = 30_000, Most = 500;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Answer> Answers = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A test brings a disk that takes its time.</summary>
    internal static Func<string, bool> Look = File.Exists;

    /// <summary>
    /// What is known now, at once. An answer older than half a minute is asked for again, and
    /// <paramref name="changed"/> is called on the window's thread when it turns out different.
    /// </summary>
    public static bool There(string path, Action? changed = null)
    {
        lock (Gate)
        {
            var a = Of(path);
            if (changed != null && a.Asking != null && !a.Waiting.ContainsKey(changed))
            {
                var ui = GameLibrary.WindowThread() ?? new System.Windows.Forms.WindowsFormsSynchronizationContext();
                a.Waiting[changed] = () => ui.Post(_ => changed(), null);
            }
            return a.There;
        }
    }

    /// <summary>For a worker: waits a moment for a fresh answer. False = the disk has not answered yet, ask again later.</summary>
    public static bool Settled(string path, int waitMs)
    {
        Task? asking;
        lock (Gate) asking = Of(path).Asking;
        return asking == null || asking.Wait(waitMs);
    }

    // Inside the lock. Every path has a worker of its own: a dead share must not hold back the answer about a local disk.
    private static Answer Of(string path)
    {
        if (!Answers.TryGetValue(path, out var a))
        {
            if (Answers.Count >= Most) Answers.Clear();
            Answers[path] = a = new Answer();
        }
        if (a.Asking == null && (a.At < 0 || Environment.TickCount64 - a.At >= FreshMs)) a.Asking = Task.Run(() => Ask(path, a));
        return a;
    }

    private static void Ask(string path, Answer a)
    {
        bool there;
        try { there = Look(path); } catch { there = true; }
        Action[] tell;
        lock (Gate)
        {
            tell = there != a.There ? a.Waiting.Values.ToArray() : Array.Empty<Action>();
            a.Waiting.Clear();
            (a.There, a.At, a.Asking) = (there, Environment.TickCount64, null);
        }
        foreach (var t in tell) try { t(); } catch { }   // the window has gone
    }
}
