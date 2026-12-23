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
    private static readonly string[] HelperWords =
    {
        "crash", "unins", "setup", "install", "redist", "vcredist", "dxsetup", "dotnet", "report", "updater",
        "easyanticheat", "eac", "battleye", "beservice", "beclient", "launcher", "helper", "overlay", "cefprocess",
        "webhelper", "touchup", "activation", "cleanup", "config", "settings", "benchmark", "server", "editor",
        "createdump", "vconsole", "resourcecompiler", "resourceinfo",
    };

    /// <summary>A program that lives beside a game (an installer, a crash reporter, a launcher), judged by its name.</summary>
    public static bool IsHelper(string process) =>
        HelperWords.Any(w => w == "eac"
            ? process.StartsWith("eac", StringComparison.OrdinalIgnoreCase)   // "peace", "beach" and the like are games
            : process.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The rule of a running program, or null. The full path wins over the name, the name over the
    /// folder. Two games can share a program name ("game.exe"): when a rule knows its path, that
    /// file is still there and the running one is another file, the name alone does not count.
    /// A path that is gone (the game was moved, the settings came from another computer) falls
    /// back to the name.
    /// </summary>
    public static GameRule? Find(IEnumerable<GameRule> rules, string process, string? path, Func<string, bool>? fileExists = null)
    {
        fileExists ??= System.IO.File.Exists;
        var list = rules as IReadOnlyCollection<GameRule> ?? rules.ToList();
        if (path != null && list.FirstOrDefault(r => r.Path is { Length: > 0 } p && p.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } byPath)
            return byPath;
        foreach (var r in list)
        {
            if (r.Process.Length == 0 || !r.Process.Equals(process, StringComparison.OrdinalIgnoreCase)) continue;
            if (path != null && r.Path is { Length: > 0 } rp && !InFolder(path, r.Folder) && fileExists(rp)) continue;
            return r;
        }
        if (path != null && !IsHelper(process))
            return list.FirstOrDefault(r => InFolder(path, r.Folder));
        return null;
    }

    private static bool InFolder(string path, string? folder) =>
        folder is { Length: > 3 } f && path.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
