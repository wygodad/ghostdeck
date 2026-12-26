using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhostDeck;

/// <summary>How one switch ended.</summary>
public enum GpuHistoryResult
{
    Applied,      // the laptop started in the mode asked for
    NotApplied,   // the request went to the firmware; after the restart the laptop was in the old mode
    Mismatch,     // after the restart the variable showed neither of the two
    Cancelled,    // withdrawn with "stay in the current mode"
    Stopped,      // stopped before the signal went out; nothing was left changed
}

/// <summary>One switch on this laptop. The start time identifies it: its entry is written once and replaced when the result is known.</summary>
public sealed class GpuHistoryEntry
{
    public DateTime StartedUtc { get; set; }
    public DateTime ResultUtc { get; set; }
    public GpuMode From { get; set; }
    public GpuMode To { get; set; }
    public GpuHistoryResult Result { get; set; }
    public string Firmware { get; set; } = "";
    public string Bios { get; set; } = "";
    public string App { get; set; } = "";
    public string? Detail { get; set; }
}

public interface IGpuHistoryPort
{
    List<GpuHistoryEntry> Load();
    bool Save(List<GpuHistoryEntry> entries);
}

/// <summary>One direction between two modes with what is known about it on this laptop.</summary>
public sealed record GpuDirection(GpuMode From, GpuMode To, GpuHistoryEntry? LastApplied, GpuHistoryEntry? LaterFailure);

/// <summary>
/// The switches made on this laptop, every direction of them: the card shows the table, and a
/// report carries it whole, so a reader sees which directions were confirmed and which nobody
/// tried. Local to the computer (a file of its own next to the settings, never imported).
/// </summary>
/// <summary>The full test of one laptop in two numbers: directions that worked, and directions there are.</summary>
public readonly record struct GpuProgress(int Done, int Total)
{
    public bool Complete => Total > 0 && Done >= Total;
    public int Left => Math.Max(0, Total - Done);
}

public static class GpuHistory
{
    public const int Keep = 200;

    /// <summary>Adds the entry, or replaces the one of the same switch; the oldest go once there are more than <see cref="Keep"/>.</summary>
    public static void Put(List<GpuHistoryEntry> entries, GpuHistoryEntry entry)
    {
        int at = entries.FindIndex(e => e.StartedUtc == entry.StartedUtc);
        if (at >= 0) entries[at] = entry; else entries.Add(entry);
        entries.Sort((a, b) => a.StartedUtc.CompareTo(b.StartedUtc));
        // The oldest go first, but never the entry a direction's state rests on: its last switch
        // that worked and its last failure. A direction switched once, long ago, stays counted.
        while (entries.Count > Keep)
        {
            int drop = entries.FindIndex(e => !Decisive(entries, e));
            if (drop < 0) break;
            entries.RemoveAt(drop);
        }
    }

    private static bool Decisive(List<GpuHistoryEntry> entries, GpuHistoryEntry e)
    {
        bool Failure(GpuHistoryEntry x) => x.Result is GpuHistoryResult.NotApplied or GpuHistoryResult.Mismatch;
        if (e.Result != GpuHistoryResult.Applied && !Failure(e)) return false;
        bool applied = e.Result == GpuHistoryResult.Applied;
        return ReferenceEquals(e, entries.LastOrDefault(x => x.From == e.From && x.To == e.To
            && (applied ? x.Result == GpuHistoryResult.Applied : Failure(x))));
    }

    /// <summary>
    /// Every direction between the modes the laptop offers (three modes: six, two modes: two),
    /// with the last switch that worked and a failure that came after it, if any.
    /// </summary>
    public static List<GpuDirection> Directions(IReadOnlyList<GpuMode> modes, IReadOnlyList<GpuHistoryEntry> entries)
    {
        var list = new List<GpuDirection>();
        foreach (var from in modes)
            foreach (var to in modes)
            {
                if (from == to) continue;
                var mine = entries.Where(e => e.From == from && e.To == to).OrderBy(e => e.StartedUtc).ToList();
                var applied = mine.LastOrDefault(e => e.Result == GpuHistoryResult.Applied);
                var failure = mine.LastOrDefault(e => e.Result is GpuHistoryResult.NotApplied or GpuHistoryResult.Mismatch
                                                      && (applied == null || e.StartedUtc > applied.StartedUtc));
                list.Add(new GpuDirection(from, to, applied, failure));
            }
        return list;
    }

    /// <summary>
    /// How far the laptop's own full test has got: a direction counts when its last switch worked
    /// and nothing failed after it. Complete means every direction between the modes the laptop
    /// offers (six with three modes, two with two).
    /// </summary>
    public static GpuProgress Progress(IReadOnlyList<GpuMode> modes, IReadOnlyList<GpuHistoryEntry> entries)
    {
        var all = Directions(modes, entries);
        return new GpuProgress(all.Count(d => d.LastApplied != null && d.LaterFailure == null), all.Count);
    }

    /// <summary>
    /// The firmware versions the confirmed directions were made on, oldest first, each once. A
    /// full test is the history of the laptop: after a firmware update it still counts, and the
    /// card and the report say which version it was made on instead of implying the new one.
    /// </summary>
    public static IReadOnlyList<(string Firmware, string Bios)> TestedOn(IReadOnlyList<GpuDirection> directions)
    {
        var seen = new List<(string, string)>();
        foreach (var e in directions.Where(d => d.LastApplied != null && d.LaterFailure == null).Select(d => d.LastApplied!).OrderBy(e => e.ResultUtc))
        {
            var pair = (e.Firmware.Trim(), e.Bios.Trim());
            if (pair.Item1.Length + pair.Item2.Length > 0 && !seen.Contains(pair)) seen.Add(pair);
        }
        return seen;
    }

    /// <summary>One pair of versions the way it is shown and reported: "EC 17S1IMS1.114 · BIOS E17S1IMS.114".</summary>
    public static string Versions(string firmware, string bios)
    {
        string ec = firmware.Trim(), b = bios.Trim();
        return ec.Length > 0 && b.Length > 0 ? "EC " + ec + " \u00B7 BIOS " + b : ec.Length > 0 ? "EC " + ec : b.Length > 0 ? "BIOS " + b : "";
    }

    private static string En(GpuMode m) => m switch { GpuMode.Hybrid => "Hybrid", GpuMode.Discrete => "Discrete", _ => "Integrated" };

    /// <summary>The text of a report, in English: the laptop, the versions and the whole table of directions.</summary>
    public static string ReportText(string model, string firmware, string bios, string app, GpuStatus? status,
                                    IReadOnlyList<GpuHistoryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Model: " + model);
        sb.AppendLine("EC firmware: " + firmware);
        sb.AppendLine("BIOS: " + bios);
        sb.AppendLine("GhostDeck: " + app);
        var modes = status?.Modes ?? Array.Empty<GpuMode>();
        if (status != null)
        {
            sb.AppendLine("Switch: " + (status.Family == GpuFamily.ThreeMode ? "new switch, modes offered: " + string.Join(", ", modes.Select(En))
                                        : status.Family == GpuFamily.TwoModeOlder ? "older two-mode switch (read only)" : "none reported"));
            if (status.Endpoint is { } ep) sb.AppendLine("WMI: " + ep.Major + "." + ep.Minor);
            if (status.Var is { } v) sb.AppendLine("Mode byte: 0x" + v.Raw.ToString("X2") + ", variable " + status.VarLength + " bytes");
        }
        sb.AppendLine();
        sb.AppendLine("Directions on this laptop:");
        var directions = Directions(modes, entries);
        foreach (var d in directions)
        {
            string line = En(d.From) + " -> " + En(d.To) + ": ";
            // the date as the owner's clock had it, the same day the card shows
            line += d.LastApplied != null ? "applied " + d.LastApplied.ResultUtc.ToLocalTime().ToString("yyyy-MM-dd") : "not tried";
            if (d.LaterFailure != null)
                line += (d.LastApplied != null ? ", later " : "; ") + (d.LaterFailure.Result == GpuHistoryResult.NotApplied ? "not applied " : "mismatch ")
                        + d.LaterFailure.ResultUtc.ToLocalTime().ToString("yyyy-MM-dd");
            sb.AppendLine(line);
        }
        // the versions the confirmed directions were made on: they can be older than the versions above
        var tested = TestedOn(directions);
        if (tested.Count > 0) sb.AppendLine("Tested on: " + string.Join("; ", tested.Select(t => Versions(t.Firmware, t.Bios).Replace(" \u00B7 ", ", "))));
        int cancelled = entries.Count(e => e.Result == GpuHistoryResult.Cancelled), stopped = entries.Count(e => e.Result == GpuHistoryResult.Stopped);
        if (cancelled + stopped > 0) sb.AppendLine("Withdrawn: " + cancelled + ", stopped before the signal: " + stopped);
        return sb.ToString();
    }
}

/// <summary>The history as a file next to the settings; written to a temporary file first, like the journal.</summary>
public sealed class GpuHistoryFile : IGpuHistoryPort
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath => Path.Combine(AppSettings.Dir, "gpu-switch-history.json");

    // The file was there and could not be opened at the last Load (in use, no access): what was
    // loaded is not the history, so it must not be written back over the file.
    private bool _unread;
    // A reader that only looks (the status command, the model report): a file whose text is not
    // the history stays where it is, and nothing is written.
    private readonly bool _look;

    public GpuHistoryFile(bool look = false) => _look = look;

    public List<GpuHistoryEntry> Load()
    {
        string path = FilePath;
        _unread = false;
        if (!File.Exists(path)) return new List<GpuHistoryEntry>();
        string text;
        try { text = File.ReadAllText(path); }
        catch
        {
            _unread = true;   // not damaged, only out of reach for now: left where it is
            return new List<GpuHistoryEntry>();
        }
        try
        {
            return JsonSerializer.Deserialize<List<GpuHistoryEntry>>(text, Options) ?? new List<GpuHistoryEntry>();
        }
        catch
        {
            // a file whose text is not the history is set aside, not written over: the next save starts a new one
            if (!_look)
                try { File.Move(path, Path.Combine(AppSettings.Dir, "gpu-switch-history.damaged.json"), overwrite: true); } catch { }
            return new List<GpuHistoryEntry>();
        }
    }

    public bool Save(List<GpuHistoryEntry> entries)
    {
        if (_unread || _look) return false;
        string path = FilePath, tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(entries, Options);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch { return false; }
    }
}
