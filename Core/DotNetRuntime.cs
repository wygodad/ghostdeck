using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace GhostDeck;

/// <summary>
/// The .NET Desktop Runtime a GhostDeck release needs, and the one exception to "GhostDeck
/// installs nothing" (TECHNICAL 19.10): when an update needs a newer .NET major than the
/// computer has, the user may choose to install it together with the update. Nothing here
/// runs on its own; the Updates page calls it only after that choice on the .NET card.
///
/// Where the installer comes from: Microsoft's release metadata for the channel
/// (<see cref="MetadataUrl"/>), which names the current Windows Desktop Runtime installer, its
/// download address and its SHA-512. The file is accepted only when the address is an https
/// one on a microsoft.com host, the hash matches, and the Authenticode signature verifies with
/// Microsoft Corporation as the signer. It is downloaded next to the running exe and held open
/// for reading from the check until the installer has finished, for the same reason the update
/// file is (<see cref="Updater"/>): between the check and the run, nothing can swap it.
/// </summary>
public static class DotNetRuntime
{
    /// <summary>Microsoft's release metadata of one .NET channel, e.g. 10.0.</summary>
    public static string MetadataUrl(int major) => $"https://builds.dotnet.microsoft.com/dotnet/release-metadata/{major}.0/releases.json";

    /// <summary>Microsoft's download page of one .NET channel, for "Download .NET myself".</summary>
    public static string DownloadPage(int major) => $"https://dotnet.microsoft.com/download/dotnet/{major}.0";

    private const string InstallerRid = "win-x64";
    private const string InstallerName = "windowsdesktop-runtime-win-x64.exe";
    // Documented switches of the .NET runtime installer: no user interface, no restart.
    private const string InstallerArgs = "/install /quiet /norestart";

    /// <summary>
    /// Whether a GhostDeck build for .NET <paramref name="major"/> would start here: the same
    /// answer the .NET host in the exe gives at launch, as far as it can be read from outside.
    /// The host uses ONE install location (<see cref="HostRoot"/>) and needs two frameworks in
    /// it: Microsoft.WindowsDesktop.App of that major, and the Microsoft.NETCore.App that this
    /// desktop runtime itself asks for in its runtimeconfig.json (the same major.minor, that patch
    /// or a later one). Of several desktop runtimes the host takes the lowest minor version with its
    /// highest patch, and starts no older one when that has no matching other part, so only that one
    /// is judged. Only released versions count (a preview such as 10.0.0-rc.1 is older than
    /// 10.0.0), and only folders holding the framework's deps.json (a folder left half-written by
    /// a failed install does not count either).
    /// </summary>
    public static bool HasDesktop(int major)
    {
        try
        {
            string? root = HostRoot();
            if (root == null || !Directory.Exists(root)) return false;
            var cores = Released(root, "Microsoft.NETCore.App", major).Select(f => f.Version).ToList();
            if (cores.Count == 0) return false;
            var desktops = Released(root, "Microsoft.WindowsDesktop.App", major);
            if (desktops.Count == 0) return false;
            var (ver, dir) = desktops.OrderBy(f => f.Version.Minor).ThenByDescending(f => f.Version).First();
            var need = CoreNeeded(dir) ?? ver;
            return cores.Any(c => c.Major == need.Major && c.Minor == need.Minor && c >= need);
        }
        catch { return false; }
    }

    /// <summary>The released versions of one framework of <paramref name="major"/> in an install location, with their folders.</summary>
    private static List<(Version Version, string Dir)> Released(string root, string name, int major)
    {
        var list = new List<(Version, string)>();
        string dir = Path.Combine(root, "shared", name);
        if (!Directory.Exists(dir)) return list;
        foreach (string sub in Directory.EnumerateDirectories(dir))
        {
            string ver = Path.GetFileName(sub);
            if (ver.Contains('-')) continue;   // a preview or release candidate
            if (Version.TryParse(ver, out var v) && v.Major == major && File.Exists(Path.Combine(sub, name + ".deps.json")))
                list.Add((v, sub));
        }
        return list;
    }

    /// <summary>
    /// The Microsoft.NETCore.App version a Microsoft.WindowsDesktop.App folder asks for in its own
    /// runtimeconfig.json ("framework" or the first of "frameworks"); null when it cannot be read.
    /// </summary>
    private static Version? CoreNeeded(string desktopDir)
    {
        try
        {
            string file = Path.Combine(desktopDir, "Microsoft.WindowsDesktop.App.runtimeconfig.json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("runtimeOptions", out var ro)) return null;
            var fws = new List<JsonElement>();
            if (ro.TryGetProperty("framework", out var one)) fws.Add(one);
            if (ro.TryGetProperty("frameworks", out var many) && many.ValueKind == JsonValueKind.Array) fws.AddRange(many.EnumerateArray());
            foreach (var fw in fws)
                if (fw.TryGetProperty("name", out var n) && n.GetString() == "Microsoft.NETCore.App"
                    && fw.TryGetProperty("version", out var v) && Version.TryParse(v.GetString(), out var ver))
                    return ver;
        }
        catch { }
        return null;
    }

    /// <summary>
    /// The install location the .NET host of an x64 app uses, in the host's own order: the
    /// DOTNET_ROOT_X64 or DOTNET_ROOT environment variable, when its folder exists (the host
    /// passes over one whose folder is missing); else the location registered by the installers
    /// (HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64, InstallLocation, read from the 32-bit
    /// registry view as the host reads it), taken as it is even when that folder is gone, as the
    /// host takes it; else Program Files\dotnet, or Program Files\dotnet\x64 when an x64 app runs
    /// under emulation on ARM64. <see cref="HasDesktop"/> answers no for a place that does not exist.
    /// </summary>
    internal static string? HostRoot()
    {
        foreach (var name in new[] { "DOTNET_ROOT_X64", "DOTNET_ROOT" })
        {
            string? env = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env;
        }
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var k = hklm.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
            if (k?.GetValue("InstallLocation") is string reg && !string.IsNullOrWhiteSpace(reg)) return reg;
        }
        catch { }
        string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        if (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64)
            pf = Path.Combine(pf, "x64");
        return pf;
    }

    // ---- a restart the .NET installer asked for ----
    // After exit code 3010 / 1641 the update waits for a Windows restart, whatever the folders on
    // disk already show. Kept in the settings with the start time of the running Windows, so
    // closing and opening GhostDeck does not forget it and a real restart ends it.

    /// <summary>When the running Windows started, in whole minutes (UTC): changes with every restart, not with sleep.</summary>
    private static long BootMinute() => (DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64)).Ticks / TimeSpan.TicksPerMinute;

    /// <summary>The value to keep in the settings when the installer of .NET <paramref name="major"/> asked for a restart.</summary>
    public static string RestartMark(int major) => $"{major}|{BootMinute()}";

    /// <summary>
    /// Whether <paramref name="mark"/> (from <see cref="RestartMark"/>) still asks for a restart
    /// before .NET <paramref name="major"/> is used: the same .NET and the same Windows start
    /// (two minutes of slack for the clock).
    /// </summary>
    public static bool RestartStillPending(string? mark, int major)
    {
        if (string.IsNullOrEmpty(mark)) return false;
        var parts = mark.Split('|');
        return parts.Length == 2 && int.TryParse(parts[0], out int m) && m == major
            && long.TryParse(parts[1], out long boot) && Math.Abs(boot - BootMinute()) <= 2;
    }

    /// <summary>Which step of <see cref="InstallAsync"/> stopped it.</summary>
    /// <remarks>
    /// <see cref="Step.Restart"/>: the installer finished but reported that Windows must restart
    /// first (exit code 3010, or 1641 when it started the restart itself). The update stops
    /// there, before the exe is swapped: until the restart the new .NET may not be usable, and
    /// a new GhostDeck put in place now could fail to start. After the restart the update is
    /// installed again from the Updates page, and .NET is then already there.
    /// </remarks>
    public enum Step { None, Find, Download, Verify, Install, Missing, Restart }

    /// <summary>The result; <see cref="Detail"/> is English, for the log.</summary>
    public readonly record struct Outcome(Step FailedAt, string Detail)
    {
        public bool Ok => FailedAt == Step.None;
    }

    /// <summary>What Microsoft's metadata says about the current installer of a channel.</summary>
    public readonly record struct Installer(string Version, string Url, string Sha512);

    /// <summary>
    /// The current Windows Desktop Runtime installer of <paramref name="major"/>, from the
    /// metadata text. Null when the text is not that channel's, or names no usable installer.
    /// </summary>
    public static Installer? ParseInstaller(string json, int major)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("channel-version", out var ch) || ch.GetString() != $"{major}.0") return null;
            if (!root.TryGetProperty("releases", out var releases)) return null;
            // newest first by Microsoft's convention; the first release with a desktop installer wins
            foreach (var rel in releases.EnumerateArray())
            {
                if (!rel.TryGetProperty("windowsdesktop", out var wd) || wd.ValueKind != JsonValueKind.Object) continue;
                string ver = wd.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
                if (!wd.TryGetProperty("files", out var files)) continue;
                foreach (var f in files.EnumerateArray())
                {
                    string name = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    string rid = f.TryGetProperty("rid", out var r) ? r.GetString() ?? "" : "";
                    if (name != InstallerName || rid != InstallerRid) continue;
                    string url = f.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                    string hash = f.TryGetProperty("hash", out var h) ? h.GetString() ?? "" : "";
                    if (!TrustedUrl(url) || hash.Length != 128) return null;
                    return new Installer(ver, url, hash);
                }
            }
        }
        catch { }
        return null;
    }

    /// <summary>An https address on a microsoft.com host; nothing else is downloaded.</summary>
    public static bool TrustedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
        (u.Host.Equals("microsoft.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Finds, downloads, checks and runs the .NET <paramref name="major"/> Desktop Runtime
    /// installer, then confirms the runtime is there. <paramref name="progress"/> gets the
    /// download percent, <paramref name="stage"/> "verify" and "install" as those steps start.
    /// Any failure leaves the computer as it was (apart from a runtime the installer itself may
    /// have put in place) and deletes the downloaded file.
    /// </summary>
    public static async Task<Outcome> InstallAsync(int major, IProgress<int>? progress, IProgress<string>? stage)
    {
        // 1. which installer: Microsoft's metadata for the channel
        Installer inst;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GhostDeck-UpdateCheck");
            string json = await http.GetStringAsync(MetadataUrl(major)).ConfigureAwait(false);
            if (ParseInstaller(json, major) is not { } found) return Fail(Step.Find, $"no .NET {major} desktop installer in {MetadataUrl(major)}");
            inst = found;
        }
        catch (Exception ex) { return Fail(Step.Find, ex.Message); }
        AppLifecycle.Note($".NET {major}: installer {inst.Version} from {inst.Url}");

        // 2. download next to the exe (the folder has the exe's own protection, see Updater)
        string dest;
        try { dest = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, $"dotnet-windowsdesktop-runtime-{inst.Version}-win-x64.exe"); }
        catch (Exception ex) { return Fail(Step.Download, ex.Message); }
        var clock = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GhostDeck-UpdateCheck");
            using var resp = await http.GetAsync(inst.Url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            int lastPct = -1;
            await using var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            await using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
            var buf = new byte[81920]; long done = 0; int n;
            using var idle = new CancellationTokenSource();
            while ((n = await Updater.ReadOrStall(src, buf, idle).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n)).ConfigureAwait(false);
                done += n;
                int pct = total > 0 ? (int)(done * 100 / total) : -1;
                if (pct >= 0 && pct != lastPct) { lastPct = pct; progress?.Report(pct); }
            }
            AppLifecycle.Note($".NET {major}: downloaded {done} bytes in {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            TryDelete(dest);
            return Fail(Step.Download, ex.Message);
        }

        // 3. check and run through one read handle that keeps writers out until the installer is done
        stage?.Report("verify");
        FileStream? held = null;
        int exitCode;
        try
        {
            held = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read);
            string sha;
            using (var h = SHA512.Create()) sha = Convert.ToHexString(h.ComputeHash(held));
            if (!sha.Equals(inst.Sha512, StringComparison.OrdinalIgnoreCase))
                return Fail(Step.Verify, "the file's SHA-512 does not match Microsoft's release metadata");
            if (!Authenticode.IsMicrosoft(dest, out string why))
                return Fail(Step.Verify, why);
            AppLifecycle.Note($".NET {major}: installer verified (SHA-512 and {Authenticode.MicrosoftSigner} signature)");

            stage?.Report("install");
            clock.Restart();
            using var p = Process.Start(new ProcessStartInfo(dest, InstallerArgs) { UseShellExecute = false, CreateNoWindow = true });
            if (p == null) return Fail(Step.Install, "the installer did not start");
            using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20)))
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            exitCode = p.ExitCode;
            AppLifecycle.Note($".NET {major}: installer exit code {exitCode} after {clock.ElapsedMilliseconds} ms");
            // 0 = done, 3010 = done, restart required, 1641 = done, restart started by the installer
            if (exitCode is not (0 or 3010 or 1641)) return Fail(Step.Install, $"the installer ended with code {exitCode}");
        }
        catch (Exception ex) { return Fail(Step.Install, ex.Message); }
        finally
        {
            try { held?.Dispose(); } catch { }
            TryDelete(dest);
        }

        // 4. a restart first: the update stops here and is installed again after it
        if (exitCode != 0)
            return Fail(Step.Restart, $"the installer finished with code {exitCode}: Windows must restart before .NET {major} can be used");

        // 5. the runtime the update needs must now be there
        return HasDesktop(major) ? new Outcome(Step.None, "") : Fail(Step.Missing, $"the installer finished, but no .NET {major} desktop runtime was found");

        static Outcome Fail(Step s, string why)
        {
            AppLifecycle.Note($".NET install stopped at {s}: {why}");
            return new Outcome(s, why);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
