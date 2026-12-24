using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhostDeck;

/// <summary>
/// (roadmap #1, #120) What comes on when a game starts: a crosshair preset OR a scene, never both.
/// The game is known by the name of its program; the full path and the store's install folder,
/// when known, tell two games with the same program name apart. Lives in settings.json, edited
/// under Settings → Gaming → Games; the engine is <see cref="GameWatch"/>.
/// </summary>
public sealed class GameRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";          // the name on the list
    public string Process { get; set; } = "";       // the program, without ".exe"
    public string? Path { get; set; }               // full path of the program, when it was picked or seen
    public string? Folder { get; set; }             // install folder of a game found in a store: any program of the game inside it counts
    public string? CrosshairPreset { get; set; }    // a saved crosshair by name...
    public string? SceneId { get; set; }            // ...or a scene; one of the two
    public bool ReturnAfter { get; set; } = true;   // scene only: after the game put back what the scene changed

    // Fields a newer version added: kept and written back unchanged (see AppSettings.Extra).
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    [JsonIgnore] public bool IsSet => CrosshairPreset is { Length: > 0 } || SceneId is { Length: > 0 };

    /// <summary>True when both rules switch the same thing on (the name and the return switch do not count).</summary>
    public bool SameTarget(GameRule o) =>
        string.Equals(CrosshairPreset, o.CrosshairPreset, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SceneId, o.SceneId, StringComparison.OrdinalIgnoreCase);

    public GameRule Clone() => (GameRule)MemberwiseClone();

    /// <summary>"game.exe" → "game"; a full path gives its file name.</summary>
    public static string ProcessOf(string exe)
    {
        string n = System.IO.Path.GetFileName(exe.Trim());
        return n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
    }
}

/// <summary>Which rule a running program belongs to. No state, no Windows calls: the callers bring the facts.</summary>
public static class GameMatcher
{
    // Programs that sit in a game's folder and are not the game: they come up beside it, and a
    // game found by its folder must not count as started because of one of them.
    // Anywhere in the name: words that mean one thing only.
    private static readonly string[] HelperParts =
    {
        "crashreport", "crashhandler", "crashpad", "crashsend", "crashdump", "crashclient", "crashupload", "crashmonitor", "createdump",
        "bugreport", "errorreport", "sendreport", "unins", "setup", "installer", "redist", "dotnet", "updater", "easyanticheat", "battleye", "beservice", "beclient",
        "launcher", "helper", "overlay", "cefprocess", "touchup", "vconsole", "resourcecompiler", "resourceinfo",
        "gameserver", "dedicatedserver", "gameconfig", "gamesettings", "leveleditor", "mapeditor", "worldeditor",
    };
    // As a word of its own: these also sit inside the names of games ("Observer", "CrashBandicoot", "Peace").
    private static readonly string[] HelperWords = { "eac", "server", "editor", "settings", "benchmark", "activation" };
    // As the beginning of a word: Install64, Reporter, Configurator.
    private static readonly string[] HelperStarts = { "install", "report", "config" };
    // As the whole name.
    private static readonly string[] HelperNames = { "crash", "cleanup" };

    /// <summary>A program that lives beside a game (an installer, a crash reporter, a launcher), judged by its name.</summary>
    public static bool IsHelper(string process)
    {
        if (HelperNames.Contains(process, StringComparer.OrdinalIgnoreCase)) return true;
        if (HelperParts.Any(p => process.Contains(p, StringComparison.OrdinalIgnoreCase))) return true;
        return Words(process).Any(w => HelperWords.Contains(w, StringComparer.OrdinalIgnoreCase) ||
                                       HelperStarts.Any(s => w.StartsWith(s, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The words of a program's name: "ShooterGame_EACServer64" → Shooter, Game, EAC, Server.</summary>
    internal static List<string> Words(string name)
    {
        var words = new List<string>();
        int start = 0;
        for (int i = 0; i <= name.Length; i++)
        {
            bool cut = i == name.Length || !char.IsLetter(name[i])
                       || i > start && char.IsUpper(name[i]) && (!char.IsUpper(name[i - 1]) || i + 1 < name.Length && char.IsLower(name[i + 1]));
            if (!cut) continue;
            if (i > start) words.Add(name[start..i]);
            start = i < name.Length && char.IsLetter(name[i]) ? i : i + 1;
        }
        return words;
    }

    /// <summary>How surely a program belongs to a rule: it is the game's own program, or only sits in its folder.</summary>
    public enum Match { None, Folder, Program }

    /// <summary>
    /// The rule of a running program, or null. What says where the program is comes first: the full
    /// path, then the name inside the game's own folder, then any other program of that folder. The
    /// name alone comes last, for a rule without a path, for one whose file is gone (the game was
    /// moved, the settings came from another computer) and for a program whose path Windows does not
    /// give away. Two games can share a program name ("game.exe"): a rule whose file is still there
    /// does not take another file of that name, and when two rules are left the name decides nothing.
    /// Whether the file is there comes from <see cref="GameFiles"/>, which never waits for a disk.
    /// </summary>
    public static GameRule? Find(IEnumerable<GameRule> rules, string process, string? path, Func<string, bool>? fileExists = null) =>
        Find(rules, process, path, out _, fileExists);

    public static GameRule? Find(IEnumerable<GameRule> rules, string process, string? path, out Match match, Func<string, bool>? fileExists = null)
    {
        fileExists ??= p => GameFiles.There(p);
        var list = rules as IReadOnlyCollection<GameRule> ?? rules.ToList();
        if (ByPlace(list, process, path, out match) is { } placed) return placed;
        GameRule? only = null;
        foreach (var r in list)
        {
            if (!Named(r, process) || Doubtful(r, path) && fileExists(r.Path!)) continue;
            if (only != null) return null;
            only = r;
        }
        if (only != null) match = Match.Program;
        return only;
    }

    // The folder that fits closest counts: one game can sit inside the folder of another.
    private static GameRule? ByPlace(IReadOnlyCollection<GameRule> list, string process, string? path, out Match match)
    {
        match = Match.None;
        if (path == null) return null;
        match = Match.Program;
        if (list.FirstOrDefault(r => r.Path is { Length: > 0 } p && p.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var around = list.Where(r => InFolder(path, r.Folder)).OrderByDescending(r => r.Folder!.TrimEnd('\\').Length).ToList();
        if (around.FirstOrDefault(r => Named(r, process)) is { } own) return own;
        match = Match.None;
        if (around.Count == 0 || IsHelper(process)) return null;
        match = Match.Folder;
        return around[0];
    }

    private static bool Named(GameRule r, string process) => r.Process.Length > 0 && r.Process.Equals(process, StringComparison.OrdinalIgnoreCase);

    // The name fits, the place does not: the same game moved, or another one with a program of that name.
    private static bool Doubtful(GameRule r, string? path) => path != null && r.Path is { Length: > 0 } && !InFolder(path, r.Folder);

    /// <summary>The files that have to be asked about before <c>Find</c> can decide on this program.</summary>
    public static List<string> Doubts(IReadOnlyCollection<GameRule> rules, string process, string? path) =>
        ByPlace(rules, process, path, out _) != null ? new() :
        rules.Where(r => Named(r, process) && Doubtful(r, path)).Select(r => r.Path!).ToList();

    private static bool InFolder(string path, string? folder) =>
        folder is { Length: > 3 } f && path.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
