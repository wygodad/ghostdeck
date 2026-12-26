using System.IO.Compression;
using System.Management;
using System.Text;

namespace GhostDeck;

/// <summary>
/// One-zip diagnostic package (#30): report.txt, a read-only EC dump (or the exact failure it
/// produced - that failure IS diagnostic data, see #48), the vendor WMI blocks, the WMI
/// plumbing behind the EC interface (#56), and copies of settings/changelog/errors. Shared by
/// the Settings button and CLI --diag; collection is strictly read-only.
/// </summary>
public static class Diagnostics
{
    // the panel's identifier (a model, not a serial number) decides whether the OverDrive switch is offered
    private static string OverDriveLine()
    {
        string? id = PanelOverDrive.PanelId();
        string line = $"Built-in screen: {id ?? "not active"}   OverDrive panel group: {PanelOverDrive.GroupOf(id)}";
        if (Ec.OnBackupPath) return line;
        static string Say(bool? v, string yes, string no) => v is { } b ? b ? yes : no : "not read";
        try { return line + $"   laptop: {Say(Ec.GetOverDriveSupported(), "supported", "not supported")}, {Say(Ec.GetOverDrive(), "on", "off")}"; }
        catch { return line; }
    }

    /// <summary>Write the package to <paramref name="path"/>. Throws on an IO failure.</summary>
    public static void Save(string path, string appVersion, string firmware, string model, string tier)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var sb = new StringBuilder();
        sb.AppendLine("=== GhostDeck diagnostic package ===");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm}  (read-only, no EC writes)");
        sb.AppendLine($"App version: {appVersion}");
        sb.AppendLine($"EC firmware: {(firmware.Length > 0 ? firmware : "-")}");
        sb.AppendLine($"Detected model: {model}   Tier: {tier}");
        if (Ec.OnBackupPath) sb.AppendLine("EC path: backup WMI path (data blocks), read-only in this build");
        sb.AppendLine($"Windows: {Environment.OSVersion.VersionString}   64-bit: {Environment.Is64BitOperatingSystem}");
        sb.AppendLine(OverDriveLine());
        sb.AppendLine(TrueColor.DiagLine());   // roadmap #119: version, path, running, recorded profile, exe hash (triage only)
        sb.AppendLine();
        sb.AppendLine("Contents: ec-dump.txt (read-only EC snapshot, or the exact error it produced),");
        sb.AppendLine("wmi-interface.txt (schema registration and its source file), gpu-switch.txt (what the");
        sb.AppendLine("laptop reports about its graphics switch, read only), settings.json,");
        sb.AppendLine("changelog.json, errors.log (only when it exists).");
        sb.AppendLine("settings.json, changelog.json and errors.log are cleaned copies. Left out: the disk write");
        sb.AppendLine("alert's list of exceptions and the text of its entries (program names, folders, file paths),");
        sb.AppendLine("the list of games, the folders with games, the text of the entries about games and the game's");
        sb.AppendLine("name in the file name of an FPS snapshot, and every file and folder path in errors.log.");
        sb.AppendLine("Names you gave yourself stay as they are: scenes, fan-curve presets and crosshair presets.");
        AddText(zip, "report.txt", sb.ToString());

        string dump;
        try
        {
            var d = Ec.DumpAll();
            var ds = new StringBuilder();
            for (int r = 0; r < 256; r += 16)
            {
                ds.Append($"{r:X2}: ");
                for (int i = 0; i < 16; i++) ds.Append($"{d[r + i]:X2} ");
                ds.AppendLine();
            }
            dump = ds.ToString();
        }
        catch (Exception ex)
        {
            dump = "EC dump failed: " + AppLifecycle.DescribeEcFailure(ex) + "\r\nRaw error: " + ex.Message;
        }
        AddText(zip, "ec-dump.txt", dump);
        AddText(zip, "msi-wmi-blocks.txt", MsiTelemetry.Dump());   // (#48) telemetry-mode triage
        AddText(zip, "wmi-interface.txt", WmiInterfaceInfo());     // (#56) schema/plumbing triage
        AddText(zip, "gpu-switch.txt", GpuSwitchText());           // what the laptop reports about its graphics switch (read only)

        // settings.json, changelog.json and errors.log go in as cleaned copies, never as the files
        // themselves: the package is made to be attached to a report. The disk write alert leaves folder
        // paths (with the Windows account's name in them), program names and file paths in the first two,
        // the games list leaves names and paths there, and an error's text can name a file. A file that
        // cannot be cleaned is left out, and the package says so, rather than sent as it is.
        foreach (var (name, clean) in new (string, Func<string, string>)[]
                 { ("settings.json", CleanSettings), ("changelog.json", CleanChangeLog), ("errors.log", AppLifecycle.WithoutPaths) })
        {
            var p = Path.Combine(AppSettings.Dir, name);
            if (!File.Exists(p)) continue;
            try { AddText(zip, name, clean(File.ReadAllText(p))); }
            // the kind of error only: an error's own text can carry the file's path, with the Windows account's name in it
            catch (Exception ex) { AddText(zip, name + ".left-out.txt", name + " was left out of this package: it could not be read and cleaned (" + ex.GetType().Name + ")."); }
        }
        var pathTest = Path.Combine(AppSettings.Dir, "backup-path-test.txt");
        if (File.Exists(pathTest)) zip.CreateEntryFromFile(pathTest, "backup-path-test.txt");
    }

    /// <summary>
    /// The settings file as it goes into the package: the list of programs and folders the disk
    /// write alert leaves alone, the list of games and the folders with games are each replaced by
    /// how many entries they have. Throws when the text is not the settings' JSON (the caller then
    /// leaves the file out).
    /// </summary>
    internal static string CleanSettings(string json)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ?? throw new InvalidDataException("not a JSON object");
        // whatever the field holds, it does not go out: a list is replaced by its length, anything else (a file edited by hand) by a note
        foreach (var field in new[] { nameof(AppSettings.DiskAlertSkip), nameof(AppSettings.GameRules), nameof(AppSettings.GameScanFolders) })
            if (root.ContainsKey(field))
                root[field] = new System.Text.Json.Nodes.JsonArray(root[field] is System.Text.Json.Nodes.JsonArray list
                    ? $"({list.Count} entries, left out of the diagnostic package)" : "(left out of the diagnostic package)");
        // where the recovery bundle of the graphics mode switch was saved (a folder the owner picked,
        // often with the Windows account's name in it), the checksum of the firmware variable, and
        // the mark of this Windows installation the consent is tied to
        foreach (var field in new[] { nameof(AppSettings.GpuSwitchBundleDir), nameof(AppSettings.GpuSwitchBundleHash), nameof(AppSettings.GpuSwitchConsentMachine) })
            if (root[field] is System.Text.Json.Nodes.JsonValue value && (!value.TryGetValue(out string? text) || text.Length > 0))
                root[field] = "(left out of the diagnostic package)";
        return root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// The change history as it goes into the package: an entry of the disk write alert keeps its
    /// time and its kind, and loses its text (a program's name, a folder, a file's path), and so does
    /// one of a game. The FPS snapshot's file is named after the game it was taken in: that name goes
    /// out of the entry, the date stays. Throws when the text is not the history's JSON.
    /// </summary>
    internal static string CleanChangeLog(string json)
    {
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<LogEntry>>(json) ?? throw new InvalidDataException("not a list of entries");
        for (int i = 0; i < entries.Count; i++)
            entries[i] = entries[i].Source switch
            {
                ChangeSource.Disk => entries[i] with { Detail = "(disk write alert: details left out of the diagnostic package)", Result = "" },
                ChangeSource.Game => entries[i] with { Detail = "(game: details left out of the diagnostic package)", Result = "" },
                _ => entries[i] with { Detail = NoGameName(entries[i].Detail), Result = NoGameName(entries[i].Result) },
            };
        return System.Text.Json.JsonSerializer.Serialize(entries);
    }

    private static string NoGameName(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text ?? "", @"(ghostdeck-fps-snapshot)-.*?(-\d{8}-\d{6}\.txt)", "$1-(game)$2");

    /// <summary>
    /// The WMI plumbing behind the EC interface (discussion #56): the probe verdict, whether
    /// the MSI_ACPI schema is registered, where Windows says it comes from, whether the vendor
    /// schema file is deployed and signed, and the ACPI-WMI mapper devices. Answers "why is
    /// this machine unsupported" from one zip instead of a round of scripts. Read-only.
    /// </summary>
    private static string GpuSwitchText()
    {
        try { return GpuSwitchInfo.Report(GpuSwitchInfo.Read(false)); }
        catch (Exception ex) { return "Graphics mode switch: not read (" + ex.Message + ")"; }
    }

    private static string WmiInterfaceInfo()
    {
        var sb = new StringBuilder();
        void Line(string label, Func<string> get)
        {
            try { sb.AppendLine(label + get()); }
            catch (Exception ex) { sb.AppendLine(label + "query failed: " + ex.Message); }
        }

        var probe = Ec.ProbeFirmwareWithOwn();
        sb.AppendLine($"Firmware probe: {probe.Status}"
                      + (probe.Firmware.Length > 0 ? $"  ({probe.Firmware})" : "")
                      + (probe.Error != null ? $"  [{probe.Error.GetType().Name}: {probe.Error.Message}]" : ""));
        // Which description of the method interface the probe went through: the vendor's, or
        // GhostDeck's own (Core/OwnSchema.cs), and whether ours is in Windows at all
        sb.AppendLine("Classes in use: " + (Ec.OnOwnClasses
            ? $"GhostDeck's own ({OwnSchema.AcpiClass}, {OwnSchema.PackageClass})"
            : "the vendor's (MSI_ACPI, Package_32)")
            + (OwnSchema.OnlyOwn ? "  [test switch --own-wmi-only]" : ""));
        Line("GhostDeck's own classes: ", OwnSchema.Describe);
        // Checked when the method interface is refused or not registered in Windows (see Ec.TryBackupPath)
        var bp = Ec.LastBackupProbe;
        sb.AppendLine("Backup path (data blocks): " + (bp == null
            ? "not checked"
            : $"{(bp.Active ? "ACTIVE" : "not active")} - {bp.Detail}  [BIOS {(bp.Bios.Length > 0 ? bp.Bios : "-")}]"));
        if (bp is { Active: true, Device: { } bdev })
            Line("Backup path readings: ", () =>
            {
                Ec.TryReadHw(bdev, out var hw);
                return $"shift=0x{Ec.ReadByte(bdev.ShiftMode):X2}, fan=0x{Ec.ReadByte(bdev.FanMode):X2}, profile={Ec.GetCurrent(bdev)}, "
                     + $"cpuTemp={hw.CpuTemp}, gpuTemp={hw.GpuTemp}, cpuDuty={hw.CpuFan}, gpuDuty={hw.GpuFan}, cpuRpm={hw.CpuRpm}, gpuRpm={hw.GpuRpm}";
            });
        sb.AppendLine();

        Line("MSI_ACPI class: ", () =>
        {
            using var cls = new ManagementClass(@"root\wmi", "MSI_ACPI", null);
            cls.Get();
            return $"present, methods={cls.Methods.Count}";
        });
        Line("MSI_ACPI instances: ", () =>
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName FROM MSI_ACPI");
            var names = s.Get().Cast<ManagementBaseObject>()
                .Select(o => o["InstanceName"]?.ToString() ?? "?").ToList();
            return $"{names.Count}  [{string.Join(", ", names)}]";
        });
        Line("Schema source (WDMClassesOfDriver): ", () =>
        {
            using var s = new ManagementObjectSearcher(@"root\wmi",
                "SELECT ClassName, Driver FROM WDMClassesOfDriver WHERE ClassName='MSI_ACPI' OR ClassName='Package_32'");
            var rows = s.Get().Cast<ManagementBaseObject>()
                .Select(o => $"{o["ClassName"]} <- {o["Driver"]}").ToList();
            return rows.Count > 0 ? string.Join("; ", rows) : "no rows";
        });
        Line("WmiAcpi MofImagePath: ", () =>
            Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WmiAcpi",
                "MofImagePath", null) as string ?? "(not set)");
        Line("msiapcfg.dll: ", () =>
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                                 "SysWOW64", "msiapcfg.dll");
            if (!File.Exists(p)) return "NOT PRESENT (" + p + ")";
            var fi = new FileInfo(p);
            var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(p);
            string signer;
            try { signer = Authenticode.SignerName(p) ?? "(unsigned or unreadable)"; }
            catch { signer = "(unsigned or unreadable)"; }
            return $"present, size={fi.Length}, fileVersion={vi.FileVersion}, signer={signer}";
        });
        Line("PNP0C14 devices: ", () =>
        {
            using var s = new ManagementObjectSearcher(
                "SELECT DeviceID, Status, Service FROM Win32_PnPEntity WHERE DeviceID LIKE '%PNP0C14%'");
            var rows = s.Get().Cast<ManagementBaseObject>()
                .Select(o => $"{o["DeviceID"]} status={o["Status"]} service={o["Service"]}").ToList();
            return rows.Count > 0 ? string.Join("; ", rows) : "none";
        });
        return sb.ToString();
    }

    private static void AddText(ZipArchive zip, string name, string content)
    {
        var e = zip.CreateEntry(name);
        using var w = new StreamWriter(e.Open());
        w.Write(content);
    }
}
