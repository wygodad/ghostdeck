using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDeck;

/// <summary>
/// Raised when something asks the backup WMI path for a register it does not carry, or for a
/// write this build does not perform there. Derives from InvalidOperationException so the
/// periodic-sampling guards (Ec.TryReadHw) treat it as a missing sample, not a crash.
/// </summary>
public sealed class EcPathException : InvalidOperationException
{
    public EcPathException(string message) : base(message) { }
}

/// <summary>
/// The backup WMI path: MSI's data blocks in root\wmi (`MSI_System`, `MSI_CPU`, `MSI_VGA`,
/// `MSI_AP`, ...). On firmware that refuses the `MSI_ACPI` method interface these blocks are
/// still served by the firmware (TECHNICAL §81), each as instances `ACPI\PNP0C14\0_N` whose
/// value sits in a property named after the class. A slot is addressed as class[index] - the
/// index the firmware itself uses.
///
/// This class is the transport only. <see cref="Write"/> stores one slot and decides nothing:
/// which slots may be written, with which values and when is decided in Ec (BackupWrite),
/// the single caller.
///
/// MSIPS_BLOCKS_FILE=&lt;msi-wmi-blocks.txt&gt; replays a saved block dump instead of querying
/// WMI, and MSIPS_BLOCKS_BIOS supplies the BIOS version string to go with it (this-machine
/// testing hook, same spirit as MSIPS_FORCE_FIRMWARE). In a replay a write lands in the
/// in-memory copy of the dump; MSIPS_BLOCKS_STUCK=1 makes the copy ignore writes, which is how
/// a firmware that accepts a write and keeps the old value looks from here.
/// </summary>
public static class EcBlocks
{
    // Blocks read by the diagnostic dump. MSI_Software is not among them: it holds text rather
    // than readings, and has its own read below (ReadEcVersion, MSI_Software dump section).
    private static readonly string[] DumpClasses =
    {
        "MSI_CPU", "MSI_VGA", "MSI_System", "MSI_AP", "MSI_Power",
        "MSI_Master_Battery", "MSI_Slave_Battery", "MSI_Device",
    };

    private static readonly HashSet<string> KnownClasses =
        new(DumpClasses, StringComparer.Ordinal);

    public static bool IsKnownClass(string cls) => KnownClasses.Contains(cls);

    /// <summary>Value property of a block class: the class name without its "MSI_" prefix.</summary>
    private static string Prop(string cls) => cls[4..];

    // One WQL query returns every instance of a block, so a tick that needs three slots of
    // MSI_CPU costs one query, not three. Entries live for a second - shorter than the 3 s poll,
    // long enough for the reads that belong to one sample.
    private static readonly Dictionary<string, (long At, Dictionary<int, int> Values)> _cache = new();
    private static readonly object _lock = new();
    private const int CacheMs = 1000;

    private static readonly string? ReplayFile = Environment.GetEnvironmentVariable("MSIPS_BLOCKS_FILE");
    public static bool Replaying => !string.IsNullOrEmpty(ReplayFile) && File.Exists(ReplayFile);

    /// <summary>Every instance of one block: index -> value. Throws what WMI throws.</summary>
    public static Dictionary<int, int> ReadClass(string cls)
    {
        if (!IsKnownClass(cls)) throw new EcPathException("Unknown data block " + cls);
        lock (_lock)
        {
            long now = Environment.TickCount64;
            if (_cache.TryGetValue(cls, out var hit) && now - hit.At < CacheMs) return hit.Values;
            var values = Replaying ? ReplayClass(cls) : QueryClass(cls);
            _cache[cls] = (now, values);
            return values;
        }
    }

    private static Dictionary<int, int> QueryClass(string cls)
    {
        var values = new Dictionary<int, int>();
        string prop = Prop(cls);
        using var searcher = new ManagementObjectSearcher(@"root\wmi", $"SELECT InstanceName, {prop} FROM {cls}");
        foreach (ManagementObject o in searcher.Get())
            using (o)
            {
                if (IndexOf(o["InstanceName"]?.ToString()) is not { } idx) continue;
                var v = o[prop];
                if (v != null) values[idx] = Convert.ToInt32(v);
            }
        return values;
    }

    /// <summary>Instance names end with "_&lt;index&gt;".</summary>
    private static int? IndexOf(string? instanceName)
    {
        if (string.IsNullOrEmpty(instanceName)) return null;
        int us = instanceName.LastIndexOf('_');
        return us >= 0 && int.TryParse(instanceName[(us + 1)..], out int idx) ? idx : null;
    }

    /// <summary>One slot. Throws EcPathException when the block does not carry that index.</summary>
    public static int Read(BlockRef r) =>
        ReadClass(r.Class).TryGetValue(r.Index, out int v)
            ? v
            : throw new EcPathException($"{r} is not served by this firmware");

    /// <summary>
    /// A tachometer on the blocks: a byte pair whose low byte is the slot itself and whose high
    /// byte is the next instance (MSI_AP[3]:[2] for the CPU fan, [5]:[4] for the GPU fan), the way
    /// the vendor's own fan routine reads it (TECHNICAL 16). RPM = RpmConst / the value.
    /// </summary>
    public static int ReadPair(BlockRef r) => (Read(r with { Index = r.Index + 1 }) << 8) | Read(r);

    /// <summary>
    /// The EC firmware version from the MSI_Software block ("17G1EMS1.102"), or "" when the
    /// block is absent or holds no version. One character per slot, in the layout the EC keeps
    /// at 0xA0 on newer boards: version, date, time (measured on a GS75 Stealth 8SE, slots
    /// 6-33 = "17G1EMS1.102" "01252019" "09:14:25"). The firmware flags this block "expensive",
    /// so Windows calls its enable routine before the read; on that machine the other blocks
    /// carry the same flag and the read showed no side effect.
    /// </summary>
    public static string ReadEcVersion()
    {
        try { return ParseEcVersion(Replaying ? ReplayClass("MSI_Software") : QuerySoftware()); }
        catch { return ""; }
    }

    private static Dictionary<int, int> QuerySoftware()
    {
        var values = new Dictionary<int, int>();
        using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM MSI_Software");
        searcher.Options.Timeout = TimeSpan.FromSeconds(10);
        foreach (ManagementObject o in searcher.Get())
            using (o)
            {
                if (IndexOf(o["InstanceName"]?.ToString()) is not { } idx) continue;
                foreach (PropertyData p in o.Properties)
                {
                    if (p.Name is "InstanceName" or "Active" || p.Value == null || p.IsArray) continue;
                    values[idx] = Convert.ToInt32(p.Value);
                    break;
                }
            }
        return values;
    }

    /// <summary>Finds the version in the block's characters: eight letters or digits, a dot, three more.</summary>
    public static string ParseEcVersion(IReadOnlyDictionary<int, int> slots)
    {
        var text = new string(slots.OrderBy(kv => kv.Key).Select(kv => kv.Value is >= 32 and <= 126 ? (char)kv.Value : '.').ToArray());
        var m = Regex.Match(text, @"(?<![0-9A-Z])[0-9A-Z]{8}\.[0-9A-Z]{3}");
        return m.Success ? m.Value : "";
    }

    /// <summary>Drop cached block values (after sleep/resume the first sample must be fresh).</summary>
    public static void DropCache() { lock (_lock) _cache.Clear(); }

    // ---------------- layout fingerprint ----------------
    // Three boards of three generations (Delta 15 A5EFK, GF65 Thin 10UE, GS75 Stealth 8SE)
    // answered with the same instance count in every block and the same constant markers.
    // A machine that shows this fingerprint is READ in that layout - fan duty and tachometers
    // in the monitoring-only mode, the report wizard's snapshots. Writing still needs a model
    // entry: the fingerprint says where the registers are, a recipe says what may go in them.
    // MSI_System[11] is not a marker: on a GS66 Stealth (16V1EMS1, issue #268) it follows the
    // scenario (Silent 5, Balanced 3, Extreme 2, Super Battery 5), so a machine started in
    // Balanced or Extreme failed the check and showed temperatures only.
    private static bool? _layoutKnown;

    public static bool LayoutKnown()
    {
        if (_layoutKnown is { } known) return known;
        bool ok;
        try
        {
            var cpu = ReadClass("MSI_CPU"); var vga = ReadClass("MSI_VGA");
            var sys = ReadClass("MSI_System"); var ap = ReadClass("MSI_AP");
            ok = cpu.Count == 19 && vga.Count == 18 && sys.Count == 21 && ap.Count == 8
                 && cpu.GetValueOrDefault(0) == 13 && sys.GetValueOrDefault(1) == 2
                 && sys.GetValueOrDefault(19) == 226 && ap.GetValueOrDefault(1) == 20;
        }
        catch { ok = false; }
        _layoutKnown = ok;
        return ok;
    }

    /// <summary>
    /// Every slot of the surveyed blocks, read fresh, as "Class[index]" -> value. The report
    /// wizard takes one per scenario on a machine that has no EC image to capture.
    /// </summary>
    public static Dictionary<string, int> Snapshot(Action<int, int>? progress = null)
    {
        DropCache();
        var all = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < DumpClasses.Length; i++)
        {
            string cls = DumpClasses[i];
            try { foreach (var kv in ReadClass(cls).OrderBy(k => k.Key)) all[$"{cls}[{kv.Key}]"] = kv.Value; }
            catch { }   // a block this firmware does not serve is simply absent from the snapshot
            progress?.Invoke(i + 1, DumpClasses.Length);
        }
        return all;
    }

    /// <summary>One slot, read from the firmware now rather than from the one-second cache.</summary>
    public static int ReadFresh(BlockRef r)
    {
        lock (_lock) _cache.Remove(r.Class);
        return Read(r);
    }

    /// <summary>
    /// Store one slot: the instance is found by its index, its value property is set and the
    /// instance is put back - Windows then calls the firmware's write routine for that block
    /// with the index and the value. The value keeps the property's own numeric type.
    /// Internal: Ec.BackupWrite is the only caller and holds every rule about what may be written.
    /// </summary>
    internal static void Write(BlockRef r, byte value)
    {
        if (!IsKnownClass(r.Class)) throw new EcPathException("Unknown data block " + r.Class);
        try
        {
            if (Replaying)
            {
                var block = ReplayClass(r.Class);
                if (!block.ContainsKey(r.Index)) throw new EcPathException($"{r} is not served by this firmware");
                if (Environment.GetEnvironmentVariable("MSIPS_BLOCKS_STUCK") != "1") block[r.Index] = value;
                return;
            }
            string prop = Prop(r.Class);
            using var searcher = new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM {r.Class}");
            foreach (ManagementObject o in searcher.Get())
                using (o)
                {
                    if (IndexOf(o["InstanceName"]?.ToString()) != r.Index) continue;
                    object? cur = o[prop];
                    o[prop] = cur != null ? Convert.ChangeType(value, cur.GetType()) : value;
                    o.Put();
                    return;
                }
            throw new EcPathException($"{r} is not served by this firmware");
        }
        finally
        {
            lock (_lock) _cache.Remove(r.Class);   // the next read of this block comes from the firmware
        }
    }

    // ---------------- BIOS version -> board code ----------------

    /// <summary>SMBIOS BIOS version (e.g. "E16W2IMS.105"), or "" when it cannot be read.</summary>
    public static string BiosVersion()
    {
        var env = Environment.GetEnvironmentVariable("MSIPS_BLOCKS_BIOS");
        if (Replaying && !string.IsNullOrEmpty(env)) return env;
        try
        {
            using var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
            foreach (ManagementObject o in s.Get())
                using (o) return o["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? "";
        }
        catch { }
        return "";
    }

    // MSI BIOS versions read E + <4-character board code> + <three letters> + "." + revision:
    // E16W2IMS.105 (Intel), E15CKAMS.10C (AMD), and on some units another letter pair than
    // "MS", e.g. E16V3INV.102 on a GS66 Stealth 10UH whose EC firmware reads 16V3ENV1 (#415).
    // The EC firmware of the same board reads <board code> + "EMS1" (or that other pair). Only
    // the board code is shared, so only that is extracted.
    private static readonly Regex BiosPattern = new(@"^E([0-9A-Z]{4})[A-Z]{3}\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Board code from a BIOS version string, or null when the string has another shape.</summary>
    public static string? BoardFromBios(string biosVersion)
    {
        var m = BiosPattern.Match(biosVersion ?? "");
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;   // dpi-ok: a board code, not interface text
    }

    // ---------------- diagnostic dump ----------------

    /// <summary>
    /// Raw survey of the vendor blocks for the diagnostic package: every instance with its
    /// index and value (or the exact error the class returned), how long each query took,
    /// the type and access of the value property, whether a single instance can be fetched
    /// by path, and the names of the block routines the firmware declares. Read-only.
    /// </summary>
    public static string Dump()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== MSI WMI vendor blocks (root\\wmi) ===");
        sb.AppendLine("Instance suffix = index inside the block. Read-only survey.");
        if (Replaying) sb.AppendLine("REPLAY of a saved dump: " + ReplayFile);
        sb.AppendLine("BIOS version: " + BiosVersion());
        sb.AppendLine();
        foreach (var cls in DumpClasses)
        {
            sb.Append(cls).Append(':');
            try
            {
                var sw = Stopwatch.StartNew();
                var names = new List<(int Idx, string Name, object? Val)>();
                if (Replaying)
                {
                    foreach (var kv in ReplayClass(cls)) names.Add((kv.Key, $"(replay)_{kv.Key}", kv.Value));
                }
                else
                {
                    using var searcher = new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM {cls}");
                    foreach (ManagementObject o in searcher.Get())
                        using (o)
                        {
                            string name = o["InstanceName"]?.ToString() ?? "?";
                            object? v = null;
                            try { v = o[Prop(cls)]; } catch { }
                            names.Add((IndexOf(name) ?? -1, name, v));
                            if (names.Count >= 64) break;
                        }
                }
                sw.Stop();
                sb.AppendLine($"  ({names.Count} instances, {sw.ElapsedMilliseconds} ms{PropertyInfo(cls)})");
                foreach (var (_, name, v) in names.OrderBy(n => n.Idx))
                    sb.AppendLine($"  {name} -> {Prop(cls)} = {v ?? "(null)"}");
                if (names.Count == 0) sb.AppendLine("  (no instances returned)");
            }
            catch (Exception ex)
            {
                sb.AppendLine();
                sb.AppendLine($"  ERROR: {ex.GetType().Name}: {ex.Message.Trim()}");
            }
            sb.AppendLine();
        }
        sb.AppendLine("MSI_Software:");
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var soft = Replaying ? ReplayClass("MSI_Software") : QuerySoftware();
            sw.Stop();
            sb.AppendLine($"  ({soft.Count} instances, {sw.ElapsedMilliseconds} ms, flagged expensive by the firmware)");
            foreach (var kv in soft.OrderBy(k => k.Key)) sb.AppendLine($"  MSI_Software_{kv.Key} -> Software = {kv.Value}");
            sb.AppendLine("  EC version found: " + (ParseEcVersion(soft) is { Length: > 0 } ver ? ver : "(none)"));
        }
        catch (Exception ex) { sb.AppendLine($"  ERROR: {ex.GetType().Name}: {ex.Message.Trim()}"); }
        sb.AppendLine();
        sb.AppendLine("Single-instance fetch by path (MSI_System index 7): " + SingleInstanceProbe("MSI_System", 7));
        sb.AppendLine("Firmware block routines (DSDT): " + FirmwareRoutines());
        return sb.ToString();
    }

    /// <summary>CIM type and write qualifier of a block's value property, from the schema only.</summary>
    private static string PropertyInfo(string cls)
    {
        if (Replaying) return "";
        try
        {
            using var c = new ManagementClass(@"root\wmi", cls, null);
            c.Get();
            var p = c.Properties[Prop(cls)];
            bool write = false;
            foreach (QualifierData q in p.Qualifiers)
                if (q.Name.Equals("write", StringComparison.OrdinalIgnoreCase)) write = true;
            return $", {Prop(cls)}: {p.Type}, write qualifier: {(write ? "yes" : "no")}";
        }
        catch { return ""; }
    }

    /// <summary>
    /// Can one instance be fetched by its object path, without listing the whole block?
    /// A read; the answer decides how later builds address a single slot.
    /// </summary>
    private static string SingleInstanceProbe(string cls, int index)
    {
        if (Replaying) return "skipped (replay)";
        try
        {
            string? instance = null;
            using (var searcher = new ManagementObjectSearcher(@"root\wmi", $"SELECT InstanceName FROM {cls}"))
                foreach (ManagementObject o in searcher.Get())
                    using (o)
                    {
                        string n = o["InstanceName"]?.ToString() ?? "";
                        if (IndexOf(n) == index) { instance = n; break; }
                    }
            if (instance == null) return "no such instance";
            // inside an object path the backslash is an escape character
            string path = $"{cls}.InstanceName=\"{instance.Replace(@"\", @"\\")}\"";
            var sw = Stopwatch.StartNew();
            using var mo = new ManagementObject(@"root\wmi", path, null);
            mo.Get();
            sw.Stop();
            return $"ok, value={mo[Prop(cls)]}, {sw.ElapsedMilliseconds} ms";
        }
        catch (Exception ex)
        {
            return $"failed: {ex.GetType().Name}: {ex.Message.Trim()}";
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint provider, uint id, byte[]? buffer, uint size);

    /// <summary>
    /// Names of the block routines in the firmware's ACPI table: `WQxx` answers a read of block
    /// xx, `WSxx` a write. Windows hands the table out to any process; nothing is executed.
    /// A name alone proves only that it exists in the table, which is why this is diagnostic
    /// text and never a condition in code.
    /// </summary>
    public static string FirmwareRoutines()
    {
        try
        {
            const uint acpi = 0x41435049, dsdt = 0x54445344;   // 'ACPI', 'DSDT'
            uint size = GetSystemFirmwareTable(acpi, dsdt, null, 0);
            if (size == 0) return "table not available";
            var buf = new byte[size];
            if (GetSystemFirmwareTable(acpi, dsdt, buf, size) == 0) return "table not available";
            string text = Encoding.Latin1.GetString(buf);
            var names = Regex.Matches(text, "W[QS][A-Z0-9][A-Z0-9]").Select(m => m.Value)
                .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (names.Count == 0) return $"none found ({size} bytes)";
            var pairs = names.Where(n => n[1] == 'Q' && names.Contains("WS" + n[2..]))
                .Select(n => n[2..]).ToList();
            return $"{string.Join(", ", names)}  |  read+write pairs: {(pairs.Count > 0 ? string.Join(", ", pairs) : "none")}  ({size} bytes)";
        }
        catch (Exception ex)
        {
            return "failed: " + ex.Message;
        }
    }

    // ---------------- replay of a saved dump (testing hook) ----------------

    private static Dictionary<string, Dictionary<int, int>>? _replay;

    private static Dictionary<int, int> ReplayClass(string cls)
    {
        _replay ??= ParseDump(File.ReadAllLines(ReplayFile!));
        return _replay.TryGetValue(cls, out var v)
            ? v
            : throw new ManagementException("Not supported (class absent from the replayed dump)");
    }

    // "MSI_CPU:" opens a block; "  ACPI\PNP0C14\0_7 -> System = 196" is one instance.
    private static Dictionary<string, Dictionary<int, int>> ParseDump(string[] lines)
    {
        var all = new Dictionary<string, Dictionary<int, int>>(StringComparer.Ordinal);
        Dictionary<int, int>? cur = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var head = Regex.Match(line, @"^(MSI_[A-Za-z_]+):");
            if (head.Success) { cur = all[head.Groups[1].Value] = new(); continue; }
            var m = Regex.Match(line, @"_(\d+) -> \w+ = (\d+)\s*$");
            if (m.Success && cur != null)
                cur[int.Parse(m.Groups[1].Value)] = int.Parse(m.Groups[2].Value);
        }
        // a block that listed no instance at all was not served
        foreach (var k in all.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList()) all.Remove(k);
        return all;
    }
}
