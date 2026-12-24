using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace GhostDeck;

/// <summary>
/// The places the "Add a game" card takes games from (roadmap #1, #120). Looking for installed
/// games runs only after the owner agreed, and only in the stores and folders picked: it reads
/// each store's own list of installed games (names and install folders) and, inside those
/// folders, the names and sizes of the programs, to know which one is the game. Nothing is
/// written, started or sent anywhere.
/// </summary>
public static class GameLibrary
{
    /// <summary>One game found. Exe = full path of its program; null when none was recognised.</summary>
    public sealed record Found(string Name, string Store, string Folder, string? Exe);

    /// <summary>The stores in the order the card shows them; the key goes into settings.json.</summary>
    public static readonly (string Key, string Name)[] Stores =
    {
        ("steam", "Steam"), ("gog", "GOG"), ("epic", "Epic"), ("ubisoft", "Ubisoft"), ("ea", "EA"), ("battlenet", "Battle.net"),
    };

    /// <summary>The store value of a game found in a folder the owner added.</summary>
    public const string FolderStore = "folder";

    public static List<string> AllStores() => Stores.Select(s => s.Key).ToList();
    public static bool IsStore(string key) => Stores.Any(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    // ---------------- the last search, kept for this run of the app ----------------

    private static readonly object Gate = new();
    private static List<Found>? _last;
    private static bool _busy;
    private static (List<string> Stores, List<string> Folders)? _next;   // asked for while a search was running
    private static readonly List<Action> Waiting = new();

    /// <summary>The games of the last search, null before the first one.</summary>
    public static IReadOnlyList<Found>? Last { get { lock (Gate) return _last; } }
    public static bool Busy { get { lock (Gate) return _busy; } }

    /// <summary>
    /// Searches on a worker and hands the result over on the caller's window thread. Does nothing
    /// without the consent, and one search at a time: other stores or folders picked while one runs are
    /// searched right after it, and only that result is shown.
    /// </summary>
    public static void Search(AppSettings s, Action done)
    {
        if (!s.GameScanAllowed) return;
        var ui = WindowThread();
        var ask = (Stores: new List<string>(s.GameScanStores), Folders: new List<string>(s.GameScanFolders));
        lock (Gate)
        {
            Waiting.Add(ui == null ? done : () => ui.Post(_ => done(), null));
            if (_busy) { _next = ask; return; }
            _busy = true;
            _next = null;
        }
        Task.Run(() => Work(ask, Scan));
    }

    private static void Work((List<string> Stores, List<string> Folders) ask, Func<IReadOnlyCollection<string>, IReadOnlyCollection<string>, List<Found>> scan)
    {
        while (true)
        {
            List<Found> found;
            try { found = scan(ask.Stores, ask.Folders); }
            catch (Exception ex) { AppLifecycle.Report(ex, "game-library", paths: false); found = new(); }
            Action[] calls;
            lock (Gate)
            {
                var next = _next;
                _next = null;
                if (next is { } n && !(n.Stores.SequenceEqual(ask.Stores) && n.Folders.SequenceEqual(ask.Folders))) { ask = n; continue; }
                _last = found;
                _busy = false;
                calls = Waiting.ToArray();
                Waiting.Clear();
            }
            foreach (var c in calls) try { c(); } catch { }   // the window that asked has gone
            return;
        }
    }

    /// <summary>
    /// The way back to the window that asks. Outside a message loop Windows Forms leaves the plain
    /// context in place, and that one runs a callback on a worker: two threads would then draw one
    /// window. Null only where there is no window at all.
    /// </summary>
    internal static SynchronizationContext? WindowThread() =>
        SynchronizationContext.Current is { } c && c.GetType() == typeof(SynchronizationContext)
            ? new System.Windows.Forms.WindowsFormsSynchronizationContext() : SynchronizationContext.Current;

    /// <summary>The preview tool: a result to show instead of a real search.</summary>
    internal static void SetLastForTest(List<Found>? found) { lock (Gate) _last = found; }

    /// <summary>Everything the picked stores and folders hold, by name. A store that is not installed gives nothing.</summary>
    public static List<Found> Scan(IReadOnlyCollection<string> stores, IReadOnlyCollection<string> folders)
    {
        bool On(string key) => stores.Contains(key, StringComparer.OrdinalIgnoreCase);
        var raw = new List<Found>();
        void Add(string key, Func<IEnumerable<Found>> read)
        {
            if (!On(key)) return;
            // each store on its own: one with a broken list must not hide the others
            // Several entries can share one folder (a game and its episodes): the shortest name stands for all of them.
            try { raw.AddRange(read().OrderBy(g => g.Name.Length)); } catch (Exception ex) { AppLifecycle.Report(ex, "game-library:" + key, paths: false); }
        }
        Add("steam", () => Steam(SteamRoot()));
        Add("gog", () => Gog(Registry.LocalMachine));
        Add("epic", () => Epic(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests")));
        Add("epic", () => EpicNew(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2")));
        Add("ubisoft", () => Ubisoft(Registry.LocalMachine));
        Add("ea", () => Ea(Registry.LocalMachine));
        Add("battlenet", () => BattleNet(Registry.LocalMachine));
        foreach (var f in folders)
            try { raw.AddRange(FromFolder(f)); } catch (Exception ex) { AppLifecycle.Report(ex, "game-library:folder", paths: false); }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<Found>();
        foreach (var g in raw)
        {
            string dir = Full(g.Folder);
            if (dir.Length < 4 || !Directory.Exists(dir) || !seen.Add(dir)) continue;   // uninstalled, or the same game from two lists
            string? exe = g.Exe is { } e && File.Exists(e) && !GameMatcher.IsHelper(GameRule.ProcessOf(e)) ? Full(e) : PickExe(dir, g.Name);
            if (exe == null) continue;   // a folder without a program (a soundtrack, leftovers): nothing that could start
            list.Add(g with { Folder = dir, Exe = exe });
        }
        return list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // A store that is open right now may be writing its list: share the file with it.
    private static string[] FilesIn(string folder, string pattern)
    {
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : Array.Empty<string>(); }
        catch (Exception ex) when (NoAccess(ex)) { return Array.Empty<string>(); }
    }

    private static string ReadShared(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    // A file or a folder this Windows user may not open, or one that a store is changing right now: that
    // one is left out, the rest of the list is not.
    private static bool NoAccess(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    /// <summary>A drive by itself ("D:\"). Whole disks are never searched; a folder on one is.</summary>
    public static bool IsWholeDisk(string path)
    {
        static bool Drive(string p) => p.Length == 2 && p[1] == ':';
        // "D:" without the backslash would mean the folder this program stands in on that disk, so the text is judged first
        return Drive(path.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\')) || Drive(Full(path));
    }

    /// <summary>
    /// The same, with the disk asked: a folder can also stand for a whole disk, one that Windows mounts
    /// there instead of giving it a letter, or a link to one. The root of a network share is a folder
    /// like any other. For a worker: a sleeping disk takes its time.
    /// </summary>
    public static bool IsDiskRoot(string path)
    {
        if (IsWholeDisk(path)) return true;
        string dir = Full(path);
        if (dir.Length == 0 || dir.StartsWith(@"\\")) return false;
        try
        {
            if (new DirectoryInfo(dir).ResolveLinkTarget(true) is { } to && (IsWholeDisk(to.FullName) || to.FullName.StartsWith(@"\\?\Volume{") && to.FullName.TrimEnd('\\').EndsWith('}'))) return true;
            var root = new System.Text.StringBuilder(1024);
            return GetVolumePathName(dir + "\\", root, root.Capacity) && root.ToString().TrimEnd('\\').Equals(dir, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (NoAccess(ex)) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetVolumePathNameW")]
    private static extern bool GetVolumePathName(string path, System.Text.StringBuilder root, int size);

    private static string Full(string path)
    {
        try { return Path.GetFullPath(path.Trim().Trim('"').Replace('/', '\\')).TrimEnd('\\'); } catch { return ""; }
    }

    // ---------------- which program is the game ----------------

    private static readonly string[] SkipDirs =
    {
        "_commonredist", "commonredist", "__installer", "redist", "redistributables", "directx", "vcredist", "dotnet", "support",
        "easyanticheat", "battleye", "engine", "monobleedingedge", "crashpad", "crashreporter", "tools", "sdk", "docs", "soundtrack",
    };
    private const int MaxDepth = 5;
    private const int MaxExes = 200;

    /// <summary>
    /// The program that is the game: the names of installers, crash reporters and launchers are
    /// left out; an Unreal "…-Shipping" program wins (the small one beside the folder only starts
    /// it), then a name close to the game's, then the largest file.
    /// </summary>
    public static string? PickExe(string folder, string gameName)
    {
        var found = new List<(string Path, long Size)>();
        void Walk(string dir, int depth)
        {
            if (found.Count >= MaxExes) return;
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.exe"))
                {
                    if (GameMatcher.IsHelper(GameRule.ProcessOf(f.Name))) continue;
                    found.Add((f.FullName, f.Length));
                    if (found.Count >= MaxExes) return;
                }
                if (depth >= MaxDepth) return;
                foreach (var d in new DirectoryInfo(dir).EnumerateDirectories())
                {
                    if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;   // never out of the game's folder
                    if (SkipDirs.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    Walk(d.FullName, depth + 1);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        Walk(folder, 0);
        // Valve's older engine brings its map and model tools along in "bin", larger than the game's own program
        if (found.Any(f => GameRule.ProcessOf(f.Path).Equals("studiomdl", StringComparison.OrdinalIgnoreCase)))
            found.RemoveAll(f => Path.GetFileName(Path.GetDirectoryName(f.Path)!).Equals("bin", StringComparison.OrdinalIgnoreCase));
        if (found.Count == 0) return null;
        string key = Letters(gameName);
        int Score((string Path, long Size) f)
        {
            string n = GameRule.ProcessOf(f.Path);
            if (n.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase)) return 3;
            string l = Letters(n);
            string bare = l.TrimEnd("0123456789".ToCharArray());   // wallpaper64, game32
            return key.Length >= 3 && (l.Length >= 3 && (key.Contains(l) || l.Contains(key)) || bare.Length >= 3 && key.Contains(bare)) ? 2 : 1;
        }
        return found.OrderByDescending(Score).ThenByDescending(f => f.Size).First().Path;
    }

    private static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    // ---------------- Steam: libraryfolders.vdf → appmanifest_*.acf ----------------

    private static string? SteamRoot()
    {
        using var user = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (user?.GetValue("SteamPath") is string p && Directory.Exists(p)) return p;
        using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
        return machine?.GetValue("InstallPath") as string;
    }

    private static readonly Regex VdfPair = new("\"([^\"]+)\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

    // Steam's list holds more than games: the shared runtimes, Proton, the VR runtime.
    private static bool SteamTool(string id, string name) =>
        id == "228980" || name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Steamworks ", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("SteamVR", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(" Dedicated Server", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(" Soundtrack", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<Found> Steam(string? root)
    {
        if (string.IsNullOrEmpty(root)) yield break;
        var libs = new List<string> { root };
        string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf"), listed = "";
        try { if (File.Exists(vdf)) listed = ReadShared(vdf); } catch (Exception ex) when (NoAccess(ex)) { }   // the first library is still there
        foreach (Match m in VdfPair.Matches(listed))
            if (m.Groups[1].Value.Equals("path", StringComparison.OrdinalIgnoreCase))
                libs.Add(m.Groups[2].Value.Replace(@"\\", @"\"));
        foreach (var lib in libs.Select(Full).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string apps = Path.Combine(lib, "steamapps");
            foreach (var file in FilesIn(apps, "appmanifest_*.acf"))
            {
                string text;
                try { text = ReadShared(file); } catch (Exception ex) when (NoAccess(ex)) { continue; }   // removed or locked just now
                string id = "", name = "", dir = "";
                foreach (Match m in VdfPair.Matches(text))
                {
                    string k = m.Groups[1].Value.ToLowerInvariant(), v = m.Groups[2].Value.Replace(@"\\", @"\").Replace("\\\"", "\"");
                    if (k == "appid" && id.Length == 0) id = v;
                    else if (k == "name" && name.Length == 0) name = v;
                    else if (k == "installdir" && dir.Length == 0) dir = v;
                }
                name = name.Trim();
                if (name.Length == 0 || dir.Length == 0 || SteamTool(id, name)) continue;
                yield return new Found(name, "steam", Path.Combine(apps, "common", dir), null);
            }
        }
    }

    // ---------------- GOG: one registry key per game ----------------

    public static IEnumerable<Found> Gog(RegistryKey machine)
    {
        foreach (var (k, _) in SubKeys(machine, @"SOFTWARE\WOW6432Node\GOG.com\Games"))
        {
            using (k)
            {
                if (k.GetValue("dependsOn") is string dep && dep.Trim().Length > 0) continue;   // an add-on of another game
                if (k.GetValue("gameName") is not string name || k.GetValue("path") is not string path) continue;
                yield return new Found(name, "gog", path, k.GetValue("exe") as string);
            }
        }
    }

    // ---------------- Epic: one JSON file (.item) per installed game ----------------

    public static IEnumerable<Found> Epic(string manifests)
    {
        foreach (var file in FilesIn(manifests, "*.item"))
        {
            Found? g = null;
            try
            {
                using var doc = JsonDocument.Parse(ReadShared(file));
                var o = doc.RootElement;
                string? main = Text(o, "MainGameAppName");
                bool addOn = main is { Length: > 0 } && !main.Equals(Text(o, "AppName"), StringComparison.OrdinalIgnoreCase);
                // the engine and its plugins are in the same list; games carry the category "games"
                bool game = !Prop(o, "AppCategories", JsonValueKind.Array, out var cats)
                            || cats.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games");
                if (!Yes(o, "bIsIncompleteInstall") && !addOn && game && Text(o, "DisplayName") is { Length: > 0 } name && Text(o, "InstallLocation") is { Length: > 0 } dir)
                    g = EpicGame(name, dir, Text(o, "LaunchExecutable"));
            }
            catch (JsonException) { }
            catch (Exception ex) when (NoAccess(ex)) { }
            if (g != null) yield return g;
        }
    }

    /// <summary>
    /// The launcher Epic brought out in 2026 keeps one log instead of the files above, and removes
    /// them when it takes over: installations.jsonl, one JSON object per line, where the last line
    /// of an installation is its present state. The names are in the launcher's catalogue.
    /// </summary>
    public static IEnumerable<Found> EpicNew(string root)
    {
        string log = Path.Combine(root, "installations.jsonl");
        if (!File.Exists(log)) return Array.Empty<Found>();
        var now = new Dictionary<string, (string Dir, string Item, string? Exe)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in ReadShared(log).Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var o = doc.RootElement;
                if (Text(o, "installationId") is not { Length: > 0 } id) continue;   // the first line describes the file
                if (Yes(o, "deleted")) { now.Remove(id); continue; }
                if (Text(o, "parentInstallationId") is { Length: > 0 }) { now.Remove(id); continue; }   // an add-on
                if (Text(o, "platform") is { Length: > 0 } os && !os.Equals("Windows", StringComparison.OrdinalIgnoreCase)) continue;
                if (Text(o, "dir") is not { Length: > 0 } dir) continue;
                // not complete = downloading for the first time, or an update of a game that is there and runs
                if (!Yes(o, "complete") && Text(o, "version") is not { Length: > 0 } && !now.ContainsKey(id)) continue;
                now[id] = (dir, Text(o, "itemId") ?? "", Text(o, "launchExecutable"));
            }
            catch (JsonException) { }   // a line that is being written
        }
        if (now.Count == 0) return Array.Empty<Found>();

        var names = new Dictionary<string, (string? Title, bool Game)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string catalogue = Path.Combine(root, "cache", "prod", "catalog-cache.json");
            if (File.Exists(catalogue))
            {
                using var doc = JsonDocument.Parse(ReadShared(catalogue));
                if (Prop(doc.RootElement, "items", JsonValueKind.Object, out var items))
                    foreach (var i in items.EnumerateObject())
                    {
                        if (!Prop(i.Value, "item", JsonValueKind.Object, out var item)) continue;
                        bool game = !Prop(item, "categories", JsonValueKind.Array, out var cats) || cats.GetArrayLength() == 0
                                    || cats.EnumerateArray().Any(c => Text(c, "path") == "games");
                        names[i.Name] = (Text(item, "title"), game);
                    }
            }
        }
        catch (JsonException) { }   // without the catalogue a game has the name of its folder
        catch (Exception ex) when (NoAccess(ex)) { }

        var list = new List<Found>();
        foreach (var (dir, item, exe) in now.Values)
        {
            bool known = names.TryGetValue(item, out var n);
            if (known && !n.Game) continue;
            list.Add(EpicGame(known && n.Title is { Length: > 0 } t ? t : FolderName(dir), dir, exe));
        }
        return list;
    }

    private static Found EpicGame(string name, string dir, string? exe)
    {
        string? path = exe is { Length: > 0 } && !GameMatcher.IsHelper(GameRule.ProcessOf(exe)) ? Path.Combine(dir, exe.Replace('/', '\\')) : null;
        // Unreal games name their small starter here; the real one is deeper in the folder
        if (path != null && PickExe(dir, name) is { } deep && deep.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase)) path = deep;
        return new Found(name, "epic", dir, path);
    }

    private static bool Prop(JsonElement o, string name, JsonValueKind kind, out JsonElement value)
    {
        value = default;
        return o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out value) && value.ValueKind == kind;
    }
    private static string? Text(JsonElement o, string name) => Prop(o, name, JsonValueKind.String, out var v) ? v.GetString() : null;
    private static bool Yes(JsonElement o, string name) => Prop(o, name, JsonValueKind.True, out _);

    // ---------------- Ubisoft Connect: install folders by number, names in Windows' uninstall list ----------------

    public static IEnumerable<Found> Ubisoft(RegistryKey machine)
    {
        foreach (var (k, id) in SubKeys(machine, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"))
        {
            using (k)
            {
                if (k.GetValue("InstallDir") is not string dir) continue;
                string? name = null;
                foreach (var root in UninstallRoots)
                {
                    using var u = machine.OpenSubKey(root + @"\Uplay Install " + id);
                    name ??= u?.GetValue("DisplayName") as string;
                }
                yield return new Found(name is { Length: > 0 } ? name : FolderName(dir), "ubisoft", dir, null);
            }
        }
    }

    // ---------------- EA app / Origin: one key per game, or its own installer data ----------------

    public static IEnumerable<Found> Ea(RegistryKey machine)
    {
        foreach (var root in new[] { @"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\EA Games", @"SOFTWARE\WOW6432Node\Electronic Arts", @"SOFTWARE\Electronic Arts" })
            foreach (var (k, id) in SubKeys(machine, root))
                using (k)
                    if (k.GetValue("Install Dir") is string dir && dir.Length > 0)
                        yield return new Found(k.GetValue("DisplayName") as string is { Length: > 0 } n ? n : EaTitle(dir) ?? id, "ea", dir, null);
        // Studios with a key of their own (Respawn, BioWare...) are only in Windows' uninstall list, where
        // every EA game is removed by Common Files\EAInstaller\<game>\Cleanup.exe, older ones by <game>\__Installer.
        foreach (var u in Uninstall(machine))
            if (u.Folder.Length > 0 && (u.Command.Contains(@"\__Installer\", StringComparison.OrdinalIgnoreCase) ||
                (u.Command.Contains(@"\EAInstaller\", StringComparison.OrdinalIgnoreCase) && u.Command.Contains("Cleanup.exe", StringComparison.OrdinalIgnoreCase))))
                yield return new Found(EaTitle(u.Folder) ?? u.Name, "ea", u.Folder, null);
    }

    private static string? EaTitle(string folder)
    {
        try
        {
            string xml = Path.Combine(folder, "__Installer", "installerdata.xml");
            if (!File.Exists(xml)) return null;
            var titles = XDocument.Load(xml).Descendants("gameTitle").ToList();
            return (titles.FirstOrDefault(t => (string?)t.Attribute("locale") == "en_US") ?? titles.FirstOrDefault())?.Value.Trim();
        }
        catch { return null; }
    }

    // ---------------- Battle.net: Windows' uninstall list, by Blizzard's own uninstaller ----------------

    public static IEnumerable<Found> BattleNet(RegistryKey machine)
    {
        foreach (var u in Uninstall(machine))
        {
            if (!u.Command.Contains("Blizzard Uninstaller", StringComparison.OrdinalIgnoreCase) &&
                !u.Command.Contains(@"\Battle.net\Agent", StringComparison.OrdinalIgnoreCase)) continue;
            if (u.Name.Equals("Battle.net", StringComparison.OrdinalIgnoreCase) || u.Folder.Length == 0) continue;   // the store itself
            yield return new Found(u.Name, "battlenet", u.Folder, null);
        }
    }

    // ---------------- folders the owner added ----------------

    /// <summary>
    /// A folder of games: every subfolder with a program is one game, named after the folder. A
    /// folder that holds a program itself is one game. A whole disk is not a folder of games, and a
    /// link to somewhere else is not followed.
    /// </summary>
    public static IEnumerable<Found> FromFolder(string folder)
    {
        if (IsDiskRoot(folder)) yield break;
        string dir = Full(folder);
        if (dir.Length == 0 || !Directory.Exists(dir)) yield break;
        var top = new DirectoryInfo(dir);
        if (top.EnumerateFiles("*.exe").Any(f => !GameMatcher.IsHelper(GameRule.ProcessOf(f.Name))))
        {
            yield return new Found(FolderName(dir), FolderStore, dir, null);
            yield break;
        }
        foreach (var d in top.EnumerateDirectories())
        {
            if ((d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0 && d.LinkTarget != null) continue;   // a synced folder (OneDrive) is not a link
            yield return new Found(d.Name, FolderStore, d.FullName, null);
        }
    }

    private static string FolderName(string dir) => Path.GetFileName(Full(dir)) is { Length: > 0 } n ? n : dir;

    // ---------------- registry helpers ----------------

    private static readonly string[] UninstallRoots =
    {
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    private static IEnumerable<(RegistryKey Key, string Name)> SubKeys(RegistryKey root, string path)
    {
        using var parent = root.OpenSubKey(path);
        if (parent == null) yield break;
        foreach (var name in parent.GetSubKeyNames())
        {
            RegistryKey? k = null;
            try { k = parent.OpenSubKey(name); } catch (Exception ex) when (NoAccess(ex)) { }
            if (k != null) yield return (k, name);
        }
    }

    private static IEnumerable<(string Name, string Folder, string Command)> Uninstall(RegistryKey machine)
    {
        foreach (var root in UninstallRoots)
            foreach (var (k, _) in SubKeys(machine, root))
                using (k)
                    if (k.GetValue("DisplayName") is string name && k.GetValue("UninstallString") is string cmd)
                        yield return (name, k.GetValue("InstallLocation") as string ?? "", cmd);
    }

    // ---------------- finding a game by what was typed ----------------

    // Letters that have no plain letter inside them for Windows to take the mark off.
    private const string OddLetters = "łđøıßæœ";
    private static readonly string[] PlainLetters = { "l", "d", "o", "i", "ss", "ae", "oe" };

    /// <summary>
    /// A name as it is compared: small letters without accents, dots and spaces. The rules of the
    /// Windows language stay out of it (in Polish "s" would not find "ś", in Turkish "i" not "I").
    /// </summary>
    private static string Plain(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (!char.IsLetterOrDigit(c)) continue;
            char l = char.ToLowerInvariant(c);
            int odd = OddLetters.IndexOf(l);
            if (odd >= 0) sb.Append(PlainLetters[odd]); else sb.Append(l);
        }
        return sb.ToString();
    }

    /// <summary>Every word typed is somewhere in the game's name or its program's name: "witcher wild", "stalker 2", "prodeus".</summary>
    public static bool Matches(string typed, string name, string process)
    {
        string n = Plain(name), p = Plain(process);
        return typed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Plain).All(w => n.Contains(w, StringComparison.Ordinal) || p.Contains(w, StringComparison.Ordinal));
    }

    // ---------------- programs open right now ----------------

    /// <summary>One open program: Likely = it sits where stores keep their games, or was played before.</summary>
    public sealed record Open(string Name, string Process, string? Path, bool Likely);

    // Programs with a window that are never a game. A game missing here only shows one line too many.
    private static readonly string[] NotGames =
    {
        "explorer", "ghostdeck", "applicationframehost", "textinputhost", "systemsettings", "taskmgr", "mmc", "regedit", "notepad", "notepad++",
        "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "iexplore", "msedgewebview2", "claude", "code", "devenv", "rider64", "phpstorm64",
        "idea64", "pycharm64", "webstorm64", "windowsterminal", "powershell", "pwsh", "cmd", "conhost", "discord", "teams", "ms-teams", "slack",
        "whatsapp", "telegram", "signal", "zoom", "skype", "outlook", "olk", "thunderbird", "winword", "excel", "powerpnt", "onenote", "acrobat",
        "acrord32", "spotify", "vlc", "obs64", "steam", "steamwebhelper", "epicgameslauncher", "galaxyclient", "upc", "ubisoftconnect", "eadesktop",
        "origin", "battle.net", "xboxpcapp", "gamebar", "nvidia app", "nvcontainer", "msi center", "msicenter", "dragoncenter", "msi.centralserver",
        "msiafterburner", "rtss", "hwinfo64", "photoshop", "gimp-2.10", "blender", "7zfm", "winrar", "totalcmd64", "filezilla", "calc", "calculatorapp",
        "photos", "mspaint", "snippingtool", "phoneexperiencehost", "widgets", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "lockapp",
    };

    private static readonly string[] GamePlaces =
    {
        @"\steamapps\common\", @"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\XboxGames\", @"\Ubisoft Game Launcher\games\",
        @"\EA Games\", @"\Origin Games\", @"\Games\", @"\Riot Games\", @"\Gry\",
    };

    /// <summary>Programs with a window of their own, the likely games first. Known tools and everything of Windows are left out.</summary>
    public static List<Open> OpenPrograms(AppSettings s)
    {
        var played = new HashSet<string>(GameSessions.All().Select(g => g.Process), StringComparer.OrdinalIgnoreCase);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        var list = new List<Open>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero || p.Id == Environment.ProcessId) continue;
                    string proc = p.ProcessName;
                    if (NotGames.Contains(proc, StringComparer.OrdinalIgnoreCase)) continue;
                    string? path = GameWatch.PathOf(p.Id);
                    if (path != null && path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(path ?? proc)) continue;
                    bool likely = played.Contains(proc) || path != null &&
                        (GamePlaces.Any(g => path.Contains(g, StringComparison.OrdinalIgnoreCase)) ||
                         s.GameScanFolders.Any(f => path.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) ||
                         Last?.Any(g => path.StartsWith(g.Folder + "\\", StringComparison.OrdinalIgnoreCase)) == true);
                    list.Add(new Open(NameOf(path, proc), proc, path, likely));
                }
                catch (InvalidOperationException) { }              // it closed while we were looking
                catch (System.ComponentModel.Win32Exception) { }   // a protected system program
            }
        }
        return list.OrderByDescending(o => o.Likely).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// A readable name for a program: the found game it belongs to, the store's folder it sits in,
    /// what the file says about itself, or the program's name.
    /// </summary>
    public static string NameOf(string? path, string process)
    {
        if (path != null)
        {
            if (Last?.FirstOrDefault(g => path.StartsWith(g.Folder + "\\", StringComparison.OrdinalIgnoreCase)) is { } known) return known.Name;
            foreach (var place in new[] { @"\steamapps\common\", @"\Epic Games\", @"\GOG Games\", @"\XboxGames\", @"\EA Games\" })
            {
                int i = path.IndexOf(place, StringComparison.OrdinalIgnoreCase);
                if (i < 0) continue;
                string rest = path[(i + place.Length)..];
                int cut = rest.IndexOf('\\');
                if (cut > 0) return rest[..cut];
            }
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                foreach (var n in new[] { v.ProductName, v.FileDescription })
                    if (n?.Trim() is { Length: >= 2 and <= 60 } t && !t.Equals("Unity", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("UnrealEngine", StringComparison.OrdinalIgnoreCase)
                        && !t.Contains("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase)) return t;
            }
            catch { }   // no version data: the program's name does
        }
        return Pretty(process);
    }

    /// <summary>"SystemReShock-Win64-Shipping" → "SystemReShock"; "Bridge_Constructor_Portal" → "Bridge Constructor Portal".</summary>
    public static string Pretty(string process)
    {
        string n = Regex.Replace(process, @"[-_ ]?(Win64|Win32|WinGDK)[-_ ]?(Shipping|Test|Development)$", "", RegexOptions.IgnoreCase);
        n = n.Replace('_', ' ').Trim();
        return n.Length == 0 ? process : n;
    }
}
