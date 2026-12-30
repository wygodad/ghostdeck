namespace GhostDeck;

public enum Tier { Tested, Experimental }

/// <summary>
/// Per-model fan-curve layout (read-only for now). Curve = N points of
/// (temperature threshold, fan speed %) stored in consecutive EC bytes, separate
/// tables for CPU (Fan 1) and GPU (Fan 2). Advanced mode value goes in FanMode.
/// Addresses differ per model; null on a DeviceProfile = no curve support.
/// </summary>
public sealed record FanCurveSpec(
    byte AdvancedModeValue,
    byte CpuTempBase, byte CpuSpeedBase,
    byte GpuTempBase, byte GpuSpeedBase,
    int Points,
    bool Verified = false,    // false = read-only preview (addresses unconfirmed on real hardware)
    bool SingleFan = false,   // true = one fan in the chassis and ONE slider in MSI Center: the
                              // editor shows one curve and the normal writes go to the Fan 1
                              // tables only, the way MSI Center's single slider does (#22, #293).
                              // The Fan 2 tables still exist in the firmware and it reads them
                              // (#224: their factory values set a floor under the one fan); what
                              // the firmware does with the two is what the two-table test
                              // measures (TwoTableTest, TECHNICAL 85). Not a statement that the
                              // Fan 2 tables are unused.
    int MaxFanPct = 150);     // top of the speed scale the editor allows. 150 matches the vendor
                              // tools: MSI Center's Advanced sliders go to 150 % (byte-proven on
                              // 17S1IMS1: Save 150 -> 0x77/0x8F = 0x96) and MControlCenter hard-
                              // codes maximum=150 for every model. Stock curves stay <= 100 %
                              // (some boards ship >100 in the hidden 7th byte we never touch);
                              // built-in presets never exceed 100 - only a deliberate manual drag
                              // reaches the range above. Lower per model here if a board ever
                              // proves to misbehave.

/// <summary>
/// An extra value the shift-mode register accepts on some boards, on top of the three the four
/// profiles use. MSI Center presents it as a switch inside its top performance scenario rather
/// than as a fifth scenario, and the value differs per board, which is why it lives here and not
/// in a constant. Only the value is recorded, because a per-scenario capture proves only that:
/// whether the register accepts it from outside MSI Center, and what else moves with it, is what
/// the Power test measures. <see cref="Name"/> is the label the vendor's own software shows, kept
/// so a report is recognisable to its owner. Null on a DeviceProfile = no such value known.
/// </summary>
public sealed record FourthModeSpec(string Name, byte ShiftValue);

/// <summary>One slot of an MSI WMI data block: the class in root\wmi and the instance index.</summary>
public sealed record BlockRef(string Class, int Index)
{
    public override string ToString() => $"{Class}[{Index}]";
}

/// <summary>
/// Where a model keeps its registers on the backup WMI path - the device's data blocks
/// (`MSI_System`, `MSI_CPU`, `MSI_VGA`, `MSI_AP`), used when the firmware refuses the
/// `MSI_ACPI` method interface (TECHNICAL §81). Every slot is addressed as class[index],
/// which is what the firmware itself indexes by; EC addresses play no part on this path.
/// Recorded per model, from that model's own block dump. Null on a DeviceProfile = the model
/// has no backup path on record and stays temperatures-only when the interface is refused.
/// </summary>
public sealed record BlockPathSpec(
    BlockRef ShiftMode, BlockRef FanMode, BlockRef CpuTemp,
    BlockRef? GpuTemp = null,
    BlockRef? CpuDuty = null, BlockRef? GpuDuty = null,
    BlockRef? CpuRpm = null, BlockRef? GpuRpm = null,
    BlockCurveSpec? CpuCurve = null, BlockCurveSpec? GpuCurve = null,
    // Keyboard-backlight slot, on record per model once its owner has shown it moving with
    // the backlight key (issue #230: MSI_System[8] = 0x80 | level on the GF65 Thin 10UE). The
    // path enables it only when the model's keyboard-backlight register is the EC address
    // that slot stands for (MSI_System[n] = 0xEB + n), so the two maps cannot disagree.
    BlockRef? KbdBacklight = null);

/// <summary>
/// Where one fan's curve table sits inside a data block: <see cref="Count"/> temperature
/// slots from <see cref="TempFirst"/> (the first is the 0-degree anchor) and as many speed
/// slots from <see cref="SpeedFirst"/>. Recorded so the path test can check whether the
/// firmware follows the table; no editor uses it. The slot just below the temperature run
/// holds the firmware's critical-temperature limit and is never part of a table.
/// </summary>
public sealed record BlockCurveSpec(string Class, int TempFirst, int SpeedFirst, int Count)
{
    public BlockRef Temp(int i) => new(Class, TempFirst + i);
    public BlockRef Speed(int i) => new(Class, SpeedFirst + i);
}

/// <summary>
/// Per-model EC definition: firmware match, EC addresses, per-profile recipes, and a tier.
/// Tested = verified on real hardware. Experimental = built from msi-ec's documented
/// shift/fan registers but NOT verified (the "Silent" power-cap behaviour is unconfirmed).
/// Adding a model = one entry below.
/// </summary>
public sealed class DeviceProfile
{
    public required string Name { get; init; }
    public required string[] FirmwarePrefixes { get; init; }
    public Tier Tier { get; init; } = Tier.Tested;

    // EC register addresses (defaults = G2 family / 17S1IMS1)
    public byte ShiftMode { get; init; } = 0xD2;
    public byte FanMode { get; init; } = 0xD4;
    public byte CpuTemp { get; init; } = 0x68;
    public byte GpuTemp { get; init; } = 0x80;
    public byte CpuFan { get; init; } = 0x71;
    public byte GpuFan { get; init; } = 0x89;
    public byte ChargeCtrl { get; init; } = 0xD7;

    // Cooler Boost (max fans) toggle. msi-ec documents this as address 0x98, bit 7 (mask 0x80)
    // across the whole G1/G2 range (msi-ec.c cooler_boost), matching MSI Center's Cooler Boost
    // button. Read-modify-write bit 7 only; fully reversible. See TECHNICAL §17.7.
    public byte CoolerBoost { get; init; } = 0x98;
    public byte CoolerBoostMask { get; init; } = 0x80;

    // Fan tachometer registers (0 = unknown -> RPM not shown). RPM = RpmConst / raw.
    public byte CpuRpmAddr { get; init; }
    public byte GpuRpmAddr { get; init; }
    // Wide (16-bit) tachometers: the EC holds the divisor as a big-endian byte PAIR at
    // addr (high) : addr+1 (low), 0xC8:0xC9 / 0xCA:0xCB on every board so far, and the vendor's
    // own fan routine reads the pair everywhere (TECHNICAL 16, issue #347). A single-byte read
    // of the pair is right only while the high byte is 00 (fans above ~1880 rpm). These fields
    // hold the HIGH-byte address and win over the single-byte fields above (Ec.ReadHw). Models
    // that shipped with the single-byte fields keep them beside the pair, so an app older than
    // 1.37.0 - which knows only those - reads what it read before; models enabled since
    // database 20261209 carry the pair alone.
    public byte CpuRpmAddr16 { get; init; }
    public byte GpuRpmAddr16 { get; init; }
    public FanCurveSpec? FanCurve { get; init; }
    // 480000 is MSI Center's own formula, 60000000 / (raw * 2 * 62.5): the EC counts 62.5 µs ticks
    // between two tacho pulses, two pulses per revolution (TECHNICAL 16, issue #347). 478000 up to
    // 1.45.0 - HWiNFO64's figure, 0.4 % lower.
    public const int DefaultRpmConst = 480000;
    public int RpmConst { get; init; } = DefaultRpmConst;

    public byte FanSilentValue { get; init; } = 0x1D;
    public byte ShiftTurboValue { get; init; } = 0xC4;
    public byte ShiftEcoValue { get; init; } = 0xC2;

    // A fourth shift-mode value this board is known to accept (captured from the vendor software),
    // or null. Nothing writes it yet - it is what the Power test probes. See FourthModeSpec.
    public FourthModeSpec? FourthMode { get; init; }

    // Backup WMI path (data blocks) for units of this model whose firmware refuses the method
    // interface, or null. See BlockPathSpec.
    public BlockPathSpec? BlockPath { get; init; }

    // Community attribution (Models tab "Thanks" column): GitHub login of the person whose
    // report/verification backs this entry, and the issue to link as a thank-you.
    public string Credit { get; init; } = "";
    public string CreditUrl { get; init; } = "";
    // Every report of every thanked person, by login (Models tab: each login lists its own
    // issues). Kept in the order of Credit; tools/model-history.py --check fails when a login in
    // Credit has no entry here.
    public IReadOnlyDictionary<string, int[]> CreditIssues { get; init; } = NoIssues;
    internal static readonly IReadOnlyDictionary<string, int[]> NoIssues = new Dictionary<string, int[]>();

    // Models tab history (yyyy-MM-dd, "" = unknown): first recognised, and first seen as Tested
    // ("" while Experimental). Filled from data/model-history.json (tools/model-history.py), never
    // by hand; carried in the signed database so the growth chart and timeline follow it.
    public string Added { get; internal set; } = "";
    public string TestedOn { get; internal set; } = "";

    public required Dictionary<ProfileId, (byte addr, byte val)[]> Recipes { get; init; }

    public bool Matches(string firmware) =>
        !string.IsNullOrEmpty(firmware) &&
        FirmwarePrefixes.Any(p => firmware.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>The firmware prefix this device matched on, or null. Per-model experimental
    /// write consent is keyed by this exact prefix, so a BIOS update that changes the prefix
    /// lands back on read-only until the owner consents again.</summary>
    public string? MatchedPrefix(string firmware) =>
        string.IsNullOrEmpty(firmware) ? null :
        FirmwarePrefixes.FirstOrDefault(p => firmware.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}

public static class Devices
{
    // Version of the COMPILED tables below. Bump together with any model-data change; the
    // generated data/models.json carries the same number (CI byte-compares a fresh dump
    // against the committed file, so the two cannot drift). A downloaded database is used
    // only when its dataVersion is strictly NEWER than this (anti-rollback, see ModelDb).
    public const int DataVersion = 20270213;

    // A signed, newer database downloaded from the repo (ModelDb.LoadOverride). Null = the
    // compiled tables below are in effect. Volatile because it is applied on the UI thread and
    // read from the sampling and page-refresh threads.
    private static volatile ModelDb.Parsed? _override;

    /// <summary>
    /// Put a downloaded database in effect. Returns false when it is not newer than what is
    /// already effective: the anti-rollback lives HERE because the database is applied from
    /// several places (startup, the periodic check, the Models tab, the Settings button) and two
    /// of them racing must never walk the tables backwards.
    /// </summary>
    public static bool ApplyOverride(ModelDb.Parsed parsed)
    {
        if (parsed.DataVersion <= EffectiveDataVersion) return false;
        ModelHistory.Apply(parsed.Models, onlyMissing: true);   // a database from before the dates
        _override = parsed;
        return true;
    }
    public static bool UsingOverride => _override != null;
    public static int EffectiveDataVersion => _override?.DataVersion ?? DataVersion;

    /// <summary>The database in effect: the downloaded override when active, else the compiled tables.</summary>
    public static IReadOnlyList<DeviceProfile> All => _override?.Models ?? BuiltIn;

    // Wire-format accessors for ModelDb.Dump (always the COMPILED tables, never the override).
    internal static IReadOnlyDictionary<string, byte> KbdBacklightRef => KbdBacklightMap;
    internal static IReadOnlyCollection<string> NoWebcamCtrlRef => NoWebcamCtrl;
    internal static IReadOnlyDictionary<string, (byte Addr, bool Invert)> FnWinSwapRef => FnWinSwapMap;
    internal static IReadOnlyCollection<string> GpuSwitchRef => GpuSwitchConfirmed;

    // Generic recipe set from documented msi-ec shift_mode + fan_mode (+ optional super_battery).
    // Used for EXPERIMENTAL models. Note: does NOT include our tested model's undocumented
    // 0x34 power-cap co-flag — so on these models "Silent" may not cap power the same way.
    /// <summary>
    /// Standard recipe plus ONE extra register written per profile. Used where a board needs a
    /// vendor byte that the shared recipe does not carry - today only the power-management byte
    /// 0xD6 on the GE66/GP66 board, see the comment at that model.
    /// </summary>
    private static Dictionary<ProfileId, (byte, byte)[]> StdRecipesPlus(byte shift, byte fan, byte? superBatt,
                                                                        byte addr, byte silent, byte balanced, byte extreme, byte superB)
    {
        var b = StdRecipes(shift, fan, superBatt);
        var extra = new Dictionary<ProfileId, byte>
        {
            [ProfileId.Silent] = silent, [ProfileId.Balanced] = balanced,
            [ProfileId.Extreme] = extreme, [ProfileId.SuperBattery] = superB,
        };
        return b.ToDictionary(kv => kv.Key, kv => kv.Value.Append((addr, extra[kv.Key])).ToArray());
    }

    private static Dictionary<ProfileId, (byte, byte)[]> StdRecipes(byte shift, byte fan, byte? superBatt)
    {
        (byte, byte)[] R(byte shiftVal, byte fanVal, bool sbOn)
        {
            var l = new List<(byte, byte)> { (shift, shiftVal), (fan, fanVal) };
            if (superBatt is byte sb) l.Add((sb, (byte)(sbOn ? 0x0F : 0x00)));
            return l.ToArray();
        }
        return new()
        {
            [ProfileId.Silent]       = R(0xC1, 0x1D, false),   // comfort + fan silent
            [ProfileId.Balanced]     = R(0xC1, 0x0D, false),   // comfort + fan auto
            [ProfileId.Extreme]      = R(0xC4, 0x0D, false),   // turbo   + fan auto
            [ProfileId.SuperBattery] = R(0xC2, 0x0D, true),    // eco     + fan auto + super-batt
        };
    }

    // Modern-family fan-curve layout (same as the tested 17S1IMS1). The same fixed table addresses
    // (CPU temp 0x6A/speed 0x72, GPU temp 0x82/speed 0x8A) are what MControlCenter reads/writes for the
    // whole G2 family (src/operate.cpp), so they are practice-confirmed, not guessed. Verified = false is
    // NOT a write block (see TECHNICAL §19.2): it is a UI confidence marker only. Editing is allowed once
    // Experimental is on (like profile switching); the live preview is the sanity check, and it's reversible.
    private static readonly FanCurveSpec ModernCurve =
        new(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: false);

    // Same table layout as ModernCurve, but Verified: an owner set a known test curve in MSI Center and
    // GhostDeck's fan-curve wizard found those exact values at 0x72 (CPU) / 0x8A (GPU) — so the addresses
    // are hardware-confirmed for that model (not just family-inferred).
    private static readonly FanCurveSpec ModernCurveVerified =
        new(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true);

    // Backup-path layout of the Dragon Center era boards (TECHNICAL §81). Read with GhostDeck's
    // own diagnostic package on both machines that carry it below - a Delta 15 A5EFK (issue #48)
    // and a GF65 Thin 10UE (issue #117): the same instance count in every block and the same
    // slots. Shift mode and fan mode sit in MSI_System (196 / 13 / 141 = C4 / 0D / 8D in the
    // dumps), live temperature and fan duty in MSI_CPU / MSI_VGA, the fan tachometers in MSI_AP
    // (a byte pair: the low byte at [2] / [4], the high byte in the next instance, as the vendor's
    // own fan routine reads it; 480000 / pair, 0 while a fan stands still). Each fan's curve table is seven
    // temperature slots from index 4 (the 0-degree anchor, then six thresholds: 55 64 73 76 82 88
    // on the GF65, 55 60 70 78 85 90 on the Delta) and seven speed slots from index 11; index 3
    // is the critical-temperature limit and belongs to no table. A model gets this layout only
    // once its own dump shows it - the layout is never assumed from the generation.
    internal static BlockPathSpec DragonEraLayout => DragonEraBlocks;
    private static readonly BlockPathSpec DragonEraBlocks = new(
        ShiftMode: new("MSI_System", 7), FanMode: new("MSI_System", 9),
        CpuTemp: new("MSI_CPU", 1), GpuTemp: new("MSI_VGA", 1),
        CpuDuty: new("MSI_CPU", 2), GpuDuty: new("MSI_VGA", 2),
        CpuRpm: new("MSI_AP", 2), GpuRpm: new("MSI_AP", 4),
        CpuCurve: new("MSI_CPU", 4, 11, 7), GpuCurve: new("MSI_VGA", 4, 11, 7));

    // ---------------------------------------------------------------------
    // (#26) Keyboard-backlight level register, per firmware prefix. Generated from msi-ec's
    // per-conf kbd_bl blocks (bl_state_address): write 0x80 | level (0-3 = off/low/mid/high),
    // read the low 2 bits. Boards absent here have no EC-level brightness register in msi-ec -
    // that includes the per-key RGB models (SteelSeries-controlled). Hardware-verified additions
    // go at the end of the map.
    private static readonly Dictionary<string, byte> KbdBacklightMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["13P3EMS1"] = 0xD3, ["13P5EMS1"] = 0xD3, ["13Q2EMS1"] = 0xD3, ["13Q3EMS1"] = 0xD3, ["14C4EMS1"] = 0xD3, ["14C6EMS1"] = 0xD3, ["14D2EMS1"] = 0xD3, ["14D3EMS1"] = 0xD3,
        ["14F1EMS1"] = 0xD3, ["14J1IMS1"] = 0xD3, ["14L1EMS1"] = 0xD3, ["14N1EMS1"] = 0xD3, ["14N2EMS1"] = 0xD3, ["14P1IMS1"] = 0xD3, ["14P1IWS1"] = 0xD3, ["14QKIMS1"] = 0xD3, ["1552EMS1"] = 0xD3,
        ["1581EMS1"] = 0xD3, ["1582EMS1"] = 0xD3, ["1583EMS1"] = 0xD3, ["1584EMS1"] = 0xD3, ["1584IMS1"] = 0xD3, ["1585EMS1"] = 0xD3, ["1585EMS2"] = 0xD3, ["158PIMS1"] = 0xD3,
        ["1591EMS1"] = 0xD3, ["1592EMS1"] = 0xD3, ["1594EMS1"] = 0xD3, ["1596EMS1"] = 0xD3, ["159KIMS1"] = 0xD3, ["15A1EMS1"] = 0xD3, ["15A2EMS1"] = 0xD3, ["15A3EMS1"] = 0xD3, ["15A3EBA1"] = 0xD3, ["15H1IMS1"] = 0xD3,
        ["15H2IMS1"] = 0xD3, ["15H5EMS1"] = 0xD3, ["15K1IMS1"] = 0xD3, ["16R6EMS1"] = 0xD3, ["16R7IMS1"] = 0xD3, ["16R8IMS1"] = 0xD3, ["16R8IMS2"] = 0xD3, ["16RKIMS1"] = 0xD3,
        ["16RKIMS2"] = 0xD3, ["16S6EMS1"] = 0xD3, ["16S8EMS1"] = 0xD3, ["16V6EMS1"] = 0xD3, ["17L1EMS1"] = 0xD3, ["17L2EMS1"] = 0xD3, ["17L3EMS1"] = 0xD3, ["17L4EMS1"] = 0xD3,
        ["17LNIMS1"] = 0xD3, ["17M1EMS2"] = 0xD3,
        ["14C1EMS1"] = 0xF3, ["14D1EMS1"] = 0xF3, ["14DKEMS1"] = 0xF3, ["14DLEMS1"] = 0xF3, ["14JKEMS1"] = 0xF3, ["1551EMS1"] = 0xF3, ["155LEMS1"] = 0xF3, ["158KEMS1"] = 0xF3,
        ["158MEMS1"] = 0xF3, ["15HKEMS1"] = 0xF3, ["16R1EMS1"] = 0xF3, ["16R3EMS1"] = 0xF3, ["16R4EMS1"] = 0xF3, ["16R4EMS2"] = 0xF3, ["16R5EMS1"] = 0xF3, ["16S1EMS1"] = 0xF3,
        ["16S3EMS1"] = 0xF3, ["16U7EMS1"] = 0xF3, ["16V2EMS1"] = 0xF3, ["16W1EMS1"] = 0xF3, ["16W1EMS2"] = 0xF3, ["16W2EMS1"] = 0xF3, ["16WKEMS1"] = 0xF3, ["17E7EMS1"] = 0xF3,
        ["17E8EMS1"] = 0xF3, ["17F2EMS1"] = 0xF3, ["17F3EMS1"] = 0xF3, ["17F3EMS2"] = 0xF3, ["17F4EMS2"] = 0xF3, ["17F5EMS1"] = 0xF3, ["17F6EMS1"] = 0xF3, ["17FKEMS1"] = 0xF3,
        // 158NIMS1 (Bravo 15 C7V / Katana A15 AI B8VG) is deliberately absent: writing 0x80 | level
        // to 0xD3 left the Katana's 4-zone RGB backlight unchanged on the owner's machine (#276).
    };

    /// <summary>(#26) Keyboard-backlight register for this firmware, or 0 = not supported.</summary>
    public static byte KbdBacklightFor(string firmware)
    {
        if (string.IsNullOrEmpty(firmware)) return 0;
        var map = _override?.KbdBacklight ?? KbdBacklightMap;
        return map.TryGetValue(FwPrefix(firmware), out var a) ? a : (byte)0;
    }

    // (#27) msi-ec documents the webcam switch (0x2E) and webcam block (0x2F) identically on
    // every conf; only these boards are annotated as having no hardware webcam control at all.
    private static readonly HashSet<string> NoWebcamCtrl = new(StringComparer.OrdinalIgnoreCase)
    {
        "159KIMS1", "15H5EMS1", "13P5EMS1",
        "15A2EMS1",   // owner-tested, 0x2E moves but the camera stays on (#237)
        "15M1IMS2",   // owner-tested, neither the switch nor the block reaches the camera (#104)
        "17S1IMS2",   // owner-tested, the same: the camera works with the switch off and with the block on (#470)
    };

    // Boards on which an owner ran GhostDeck's graphics mode switch (Core/GpuSwitch) and the laptop
    // came back in the mode that was picked, by firmware prefix. A board that is not here still
    // gets the switch when its firmware reports it: the consent then says that nobody has
    // confirmed it on this model yet, and the Scenarios bar and the Dashboard widget stay away
    // until it is. The list is a part of the signed database, so a board is added (or taken off
    // again) without a release.
    // A board gets here when an owner's report shows every direction between the modes the laptop
    // offers, each with the laptop coming back in the mode that was picked (the "full test";
    // GpuHistory.Progress). Until then the owner unlocks the bar and the widget on the laptop
    // itself by going through that same test.
    private static readonly HashSet<string> GpuSwitchConfirmed = new(StringComparer.OrdinalIgnoreCase)
    {
        "17S1IMS1",   // Raider GE78 HX 13V, the project's own laptop: all six directions, 26-27 December 2026 (EC .114, BIOS E17S1IMS.114)
        "15M1IMS2",   // Vector 16 HX A13V / Raider GE68 HX 14VIG, issue #473 (dodi6161, Vector 16 HX A13VHG): all six directions, 27 December 2026 (EC .112, BIOS E15M1IMS.915)
        "15M1IMS1",   // Vector GP68 HX 13V, issue #474 (mara-zhu, Vector GP68HX 13VH): all six directions, 27 December 2026 (EC .114, BIOS E15M1IMS.311)
        "15P2EMS1",   // Sword 16 HX B13V / B14V, issue #472 (skandy121, Sword 16 HX B13VFKG): all six directions, 27 December 2026 (EC .110, BIOS E15P2IMS.110)
        "15P3EMS1",   // Pulse 16 AI C1VGKG / C1VFKG, issue #475 (TingKaiChang-fify, Pulse 16 AI C1VFKG): all six directions, 27 December 2026 (EC .104, BIOS E15P3IMS.106)
        "1585EMS2",   // Katana 15 B12VEK / B12VFK / B12VGK / B12UDXK, issue #479 (VyMero, Katana 15 B12VEK): all six directions, 28 December 2026 (EC .115, BIOS E1585IMS.31A)
        "15M4EMS1",   // Vector 16 HX AI A2XWGG, issue #481 (josebot1195-ux): all six directions, 28 December 2026 (EC .107, BIOS E15M4IMS.10C)
        "15M3EMS1",   // Vector 16 HX AI / Raider 16 HX AI A2XWHG / A2XWIG, issue #483 (pumpkin-bot, Vector 16 HX AI A2XWHG): all six directions, 28 December 2026 (EC .113, BIOS E15M3IMS.117)
        "183KIMS1",   // Stealth A18 AI+ A3XWHG / A3XWJG, issue #484 (D4rXiD3, Stealth A18 AI+ A3XWJG): all six directions, 29 December 2026 (EC .105, BIOS E183KAMS.107)
    };

    /// <summary>Whether the switch is confirmed on any of this model's boards (the Models tab).</summary>
    public static bool GpuSwitchConfirmedFor(DeviceProfile d)
    {
        var list = _override?.GpuSwitch ?? GpuSwitchConfirmed;
        return d.FirmwarePrefixes.Any(list.Contains);
    }

    /// <summary>
    /// Whether the graphics mode switch is confirmed on this firmware. A downloaded database
    /// that carries the list decides; one from before the list existed leaves the compiled one in force.
    /// </summary>
    public static bool GpuSwitchConfirmedOn(string? firmware) =>
        !string.IsNullOrEmpty(firmware) && (_override?.GpuSwitch ?? GpuSwitchConfirmed).Contains(FwPrefix(firmware));

    /// <summary>(#27) Whether the EC webcam switch is expected to exist on this firmware.</summary>
    public static bool WebcamSupported(string firmware) =>
        !string.IsNullOrEmpty(firmware) && !(_override?.NoWebcamCtrl ?? NoWebcamCtrl).Contains(FwPrefix(firmware));

    // ---------------------------------------------------------------------
    // Fn/Windows key swap register, per firmware prefix. Generated from msi-ec's per-conf
    // fn_win_swap blocks: the bit is 4 on every conf; the address is 0xBF or 0xE8 and some
    // families invert the direction. Normalized semantics follow msi-ec's fn_key attribute:
    // (raw bit ^ invert) = 1 means the WIN key sits on the left (so Fn is on the right).
    // Boards absent here have no fn_win_swap block in msi-ec (no cross-conf contradictions
    // existed at generation time). 17S2IMS2 (same board as 17S1IMS1) is not listed in msi-ec
    // and stays out until an owner verifies it.
    private static readonly Dictionary<string, (byte Addr, bool Invert)> FnWinSwapMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // address 0xBF, invert=false
        ["14C1EMS1"] = (0xBF, false), ["14JKEMS1"] = (0xBF, false), ["1551EMS1"] = (0xBF, false), ["16JFEMS1"] = (0xBF, false), ["16P5EMS1"] = (0xBF, false), ["16S3EMS1"] = (0xBF, false),
        ["16U7EMS1"] = (0xBF, false), ["1782EMS1"] = (0xBF, false), ["1799EMS1"] = (0xBF, false), ["17E7EMS1"] = (0xBF, false), ["17E8EMS1"] = (0xBF, false), ["17E9EMS1"] = (0xBF, false),
        ["17F2EMS1"] = (0xBF, false), ["17F3EMS1"] = (0xBF, false), ["17F3EMS2"] = (0xBF, false), ["17F4EMS1"] = (0xBF, false), ["17F4EMS2"] = (0xBF, false), ["17F5EMS1"] = (0xBF, false),
        ["17F6EMS1"] = (0xBF, false), ["17FKEMS1"] = (0xBF, false), ["17G1EMS1"] = (0xBF, false), ["17G1EMS2"] = (0xBF, false), ["17G3EMS1"] = (0xBF, false), ["17H1EMS1"] = (0xBF, false),
        // address 0xBF, invert=true
        ["14D1EMS1"] = (0xBF, true), ["14DKEMS1"] = (0xBF, true), ["14DLEMS1"] = (0xBF, true), ["1541EMS1"] = (0xBF, true), ["1542EMS1"] = (0xBF, true), ["155LEMS1"] = (0xBF, true),
        ["158KEMS1"] = (0xBF, true), ["158LEMS1"] = (0xBF, true), ["158MEMS1"] = (0xBF, true), ["15CKEMS1"] = (0xBF, true), ["15HKEMS1"] = (0xBF, true), ["16Q2EMS1"] = (0xBF, true),
        ["16Q3EMS1"] = (0xBF, true), ["16Q4EMS1"] = (0xBF, true), ["16R1EMS1"] = (0xBF, true), ["16R3EMS1"] = (0xBF, true), ["16R4EMS1"] = (0xBF, true), ["16R4EMS2"] = (0xBF, true),
        ["16R5EMS1"] = (0xBF, true), ["16S1EMS1"] = (0xBF, true), ["16V1EMS1"] = (0xBF, true), ["16V2EMS1"] = (0xBF, true), ["16V3EMS1"] = (0xBF, true), ["16W1EMS1"] = (0xBF, true),
        ["16W1EMS2"] = (0xBF, true), ["16W2EMS1"] = (0xBF, true), ["16WKEMS1"] = (0xBF, true), ["17K2EMS1"] = (0xBF, true), ["17LLEMS1"] = (0xBF, true),
        // address 0xE8, invert=false
        ["13P3EMS1"] = (0xE8, false), ["13P5EMS1"] = (0xE8, false), ["13Q2EMS1"] = (0xE8, false), ["13Q3EMS1"] = (0xE8, false), ["14F1EMS1"] = (0xE8, false), ["14J1IMS1"] = (0xE8, false),
        ["14K1EMS1"] = (0xE8, false), ["14K2EMS1"] = (0xE8, false), ["14L1EMS1"] = (0xE8, false), ["14N1EMS1"] = (0xE8, false), ["14N2EMS1"] = (0xE8, false), ["14P1IMS1"] = (0xE8, false), ["14P1IWS1"] = (0xE8, false),
        ["14Q2EMS1"] = (0xE8, false), ["14QKIMS1"] = (0xE8, false), ["14T2EMS1"] = (0xE8, false), ["15A1EMS1"] = (0xE8, false), ["15A2EMS1"] = (0xE8, false), ["15A3EMS1"] = (0xE8, false), ["15A3EBA1"] = (0xE8, false), ["15Q3EMS1"] = (0xE8, false),
        ["15QKIMS1"] = (0xE8, false),
        // address 0xE8, invert=true
        ["14C4EMS1"] = (0xE8, true), ["14C6EMS1"] = (0xE8, true), ["14D2EMS1"] = (0xE8, true), ["14D3EMS1"] = (0xE8, true), ["1543EMS1"] = (0xE8, true), ["1544EMS1"] = (0xE8, true),
        ["1545IMS1"] = (0xE8, true), ["1552EMS1"] = (0xE8, true), ["1562EMS1"] = (0xE8, true), ["1563EMS1"] = (0xE8, true), ["1571EMS1"] = (0xE8, true), ["1572EMS1"] = (0xE8, true),
        ["1581EMS1"] = (0xE8, true), ["1582EMS1"] = (0xE8, true), ["1583EMS1"] = (0xE8, true), ["1584EMS1"] = (0xE8, true), ["1584IMS1"] = (0xE8, true), ["1585EMS1"] = (0xE8, true),
        ["1585EMS2"] = (0xE8, true), ["1587EMS1"] = (0xE8, true), ["158NIMS1"] = (0xE8, true), ["158PIMS1"] = (0xE8, true), ["1591EMS1"] = (0xE8, true), ["1592EMS1"] = (0xE8, true),
        ["1594EMS1"] = (0xE8, true), ["1596EMS1"] = (0xE8, true), ["159KIMS1"] = (0xE8, true), ["15B1EMS1"] = (0xE8, true), ["15F2EMS1"] = (0xE8, true), ["15F3EMS1"] = (0xE8, true),
        ["15F4EMS1"] = (0xE8, true), ["15F5EMS1"] = (0xE8, true), ["15FKIMS1"] = (0xE8, true), ["15FLIMS1"] = (0xE8, true), ["15FMIBA1"] = (0xE8, true), ["15G2EWS1"] = (0xE8, true),
        ["15H1IMS1"] = (0xE8, true), ["15H2IMS1"] = (0xE8, true), ["15H4IMS1"] = (0xE8, true), ["15H5EMS1"] = (0xE8, true), ["15K1IMS1"] = (0xE8, true), ["15K2EMS1"] = (0xE8, true),
        ["15M1IMS1"] = (0xE8, true), ["15M1IMS2"] = (0xE8, true), ["15M2IMS1"] = (0xE8, true), ["15M2IMS2"] = (0xE8, true), ["15M3EMS1"] = (0xE8, true), ["15P2EMS1"] = (0xE8, true),
        ["15P3EMS1"] = (0xE8, true), ["15P4EMS1"] = (0xE8, true), ["16R6EMS1"] = (0xE8, true), ["16R7IMS1"] = (0xE8, true), ["16R8IMS1"] = (0xE8, true), ["16R8IMS2"] = (0xE8, true),
        ["16RKIMS1"] = (0xE8, true), ["16RKIMS2"] = (0xE8, true), ["16S6EMS1"] = (0xE8, true), ["16S8EMS1"] = (0xE8, true), ["16V4EMS1"] = (0xE8, true), ["16V4EMS2"] = (0xE8, true),
        ["16V5EMS1"] = (0xE8, true), ["16V6EMS1"] = (0xE8, true), ["17K3EMS1"] = (0xE8, true), ["17K4EMS1"] = (0xE8, true), ["17K5IMS1"] = (0xE8, true), ["17KKIMS1"] = (0xE8, true),
        ["17L1EMS1"] = (0xE8, true), ["17L2EMS1"] = (0xE8, true), ["17L3EMS1"] = (0xE8, true), ["17L4EMS1"] = (0xE8, true), ["17L5EMS1"] = (0xE8, true), ["17L5EMS2"] = (0xE8, true),
        ["17L7EMS1"] = (0xE8, true), ["17LNIMS1"] = (0xE8, true), ["17M1EMS1"] = (0xE8, true), ["17M1EMS2"] = (0xE8, true), ["17N1EMS1"] = (0xE8, true), ["17P1EMS1"] = (0xE8, true),
        ["17P2EMS1"] = (0xE8, true), ["17Q1IMS1"] = (0xE8, true), ["17Q2IMS1"] = (0xE8, true), ["17S1IMS1"] = (0xE8, true), ["17S1IMS2"] = (0xE8, true), ["17S2IMS1"] = (0xE8, true),
        ["17S3EMS1"] = (0xE8, true), ["17T2EMS1"] = (0xE8, true), ["1822EMS1"] = (0xE8, true), ["1824EMS1"] = (0xE8, true), ["182KIMS1"] = (0xE8, true), ["182LIMS1"] = (0xE8, true),
    };

    /// <summary>Fn/Win swap register (address + direction invert) for this firmware, or null.</summary>
    public static (byte Addr, bool Invert)? FnWinSwapFor(string firmware)
    {
        if (string.IsNullOrEmpty(firmware)) return null;
        var map = _override?.FnWinSwap ?? FnWinSwapMap;
        return map.TryGetValue(FwPrefix(firmware), out var v) ? v : null;
    }

    /// <summary>
    /// The Fn/Win swap register of a board that is NOT in the map above: the bit is where the rest of
    /// its family has it (0xE8 on the 0xD2 layout, 0xBF on the 0xF2 one), only which value means "Fn on
    /// the left" is not on record. So the app offers a plain swap there and names no side. 0 = the board
    /// is in the map (use FnWinSwapFor), or its layout is neither of the two.
    /// </summary>
    public static byte FnWinSwapAddrOnly(DeviceProfile? dev, string firmware) =>
        dev == null || FnWinSwapFor(firmware) != null ? (byte)0
        : dev.ShiftMode == 0xD2 ? (byte)0xE8
        : dev.ShiftMode == 0xF2 ? (byte)0xBF : (byte)0;

    // "login:1,2; other:3" -> ordered map (the Credit order is kept for display and the dump)
    private static IReadOnlyDictionary<string, int[]> Issues(string spec)
    {
        var map = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int c = part.IndexOf(':');
            map[part[..c].Trim()] = part[(c + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                                .Select(int.Parse).ToArray();
        }
        return map;
    }

    // The EC prefix of a firmware string. On the backup WMI path the string carries the BIOS
    // version it was derived from - "16W2EMS1 (BIOS E16W2IMS.105)" - so the part after the
    // first space goes before the dot is looked for (issue #230).
    /// <summary>The board a firmware string belongs to: its prefix, "17S1IMS1" of "17S1IMS1.114".</summary>
    public static string BoardOf(string? firmware) => FwPrefix(firmware ?? "");

    private static string FwPrefix(string firmware)
    {
        if (string.IsNullOrEmpty(firmware)) return "";
        int sp = firmware.IndexOf(' ');
        if (sp > 0) firmware = firmware[..sp];
        int dot = firmware.IndexOf('.');
        return dot > 0 ? firmware[..dot] : firmware;
    }

    internal static readonly DeviceProfile[] BuiltIn =
    {
        // ---------- TESTED ----------
        new()
        {
            Name = "MSI Raider GE78HX 13V, Vector 17 HX A14V",  // 17S1IMS1 (13V, also Vector GP78HX 13V) + 17S2IMS2
            // MS-17S1 and MS-17S2 are different boards with a dump-confirmed identical EC layout.
            // Every 17S2IMS2 report on record comes from Vector 17 HX owners (issue #32 here,
            // msi-ec #668 upstream: "Vector 17 HX A14VGG"); no GE78 HX 14V owner has ever
            // reported, so the entry is named after the machines that supplied the evidence.
            // 17S2IMS2 stays Tier.Tested on those confirmations. See TECHNICAL §19.5.
            // The Vector 17 HX A14V ships the same MS-17S2 board (17S2IMS2.112, issue #32): its owner's
            // fan-curve wizard found the test curve at the shipped 0x72/0x8A — independent 14V confirmation.
            FirmwarePrefixes = new[] { "17S1IMS1", "17S2IMS2" },
            Tier = Tier.Tested,
            // Tachometers are 16-bit pairs (RPM = 480000 / raw). The single-byte 0xC9/0xCB read
            // matched MSI Center for a year because the factory curves never let the fans drop
            // below ~1870 rpm, where both formats coincide. A flat 25 % curve on the reference
            // GE78HX (17S1IMS1.114, 2026-10-29) took them lower: 0xCA:0xCB = 01:4D / 01:40 =
            // 1435 / 1493 rpm, exactly HWiNFO64's "MSI EC" figures, and the CPU fan at 1435 rpm
            // (HWiNFO) read 0x4D in 0xC9 alone, i.e. "6207 rpm" - only 0x014D explains it.
            CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
            // Re-confirmed on firmware 17S1IMS1.114 by a 13VH owner (issue #115, MSI Center
            // 2.0.48): recipe bytes match in all four scenarios and all three hardware checks
            // passed - credit shared as thanks. (His Extreme column showed 0xD4=8D: his own
            // MSI Center Advanced curve active at capture time, not a board quirk.)
            // A third 17S1IMS1.114 capture (issue #246, MSI Center 2.0.48) matched the recipes
            // again, with 0x34 reading 01 in every scenario, Extreme included, where the
            // reference unit reads 00 there - the register is dynamic, nothing written changes.
            // A 17S2IMS2.112 capture (issue #296, Vector 17 HX A14V, MSI Center 2.0.74, all three
            // hardware checks) matched Balanced C1/0D, Extreme C4 (0xD4=8D: his own Advanced curve)
            // and Super Battery C2/0F; the "Silent" column held Super Battery's bytes (2.0.74 has no
            // Silent tile). 0x34 read 01 under Extreme and 00 under Super Battery - observation only.
            // A 17S1IMS1.113 owner (issues #446-#448, alex625051, MSI Center 2.0.48, RTX 4090): D2 / D4 /
            // EB match in all four scenarios (0x34 again 01 only under Extreme), the test curve sits byte
            // for byte at 0x72 / 0x8A, and a clean power test (4 % drift, CPU+GPU load) reads every recipe
            // back: Silent 3009 MHz, 88 % of Balanced's work, fans 2973/2978 rpm; Balanced 3384 MHz,
            // 4486/4196 rpm; Extreme 4447 MHz, 132 %, 6186/6288 rpm.
            Credit = "wygodad, megadude9704, Sombrilla1994, alex625051", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/1",
                CreditIssues = Issues("wygodad:1,72; megadude9704:115; Sombrilla1994:296; alex625051:446,447,448"),

            // Fan-curve tables located via the test tool; 6 points each (read-only preview for now).
            // First point is the 0°C→0% entry; tables verified 1:1 against MSI Center (6 points each).
            FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true),
            Recipes = new()
            {
                // 0x34 matches MSI Center 2.0.48 exactly: 0x00 ONLY in Extreme (unlocks turbo power), 0x01 elsewhere.
                [ProfileId.Silent]       = new (byte, byte)[] { (0xD2, 0xC1), (0x34, 0x01), (0xEB, 0x00), (0xD4, 0x1D) },
                [ProfileId.Balanced]     = new (byte, byte)[] { (0xD2, 0xC1), (0x34, 0x01), (0xEB, 0x00), (0xD4, 0x0D) },
                [ProfileId.Extreme]      = new (byte, byte)[] { (0xD2, 0xC4), (0x34, 0x00), (0xEB, 0x00), (0xD4, 0x0D) },
                [ProfileId.SuperBattery] = new (byte, byte)[] { (0xD2, 0xC2), (0x34, 0x01), (0xEB, 0x0F), (0xD4, 0x0D) },
            },
        },

        // Crosshair A16 HX (D7W/D8W) — full per-scenario EC dumps (issues #3/#4, fw 15PLIMS1.106) confirm:
        // shift (0xD2: C1/C1/C4/C2), fan (0xD4: 1D/0D/0D/0D), no super-batt register (0xEB stays 00, hence null),
        // 0x34 constant at 01, the ModernCurve tables (0x69/0x72/0x81/0x8A) hold a valid ascending curve, and
        // fan RPM lives at 0xC9/0xCB (varies per scenario). Real-hardware write-tested in issue #5: Silent
        // measurably lowers CPU package power/clocks vs Balanced (HWiNFO64), promoted to Tested. Note: Silent
        // and Super Battery read identically on this unit (both ~35.7-35.8 W in the owner's test) — unlike the
        // Intel reference board, ECO shift (C2) doesn't cap further than Comfort+silent-fan (C1/1D) here.
        // Fan curve VERIFIED (issue #11): the owner ran the wizard and it found the test curve at exactly
        // 0x72 (CPU) / 0x8A (GPU) — the shipped ModernCurve addresses — so ModernCurveVerified.
        // Second owner (maestory, issues #297/#298, .106, MSI Center 2.0.75, app 1.42.0, RTX 5070,
        // 8 logical processors - he reports one chiplet disabled): the test curve sits byte for byte
        // at 0x72/0x8A again; clean power test (0 % drift, bytes read back in every phase): Silent
        // and Balanced both held 2495 MHz with no spread (work 100), Silent on slower fans (2400 vs
        // 3655 rpm, 70 vs 74 C); Extreme 5037 MHz, work 202.
        //   Fan sweep (discussion #299, maestory, .106, app 1.43.0): the curve tops out at 100 % -
        //   30/45/60/80/100/150 % gave 2786/2700/3408/4320/4979/4944 rpm (CPU) and
        //   2826/2721/3658/4830/4962/4979 (GPU), so 150 % adds nothing over 100 %; Fan Boost
        //   reaches ~7000 rpm and ignores the curve while on. MaxFanPct left at 150 (no harm).
        //   Third owner (dennyblr1-hash, issue #341, .106, MSI Center 2.0.75): capture matches in
        //   Balanced, Extreme and Super Battery; the "Silent" tile writes the Super Battery set.
        //   Fourth owner (PaulRohan63, issue #351, .106, MSI Center 2.0.52): the same picture, byte
        //   for byte (C1/0D, C4/0D, C2/0D, 0xEB 00 throughout; "Silent" = the Super Battery set).
        new() { Name = "MSI Crosshair A16 HX (D7W/D8W)", FirmwarePrefixes = new[] { "15PLIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "cesarcamps, maestory, dennyblr1-hash, PaulRohan63", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/5",
                CreditIssues = Issues("cesarcamps:3,4,5,11,99,100; maestory:297,298,299; dennyblr1-hash:341; PaulRohan63:351") },

        // Sword 16 HX B13V / B14V (15P2EMS1) — owner per-scenario dump (issue #6) matches StdRecipes 1:1:
        // shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery. Real-hardware
        // write-tested by the owner (issue #6): Cinebench 2026 + HWiNFO64 confirm each profile hits the intended
        // package-power limit, and the fan curve behaves on par with MSI Center. Promoted to Tested.
        // Fan RPM at 0xC9/0xCB (same as the tested G2 GE78HX): the #6 dump shows 0xC9 = C6/C0/C4/C0 across
        // scenarios → 480000/raw ≈ 2420-2500 RPM (plausible, load-varying); 0xCB = 00 (dGPU fan idle at capture).
        // Enabled so CPU fan RPM shows (issue #7); owner-confirm the value against HWiNFO.
        // Silent on THIS board measured as fan-only (owner power test, issue #93): over 60 s phases
        // Silent and Balanced completed the same work (within 0.04 %, against ~2 % second-to-second
        // noise) at the same clocks (4465 vs 4453 MHz), and only the fans differed (3053 vs 3665 RPM,
        // 3 °C cooler). The same run separated Extreme by 12 %, so the method had the sensitivity;
        // a cap that only tightens after minutes would still be invisible to it. Not a fault and nothing is written differently - the same
        // 0xD4 = 0x1D means "less noise" here and "less power" on a GE78HX. Recorded so nobody later
        // reads the equal work columns as a bug (FAQ: "Does Silent lower power on every laptop?").
        // Fan curve VERIFIED (issue #8): the owner set a known test curve in MSI Center and the wizard found
        // it at exactly 0x72 (CPU) / 0x8A (GPU) — the shipped ModernCurve addresses — so ModernCurveVerified.
        // A second owner's capture on 15P2EMS1.110 (issue #307, MSI Center 2.0.74 without Silent) matches the
        // recipes in Balanced, Extreme and Super Battery; that owner joins the credit.
        new() { Name = "MSI Sword 16 HX B13V / B14V", FirmwarePrefixes = new[] { "15P2EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "skandy121, Allsoon", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/6",
                CreditIssues = Issues("skandy121:6,8,92,93,472; Allsoon:307") },

        // Raider GE67 HX 12U (1545IMS1) — owner per-scenario snapshot (issue #14) matches StdRecipes 1:1:
        // shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery. Owner
        // hardware-confirmed all three checks (Silent lowers power/noise vs Balanced, Extreme unlocks,
        // switching stable), so promoted to Tested. Fan curve VERIFIED (issue #16): the owner ran the wizard
        // and it reported the test curve at 0x72 (CPU) / 0x8A (GPU) — the shipped ModernCurve addresses.
        //   RPM: 16-bit wide-tach pairs 0xC8:0xC9 / 0xCA:0xCB (the sixth wide-tach carrier).
        //   The two formats cannot be told apart above ~1870 rpm, because there the raw
        //   divisor fits in one byte and the high byte reads 00 - which is why a second
        //   owner's Fan Boost capture (issue #164, 62/61 = ~4880/4930 rpm) looked single-byte.
        //   His idle side-by-side settles it: a single-byte read of 0xC9=0x4D shows 6207 rpm
        //   where HWiNFO64 and MSI Center read ~1435-1500, and the pair 0x01:0x4D = 333 as
        //   one 16-bit divisor is exactly HWiNFO's recorded 1435 rpm minimum.
        new() { Name = "MSI Raider GE67 HX 12U", FirmwarePrefixes = new[] { "1545IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "alibi90, Hobby-Schrauber-88", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/14",
                CreditIssues = Issues("alibi90:13,14,16; Hobby-Schrauber-88:163,164") },

        // Raider GE76 12UE (17K4EMS1) — owner per-scenario snapshot (issue #47) matches StdRecipes:
        // shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/…/0D/0D, super-batt 0xEB=0F only in Super Battery.
        // Balanced read 0x8D (advanced fan) rather than 0x0D because a custom curve from the curve
        // capture was still active — 0x8D is exactly the AdvancedModeValue we write for curves, so
        // the map holds. Fan curve VERIFIED (issue #45): the owner's test curve (CPU 25/35/45/55/65/75,
        // GPU 20/30/40/50/60/70) sits byte-for-byte at 0x72 / 0x8A — the shipped ModernCurve addresses.
        // RPM: 0xC9/0xCB carry plausible values in both dumps (e.g. 0x8E/0xD0 ≈ 3366/2298 RPM) — same
        // layout as the other tested G2 boards.
        // Sold as both 12UE and 12UGS (same MS-17K4 board; the #47 owner's unit is a 12UGS).
        new() { Name = "MSI Raider GE76 12UE / 12UGS", FirmwarePrefixes = new[] { "17K4EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "moragab1993", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/47",
                CreditIssues = Issues("moragab1993:45,47") },

        // Cyborg 15 A12VF (15K1IMS1) — owner per-scenario dump (issue #19) matches StdRecipes 1:1:
        // shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery
        // (0x34 constant 00 across scenarios — ignored, StdRecipes doesn't touch it). ModernCurve
        // tables (0x69/0x72/0x81/0x8A) hold a valid ascending curve in the dump. Owner confirmed
        // all three hardware checks (Silent lowers power, Extreme unlocks, switching stable), so
        // Tier.Tested. Fan RPM: 0xC9 varies per scenario (9C/85/7D/7E ≈ 3000-3800 RPM), 0xCB = 00
        // (dGPU fan idle at capture) — same layout as the other tested G2 boards. Fan curve
        // VERIFIED (issue #29): the owner ran the wizard and it found the test curve at exactly
        // 0x72 (CPU) / 0x8A (GPU) — the shipped addresses. A second owner's capture (issue #31)
        // independently matched the recipe 1:1.
        // A13VF (15K1IMS1.111-.113) owner-verified too (issue #57): all hardware checks pass,
        // incl. the classic Silent cap, plus live RPM. Note for triage: MSI Center 2.0.72 on the
        // A13VF ships only 3 scenarios — its "Silent" writes the super-battery state (D2=C2 +
        // EB=0F), byte-identical to this recipe's Super Battery; Balanced/Extreme match 1:1.
        // Third retail name (issue #224): the reporter's machine is a Cyborg 15 A13VE - the
        // RTX 4050 sibling of the same Cyborg 15 A13V family, listed beside the A13VF on
        // msi.com's own spec page (one chassis, same MS-15K1 board, firmware .108).
        // ONE FAN (issue #224, 2026-10-25): the Cyborg 15 A12V/A13V chassis has a single shared
        // fan (LaptopMedia teardown - the same chassis fact recorded on the B13WFKG entry). MSI
        // Center 2.0.71 shows one slider, the GPU tach 0xCB read 00 in all eleven captures from
        // five owners, and the second curve table at 0x8A accepts values (#29). One curve in the
        // editor, CPU tach only.
        // TWO TABLES, ONE FAN (issue #293, 2026-10-29, the two-table test on the A13VE): the
        // firmware follows the HIGHER of the two tables - 25/45, 45/25 and 45/45 all held ~2676
        // rpm, 0/45 and 45/0 ~2664, 25/25 ~1494. MSI Center 2.0.74 writes its one slider into
        // table 1 only, accepts 0 % there, and leaves table 2 at its factory 38-78 %, which is what
        // held the fan at ~2700 rpm once the app did the same (#224). The app keeps writing table 1
        // only by default (the vendor's behaviour); writing both is the opt-in of TECHNICAL 85.
        // 0xD4 read 9D under MSI Center's all-zero curve and 8D otherwise - observation only.
        // Tach is 16-BIT (0xC8:C9): the 25/25 pair read 0x40 in 0xC9 alone, an impossible 7468 rpm
        // for this fan; as the pair 0x0140 = 320 it is 1494 rpm, exactly 25 % at the board's
        // ~60 rpm per percent (2676 / 45 = 59.5) - the sibling 15K2EMS1's format.
        new() { Name = "MSI Cyborg 15 A12VF / A13VF / A13VE", FirmwarePrefixes = new[] { "15K1IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "hengeleng10-tech, M-Essa11, qq588849, DeimosCreator", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/19",
                CreditIssues = Issues("hengeleng10-tech:19,29; M-Essa11:57; qq588849:220,222,223; DeimosCreator:224,293") },

        // Thin GF63 12VE (16R8IMS1) — owner per-scenario dump (issue #21) matches StdRecipes 1:1:
        // shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery
        // (0x34 constant 00 — ignored). Fan RPM at 0xC9/0xCB (0xC9=A3 ≈ 2930 RPM in the capture,
        // 0xCB=00 = second fan idle). Fan curve VERIFIED for the CPU table (issue #22): the test
        // curve was found at exactly the shipped 0x72; this is a SINGLE-CURVE board — the owner
        // confirms MSI Center has always shown one fan slider (cross-checked with YAMDCC, it is
        // the CPU fan), so the wizard's "not located" was just the missing Fan 2. The GPU table
        // at 0x8A holds the family-standard layout; writing it appears to be a no-op here.
        //   Second owner (issues #320-#322, xXSonicSoundsXx, .108, MSI Center 2.0.75 without a
        //   Silent tile): the capture matches Balanced / Extreme / Super Battery 1:1 (its "Silent"
        //   column is the Super Battery state), the curve wizard found the test curve at 0x72 again
        //   (one slider, no Fan 2 values), and the power test read every recipe back intact with
        //   1 % drift; its work column is not usable (Silent got 73 % of the CPU against 87 %), but
        //   Silent ran the fan at ~2800 against ~3600 rpm in Balanced.
        //   Third owner (issue #432, isaac-68, a Thin GF63 12UCX - hence the second name, listed on
        //   msi.com; firmware .117): a clean extended power test (0 % drift, every recipe read back
        //   intact, CPU load only). Silent caps power: 3699 MHz at 20 W and 88 % of Balanced's work
        //   (~4180 MHz, 25 W); Extreme 5207 MHz at 44 W, 124 %. Fan Boost was on (0x98 = 86), so the
        //   fan held ~5700 rpm in every phase and the run says nothing about fan speed per profile.
        //   Fourth owner (issue #434, enderbird, a Thin GF63 12VF - hence the third name; firmware
        //   .108, MSI Center 2.0.48 with a real Silent): shift C1/C1/C4/C2, fan 1D/0D/0D/0D, 0xEB 0F
        //   only in Super Battery - the recipes 1:1, all three hardware checks ticked.
        new() { Name = "MSI Thin GF63 12VE / 12VF / 12UCX", FirmwarePrefixes = new[] { "16R8IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified with { SingleFan = true },
                Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "fwbvng, xXSonicSoundsXx, isaac-68, enderbird", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/21",
                CreditIssues = Issues("fwbvng:21,22; xXSonicSoundsXx:320,321,322; isaac-68:432; enderbird:434") },

        // Titan 18 HX Dragon Edition (1824EMS1) — owner per-scenario dump (issue #23) matches
        // StdRecipes 1:1 (shift C1/C1/C4/C2, fan 1D/0D/0D/0D, 0xEB=0F only in Super Battery).
        // Fan curve VERIFIED (issue #24): the wizard found the test curve at exactly 0x72 / 0x8A.
        // Fan RPM as 16-bit pairs 0xC8:0xC9 / 0xCA:0xCB (discussion #330): at a flat 25 % curve the
        // single-byte read showed 7709 / 7966 rpm, i.e. the low bytes 0x3E / 0x3C of the pairs
        // 0x013E / 0x013C = ~1500 / ~1510 rpm, in line with HWiNFO64. The earlier capture
        // (FB/F3 = ~1900-1970 RPM) sat in the zone where both formats read the same.
        //   Second retail name (issues #416/#417, Kracin-mgdn, firmware .108, RTX 5090): the owner
        //   gives the machine as a Titan 18 HX AI A2XWJG, and the app showed that name from the
        //   laptop itself in the power-test report. Extended power test (#417, app 1.48.0,
        //   CPU+GPU load): every phase read back as the recipes, 0 % drift; Silent 101 % of
        //   Balanced's work on fans at 2708 vs 3680 rpm ("quieter, not slower"); Extreme 118 % at
        //   90 vs 55 W and 5774 MHz, where the CPU reached 99 C and the test's own 99 C / 5 s
        //   guard stopped the run. The owner's MSI Center 2.0.76 capture (#416) held C1/1D in all
        //   four columns, so it was not switched.
        new() { Name = "MSI Titan 18 HX Dragon Edition, Titan 18 HX AI A2XWJG", FirmwarePrefixes = new[] { "1824EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Mung-Bean-Monkey, stream-posts-spec, Kracin-mgdn", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/23",
                CreditIssues = Issues("Mung-Bean-Monkey:23,24; stream-posts-spec:330; Kracin-mgdn:417") },

        // Bravo 15 B7ED (158PIMS1) — owner per-scenario dump (issue #25) confirms shift/fan 1:1
        // (0xD2 C1/C1/C4/C2, 0xD4 1D/0D/0D/0D). Like the Crosshair (the other tested AMD board),
        // 0xEB never leaves 00 → no super-battery register, hence null; the ECO shift (C2) still
        // applies in Super Battery (the owner's capture shows SB moving 0xF5/F7/F9 instead).
        new() { Name = "MSI Bravo 15 B7ED", FirmwarePrefixes = new[] { "158PIMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "AnyTw", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/25",
                CreditIssues = Issues("AnyTw:25") },

        // GF63 Thin 11UC / 11SC (16R6EMS1) — owner per-scenario dump (issue #30) matches
        // StdRecipes 1:1 (shift C1/C1/C4/C2, fan 1D/0D/0D/0D, 0xEB=0F only in Super Battery).
        //   RPM enabled from a second owner's dumps (issue #118): the CPU tach reads as a live
        //   single-byte divisor at 0xC9 (A1/A0/9F = ~2400 rpm) while 0xC8/0xCA/0xCB stay 00 in
        //   every capture, so only the CPU address ships; reporter asked to cross-check HWiNFO64.
        //   Credit shared as thanks.
        //   Fan curve VERIFIED (issue #407, firmware .106, MSI Center 2.0.76): the curve wizard found
        //   the test curve byte for byte at 0x72 / 0x8A. Its dump again shows 0xC9 live (E2) and
        //   0xCB = 00, as in #118.
        new() { Name = "MSI GF63 Thin 11UC / 11SC", FirmwarePrefixes = new[] { "16R6EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Qaron-makaron, SrBeans, boudywho", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/30",
                CreditIssues = Issues("Qaron-makaron:30; SrBeans:118; boudywho:407") },

        // Katana GF66 11UE / 11UG (1581EMS1) — owner per-scenario dump (issue #34) matches
        // StdRecipes 1:1 (shift C1/C1/C4/C2, fan 1D/0D/0D/0D, 0xEB=0F only in Super Battery).
        //   Re-confirmed on firmware .107 by a second owner (issues #121/#122): recipes 1:1
        //   again, and his test curve sits byte-for-byte at the shipped 0x72/0x8A - curve
        //   VERIFIED. His dumps also show both tachs as live single-byte divisors at 0xC9/0xCB
        //   (D1-D3 idle, 96/CA under the test curve = ~2260-3190 rpm, high bytes always 00,
        //   unlike the 16-bit sibling 1585EMS1) - RPM enabled, reporter asked to cross-check
        //   against HWiNFO64. Credit shared as thanks.
        //   RPM CONFIRMED by that owner 2026-08-25 (#121 follow-up): GhostDeck's readout matches
        //   HWiNFO64 on his machine (screenshots), so the divisor scheme is hardware fact here too.
        new() { Name = "MSI Katana GF66 11UE / 11UG", FirmwarePrefixes = new[] { "1581EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "mewmrow, vlf1e", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/34",
                CreditIssues = Issues("mewmrow:34; vlf1e:121,122") },

        // Bravo 17 C7VE / D7VFK (17LNIMS1) — owner per-scenario dump (issue #40, a D7VFK unit)
        // matches shift/fan 1:1 (0xD2 C1/C1/C4/C2, 0xD4 1D/0D/0D/0D) and the owner confirmed all
        // three hardware checks. Like the other AMD Bravos, 0xEB never leaves 00 → no
        // super-battery register (null). Fan curve VERIFIED (issue #41): wizard found the test
        // curve at exactly 0x72 / 0x8A.
        // Second owner (issue #256, a Bravo 17 D7VF - the plain retail variant beside D7VFK on msi.com,
        // Ryzen 7 7735HS + RTX 4060; firmware .10E, MSI Center 2.0.74): curve wizard MATCH, the test
        // curve byte-for-byte at 0x72 / 0x8A on both fans again; name added. That capture's only
        // live tach read 0xC9 = B5 (~2640 rpm, inside the band where the single-byte and 16-bit
        // formats coincide), 0xCB = 00.
        // Third owner (issue #278, TheCzytacz, a D7VFK on firmware .10F, MSI Center 2.0.74): the
        // test curve sits byte for byte at 0x72 / 0x8A once more. RPM ENABLED as 16-bit pairs: with
        // the slow test curve both pairs read a non-zero high byte, 0xC8:0xC9 = 01:0A (266, ~1797
        // rpm) and 0xCA:0xCB = 01:28 (296, ~1615 rpm) - a value a single-byte scheme never holds.
        new() { Name = "MSI Bravo 17 C7VE / D7VF / D7VFK", FirmwarePrefixes = new[] { "17LNIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "inokra, andreyminayevdev, TheCzytacz", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/40",
                CreditIssues = Issues("inokra:40,41; andreyminayevdev:256; TheCzytacz:278") },

        // Pulse/Katana 17 B13V/GK (17L5EMS1) — owner per-scenario dump (issue #38) matches
        // StdRecipes 1:1. Fan curve VERIFIED (issue #39): the wizard found the test curve at
        // exactly 0x72 / 0x8A. RPM: wide-tach 16-bit pairs 0xC8:0xC9 / 0xCA:0xCB (issue #76
        // dumps compute to ~1750/1530 RPM; a single-byte 0xC9 read was implausible, which is
        // how the format was found). First carrier of the wide-tach format; the 1.37.0 readout
        // matches HWiNFO64 to the rpm on both fans under load (issue #76: 5901 / 5690 RPM).
        new() { Name = "MSI Pulse/Katana 17 B13V/GK", FirmwarePrefixes = new[] { "17L5EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "eaglent1", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/38",
                CreditIssues = Issues("eaglent1:38,39,76") },

        // Crosshair 16 HX AI D2XW (15P4EMS1) — owner per-scenario dump (issue #44) shows shift
        // 0xD2 = C2/C1/C4 across scenarios and 0xEB 00↔0F, matching the shipped map (and upstream
        // msi-ec, which lists 15P4EMS1 with the standard G2 config incl. fan-silent 0x1D). In the
        // owner captures (#12, #44) the "Silent" step read eco C2 + fan auto 0x0D + 0xEB 0F —
        // identical to the Super Battery step; with this generation's renamed MSI Center
        // scenarios that may simply be a scenario-selection artifact, so it is NOT treated as a
        // board quirk. StdRecipes' Silent stays comfort C1 + fan-silent 0x1D (documented upstream,
        // owner-confirmed quieter and lower power on this unit). All three hardware checks
        // confirmed. Fan curve VERIFIED (issue #43): wizard found the test curve at exactly
        // 0x72 / 0x8A. Note: EC accepts curve speeds up to 150% here (see TODO MaxFanPct).
        new() { Name = "MSI Crosshair 16 HX AI D2XW", FirmwarePrefixes = new[] { "15P4EMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "itsHarshDabas", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/44",
                CreditIssues = Issues("itsHarshDabas:42,43,44") },

        // Modern 14 C12M (14J1IMS1) — owner per-scenario dump (issue #61, MSI Center 2.0.71)
        // matches StdRecipes: shift 0xD2 C2/C1/C4 with 0xEB=0F in the eco step (this MSI Center
        // generation labels that step "Silent" — the super-battery state, same as on the Cyborg
        // A13VF, #57); the "Super Battery" column read C4, a scenario-selection artifact like
        // issue #44, not a board quirk. All three hardware checks confirmed by the owner with
        // OUR recipes (classic Silent C1+1D audibly quieter and lower power), so Tier.Tested.
        // Fan curve VERIFIED (issue #60): the test curve sits exactly at the shipped 0x72;
        // the GPU table stayed at family defaults — SINGLE-FAN board (iGPU Modern), like the
        // Thin GF63 12VE. Fan RPM: 0xC9 reads 00 with the fan stopped and 0x51 (≈5900 RPM)
        // under load in the Extreme capture — a live tach; no second fan, so no 0xCB.
        new() { Name = "MSI Modern 14 C12M", FirmwarePrefixes = new[] { "14J1IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, FanCurve = ModernCurveVerified with { SingleFan = true },
                Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "ping-myildirim", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/61",
                CreditIssues = Issues("ping-myildirim:60,61") },

        // Pulse 16 AI C1VGKG/C1VFKG (15P3EMS1) - owner per-scenario dump (issue #68, MSI Center 2.0.48,
        // i.e. the last lineup with the classic Silent scenario) matches StdRecipes 1:1: shift 0xD2
        // C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery; charge limit
        // alive at 0xD7 (E4 = active at 100%). All three hardware checks confirmed by the owner, and
        // the power test (issue #85) proves the Silent cap outright: 59% of Balanced's work at 2954 vs
        // 5007 MHz, with the profile bytes read back intact after every phase. Fan curve VERIFIED on
        // both fans (issue #84): the test curve (CPU 25/35/45/55/65/75, GPU 20/30/40/50/60/70) sits
        // byte-for-byte at the shipped 0x72 / 0x8A. Fan RPM at 0xC9/0xCB, single-byte divisors
        // (9D/9C = ~3044/3064 RPM in Silent, both varying per scenario and alive under load).
        new() { Name = "MSI Pulse 16 AI C1VGKG/C1VFKG", FirmwarePrefixes = new[] { "15P3EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "migecko, TingKaiChang-fify", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/68",
                CreditIssues = Issues("migecko:68,84,85; TingKaiChang-fify:475") },

        // Creator M16 B13VF / Pulse 15 B13VGK / Katana 15 B13UDXK (1585EMS1) - one board, three
        // market names, discovered via the "Actual model" report field. Promoted on paired reports:
        // #90 (Pulse 15 B13VGK, MSI Center 2.0.48 = the last lineup with the classic Silent
        // scenario) delivered full per-scenario dumps matching StdRecipes 1:1 - shift 0xD2
        // C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D with the real Silent value, 0xEB=0F only in Super
        // Battery; #89 (Katana 15 B13UDXK, MSI Center 2.0.72 - its "Silent" column shows the known
        // ECO-Silent/Super Battery artifact) confirmed all three hardware checks. Curve tables hold
        // the family-standard layout (structural only, no test curve captured - NOT curve-verified).
        // Fan tachometers are 16-BIT PAIRS 0xC8:0xC9 / 0xCA:0xCB (issue #90 dumps; a single-byte
        // read would show ~10000 rpm garbage) - wide-tach readout enabled, second carrier after
        // 17L5EMS1; owners asked to cross-check against HWiNFO64 once the readout ships.
        //   Fourth retail line on this board: Crosshair 16 A13V (issue #190, name confirmed
        //   on msi.com, spotted via the report form's "Actual model" field) - that owner's
        //   clean power test (1% drift) shows Silent at 92% of Balanced's work with fans at
        //   duty 35 vs 85 and CPU 79 vs 94 C, and Extreme at +3%.
        //   Fifth retail line: Katana 15 B13VFK (issue #227, i7-13620H + RTX 4060, name
        //   confirmed in retail listings). That owner's canonical 2.0.48 snapshot re-confirms
        //   the recipes 1:1 with the real Silent fan byte, and his clean power test (2% drift,
        //   byte readbacks intact in every phase) shows a REAL Silent cap on his unit: 82% of
        //   Balanced's work at 76 vs 94 C on slower fans - against #190's milder 92% (unit
        //   spread, both runs look valid). Extreme level with Balanced (99) under the combined
        //   CPU+GPU load - the family's shared-budget pattern, recorded, not held against the
        //   entry.
        //   Sixth retail line: Katana 15 B13VGK (issue #235, i7-13620H + RTX 4070; retail
        //   listings carry the board code 9S7-158571). That owner's clean power test (0% drift,
        //   byte readbacks intact) shows Silent at 83% of Balanced's work at 79 vs 94 C on
        //   slower fans (2694 vs 3581 rpm), and Extreme at 73% - CPU 3714 vs 5051 MHz and
        //   cooler (79 C) while the GPU ran hotter (84 vs 78 C) under the combined load.
        new() { Name = "MSI Creator M16 B13VF, Pulse 15 B13VGK, Katana 15 B13UDXK / B13VFK / B13VGK, Crosshair 16 A13V",
                FirmwarePrefixes = new[] { "1585EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Punssama & Gangan-Lin, GabrielGby, houstonmcknight790-byte, sefouhi3400-hash", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/90",
                CreditIssues = Issues("Punssama:89; Gangan-Lin:90; GabrielGby:190; houstonmcknight790-byte:227; sefouhi3400-hash:235") },

        // ---------- EXPERIMENTAL (from msi-ec, unverified, opt-in) ----------
        // G2 family — same EC layout as the tested model (shift 0xD2 / fan 0xD4 / super-batt 0xEB)
        // 16V1EMS1 is msi-ec CONF_G1_3 (G1 board), not G2 — corrected to 0xF2/0xF4 (was wrongly 0xD2/0xD4).
        // Backup WMI path (issue #258, a GS66 Stealth 10SF, BIOS E16V1IMS.112, Dragon Center 2.0.149):
        // the firmware refuses MSI_ACPI, and the owner's block report shows the Dragon Center-era
        // layout with all five fingerprint markers (System[7] = C1, System[9] = 0D at rest). Layout
        // added so the path test can run; the recipes stay msi-ec's CONF_G1_3 values (C1/C4/C2,
        // 0D/1D). Switching Dragon Center scenarios moved neither slot in his capture, so the values
        // are unconfirmed on this board until a path test passes. No curve on this path yet.
        //   Confirmed 27.10 by a second owner (MyatThuyaAung, BIOS .112, Dragon Center 2.0.155):
        //   his capture (#292) moved System[7] C1/C1/C4/C2 and System[9] 1D/0D/0D/0D with the
        //   scenarios - the recipes 1:1 - and his path test (#291) PASSED: every profile read back
        //   as written, the original state restored, Super Battery 27 % of Extreme's work (1053 vs
        //   3567 MHz). Its curve step was inconclusive (the fan already at duty 100 at 95 C before
        //   the table was raised), so the curve stays off. Tested on 23 Nov 2026 (#291): the owner
        //   confirmed Silent quieter than Balanced under a light load and switching stable over
        //   days - the two checks the test cannot make. Fan Boost stays unavailable on this path.
        //   Third owner (AFencehopp3r, #377, firmware 16V1EMS1.116, Dragon Center 2.0.158): his
        //   capture moved System[7] C1/C1/C4/C2 and System[9] 1D/0D/0D/0D - the recipes 1:1 again.
        new() { Name = "MSI GS66 Stealth", FirmwarePrefixes = new[] { "16V1EMS1" }, Tier = Tier.Tested,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #258
                Credit = "SFIsaksen, MyatThuyaAung, AFencehopp3r", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/291",
                CreditIssues = Issues("SFIsaksen:258,268; MyatThuyaAung:291,292; AFencehopp3r:377") },
        new() { Name = "MSI Katana GF66",                FirmwarePrefixes = new[] { "1582EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Katana GF76",                FirmwarePrefixes = new[] { "17L1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // GE66 Raider / GP66 Leopard (1543EMS1) — owner dump from a GP66 Leopard 11UG (issue #52)
        // matches StdRecipes 1:1 including 0xEB=0F only in Super Battery. Fan curve VERIFIED
        // (issue #53): the test curve sits byte-for-byte at 0x72 / 0x8A. RPM 0xC9/0xCB vary per
        // scenario (A0/BC/B0/BC ≈ 2500-3000 RPM). Extreme confirmed by MEASUREMENT (issue #52):
        // HWiNFO package-power logs show our Extreme and MSI Center's Extreme reaching the same
        // power, which was the last open hardware check.
        //
        // 0xD6 — the extra byte this board needs for Balanced (issue #52, measured twice).
        // Symptom: with the shared recipe, our Balanced sat at a FIXED PL1 of 30 W - the same as
        // Silent - while MSI Center's Balanced held a moving 57-71 W, although both write the same
        // 0xD2/0xD4. The owner's per-scenario dump has exactly one configuration byte that differs
        // between the vendor's Silent and its Balanced: 0xD6 = 05 / 03 / 05 / 05. A one-off test
        // build writing those vendor values was run by the owner with Cinebench + HWiNFO logging:
        // PL1 became DYNAMIC (90 W at idle, settling at 55 W under load, 165 of 171 samples) and
        // package power averaged 58 W - i.e. the vendor's behaviour instead of the Silent-level
        // cap. The values written here are the vendor's own per-scenario values, Silent included,
        // so Silent keeps the cap MSI Center gives it.
        //   A second owner (issue #309, GE66 Raider 11UE, firmware .113, MSI Center 2.0.74 with a
        //   real Silent): shift, fan and super-battery match the recipes in every scenario (0xD4=8D
        //   in Extreme = his own Advanced curve), but 0xD6 read 03 / 05 / 03 / 05 - 03 in Silent and
        //   Extreme, 05 in Balanced, the reverse of the .115 capture above. 03 in Silent is seen on
        //   no other board; whether MSI Center or the EC set it is unknown. Recipes unchanged; the
        //   owner was asked for a power test. He joins the credit.
        //   A third owner (issue #385, firmware .113, MSI Center 2.0.76 with a real Silent, all three
        //   hardware checks ticked): shift, fan and super-battery match the recipes 1:1 in all four
        //   scenarios; 0xD6 read 05 / 05 / 03 / 05 - a third pattern, after 05/03/05/05 (.115, #52)
        //   and 03/05/03/05 (#309). Who sets 0xD6 is still unknown; recipes unchanged.
        new() { Name = "MSI GE66 Raider, GP66 Leopard", FirmwarePrefixes = new[] { "1543EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified,
                Recipes = StdRecipesPlus(0xD2, 0xD4, 0xEB, 0xD6, silent: 0x05, balanced: 0x03, extreme: 0x05, superB: 0x05),
                Credit = "krystian-pytlik, hjka007, NicoDemo-3", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/52",
                CreditIssues = Issues("krystian-pytlik:52,53; hjka007:309; NicoDemo-3:385") },

        // G1 family — shift 0xF2 / fan 0xF4 / charge 0xEF, no super-battery register
        new() { Name = "MSI GS65 Stealth", FirmwarePrefixes = new[] { "16Q4EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // GF65 Thin 10UE (16W2EMS1, msi-ec CONF_G1_7) - the first LIVE per-scenario capture
        // from the G1 generation (issue #230, Dragon Center 2.0.155 era): 0xF2 C1/C1/C4/C2
        // and 0xF4 1D/0D/0D/0D confirm the shipped recipe byte-for-byte, with the REAL
        // Silent fan value. Observation, not written: the vendor's Super Battery also sets
        // 0xF3 (this board's kbd-backlight register per msi-ec) from 0x83 to 0x80 - i.e.
        // turns the backlight off in eco; our recipes leave 0xF3 alone.
        //   PROVENANCE caveat: the reporter's own machine REFUSES the MSI_ACPI method
        //   interface (0x8004100c - the #117 story), so his capture and hardware checks
        //   came from his own build using the WMI data-block path (write-up archived
        //   privately; research tracked separately). TESTED since 18 Oct 2026 through the
        //   backup WMI path (TECHNICAL §81): two path-test runs on 8 Oct 2026 (every profile read
        //   back as written, Super Battery at 52 % and 34 % of Extreme's work, restore confirmed),
        //   the fan curve verified, and the owner's confirmation on 18 Oct that Silent is audibly
        //   quieter than Balanced under light load and switching stayed stable over days. The
        //   method interface stays refused on this board; the entry is tested on the backup path.
        new() { Name = "MSI GF65 Thin 10UE", FirmwarePrefixes = new[] { "16W2EMS1" }, Tier = Tier.Tested,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                // Keyboard backlight on the backup path: the owner logged MSI_System[8] stepping
                // 0x83 -> 0x82 -> 0x81 -> 0x80 and back with the Fn backlight key (issue #230,
                // 31 Oct 2026, 200 ms polling) - the 0xF3 register this prefix carries in the
                // keyboard-backlight map (slot 8 = 0xEB + 8). Writable after the path test, like
                // the profiles; the other Dragon Center-era entries keep the shared layout until
                // their own owners show the same slot.
                BlockPath = DragonEraBlocks with { KbdBacklight = new("MSI_System", 8) },   // block dump in the diagnostic package of issue #117
                // Fan curve VERIFIED by the owner's path test (issue #230, 8 Oct 2026): with every
                // speed slot of the CPU table raised to 85 and the fan mode at 0x8D, the fan went
                // 2261 -> 4733 RPM while the CPU cooled, in the comfort shift mode already. On the
                // backup path the table is addressed by block slot (BlockCurveSpec), so the EC
                // addresses here only name the pairs the editor shows.
                FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true),
                //   Second owner (issue #331, OpenFlameDmitry, BIOS version not given, Dragon Center):
                //   his block capture moved System[7] C1/C1/C4/C2 like the recipes, but System[9] read
                //   1C/0C/0C/0C where the first owner's Dragon Center wrote 1D/0D/0D/0D. Observation
                //   only - the recipes keep 1D/0D (path-tested on the first machine); his own path
                //   test will show how they behave on his. System[8] 83 -> 80 in Super Battery again.
                Credit = "scorvus99, OpenFlameDmitry", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/230",
                CreditIssues = Issues("scorvus99:117,230; OpenFlameDmitry:331") },

        // ===== BULK IMPORT (msi-ec / MControlCenter) — all EXPERIMENTAL, opt-in, unverified =====
        // G2 modern-HX siblings of the tested 17S1IMS1 board (same 0xD2/0xD4 layout).
        // Vector GP68 HX 13V (15M1IMS1) - fan curve VERIFIED (issue #131): the owner's test
        // curve sits byte-for-byte at the shipped 0x72/0x8A. RPM enabled at 0xC9/0xCB: live in
        // his dump (B1/A5) and the same divisor scheme the sister-board 15M1IMS2 owner confirmed
        // against HWiNFO64; his 0xCA read 01 once - the transient mid-update glitch known from
        // 15P3EMS1, which the plausibility gate absorbs.
        // TESTED (issues #262-#264, mara-zhu, firmware .114, MSI Center 2.0.48): the scenario
        // capture matches StdRecipes 1:1 with a real Silent column (0xD4=1D); the curve check puts
        // the test curve byte for byte at 0x72/0x8A again; the power test on 1.41.0 is clean (drift
        // +1 %, bytes read back as written in every phase): Silent does 81 % of Balanced's work at
        // 3.48 vs 4.28 GHz, 76 vs 83 C, 2962 vs 4467 rpm - a real Silent cap; Extreme +7 % at
        // ~6200 rpm. 0xD6 reads 04 in every phase, also under our Extreme.
        new() { Name = "MSI Vector GP68 HX 13V",            FirmwarePrefixes = new[] { "15M1IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Fanilo-Nantenaina, mara-zhu", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/131",
                CreditIssues = Issues("Fanilo-Nantenaina:131; mara-zhu:262,263,264,474") },

        // Vector A16 HX A8WIG (15MMIMS1) - first owner report of the MS-15MM AMD board (issue
        // #130, MSI Center 2.0.48, wizard run on a machine the app did not recognise). Snapshot =
        // standard shift/fan recipes 1:1 (real Silent 0x1D); Super Battery writes no throttle
        // register (0xEB reads 00 in every scenario), so the eco recipe is the mode byte alone.
        // Curve VERIFIED on the spot: his test curve sits byte-for-byte at the shipped 0x72/0x8A.
        // RPM at 0xC9/0xCB, single-byte divisors alive (9F/CD = ~2350-3000 rpm).
        // TESTED (issue #135, the owner's clean third power-test run on 1.36.0): Silent does 69%
        // of Balanced's work at 58 vs 72 C and 3023 vs 3950 rpm - a real Silent cap; Extreme
        // adds 8% with the fans opened to ~6125 rpm; every phase read its bytes back intact and
        // the run drifted 4%. His first two runs (#133/#134) were disturbed mid-measurement
        // (repeat phase read back an eco shift) and were not scored. Fan DUTY readback under
        // heavy load: 0x71/0x89 sit at the stock values of the extra slot past each speed table
        // (0x78 = 0x67 = 103, 0x90 = 0x70 = 112, both in the #342 dumps; once 150 in the first owner's runs), and
        // Extreme raises the rpm without moving them - RPM is the readout to trust here.
        // Second independent curve confirmation (issue #273, harunomar54, firmware .103, MSI Center
        // 2.0.74): the test curve sits byte for byte at 0x72/0x8A again.
        // Second clean power test (issue #342, CollKamm, an A8WHG on firmware .103, app 1.44.0):
        // Silent 75% of Balanced's work at 65 vs 88 C and ~2430 vs ~3900 rpm, Extreme +4% at
        // ~5800 rpm, every phase read its bytes back intact, 3% drift. Same board and firmware
        // prefix as the A8WIG, so the A8WHG name joins the entry.
        new() { Name = "MSI Vector A16 HX A8WIG / A8WHG",   FirmwarePrefixes = new[] { "15MMIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "Matt99-sys, harunomar54, CollKamm", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/130",
                CreditIssues = Issues("Matt99-sys:130,133,134,135; harunomar54:273; CollKamm:342") },
        // Raider GE68 HX 14VIG board (15M1IMS2), also sold as Vector 16 HX A13V - the owner's
        // report (issue #104, taken on MSI Center 2.0.48, the last lineup with the real Silent
        // scenario) matches StdRecipes on the three main profiles: shift 0xD2 C1/C1/C4, fan
        // 0xD4 1D/0D/0D with a true Silent 0x1D. The Super Battery column of that capture holds MSI
        // Center's Manual mode, not eco: shift 0xC6 with the two CPU power limits at 0x50/0x51 =
        // 4B/4B (75 W each, that mode's defaults). The
        // recipe is the family eco, 0xC2 + 0xEB=0F: the Vector GP68 HX 13V on the same MS-15M1
        // board has it in its capture (#262, MSI Center 2.0.48), and msi-ec lists it for this
        // firmware. No eco capture from this firmware itself yet. The power test covers the three
        // main profiles.
        // TESTED 2026-08-23 on the owner's power-test run (#105): Silent completes 73% of
        // Balanced's work at 2474 vs 3364 MHz, Extreme adds 10% on top (3649 MHz), recipe bytes
        // read back intact after every phase, 2% baseline drift. RPM: single-byte divisors at
        // 0xC9/0xCB as on the Pulse 16 AI (0xC9 = C8/C8/C8/CD = ~2390-2330 rpm, 0xCB = EB/A6 =
        // ~2030-2880 rpm where the GPU fan was awake; the wide-pair bytes 0xC8/0xCA sit at 00 in
        // all four columns) - enabled as the family scheme, owner asked to cross-check with HWiNFO.
        //   RPM CONFIRMED by the owner 2026-08-22 (#104 follow-up): GhostDeck's readout matches
        //   HWiNFO64 "100 percent" on his machine - the divisor hypothesis is hardware fact.
        //   Curve VERIFIED 2026-08-25 (issue #138): the owner set the test curve in MSI Center
        //   2.0.48 and the wizard found it byte-for-byte at the shipped 0x72 / 0x8A. His capture
        //   also shows MSI Center engaging the curve as 0xD4 = 0x9D (bit 7 on the value already
        //   there) where we write the constant 0x8D - both reach advanced mode.
        //   Second owner (issue #234, Vector 16 HX A13VHG, firmware .112, MSI Center with the
        //   real Silent): the per-scenario report matches the recipe bytes of Silent, Balanced
        //   and Extreme, and the curve wizard found the test curve at 0x72 / 0x8A
        //   again (MATCH). His power test is flat on the CPU side - the clock sat at 2258 MHz
        //   in every phase, so no CPU limit came into play - while the GPU side responded
        //   (GPU fan 2852 / 4179 / 6153 rpm across Silent / Balanced / Extreme). His repeat
        //   (#236; the owner reports turbo was likely off in the first run) does respond:
        //   Extreme +25% (4153 vs 3315 MHz at 98 C), clear of the run's 7% drift; Silent 94%
        //   sits inside the drift, on a slower CPU fan (2960 vs 3568 rpm).
        //   Super Battery with 0xC2 + 0xEB=0F CONFIRMED on hardware (issue #104, dodi6161, 27 Dec
        //   2026): the owner reports the processor held to about 15 W in it.
        //   Camera (issue #104, the same owner, Vector 16 HX A13V): 0x2F reads as a block that is
        //   on (bit 1 clear, 59 in both owners' dumps, with 0x2E = 09) while the camera works, and
        //   with the block lifted the switch does not turn the camera off - listed in NoWebcamCtrl.
        new() { Name = "MSI Raider GE68 HX 14VIG, Vector 16 HX A13V", FirmwarePrefixes = new[] { "15M1IMS2" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "dodi6161, alinayzIr", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/104",
                CreditIssues = Issues("dodi6161:104,105,138,473; alinayzIr:234,236") },
        // Raider GE68 HX 14VGG (15M2IMS2) - owner-verified by measurement (issues #244 + #245,
        // firmware .112, MSI Center 2.0.74). The capture confirmed three recipes - eco C2 with
        // 0xEB=0F behind that version's "Silent" tile, Balanced C1/0D, Extreme C4/0D (the version
        // has no Super Battery tile, so that column repeated Balanced); the real Silent came from
        // the power test, which wrote 1D and read it back intact: Silent 72 % of Balanced's work
        // at 2486 vs 3462 MHz, 9 C cooler, 1 % drift. Extreme level with Balanced under the
        // combined CPU+GPU load (shared budget, recorded).
        //   RPM: 0xC9/0xCB single-byte divisors, high bytes 00 in every dump (A3/A3 ~2900 rpm in
        //   Silent, 5A/4D ~5300/6200 in Extreme) - the sibling's HWiNFO-confirmed scheme;
        //   owner invited to cross-check. 0xD6 = 04 in every scenario, Extreme included (not the
        //   05/03 pattern of the #52 list) - observation only. 0x34 = 01 throughout.
        new() { Name = "MSI Raider GE68 HX 14VGG",          FirmwarePrefixes = new[] { "15M2IMS2" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Ghli", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/245",
                CreditIssues = Issues("Ghli:244,245") },
        // Raider GE68HX 13V (15M2IMS1) - TESTED by measurement (issues #286/#287/#288,
        // ctimmons25, firmware .113, MSI Center 2.0.74, app 1.42.0). The per-scenario capture
        // (#286) shows four unswitched columns, all Extreme with the Advanced fan mode
        // (0xD2 = C4, 0xD4 = 8D), so it carries no recipe evidence. The power test (#288)
        // settles it: every phase read its own StdRecipes bytes back intact and the starting
        // profile was restored without error; Silent held 80 % of Balanced's work at 3074 vs
        // 3830 MHz, CPU 69 C vs 77 C, CPU fan 56 % vs 75 %; Extreme 108 % at 4135 MHz. Drift
        // 7 % (repeat Balanced 93), below the Silent gap. Super Battery not measured.
        //   RPM: wide-tach 16-bit pairs 0xC8:0xC9 / 0xCA:0xCB - the power test's pre-run idle
        //   dump reads the GPU pair as 01:0A (~1797 rpm), a high byte a single-byte scheme never
        //   sets; every other dump sits in the coinciding zone (A3/A3 in Silent, 6C/4C in Extreme).
        //   Curve VERIFIED: the test curve sits byte for byte at 0x72 and 0x8A (#287).
        //   0x89 read 0x68 under graphics load in all four phases - observation only.
        new() { Name = "MSI Raider GE68HX 13V",             FirmwarePrefixes = new[] { "15M2IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "ctimmons25", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/288",
                CreditIssues = Issues("ctimmons25:286,287,288") },
        // Vector 16 HX AI (15M3EMS1) - the first model promoted on a MEASUREMENT rather than on its
        // owner's judgement. The Power test (issue #74) answers all three hardware checks with
        // numbers: Silent holds 84 % of Balanced's delivered work at 4728 MHz against 5432 and
        // 56 C against 69, so the Silent fan value caps power here as well as quietening the fans;
        // Extreme reaches 111 % at 6306 MHz, 93 C and 100 % fan; and every phase read its own
        // recipe back unchanged across a run that restored the starting profile.
        //   RPM: 0xC9/0xCB move monotonically with fan duty across four states in that run's dumps
        //   (idle B2/B2, Silent B0/B0, Balanced 88/87, Extreme 51/52 = 2685, 2715, 3514, 5901 RPM),
        //   which a constant cannot do.
        //   Curve VERIFIED (issue #70): the owner set the test curve in MSI Center, which was
        //   installed at the time, and the wizard found it at the shipped 0x72 / 0x8A.
        //   Fourth value C5 (issue #75): the owner's per-scenario capture on MSI Center 2.0.48
        //   shows the vendor's own Extreme Performance writing 0xD2 = C5, the value measured as
        //   C4's superior on the Stealth 16 AI+. Recorded so the app reads that state as Extreme
        //   instead of logging a change every poll, and so the Power test probes it. Named after
        //   what it is here - the value MSI Center itself writes - not after Stealth's "Apex".
        //   Re-confirmed on firmware .113 by a second owner (issues #113/#114, MSI Center 2.0.48,
        //   A2XWHG-275US): the snapshot matches every recipe byte, the test curve landed at the
        //   shipped 0x72/0x8A again, and both tachs are alive - credit shared with the original
        //   reporter as thanks.
        //   Re-confirmed on firmware .304 by a third owner (issues #136/#137, MSI Center 2.0.48):
        //   snapshot = recipes 1:1 with a real Silent, the test curve landed at the shipped
        //   0x72/0x8A again, and both tachs are alive. His vendor "Extreme Performance" wrote
        //   0xD2 = C4 (not C5), so the C5 fourth value looks build- or firmware-dependent - it
        //   stays recorded for detection, which accepts both. 0xD6 self-set 03 in Extreme =
        //   sixth board for the #52 observation.
        //   Re-confirmed a fourth time by the same third owner's power test on .304 (issue
        //   #144, zero drift, clean read-backs): Silent held 97 % of Balanced's work at 74 C
        //   and 3554/3549 rpm against 85 C and 4669/4900; Extreme added 3 %. First
        //   measurement of the C5 fourth mode on this board: the write was accepted and
        //   cleanly reverted, and it delivered 105 % against Extreme's 103 % while pushing
        //   the fans to 6331/6853 rpm and the CPU to 95 C - 2 % more work for a lot more
        //   noise and heat, so the app's Extreme recipe stays on C4.
        //   Dual retail name (issues #136/#144): the third owner's machine is a Raider 16 HX
        //   AI - the Raider 16 HX AI A2XW retail line matches his configuration exactly -
        //   on the same MS-15M3 board, hence both names in the entry.
        //   Stock fan tables in his dumps: CPU 0/40/48/60/75/89 (+ hidden 103 %), GPU
        //   0/48/60/70/82/93 (+ hidden 112 %) - exactly the values behind the app's
        //   "MSI default" button. The 38-86 set posted in #137 appears in no dump (it reads
        //   like the vendor editor's starting template, kept in that thread for reference).
        //   Unit spread (issues #213-#215, firmware .113, an RTX 5080 unit, the cleanest run
        //   this board has had - 1% drift): the FIRST unit where Silent measurably caps power,
        //   82% of Balanced's work on far slower fans (3491/3549 vs 4671/4907 rpm, 68 vs
        //   84 C), where earlier units measured 97-99% - the behaviour varies between units/
        //   configurations, both readings look valid. His Extreme ran the CPU slightly below
        //   Balanced (93%) while the GPU got more (112% vs 98% load) - the shared-budget
        //   behaviour again. C5 accepted and cleanly reverted once more (97%, still level
        //   with the turbo value) - the Extreme recipe stays on C4. His snapshot and curve
        //   capture re-confirm the recipes and both tables 1:1 on .113.
        //   Seventh owner (issue #254, app 1.40.0, zero drift, clean read-backs x4): Silent 90%
        //   of Balanced's work at 70 vs 88 C on 3365/3559 vs 4677/4902 rpm; Extreme 95% and
        //   C5 99% under the combined CPU+GPU load - the same picture as #213. C5 accepted and
        //   cleanly reverted again; 0xD6 self-set 03 under Extreme as before. No recipe change.
        //   Eighth owner (issue #272, app 1.41.0, an RTX 5070 Ti unit, 2% drift, clean read-backs):
        //   Silent 99% of Balanced's work at 63 vs 71 C on 3064/3557 vs 4279/4908 rpm; Extreme and
        //   C5 both 97% with the CPU held flat near 5.67 GHz. C5 accepted and cleanly reverted;
        //   writing it also moved 0xD9 09->19 (reverted with it). No recipe change.
        //   Two more owners, 8 Nov 2026, app 1.43.0, .113: raikohsan (issue #334, RTX 5080, 3% drift,
        //   clean read-backs) - Silent 85% of Balanced's work (4676 vs 5487 MHz) on 3560/3558 vs
        //   4659/4905 rpm, Extreme and C5 both 104%; pumpkin-bot (issues #335-#337, RTX 5070 Ti,
        //   MSI Center 2.0.48 with the real Silent) - snapshot 1:1 in all four scenarios, test
        //   curve at 0x72/0x8A again, power test 1% drift: Silent 108% of the work on 3550 vs
        //   4669 rpm and a cooler GPU (69 vs 75 C), Extreme and C5 level with Balanced (100%).
        //   No recipe change.
        new() { Name = "MSI Vector 16 HX AI, Raider 16 HX AI A2XWHG / A2XWIG", FirmwarePrefixes = new[] { "15M3EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                FourthMode = new FourthModeSpec("MSI Center Extreme", 0xC5),
                Credit = "xulu19861102-hub, mithril01, H0tSTUff, girfli, STRIEH, onrchnn, nicosergia08-cyber, denizkat0, raikohsan, pumpkin-bot", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/74",
                CreditIssues = Issues("xulu19861102-hub:65,70,71,74,75,78; mithril01:113,114; H0tSTUff:136,137,144; girfli:207; STRIEH:213,214,215; onrchnn:254; nicosergia08-cyber:272; denizkat0:306; raikohsan:334; pumpkin-bot:335,336,337,483") },
        // Raider GE78 HX 14VHG (17S1IMS2) - owner-verified (issues #102/#103, MSI Center 2.0.48,
        // the last lineup with the real Silent scenario). The per-scenario capture matches
        // StdRecipes 1:1 in all four scenarios; 0x34 sat at 01 in every column of his capture,
        // so unlike the sibling 17S1IMS1 entry nothing writes it here - the recipes stay
        // standard. Power test (#103): 6% thermal drift, but Silent's effect dwarfs it - CPU
        // 80 C vs Balanced's 95 C, GPU 67 vs 90 C, fans at 48% duty vs 53-77%, at 92% of
        // Balanced's work (2393 vs 2601 MHz), recipes read back intact each phase; Extreme
        // measured level with Balanced (shared package budget, recorded). Curve tables hold the
        // family layout at the shipped addresses (stock values identical to the 17S1IMS1 board)
        // but no test curve was run, so the curve stays unverified. RPM at 0xC9/0xCB,
        // single-byte divisors, alive in every scenario (A6/A6/AA/B5 and A6/AA/A6/CD =
        // ~2300-2900 rpm).
        //   Vector 17 HX A14VHG added on its owner's report (issue #470, Switchering, firmware
        //   .111, MSI Center given as "2.0.48 => 2.0.78(Eco-Silent)"; msi-ec lists the Vector 17 HX
        //   for this firmware too): Silent, Balanced and Extreme match the recipes 1:1. The Super
        //   Battery column holds MSI Center's Manual mode (shift C6, 0x50/0x51 = 4B/4B = both CPU
        //   limits at 75 W), so eco stays as captured in #102: C2 + 0xEB=0F.
        //   Camera (issue #470, the same owner): the block showed as on although he never set it, and
        //   neither the block nor the switch has any effect on the camera - listed in NoWebcamCtrl.
        new() { Name = "MSI Raider GE78 HX 14VHG, Vector 17 HX A14VHG", FirmwarePrefixes = new[] { "17S1IMS2" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "OrbNRG, Switchering", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/102",
                CreditIssues = Issues("OrbNRG:102,103; Switchering:470") },
        // Raider GE78 HX Smart Touchpad 13V (17S2IMS1) - TESTED (issues #449-#452, necrospiritus, who
        // names the machine Raider GE78HX 13VG; firmware .114, MSI Center 2.0.48 with a real Silent, app
        // 1.48.0). Capture = the recipes 1:1: shift C1/C1/C4/C2, fan 1D/0D/0D/0D, 0xEB 0F only in Super
        // Battery. Fan curve VERIFIED (#450): test curve byte for byte at 0x72 / 0x8A. Extended power
        // test (#451, CPU+GPU load, 0 % drift, every recipe read back intact): Balanced 3139 MHz, 30 W;
        // Extreme 105 % of its work at 3309 MHz, both at 95 C. SILENT TRAIT: with the GPU fully loaded
        // Silent holds the CPU at 506 MHz and 8 W (15 % of Balanced's work).
        //   RPM: pairs 0xC8:C9 / 0xCA:CB, dumps under load A3/A0 (Silent, ~2970 rpm), 6C/72 (Balanced,
        //   ~4330), 4E/4C (Extreme, ~6230) - the 17S1IMS1 sibling's speeds.
        //   Two-table test (#452, two fans, no RPM readout then, so no verdict). Observation: with one
        //   table all zeros the GPU duty readback rose above the other table's 45 (0/45 -> 69,
        //   45/0 -> 104) at 74 C.
        new() { Name = "MSI Raider GE78 HX Smart Touchpad 13V", FirmwarePrefixes = new[] { "17S2IMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "necrospiritus", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/451",
                CreditIssues = Issues("necrospiritus:449,450,451") },
        // Vector 17 HX AI A2XWHG (17S3EMS1) - owner-verified (issue #171, firmware .107): the
        // per-scenario snapshot matches StdRecipes 1:1 with a REAL Silent column (0xD4=1D) on
        // MSI Center 2.0.73 - a 2.0.7x build showing a true Silent, recorded as-is - and all
        // three hardware checks confirmed, the Tested bar. 0x34 reads 01 in every scenario
        // (the GE78-family pattern), so the recipes leave it alone. No dumps in the report,
        // so RPM stays off and the curve keeps the family-standard unverified layout.
        new() { Name = "MSI Vector 17 HX AI A2XWHG",        FirmwarePrefixes = new[] { "17S3EMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "A7GoD", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/171",
                CreditIssues = Issues("A7GoD:171") },

        // G2 family (shift 0xD2 / fan 0xD4 / super-batt 0xEB). Fan-curve tables use the shared modern layout
        // (CPU 0x6A/0x72, GPU 0x82/0x8A) that MControlCenter writes for this whole family (src/operate.cpp) —
        // so ModernCurve here is still a read-only preview (Verified=false) until eyeballed against MSI Center.
        new() { Name = "MSI Summit E13 Flip A12MT",         FirmwarePrefixes = new[] { "13P3EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Summit 13 AI+ Evo A2VM",        FirmwarePrefixes = new[] { "13P5EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Prestige 13 AI Evo A1MG",       FirmwarePrefixes = new[] { "13Q2EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Prestige 13 AI+ Evo A2VMG",     FirmwarePrefixes = new[] { "13Q3EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Prestige 14 A11SCX",            FirmwarePrefixes = new[] { "14C4EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Prestige 14 Evo A12M",          FirmwarePrefixes = new[] { "14C6EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Modern 14 B11M",                FirmwarePrefixes = new[] { "14D2EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Modern 14 B11MOU (14D3EMS1) - the vendor's high-performance tile writes shift
        // 0xD2 = C0, not the family's C4: two independent per-scenario captures from the
        // owner's machine agree (issue #170, MSI Center Pro 2.1.42, firmware .116 - the Pro
        // lineup there carries a real Silent tile, 0xD4=1D). The recipe mirrors the vendor
        // (C0), and ShiftTurboValue makes detection report C0 as Extreme. The other three
        // profiles are the family standard, eco C2 + 0xEB=0F included; 0xEB additionally
        // holds a vendor flag in bit 7 on this board (80/8F), which the masked 0xEB write
        // preserves. His power test could not be scored (20% baseline drift) - promotion
        // awaits a readable run.
        new() { Name = "MSI Modern 14 B11MOU",              FirmwarePrefixes = new[] { "14D3EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true },
                ShiftTurboValue = 0xC0,
                Recipes = new()
                {
                    [ProfileId.Silent]       = new (byte, byte)[] { (0xD2, 0xC1), (0xD4, 0x1D), (0xEB, 0x00) },
                    [ProfileId.Balanced]     = new (byte, byte)[] { (0xD2, 0xC1), (0xD4, 0x0D), (0xEB, 0x00) },
                    [ProfileId.Extreme]      = new (byte, byte)[] { (0xD2, 0xC0), (0xD4, 0x0D), (0xEB, 0x00) },
                    [ProfileId.SuperBattery] = new (byte, byte)[] { (0xD2, 0xC2), (0xD4, 0x0D), (0xEB, 0x0F) },
                },
                Credit = "userman21-d", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/170",
                CreditIssues = Issues("userman21-d:170") },
        // Prestige 14 H B13U added on an owner's report (issue #160): his Prestige 14 H
        // B13UCX-601US (BIOS E14F1IMS.50F) runs this same 14F1EMS1 EC firmware - two retail
        // lines behind one EC identity, spotted by the reporter himself. His per-scenario
        // capture matches StdRecipes 1:1 with a real Silent column and four distinct columns;
        // 0xD6 read 03 only under the vendor's Extreme (the #52 observation).
        //   Tested via the same owner's clean power test (issue #160, drift 0%): Silent does
        //   the same work as Balanced on slower, cooler fans (duty 92 vs 110, 84 vs 88 C) -
        //   the fan-side Silent criterion; Extreme measured only +4% on this thin chassis
        //   (board trait, recorded, does not block promotion).
        //   Curve VERIFIED (CPU): his test curve sits byte-for-byte at the shipped 0x72.
        //   Single fan: the GPU table stayed factory with Fan 2 set in the wizard and the
        //   owner confirms the machine has no GPU fan (his Radeon is an external card) -
        //   the Thin 15 B12 signature. RPM: CPU tach live at 0xC9, single-byte divisor
        //   (0xCB stays 00).
        new() { Name = "MSI Summit E14 Flip Evo A12MT, Prestige 14 H B13U", FirmwarePrefixes = new[] { "14F1EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9,
                FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Acoustichayes", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/160",
                CreditIssues = Issues("Acoustichayes:160,212") },
        // moved to the Tested block above (issues #60 / #61) - Modern 14 C12M (14J1IMS1)
        // Stealth 14 Studio A13VF (14K1EMS1) - owner-verified end to end in one evening (issues
        // #107/#108/#109, MSI Center 2.0.48, the last lineup with the real Silent scenario). The
        // per-scenario dump matches StdRecipes 1:1 in all four scenarios (shift 0xD2 C1/C1/C4/C2,
        // fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery). Curve VERIFIED (#107):
        // the test curve (CPU 25/35/45/55/65/75, GPU 20/30/40/50/60/70) sits byte-for-byte at the
        // shipped 0x72 / 0x8A. Power test (#108, 3% drift, recipes read back intact each phase):
        // Silent completes 103% of Balanced's work at 3591 MHz while running 4 C cooler at lower
        // fan duty (81 vs 85%) - the combined CPU+GPU load is heat-limited on this thin 14"
        // chassis, so the profiles converge under full load (same pattern as the Stealth 17
        // Studio, #82); Silent still buys the firmware's quiet-fan preset. RPM at 0xC9/0xCB,
        // single-byte divisors, alive in every capture (B3/AE/B2/B5 and B2/B4/B2/B3, ~2600-2750
        // rpm). 0xD6 flips to 03 in Extreme on its own (EC-driven at 0xD2=C4, nothing writes it) -
        // fourth board showing the D6/power-level link tracked since #52.
        // Second owner's capture (issue #343, kalenwilson87-lab, an A13VE on firmware .108, MSI
        // Center 2.0.75): shift C1/C1/C4/C2, fan 1D/0D/8D/8D, 0xEB=0F only in Super Battery -
        // the recipes on every mode byte; 0xD4=8D in Extreme and Super Battery is MSI Center's
        // Advanced fan mode where the recipes write the automatic 0D. His first capture (#242)
        // held the Super Battery shift in all four columns. Same board and firmware prefix as the
        // A13VF, so the A13VE name joins the entry.
        new() { Name = "MSI Stealth 14 Studio A13VF / A13VE", FirmwarePrefixes = new[] { "14K1EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "kltk, kalenwilson87-lab", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/109",
                CreditIssues = Issues("kltk:107,108,109; kalenwilson87-lab:242,343") },
        new() { Name = "MSI Stealth 14 AI Studio A1VGG / A1VFG", FirmwarePrefixes = new[] { "14K2EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Modern 14 H D13M (14L1EMS1) - owner's capture (issue #155) matches StdRecipes 1:1, real Silent
        // included; the tier waits for a power test.
        new() { Name = "MSI Modern 14 H D13M",              FirmwarePrefixes = new[] { "14L1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "vadivelcv", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/155",
                CreditIssues = Issues("vadivelcv:155") },
        new() { Name = "MSI Prestige 14 AI Evo C1MG",       FirmwarePrefixes = new[] { "14N1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Prestige 14 AI Studio C1UDXG (14N2EMS1) - owner-verified end to end (issues #156/
        // #157/#158, MSI Center 2.0.48, app 1.36.0, firmware .103). Snapshot matches StdRecipes
        // 1:1 with a real Silent column (#156). Curve VERIFIED on both fans (#157): the GPU test
        // curve sits at the shipped 0x8A, and the CPU re-capture with all six sliders set to the
        // custom 26-76 values landed byte-for-byte at 0x72 from the first slot (the wizard's
        // "not found" only means it looked for the standard 25-75 values). Power test (#158,
        // read with its own caveats - 6% drift, a few percent of background load): Extreme
        // +23%, clear beyond the noise; Silent does Balanced's work (99 vs 100) at 46 vs 71%
        // fan duty and 3 C cooler - the "quieter, not slower" trait, recorded so nobody "fixes"
        // it. RPM: live single-byte divisors at 0xC9/0xCB (D8/CC = ~2210/2340 rpm in the curve
        // capture, high bytes 00) - the Katana-family scheme; owner asked to cross-check HWiNFO64.
        new() { Name = "MSI Prestige 14 AI Studio C1UDXG",  FirmwarePrefixes = new[] { "14N2EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "gkyrios", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/156",
                CreditIssues = Issues("gkyrios:156,157,158") },
        new() { Name = "MSI Cyborg 14 A13VF",               FirmwarePrefixes = new[] { "14P1IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Creator M14 A13VE (14P1IWS1) - the Creator build of the SAME board as the Cyborg 14
        // above: its BIOS is E14P1IMS, and msi-ec carries the sibling prefix 14P1IMS1 in
        // CONF_G2_3, whose map is byte-identical to what StdRecipes writes here (shift 0xD2
        // C1/C2/C4, super-batt 0xEB mask 0x0F, fan 0xD4 with silent 0x1D, charge 0xD7).
        // The prefix itself is in NEITHER map: this owner's report (issue #91) and the still
        // unanswered msi-ec issue #692 are the only two captures of it. His per-scenario dump
        // matches StdRecipes 1:1 with a real Silent (0x1D), taken on MSI Center 2.0.48 - the
        // last lineup that still had the Silent scenario, so every column has a clean source.
        // Curve tables hold the family layout at the shipped ModernCurve addresses (CPU 0x69/
        // 0x72, GPU 0x81/0x8A) with ascending values. RPM: 0xC9 varies per scenario
        // (A3/A0/BA/BA = 2930/2990/2570 rpm); 0xCB stays 00, and the msi-ec reporter of the
        // same machine states one fan - so the second tachometer is left off.
        // Kbd backlight and Fn/Win swap CONFIRMED BY CHANGE by the owner (#91, 2026-08-15
        // comment): 0xD3 steps 80/81/82/83 with the backlight level (cycle Off->3->2->1) and
        // 0xE8 reads 01 unswapped / 11 swapped - the same layout as the sibling 14P1IMS1, so
        // both maps carry this prefix even though msi-ec still lists only the sibling.
        // TESTED 2026-08-23 on the owner's power-test run (#91, 2026-08-17): Silent drops the
        // fan from 3571 to 2964 rpm with work at 99 vs Balanced's 100 - it quiets the machine
        // without giving up performance - and every phase read its recipe back unchanged with
        // zero baseline drift. Extreme measured equal to Balanced under the all-core CPU+GPU
        // load (CPU pinned at ~2457 MHz throughout); likely a shared package budget on this
        // thin 14" chassis, so C4 is kept as the recipe and the equality is just recorded here.
        new() { Name = "MSI Creator M14 A13VE",             FirmwarePrefixes = new[] { "14P1IWS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "otherpartsoftheworld-spec", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/91",
                CreditIssues = Issues("otherpartsoftheworld-spec:91") },
        new() { Name = "MSI Venture 14 AI A2HMG",           FirmwarePrefixes = new[] { "14Q2EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Venture A14 AI+ A3HMG",         FirmwarePrefixes = new[] { "14QKIMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Venture 16 AI A2HMG (2612EMS1) - NEW prefix, absent from msi-ec; added from an owner's
        // read-only per-scenario report (issue #435, a4havi-lab, firmware .301, MSI Center
        // 1.1.60630.0, app 1.50.0). That MSI Center offers AI Engine / Balanced / Performance /
        // ECO-Silent and no separate Silent. Shift 0xD2 read C1 / C1 / C4 / C2 and 0xEB
        // 00 / 00 / 00 / 0F: Balanced, Extreme and Super Battery as this entry writes them,
        // AI Engine holding Balanced's values at the capture. The vendor's ECO-Silent also
        // set the fan byte 0xD4 to 1D (0D in the other three); the Super Battery recipe here
        // writes 0D. Silent (C1 / 1D) is not on record from MSI Center.
        //   Observations: 0xD3 reads C3 / C3 / C3 / C0, the C0 in ECO-Silent; 0xD6 reads 03 only
        //   under Performance.
        //   One fan: Notebookcheck's review of the Venture 16 AI A2HMTG shows the opened chassis
        //   with a single fan, and the second tachometer (0xCA:CB) reads 00 in all four dumps.
        //   RPM: 0xC9 holds a live divisor (C7 / C7 / CB / B6 = ~2410 / 2410 / 2365 / 2640 rpm),
        //   high byte 0xC8 = 00. Fan tables sit at the family addresses (0x6A-0x6F 33 3A 41 45
        //   49 4D, 0x72-0x78 00 27 2B 30 39 46 52) - unverified.
        //   TESTED on the same owner's power test (issue #467, app 1.50.0, CPU + integrated GPU
        //   load, on mains): every phase read back as the recipes, 1 % drift. Silent 20 W /
        //   ~2390 rpm / 56 C with 68 % of Balanced's work, Balanced 35 W / ~3210 rpm / 69 C,
        //   Extreme 42 W / ~4310 rpm / 72 C with 109 %. The run does not touch the curve, so the
        //   table addresses stay unverified.
        new() { Name = "MSI Venture 16 AI A2HMG",           FirmwarePrefixes = new[] { "2612EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "a4havi-lab", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/435",
                CreditIssues = Issues("a4havi-lab:435,467") },
        new() { Name = "MSI Prestige 14 Flip AI+ D3MTG",    FirmwarePrefixes = new[] { "14T2EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Vector GP66 12UGS (1544EMS1) - owner captures (issues #249 + #250, MSI Center 2.0.48,
        // firmware .112). Per-scenario dump matches StdRecipes 1:1 in all four scenarios (shift
        // 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, 0xEB=0F only in Super Battery). Curve
        // VERIFIED (#250): the test curve sits byte-for-byte at the shipped 0x72 / 0x8A on both
        // fans. 0xD6 reads 05 in every scenario, so this board needs none of the extra 0xD6 write
        // the older GE66/GP66 board (1543EMS1) carries. Tier stays Experimental: no hardware
        // checks and no power test yet.
        //   RPM: 0xC9/0xCB single-byte divisors, high bytes 00 in every dump (C6/A1 = ~2400/
        //   2970 rpm at rest; the Extreme and Super Battery columns were captured with Fan Boost
        //   on, 0x98=82, hence ~6000 rpm there). Kbd backlight 0xD3 reads 83 / 80 in the
        //   vendor's Super Battery (the 1583 pattern) - observation only.
        //   Raider GE66 12UGS on the same firmware (issue #318, Lukanlos, .112, MSI Center 2.0.48):
        //   his per-scenario capture matches StdRecipes 1:1 again, real Silent 0x1D included, hence
        //   the second name. Observation, not written: in his capture 0xD6 reads 02 / 03 / 02 / 05
        //   (Silent / Balanced / Extreme / Super Battery), where the #249 capture had 05 in every
        //   column - the byte the older 1543EMS1 board needs for Balanced. One capture is not
        //   enough to start writing it.
        new() { Name = "MSI Vector GP66 12UGS, Raider GE66 12UGS", FirmwarePrefixes = new[] { "1544EMS1" }, Tier = Tier.Experimental,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "TheOriginalBabu, Lukanlos, Trl-gger", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/250",
                CreditIssues = Issues("TheOriginalBabu:249,250,252; Lukanlos:318; Trl-gger:267") },
        new() { Name = "MSI Modern 15 A11M",                FirmwarePrefixes = new[] { "1552EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Stealth 15M A11SEK",            FirmwarePrefixes = new[] { "1562EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Stealth 15M A11UEK (1563EMS1) - first owner's capture (issue #442, azurebamboo, firmware
        // .111, MSI Center 2.0.48 with a real Silent): the recipes 1:1, shift C1/C1/C4/C2, fan
        // 1D/0D/0D/0D, 0xEB=0F only in Super Battery. No hardware checks, so Experimental until a
        // power test. Fans stopped in the dump (0xC8-0xCB all 00), so the RPM readout stays off.
        // Observations only: 0xD3 83, 80 in Super Battery; 0x91 reads 32/46/5F/32 per scenario.
        new() { Name = "MSI Stealth 15M A11UEK",            FirmwarePrefixes = new[] { "1563EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "azurebamboo", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/442",
                CreditIssues = Issues("azurebamboo:442") },
        new() { Name = "MSI Creator Z16 A11UE",             FirmwarePrefixes = new[] { "1571EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Creator Z16 A12U",              FirmwarePrefixes = new[] { "1572EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Crosshair 15 B12UEZ / B12UGSZ (1583EMS1) - owner-verified (issue #142, MSI Center
        // 2.0.48, the last lineup with the real Silent scenario). The per-scenario capture
        // matches StdRecipes 1:1 on the three main profiles (shift 0xD2 C1/C1/C4, fan 0xD4
        // 1D/0D/0D) with four distinct columns, and the owner confirmed all three hardware
        // checks - the Tested bar. His power test (issue #143) could not be scored (uneven
        // CPU shares between phases, 16 % baseline drift, thermally saturated), but every
        // phase read its recipe bytes back intact under load.
        //   RPM: single-byte divisors at 0xC9/0xCB with the high bytes 0xC8/0xCA at 00 in
        //   every column, moving with load across his power-test dumps (B2 = ~2690, 84 =
        //   ~3620, 5E = ~5085 rpm) - the 1581/1584 sister scheme; owner asked to cross-check
        //   against HWiNFO.
        //   Super Battery: RESOLVED by a second owner (issue #154, firmware .111, four distinct
        //   columns matching the recipes 1:1) - his vendor capture shows Super Battery writing
        //   the standard 0xD2=C2, so the C4 left behind in the first owner's SB column (#142)
        //   was a stale leftover of that one capture, not a board trait. The C2 recipe stands,
        //   now vendor-confirmed on this board.
        //   0xD6 read 03 in the vendor's Extreme column only (05 elsewhere), yet stayed 05
        //   in the app's own Extreme phase of the power test - seventh board for the #52
        //   observation, and the first to show the value under the vendor's Extreme but not
        //   under ours.
        new() { Name = "MSI Crosshair 15 B12UEZ / B12UGSZ", FirmwarePrefixes = new[] { "1583EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "VamiCLAY, SvinoSuper", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/142",
                CreditIssues = Issues("VamiCLAY:142,143; SvinoSuper:154") },
        // Katana GF66 12U / Sword 15 A12UC (1584EMS1) - one board behind two retail lines.
        // Tested via the Katana 12UD owner (issue #116: snapshot = StdRecipes 1:1 on MSI Center
        // 2.0.48, all three hardware checks confirmed, no dump). The Sword 15 A12UC owner
        // (issues #119/#120) supplied what that report lacked: full dumps (snapshot also 1:1)
        // and the curve proof - his test curve sits byte-for-byte at the shipped 0x72/0x8A, so
        // the curve is VERIFIED. His dumps read both tachs as live single-byte divisors at
        // 0xC9/0xCB (AD/C3/87 and BA/BB/98 = ~2450-3540 rpm, high bytes always 00, unlike the
        // 16-bit sibling 1585EMS1) - RPM enabled, both owners asked to cross-check HWiNFO64.
        new() { Name = "MSI Katana GF66 12U, Sword 15 A12UC", FirmwarePrefixes = new[] { "1584EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "messer2212, Error29112002", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/116",
                CreditIssues = Issues("messer2212:116; Error29112002:119,120") },
        new() { Name = "MSI Katana GF66 12UDO",             FirmwarePrefixes = new[] { "1584IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Katana 15 B12VEK / B12VFK / B12VGK (1585EMS2) - an owner's per-scenario dump set
        // (issue #184, MSI Center 2.0.48) matches StdRecipes 1:1 with a real Silent column;
        // his machine is a Katana 15 B12UDXK (name confirmed on msi.com, i5-12450H/i7-12650H
        // + RTX 3050 - the fourth retail line on this firmware, from the form's "Actual
        // model" field), hence the added name.
        // still Experimental until a power test or the three hardware checks. 0xD6 read 03
        // only under the vendor's Extreme (the #52 observation, twelfth board). RPM: 16-bit
        // pairs 0xC8:0xC9 / 0xCA:0xCB like the sibling 1585EMS1; in his captures the GPU pair
        // read 00:BA-00:C2 (~2500-2570 rpm, where the two formats coincide) and the CPU pair
        // 00:00 (fan parked) - enabled as pairs on the sibling's evidence, owner asked to
        // cross-check HWiNFO64 once the 16-bit readout ships.
        new() { Name = "MSI Katana 15 B12VEK / B12VFK / B12VGK / B12UDXK", FirmwarePrefixes = new[] { "1585EMS2" }, Tier = Tier.Experimental,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "rgv890, VyMero", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/253",
                CreditIssues = Issues("rgv890:184,253; VyMero:479") },
        // Katana 15 HX B14WEK (1587EMS1) - owner per-scenario snapshot (issue #63) matches StdRecipes
        // 1:1: shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, super-batt 0xEB=0F only in Super Battery.
        // All three hardware checks confirmed by the owner, so Tested. Fan curve VERIFIED (issue #64)
        // on BOTH fans: the test curve sits byte-for-byte at 0x72 and 0x8A, and the temperature tables
        // at 0x69 / 0x81 are ascending. RPM 0xC9/0xCB vary per scenario (A3/90/81/88 = 2930-3710 RPM).
        //   Re-confirmed by a second owner on .103 (issues #176/#177): a clean power test
        //   (drift 0%) with Silent at 98% of Balanced's work on slower fans (2906 vs 3552 rpm,
        //   67 vs 72 C) and Extreme at +63%, and his curve capture shows the test curve at the
        //   shipped addresses again (GPU byte-for-byte at 0x8A; CPU at 0x72 with the first
        //   slider stored as 26 for a requested 25 - a snap the wizard's exact-match search
        //   does not tolerate, the layout itself is not in doubt).
        //   Third owner (issue #191): a Katana 15 HX B14WFK - the RTX 50 refresh of the line,
        //   name confirmed on msi.com, same 1587EMS1 firmware, hence the second name. His
        //   test curve sits byte-for-byte at 0x72/0x8A on both fans - the second independent
        //   curve confirmation.
        //   Fourth report set (issues #192/#193, another B14WFK): snapshot 1:1 again, and a
        //   power test with Extreme at +45% (clear beyond that run's 12% drift) and Silent
        //   at 73% of Balanced's work on slower fans. Note the spread: the #177 machine's
        //   Silent cut almost nothing while this one cuts a quarter - both runs look valid,
        //   so it is recorded as unit-to-unit spread, not corrected either way.
        //   Fifth report (issue #280, HardFlakeCZ, MSI Center 2.0.48, firmware .106): the test
        //   curve byte for byte at 0x72/0x8A on both fans again.
        // B14WGK (the RTX 5070 variant): two owners on .104 (#304, MSI Center 2.0.74, captured on
        // battery) and .106 (#305, 2.0.48, BIOS E1587IMS.108) - Balanced/Extreme/Super Battery 1:1,
        // and the 2.0.48 capture with a real Silent (0xD4=1D) in all four scenarios.
        new() { Name = "MSI Katana 15 HX B14WEK / B14WFK / B14WGK", FirmwarePrefixes = new[] { "1587EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "zajebistylukasz-beep, DRLOGIC01, Osanosa, sensini82, HardFlakeCZ, suivan1, rudnet054", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/63",
                CreditIssues = Issues("zajebistylukasz-beep:63,64; DRLOGIC01:176,177; Osanosa:191; sensini82:192,193; HardFlakeCZ:280; suivan1:304; rudnet054:305") },
        // Bravo 15 C7V (158NIMS1) — fan curve VERIFIED (issue #27): the wizard found the test
        // curve at exactly 0x72 / 0x8A. The owner's capture (issue #26) shows standard shift/fan
        // bytes, and like the other AMD Bravos 0xEB never leaves 00 → no super-battery register
        // (null). Stays Experimental until an owner confirms the hardware checks.
        // MSI ships the same 158N board in the Katana A15 AI B8VG (issue #80): that owner's
        // per-scenario capture matches this entry byte for byte (0xD2 C1/C1/C4/C2,
        // 0xD4 1D/0D/0D/0D, 0xEB pinned to 00), with live RPM at 0xC9/0xCB.
        // TESTED (issues #274-#276, PedroElBigo, a Katana A15 AI B8VG on firmware .507, MSI Center
        // 2.0.74, app 1.41.0). Snapshot = recipes for Balanced/Extreme/Super Battery (2.0.74 has no
        // Silent tile, so that column holds Super Battery's bytes); his test curve sits byte for
        // byte at 0x72/0x8A - the third curve confirmation. Clean power test (0% drift, bytes read
        // back in every phase): Extreme +8% at 4.34 GHz. Board trait "Silent = quieter, not
        // slower": Silent did Balanced's work (100%) on clearly slower fans, 2672/2680 vs
        // 3542/3571 rpm. The same trait shows in Lofre's two runs (#81, #87: Silent 97-101% on
        // 2674 vs 3573 rpm) before their Extreme phase hit a thermal latch near 96 C - a second,
        // independent measurement, so the exception for this trait applies (Issue Desk rule 11).
        // Keyboard backlight: 0xD3 read 83 in Balanced/Extreme and 80 in Super Battery, and the
        // owner confirmed that MSI Center's Eco-Silent (= Super Battery, shift C2) switches the
        // backlight off - so 0xD3 holds the level (0x80 | level) as msi-ec's CONF_G2_1 says for the
        // Bravo firmwares of this board. It was in KbdBacklightMap from 2026-10-24 to 2026-10-29:
        // on the owner's Katana (4-zone RGB) the tile's Off / Low / Mid / High writes changed
        // nothing visible, while MSI Center and the keyboard shortcut still set the brightness
        // (#276), so the backlight tile is off for this board.
        // Firmware 158NIMS1.10F (#375, SixPathsofPain, app 1.47.0): clean power test, every phase
        // read back exactly as written (0xD2 C1/C1/C4, 0xD4 1D/0D/0D), 0% drift. Turbo boost was
        // off in that owner's Windows power plan, so the CPU sat at 3.27 GHz / 31 W in every phase.
        // Firmware 158NIMS1.10E, first power test from it (#463, xSUSASos, app 1.48.0, extended
        // run with CPU+GPU load): every phase read back as written, Balanced phases 100 / 100 /
        // 97. Silent did 96 % of Balanced's work at 40 W vs 46 W, on 2686/2691 vs 3589/3586 rpm
        // and 88 vs 95 C; Extreme 106 % at 51 W on 4774/4774 rpm.
        new() { Name = "MSI Bravo 15 C7V, Katana A15 AI B8VG", FirmwarePrefixes = new[] { "158NIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "dmas-dll, Lofre, PedroElBigo, SixPathsofPain, xSUSASos", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/27",
                CreditIssues = Issues("dmas-dll:26,27; Lofre:80,81,87; PedroElBigo:274,275,276; SixPathsofPain:375; xSUSASos:463") },
        new() { Name = "MSI Summit E16 Flip A11UCT",        FirmwarePrefixes = new[] { "1591EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Summit E16 Flip A12UCT / A12MT", FirmwarePrefixes = new[] { "1592EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Prestige 16 Studio A13VE / Summit E16 Flip A13VFT (1594EMS1) - one board, two retail
        // lines; owner-verified (issues #127/#128, MSI Center 2.0.48). Snapshot = StdRecipes 1:1
        // in all four scenarios; power test clean (2% drift): Silent does 95% of Balanced's work
        // 7 C cooler on slower fans, Extreme unlocks +34% (4472 MHz), recipes read back intact
        // each phase. 0xD6 flips to 03 in Extreme by itself - FIFTH board for the #52
        // observation. RPM at 0xC9/0xCB, single-byte divisors alive (86/87/A0 = ~2700-2840 rpm).
        // Fan curve = family standard (issue #129): the owner's on-screen slider values map
        // 1:1 onto 0x72-0x77 / 0x8A-0x8F (proven by pairing a GE78 screen with its dump the
        // same way: 0/40/48/60/75/89 = 00 28 30 3C 4B 59 exactly), and the editor's speed
        // scale covers the board's stock 130 % top slider (the scale reaches 150, same as
        // MSI Center's own sliders). Verified stays false: the wizard saw only four of the
        // six tracer values in his run, so a full six-value tracer match is still owed.
        // Note for the whole family: one extra stock byte sits past the sliders at
        // 0x78/0x90 (103 % on GE78 boards, 130 % here) that MSI Center's UI never writes; we
        // do not touch it either.
        //   RPM CONFIRMED by the owner (#129 follow-up, 2026-08-23): both fans match HWiNFO64
        //   side by side (2987/2914). Board quirk from his captures: the GPU DUTY byte reads 0
        //   at idle while the GPU fan spins (tach alive) - most likely it only reports while
        //   the dGPU is awake (his power test showed a live value under GPU load); the same
        //   one-sided-duty family as 17P2EMS1's dead CPU duty. Status then shows "-" on the
        //   GPU fan dial while the RPM tile stays correct.
        new() { Name = "MSI Prestige 16 Studio A13VE, Summit E16 Flip A13VFT", FirmwarePrefixes = new[] { "1594EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Flo827", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/127",
                CreditIssues = Issues("Flo827:127,128,129") },
        new() { Name = "MSI Summit E16 AI Studio A1VETG",   FirmwarePrefixes = new[] { "1596EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Prestige A16 AI+ A3HMG / Summit A16 AI+ A3HMTG (159KIMS1) - TESTED on the Summit (issue
        // #425, Khamigen, firmware .111, app 1.47.0). Power test of 10 Dec 2026 (extended, CPU+GPU
        // load, Windows power mode balanced): every recipe read back intact; Silent 31 W and 82 % of
        // Balanced's work (Balanced 41-52 W, falling 100 -> 92 -> 91 over the run), Extreme 68 W and
        // 119 %. A second run on 13 Dec, with Windows on best power efficiency and the modes switched
        // by hand in MSI Center S, held 41 W in Balanced and Extreme alike.
        //   MSI Center S capture (1.1.61118, custom curve off): shift 0xD2 C2/C1/C4/C2, fan 0xD4
        //   1D/0D/0D/1D, 0xEB 00 throughout. It has no Silent tile (the first column is its AI-Engine
        //   mode, in the eco state). Balanced and Extreme match the recipes. Observation only: the
        //   vendor's eco mode uses fan 1D and leaves 0xEB alone, our Super Battery writes 0D and 0F.
        //   RPM: pairs 0xC8:C9 / 0xCA:CB (00:EC / 00:F3 = ~2030 / ~1980 rpm, 00 with the fans stopped).
        new() { Name = "MSI Prestige A16 AI+ A3HMG, Summit A16 AI+ A3HMTG", FirmwarePrefixes = new[] { "159KIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Khamigen", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/425",
                CreditIssues = Issues("Khamigen:425") },
        // Prestige 16 AI Evo B1MG (15A1EMS1) - owner's capture (issue #261, MSI Center 2.0.74 without a
        // real Silent) matches the recipes in Balanced, Extreme and Super Battery.
        new() { Name = "MSI Prestige 16 AI Evo B1MG",       FirmwarePrefixes = new[] { "15A1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Jasper0122333", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/261",
                CreditIssues = Issues("Jasper0122333:261") },
        // Prestige 16 AI Studio B1VFG (15A2EMS1, board MS-15A2) - owner-verified by measurement
        // (issue #237, firmware .114, no MSI Center on the machine, a prefix absent from msi-ec;
        // the siblings 15A1/15A3 sit in CONF_G2_3). The owner built the app with the family
        // recipes, switched profiles and loaded the processor for 50 s per profile: Silent 77 %
        // of Balanced's work at 70 vs 81 C, Extreme +6 %, every byte read back as written; Super
        // Battery (0xEB=0F), Fan Boost (0x98 bit 7), kbd backlight (0xD3 81/83) and the charge
        // limit (0xD7) confirmed by hand. The EC webcam switch does NOT control the camera here
        // (0x2E changes, the camera keeps streaming) - listed in NoWebcamCtrl. His GPU-side
        // measurement: the profile moves the RTX 4060's power limit, 45 W in Silent / Super
        // Battery, 55 W in Balanced / Extreme (nvidia-smi).
        //   RPM: 0xC9/0xCB single-byte divisors (~3350 / ~2730 rpm idle, ~6200 with Fan Boost),
        //   high bytes 00 in every dump. 0xD6 05 -> 03 under Extreme (18th board of the #52
        //   observation). Fan duty bytes read on the 0-150 scale (MaxFanPct default holds).
        //   The scenario key Fn+F7 arrives as raw keyboard input from ACPI\MSNB1001, scan code
        //   E0 11, plus an MSI_Event (0x22001D) - recorded for roadmap #106, nothing wired yet.
        //   B1VGG (issue #289, u9328009, firmware .111, MSI Center 2.0.48): the RTX 4070 variant
        //   of the same B1VX line on msi.com; the per-scenario capture matches StdRecipes in all
        //   four scenarios with a real Silent (0xD4=1D) and Super Battery C2/0F. 0x34 read 00 only
        //   in Balanced there (dynamic, not written).
        new() { Name = "MSI Prestige 16 AI Studio B1VFG / B1VGG", FirmwarePrefixes = new[] { "15A2EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "halexys, u9328009", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/237",
                CreditIssues = Issues("halexys:237; u9328009:289") },
        new() { Name = "MSI Prestige 16 AI+ Evo B2VMG",     FirmwarePrefixes = new[] { "15A3EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Prestige 16 AI+ MercedesAMG B2VMG (15A3EBA1) - msi-ec import from the weekly diff (#359):
        // upstream lists it in CONF_G2_3 next to the Evo above (same MS-15A3 board, its own EC
        // line), so it takes the same recipes, curve layout and family maps.
        new() { Name = "MSI Prestige 16 AI+ MercedesAMG B2VMG", FirmwarePrefixes = new[] { "15A3EBA1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Stealth 15M B12UE",             FirmwarePrefixes = new[] { "15B1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Stealth 16 Studio A13VG (15F2EMS1) - owner-verified via the form path (issue #206,
        // MSI Center 2.0.48, firmware .109): the capture matches StdRecipes 1:1 with a real
        // Silent column (0xD4=1D) in Silent / Balanced / Extreme, and the owner confirmed all
        // three hardware checks. The Super Battery column repeats the Extreme state (that tile
        // was not clicked), so the eco recipe rides on the family standard, unconfirmed by a
        // capture there. CONFIRMED by a second owner (issue #279, XereJay, MSI Center 2.0.74):
        // Super Battery C2 + 0xEB=0F, Balanced and Extreme 1:1; that capture's Silent step
        // repeats Extreme, as 2.0.74 has no Silent tile. 0xD6 sits at 03 under the vendor's Extreme and 05 elsewhere (the #52
        // self-setting observation, 14th board). RPM: 0xC9/0xCB moved per scenario but every
        // reading sat above ~1870 rpm where the single-byte and 16-bit formats coincide
        // (TECHNICAL 16); the #279 set sat there too - left off until an idle reading classifies
        // the format. Curve VERIFIED (issue #279, XereJay, 2026-10-29): his test curve sits byte for
        // byte at 0x72 (25-75) and 0x8A (20-70), two fans. That capture's tachs (0xC8:C9 00:BC,
        // 0xCA:CB 00:C1, ~2540 / ~2480 rpm at 25 / 20 % duty) are still above the zone where the
        // formats diverge - RPM stays off.
        new() { Name = "MSI Stealth 16 Studio A13VG",       FirmwarePrefixes = new[] { "15F2EMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "sevi-05, XereJay", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/206",
                CreditIssues = Issues("sevi-05:206; XereJay:279") },
        new() { Name = "MSI Stealth 16 AI Studio A1VHG",    FirmwarePrefixes = new[] { "15F3EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Creator 16 AI Studio A1VHG (15F3EMS3) - NEW prefix, absent from msi-ec (which knows only the
        // Stealth 16 AI Studio's 15F3EMS1 on the same MS-15F3 board). Registered from an owner's
        // per-scenario capture (issue #284, bengervais, firmware .104, MSI Center 2.0.48): all four
        // columns 1:1 with StdRecipes, with a real Silent column (0xD2 C1/C1/C4/C2, 0xD4 1D/0D/0D/0D,
        // 0xEB 0F only in Super Battery). No hardware checks yet - Experimental until a power test.
        // The capture's tachs read 0xC8:C9 00:AF / 0xCA:CB 00:B2 (~2740 / ~2700 rpm). 0xD6 03 under
        // the vendor's Extreme (the #52 observation). 0x33 05 in Silent, 0D elsewhere - observation only.
        // Curve VERIFIED (issue #285, same owner): the test curve sits byte for byte at 0x72 (25-75)
        // and 0x8A (20-70) - two fans. The curve capture's tachs: 0xC8:C9 00:C5, 0xCA:CB 00:D3
        // (~2440 / ~2270 rpm).
        //   RPM on as 16-bit pairs (issue #347, same owner): his DSDT excerpt shows the firmware's
        //   Get_Fan method reading 0xC8/0xC9 and 0xCA/0xCB as the two fans, and his load test tracks
        //   both (CPU 2743 -> 4364 rpm, GPU 2791 -> 4286 rpm at 45 -> 80 % duty). MSI Center's own
        //   code reads every board's tachometers as pairs (TECHNICAL 16).
        //   Tested via the same owner's power test and his ear (issue #294): every phase read its
        //   recipe back intact, Balanced twice with 0 % drift; under the combined CPU+GPU load the
        //   clocks and work were identical across the profiles (the shared-budget pattern, Extreme
        //   = Balanced - recorded, not held against it), and the owner reports Silent audibly
        //   quieter than Balanced under a graphics load - the fan-side Silent criterion.
        new() { Name = "MSI Creator 16 AI Studio A1VHG",    FirmwarePrefixes = new[] { "15F3EMS3" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "bengervais", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/285",
                CreditIssues = Issues("bengervais:284,285,294,347") },
        // Stealth 16 AI Studio A1VFG (15F4EMS1) - two owners' captures (issues #96 and #211, MSI Center
        // 2.0.72 and 2.0.74, both without a real Silent) match the recipes in Balanced, Extreme and
        // Super Battery; the tier waits for a power test.
        new() { Name = "MSI Stealth 16 AI Studio A1VFG",    FirmwarePrefixes = new[] { "15F4EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "remi-scarlet-1, robynny169", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/96",
                CreditIssues = Issues("remi-scarlet-1:96; robynny169:211") },
        new() { Name = "MSI Stealth 16 AI A2HWFG",          FirmwarePrefixes = new[] { "15F5EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Stealth A16 AI+ A3XVFG / A3XVGG", FirmwarePrefixes = new[] { "15FKIMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Stealth A16 AI+ A3XWHG (15FLIMS1) - owner per-scenario dump set (issue #199,
        // MSI Center 2.0.48, firmware .103): four correctly switched columns, shift 0xD2
        // C1/C1/C4/C2. 0xEB reads 00 in every column including Super Battery, so the eco
        // recipe is the mode byte alone (the AMD pattern: Alpha 17, A18, Vector A16,
        // Crosshair 18) - even though msi-ec maps 0xEB for this conf, the vendor does not
        // touch it here. The vendor's Silent tile leaves the fan byte at 0x0D; our recipe
        // keeps writing 0x1D, which msi-ec documents as this conf's Silent fan value
        // (CONF_G2_10) - his power test will show what it does on the hardware.
        //   Observations: 0xD6 reads 03 only under the vendor's Extreme (the #52
        //   observation, thirteenth board); 0x34 reads 01 only in Extreme - the inverse of
        //   the GE78 canon - and we do not write it here. Tachometers 0xC8-0xCB read 00 in
        //   every capture - RPM stays off. The fan tables are laid out as on the GE78HX: the
        //   first speed (0x72 / 0x8A) is the one below the first threshold, the six others
        //   follow at 0x73-0x78 / 0x8B-0x90. No wizard run here yet, so the map stays unverified.
        //   Tested via the hardware-checks path (issue #199): the numeric power test is
        //   unreadable on this Strix Point platform - two runs ended 38% and 15% faster
        //   than they started, with clean byte readbacks both times (TECHNICAL 60.6, the
        //   STAPM write-up) - so the owner confirmed the checks in-game instead: Silent
        //   noticeably quieter than Balanced under the same load, Extreme ramping the fans
        //   clearly faster, and switching already proven stable by the two runs.
        //   Second owner (issue #399, Fleishmann83, firmware .107, app 1.47.0, RTX 5080): the
        //   owner names the machine a Stealth A16 AI+ A3XWIG (name taken from the report, not
        //   checked elsewhere). Power test with CPU+GPU load: every phase read back as the
        //   recipes, 0 % drift, but all profiles ran the CPU at the same ~2624 MHz / 37 W
        //   (Silent 103, Extreme 100) - the same unreadable picture as #199 on this platform.
        //   CPU fan duty 40 / 40 / 52 / 55 % (Silent / Balanced / Extreme / Balanced again).
        new() { Name = "MSI Stealth A16 AI+ A3XWHG / A3XWIG", FirmwarePrefixes = new[] { "15FLIMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "Sagajaz, Fleishmann83", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/199",
                CreditIssues = Issues("Sagajaz:199; Fleishmann83:399") },
        new() { Name = "MSI Stealth A16 Mercedes AMG AI+ A3XWGG", FirmwarePrefixes = new[] { "15FMIBA1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI CreatorPro Z16HXStudio B13VJTO / B13VKTO", FirmwarePrefixes = new[] { "15G2EWS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Modern 15 B13M",                FirmwarePrefixes = new[] { "15H1IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Modern 15 B12HW",               FirmwarePrefixes = new[] { "15H2IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Modern 15 B11M (15H3IMS1) - a prefix absent from msi-ec, from one owner's reports (issues
        // #300-#302, rock3tup, firmware .105, MSI Center Pro 2.1.42, a build from source carrying
        // its own entry). His power test wrote StdRecipes and read every phase back intact, but all
        // profiles ran alike (2 threads on a 2-core/4-thread CPU, ~2.9 GHz, 61 C, work 100 each).
        // The pre-run state was 0xD2 = C0 / 0xD4 = 4D, the value MSI Center Pro gives High
        // Performance on the sibling Modern 14 B11MOU (14D3EMS1, #170); his per-scenario capture
        // did not switch modes, so the Extreme value on this board is not confirmed - asked for one.
        //   Curve VERIFIED: the test curve sits byte for byte at 0x72 and 0x8A (#301).
        //   RPM: wide-tach 16-bit pair 0xC8:0xC9 - the curve capture reads 01:40 (~1490 rpm), a
        //   high byte a single-byte scheme never sets; 0xCA:0xCB read 00:00 (no discrete GPU).
        new() { Name = "MSI Modern 15 B11M",                FirmwarePrefixes = new[] { "15H3IMS1" }, Tier = Tier.Experimental,
                CpuRpmAddr16 = 0xC8, FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "rock3tup", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/302",
                CreditIssues = Issues("rock3tup:300,301,302") },
        new() { Name = "MSI Modern 15 H B13M",              FirmwarePrefixes = new[] { "15H4IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Modern 15 H AI C1MG",           FirmwarePrefixes = new[] { "15H5EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Cyborg 15 AI A1VFK / A1VEK (15K2EMS1) - TESTED on one owner's complete set (issues
        // #281/#282/#283, Jur15, firmware .109, MSI Center 2.0.48, app 1.42.0). Capture: all four
        // columns 1:1 with StdRecipes, with a real Silent column (0xD4=1D); the three hardware
        // checks confirmed. Second retail name A1VEK (the RTX 4050 line) from his report.
        //   RPM: wide-tach 16-bit pair 0xC8:0xC9, CPU only - the power test's pre-run idle dump
        //   reads 01:1D (~1680 rpm), a high byte a single-byte scheme never sets; 0xCA:0xCB read
        //   00:00 in all nine dumps, graphics load included (one fan, like every Cyborg 15).
        //   Curve VERIFIED, single fan: the test curve sits byte for byte at 0x72; the 0x8A table
        //   never changed in any dump.
        //   Power test (#283): bytes written and read back intact in all four phases, but 20 %
        //   drift at a constant 72-75 C (the repeat Balanced at 3083 MHz against 3608 at the
        //   start; cause unknown), so profile differences are unreadable from that run. Silent
        //   held the fan at 28 % for 48 s where Balanced ran 63 %; CPU work 99 % of Balanced.
        //   A second run (#283, 26.10) read every phase back intact again and stopped in the
        //   repeat Balanced at the 99 C guard; the CPU sat at 85-99 C throughout (drift +12 %,
        //   Extreme 89 % of Balanced at 95 C), so power is again unreadable. Silent again ran the
        //   fan at about half speed (1790 vs 3669 rpm), 9 C cooler, work 94 %.
        //   An earlier owner's capture (#149) showed four unswitched columns - no evidence then.
        new() { Name = "MSI Cyborg 15 AI A1VFK / A1VEK",    FirmwarePrefixes = new[] { "15K2EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Jur15", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/281",
                CreditIssues = Issues("Jur15:281,282,283") },
        // Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG (15Q3EMS1) - Tested on two owners' evidence.
        // Recipes: the first owner's vendor capture (issue #97) and the second owner's
        // snapshot (issue #140) both match StdRecipes 1:1. Measured (issue #146; the run was
        // clean - the report's not-idle warning was the fixed-bar false alarm on a 12-thread
        // CPU, shares were an even 83 % everywhere with 3 % drift): Extreme delivers +16 %
        // work; Silent does NOT cap CPU power on this board (104 % of Balanced's work at
        // near-identical temperatures) - it only keeps the fan ramp lower (GPU fan peaked
        // 57 % against Balanced's 70 %). The first owner's run (#97) showed the same no-cap
        // Silent, so this is a trait of the board, not a bad run - recorded here so nobody
        // "fixes" it later.
        //   Stock fan tables (consistent across the pre-experiment #145/#146 dumps):
        //   0/39/43/48/57/70 at 0x72-0x77 AND 0x8A-0x8F - both fans identical - with the
        //   hidden top byte 0x52 (82 %) at 0x78/0x90.
        //   RPM: wide-tach 16-bit pair 0xC8:0xC9, CPU only (single fan; 0xCA:0xCB read 00 in
        //   every dump). The #145 re-capture shows 0xC8:0xC9 = 01:19 = ~1700 rpm as a pair,
        //   while a single-byte read of 0xC9 would give 19120 rpm garbage - the same wide
        //   format as 17L5EMS1/1585EMS1 (third carrier). CONFIRMED by the owner's HWiNFO64
        //   side-by-side on 1.37.0 (#145, 2026-10-06): 2489 rpm in both programs.
        //   Curve VERIFIED, single fan (#145 re-capture): the owner's second pass set all six
        //   sliders and the test curve sits byte-for-byte at the shipped 0x72 from the first
        //   slot. The GPU table stayed factory through both passes, the owner states his
        //   machine has one fan, and Cyborg 15 chassis teardowns (LaptopMedia A12V/A13V) show
        //   a single shared fan - the Thin GF63 12VE single-curve pattern.
        new() { Name = "MSI Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG", FirmwarePrefixes = new[] { "15Q3EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8,
                FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "parkisutama, tenduo", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/97",
                CreditIssues = Issues("parkisutama:97; tenduo:140,145,146") },
        new() { Name = "MSI Venture A15 AI A2HMG / A2HMTG", FirmwarePrefixes = new[] { "15QKIMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Cyborg A15 AI B2HWGKG / B2HWEKG (15QLIMS1) - NEW prefix, absent from msi-ec;
        // registered from an owner's report (issue #198; name confirmed on msi.com:
        // Ryzen 9 270 + RTX 5070, and a B2HWEKG line with Ryzen 7 260 + RTX 5060). His
        // read-only captures (his own script) showed all four columns identical (0xD2=C2,
        // fan 0D, 0xEB=00) - the machine's resting state, which is the vendor's eco with
        // the battery limiter untouched.
        //   Tested via the same owner's power test (issue #198, firmware .704): 0% drift,
        //   full sample counts, clean byte readbacks in all four phases - the recipes work
        //   on the hardware. CPU work and clocks identical across profiles (2470 MHz flat,
        //   graphics load on - the shared-budget pattern), and Silent measurably quiets
        //   the machine at that unchanged work: fan duty 58/88 vs Balanced's 70/100 and
        //   7 C cooler - the fan-side Silent criterion, the Stealth 16 AI+ verdict.
        //   Extreme = Balanced under the combined load - recorded, not held against it.
        //   0xEB dropped from the recipe: the machine rests in eco with 0xEB=00 (both his
        //   capture set and the run's starting state), the no-0xEB pattern (TECHNICAL 17).
        //   Tachometers read 00 in every capture - RPM stays off.
        new() { Name = "MSI Cyborg A15 AI B2HWGKG / B2HWEKG", FirmwarePrefixes = new[] { "15QLIMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "ondrapa150", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/198",
                CreditIssues = Issues("ondrapa150:198") },
        // Cyborg 15 C13WEO (15T1EMS1, board MS-15T1) - NEW prefix, absent from msi-ec; added
        // from one owner's thorough report set (issues #173/#174/#175, i7-13620H + RTX 5050;
        // sold in some markets as "Cyborg 15 Max C13WEO"). His own read-only MSI_ACPI captures
        // (#174, scenario changes verified before each dump) show the standard recipes: the
        // 2.0.71 "Silent" tile writes the Super Battery set (C2 + 0xEB=0F - the known lineup
        // trap, which he identified himself), Balanced C1, Extreme C4; Apex adds 0xD2=C5 with
        // companion bytes moving (0x5A 00->01, 0xD9 05->15, 0xED C2->DA - observation only,
        // nothing written), so the C5 fourth mode ships for the power test to probe.
        //   Curve VERIFIED, single fan: the wizard's test curve sits byte-for-byte at the
        //   shipped 0x72 from the first slot (#175); MSI Center's hardware monitor lists
        //   Fan 1 only, 0xCA:0xCB read 00 everywhere and the GPU table never changes - the
        //   Cyborg 15Q3 pattern. Hidden trailing bytes 0x78/0x79 hold stock values above the
        //   six sliders (the GE78 pattern) - not written, like everywhere else.
        //   RPM: wide-tach 16-bit pair 0xC8:0xC9 (01:02 = ~1850 rpm idle), CPU only - the
        //   fifth wide-tach carrier; readout arrives with the release that ships the format.
        // Tier stays Experimental: the app could not write on the unrecognised machine, so
        // switching stability is unproven - his power test after the entry lands settles it.
        //   Switching CONFIRMED (issue #251, no MSI Center installed): the owner's second
        //   capture is the app's own writes read back - every column matches its recipe and
        //   he ticked "switching stable"; the wide-tach pair read 01:07 (~1817 rpm) again.
        //   Promoted to Tested on a second owner's report (issue #340, a Cyborg 15 C2WF, firmware
        //   .110, MSI Center 2.0.75): all three hardware checks ticked (Silent quieter, Extreme
        //   stronger, switching stable; the owner's checks, no power test yet). Capture: Balanced C1,
        //   Super Battery C2 + 0xEB=0F, the "Silent" tile writes the Super Battery set, Extreme
        //   reads C5 (the board's fourth mode) - the Extreme recipe stays on C4.
        //   The first owner again (issues #387 / #388, firmware .303, no MSI Center, app 1.47.0):
        //   the app's own profiles read back as their recipes in all four columns, all three
        //   checks ticked, and his own measurement under one CPU load puts the profiles apart -
        //   Silent 18.2 W (max 68 C, 1825 rpm), Balanced 32.9 W (78 C, 2264 rpm), Extreme 71.4 W
        //   (stopped at his 90 C limit, 3243 rpm). His two-table test: the one fan follows the
        //   HIGHER of the two tables (25/25 = 1525 rpm, 25/45 = 45/25 = 45/45 = ~2760 rpm), the
        //   rule first measured on the Cyborg 15 A12VF / A13VF / A13VE (#293).
        new() { Name = "MSI Cyborg 15 C13WEO / C2WF",       FirmwarePrefixes = new[] { "15T1EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8,
                FourthMode = new FourthModeSpec("Apex", 0xC5),
                FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Achillesfeel, SlikeynesIn480p", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/340",
                CreditIssues = Issues("Achillesfeel:173,174,175,251,387,388; SlikeynesIn480p:340") },

        // Pulse A16 AI+ C3HWFKG (15PKIMS1) - NEW prefix, absent from msi-ec; added from an
        // owner's read-only per-scenario report (issue #228, Ryzen AI 7 350 + RTX 5060; retail
        // name confirmed - the C3HW line also ships a GKG / RTX 5070 config). Captured on MSI
        // Center 2.0.48 (the last lineup with the classic Silent scenario), so every value is
        // first-hand: shift 0xD2 C1/C1/C4/C2 and fan 0xD4 1D/0D/0D/0D with the REAL Silent
        // byte; 0xEB stays 00 in all four states including Super Battery, so eco writes NO
        // battery throttle - the AMD pattern (Alpha 17 / Cyborg A15 AI / Stealth A16 AI+ /
        // A18 HX). 0x34 = 01 everywhere (the GE78-family pattern, dynamic - untouched).
        // Charge limit alive at 0xD7 (0xBC = active at 60% on his unit). Curve tables hold
        // the family-standard layout (structural only - NOT curve-verified). 0xD6 sits 05
        // and flips to 03 under Extreme on its own - the 16th board of the #52 observation.
        // RPM on as 16-bit pairs at the family-standard 0xC8:0xC9 / 0xCA:0xCB (owner
        // decision 2026-10-04): his tach reads (~1904 rpm on both fans, high bytes 00; all 00
        // with the fans stopped in the curve capture) sit in the zone where the 1-byte and
        // 16-bit formats give the same number (TECHNICAL §16). The 16-bit read is the one
        // that cannot be wrong there: it equals the 1-byte read while the high byte is 00
        // and is the correct one as soon as it is not, and app versions without the 16-bit
        // reader ignore the field. CONFIRMED by the owner's HWiNFO64 side-by-side (#228,
        // 2026-10-05): 716 / 728 rpm - below the coinciding zone - read identically in
        // both programs, as did 1904 / 1904 and 6373 / 6459. One more observation, nothing written: 0xF5 /
        // 0xF7 / 0xF9 move per scenario in his captures - not seen on other G2 boards,
        // meaning unknown.
        //   First power test (#228, same day): internally clean (0% drift, byte readbacks
        //   intact in all four phases - SWITCHING PROVEN on hardware, Silent 1D accepted),
        //   but numerically flat: the CPU sat pinned at ~2605 MHz in every phase at 51 C -
        //   the machine never left an efficiency state (boosts past 4 GHz outside the test,
        //   owner-confirmed), so no profile limit came into play. TECHNICAL 60.6 records
        //   the signature; the state proved TRANSIENT on this machine - see below.
        //   Tested via the owner's next run (#228, 2026-10-02, 1% drift, clean readbacks):
        //   Silent = a REAL power cap, 83% of Balanced's work at 55 vs 71 C on slower fans
        //   (duty 38 vs 54); Extreme a real +23% (4256 vs 3445 MHz) at 85 C with the fans
        //   ramped. His usage checks said the same (Silent audibly quieter, Extreme ramps).
        //   Whatever pinned the clock in run 1 did not recur; cause not established.
        //   Curve VERIFIED (issue #229, the same owner's third report): his test curve sits
        //   byte-for-byte at the shipped 0x72 (25-75) and 0x8A (20-70) on both fans. His
        //   MSI Center (2.0.71) enables the curve as 0xD4=9D - bit7 on the current value
        //   instead of our fixed 8D, the known pattern from #138; both work. Tachometers
        //   read 00 in that capture (fans stopped).
        //   A second owner (issues #391 / #393 / #395, firmware .104, MSI Center 2.0.48, RTX 5070,
        //   app 1.47.0): curve VERIFIED again (#393, test curve byte-for-byte at 0x72 / 0x8A);
        //   extended power test clean (#395, CPU+GPU load, Balanced 100/99/100, every phase read
        //   back as written): Silent 86% of Balanced's work at 31 vs 48 W CPU (2798 vs ~3220 MHz,
        //   60 vs 65-67 C, ~2450 vs 3400-3670 rpm), Extreme 127% at 87 W (4072 MHz, 86 C) -
        //   agreeing with #228. His profile capture (#391) has four identical columns (C4/8D), no
        //   switching. His second capture (#424, app 1.48.0) switched all four scenarios: shift
        //   C1/C1/C4/C2, fan 1D/0D/8D/0D (8D = his own Advanced curve), 0xEB=00 throughout (no
        //   super-battery register in the recipe) - the recipes 1:1, all three checks ticked.
        //   0xD6 read 05/05/03/05 - observation only.
        new() { Name = "MSI Pulse A16 AI+ C3HWFKG",         FirmwarePrefixes = new[] { "15PKIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "Xakson, AiM-lab-owl", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/228",
                CreditIssues = Issues("Xakson:228,229; AiM-lab-owl:391,393,395,424") },
        new() { Name = "MSI GV62 8RD",                      FirmwarePrefixes = new[] { "16JFEMS1" }, Tier = Tier.Experimental, ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Thin GF63 12HW",                FirmwarePrefixes = new[] { "16R7IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Thin 15 B12UCX / B12VE (16R8IMS2) - fan curve VERIFIED (issue #111): the test curve sits
        // byte-for-byte at the shipped 0x72; the GPU part was not written, the same signature as
        // the sibling 16R8IMS1 (Thin GF63 12VE) on the same MS-16R8 board, and teardown videos of
        // the Thin 15 B12 chassis show a SINGLE fan, so SingleFan like the sibling. Fan RPM: 0xC9
        // single-byte divisor, live through the whole power test (2791-5085 rpm).
        // TESTED on the owner's clean re-run (issue #159; the "not idle" banner there was the
        // fixed-bar false alarm on a 12-thread CPU - shares an even 83.2 everywhere, drift 3%):
        // Silent is a real cap, 87% of Balanced's work at 78 vs 95 C on slower fans. Board
        // trait recorded, not to be "fixed": EXTREME runs SLOWER than Balanced here (78% of its
        // work) with the CPU pinned in a flat 3086-3099 MHz band at only 79 C on fast fans -
        // a deliberate-looking clock cap under C4, not thermals (Balanced sat at 95 C and was
        // faster). The owner was asked for an optional HWiNFO power reading to chase it.
        // A second owner's per-scenario snapshot (issue #162) re-confirms every recipe byte
        // with four distinct columns - both owners share the credit.
        // A third owner's power test (issue #271, a B12VE, app 1.41.0) is clean (1% drift, every
        // phase's bytes read back) and confirms stable switching and per-profile fan speeds
        // (Silent ~2790, Balanced ~3560, Extreme ~4180 rpm). The CPU held ~2.9 GHz in every
        // phase at 63-68 C, so this run cannot show the power cap; his Windows plan was a custom
        // one named "Gaming Capped" (hypothesis, unverified: it caps the processor state).
        new() { Name = "MSI Thin 15 B12UCX / B12VE",        FirmwarePrefixes = new[] { "16R8IMS2" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, FanCurve = ModernCurveVerified with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "arcfybr, pushtamper-nice, skinthread", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/111",
                CreditIssues = Issues("arcfybr:110,111,112,159; pushtamper-nice:162; skinthread:271") },
        new() { Name = "MSI Thin A15 B7VF",                 FirmwarePrefixes = new[] { "16RKIMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Thin A15 B7VF",                 FirmwarePrefixes = new[] { "16RKIMS2" }, Tier = Tier.Experimental, FanCurve = ModernCurve with { SingleFan = true }, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Prestige 15 A11SCX",            FirmwarePrefixes = new[] { "16S6EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Prestige 15 A12SC / A12UC",     FirmwarePrefixes = new[] { "16S8EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI GS66 Stealth 11UE / 11UG",      FirmwarePrefixes = new[] { "16V4EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        new() { Name = "MSI Creator 15 A11UE",              FirmwarePrefixes = new[] { "16V4EMS2" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Stealth GS66 12UE / 12UGS (16V5EMS1) - owner per-scenario capture (issue #208, MSI
        // Center 2.0.48, firmware .107, a 12UGS unit) matches StdRecipes 1:1 in all four
        // scenarios, real Silent column (0xD4=1D) and eco 0xEB=0F included. Curve VERIFIED
        // (#209): his test curve sits byte-for-byte at the shipped 0x72/0x8A on both fans.
        // Still Experimental: his power test (#210) could not be scored (19% baseline drift;
        // its Extreme phase ran at 1.8 GHz and 68 C - the coolest and slowest phase at once,
        // hypothesis: the budget shifts to the GPU under a combined load, unverified) - a
        // readable run or the remaining two hardware checks promote it. RPM: 0xC9/0xCB moved
        // per scenario but all readings sat in the coinciding zone above ~1870 rpm
        // (TECHNICAL 16) - left off until an idle reading classifies the format.
        new() { Name = "MSI Stealth GS66 12UE / 12UGS",     FirmwarePrefixes = new[] { "16V5EMS1" }, Tier = Tier.Experimental,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Themazin", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/208",
                CreditIssues = Issues("Themazin:208,209,210") },
        new() { Name = "MSI Stealth 15 A13V",               FirmwarePrefixes = new[] { "16V6EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // GE76 Raider 10UE (issue #471, nxxxzsorteo-cell, EC 17K2EMS1.103, BIOS E17K2IMS.10E, Dragon
        // Center 2.0.148, app 1.50.0): firmware without MSI_ACPI, block report in the Dragon
        // Center-era layout (System 21 / CPU 19 / VGA 18 / AP 8 instances). The scenarios moved
        // System[7] C1/C1/C4/C2 and System[9] 1D/0D/0D/0D - the recipes 1:1, Super Battery included.
        // Two things differ from the other boards on record. MSI_CPU[0] and MSI_VGA[0] read 5 instead
        // of 13, so without an entry the fingerprint (EcBlocks.LayoutKnown) does not match. The
        // tachometer slots MSI_AP[2..5] read 0 in all four captures with the fan duty at 58-67 % and
        // 48 %, so no tachometer is on record here and the path test skips its fan-curve step.
        //   Path test PASSED on 27 Dec 2026 (issue #471, app 1.51.0, Dragon Center services
        //   running): every profile read back as written right after the write and after the hold,
        //   Super Battery's C2 / 0D included, the original state confirmed afterwards, Super Battery
        //   21 % of Extreme's work (986 vs 4173 MHz). Experimental until the two checks the test
        //   cannot make (Silent by ear, stable switching). The owner has fitted custom fans and
        //   gives that as the reason for the missing rpm: a report from a laptop with the original
        //   fans will show whether MSI_AP[2..5] hold the tachometers here as elsewhere.
        new() { Name = "MSI GE76 Raider 10UE / 10UG", FirmwarePrefixes = new[] { "17K2EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks with { CpuRpm = null, GpuRpm = null },   // block report in issue #471
                Credit = "nxxxzsorteo-cell", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/471",
                CreditIssues = Issues("nxxxzsorteo-cell:471") },
        // GE76 Raider 11U / 11UH / GP76 Leopard 11UG (17K3EMS1) - the reporter's machine is
        // a GP76 Leopard 11UG (issue #200 follow-up; name confirmed on msi.com, and its
        // product code 9S7-17K3xx carries the same MS-17K3 board id) - the GE76/GP76 twin
        // lines share the board, the GE66/GP66 pattern.
        // Owner per-scenario dump set (issue #200,
        // MSI Center 2.0.48, firmware .115): all four vendor states present with a real
        // Silent column (0xD4=1D) - the Extreme and Super Battery tiles were clicked in
        // swapped order, so those two columns hold each other's state, but the data is
        // complete and matches StdRecipes 1:1 (0xEB=0F in the eco state - this Intel board
        // uses the limiter normally).
        //   Tested via the same owner's power test (issue #200, 2026-09-20): baseline
        //   drift 1%, Silent at 91% of Balanced's work on far slower fans (~2800 rpm on
        //   both against 3571/3874), Extreme +14% (4756/5108 rpm). CPU sat at 94 C in
        //   every phase - a hot chassis, but no thermal cutoff. Switching stable with
        //   clean byte readbacks in all four phases.
        //   RPM: both tachs live at 0xC9/0xCB as single-byte divisors, format shared with
        //   the sibling 17K4EMS1 (GE76 12UE, Tested). Hardware-confirmed: the owner's
        //   per-profile HWiNFO64 readings (~2800 Silent, ~3400/3800 Balanced, ~4780 CPU
        //   in Extreme) line up with the app's readout from the same profiles.
        //   Curve VERIFIED (#219): his test curve sits byte-for-byte at the shipped 0x72/0x8A
        //   on both fans. Capture note worth keeping: on this machine MSI Center allows
        //   editing the fan curve only in the "User" scenario (Performance Level "Turbo" +
        //   Fan Speed "Advanced") - useful wording for future capture instructions.
        new() { Name = "MSI GE76 Raider 11U / 11UH, GP76 Leopard 11UG", FirmwarePrefixes = new[] { "17K3EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "ezn24", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/200",
                CreditIssues = Issues("ezn24:200,219") },
        // Monster Tulpar T7 V25.1 (17K3EF81) - a Monster-branded laptop on the MSI MS-17K3 board
        // (the board code 17K3 is the GE76 Raider / GP76 Leopard's, 17K3EMS1 above) with Monster's
        // own EC firmware line, hence a separate prefix. The owner's per-scenario capture (issue
        // #327, firmware .107, Monster's "Feature Manager" 1.0.2111) matches StdRecipes 1:1 with a
        // real Silent: shift C1/C1/C4/C2, fan 1D/0D/0D/0D, 0xEB=0F only in Super Battery (0x34
        // constant 01 - ignored). His hardware checks were made with Monster's software, since
        // GhostDeck did not recognise the prefix yet, so the entry starts Experimental, without the
        // sibling's verified curve and RPM until this firmware shows them.
        new() { Name = "Monster Tulpar T7 V25.1 (MSI MS-17K3 board)", FirmwarePrefixes = new[] { "17K3EF81" }, Tier = Tier.Experimental,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "mrhozudogru", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/327",
                CreditIssues = Issues("mrhozudogru:327") },
        // (Raider GE76 12UE moved to the Tested block above — issues #45 / #47.)
        // 17K5IMS1 - Vector GP76HX 12UHS added on an owner's report (issue #460, MasonHXTI, firmware
        // .104, BIOS E17K5IMS.308, MSI Center 2.0.48): Silent C1/1D and Balanced C1/0D match the
        // recipes; the Extreme column reads C1/0D and the Super Battery column C4/0D with 0xEB=00, so
        // those two profiles are not confirmed by the capture. His power test (app 1.48.0, processor and
        // graphics load) read every profile back as written; the two Balanced phases differ by 7 %, so
        // the work figures cannot be compared and the entry stays Experimental until an extended run.
        //   RPM enabled: both tachs live at 0xC9/0xCB with 0xC8/0xCA at 00, the 17K3/17K4 layout. Under
        //   load, at the same 85 % of the curve: ~2400 rpm in Silent, ~4000 in Balanced (both phases)
        //   and ~5100 in Extreme (raw C8/CD, 77/77, 5E/5E).
        new() { Name = "MSI Raider GE77 HX 12UGS, Vector GP76HX 12UHS", FirmwarePrefixes = new[] { "17K5IMS1" }, Tier = Tier.Experimental,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Vector GP77 13VG (17K7EMS1) - a new board code of the 17Kx line (17K3 / 17K4 / 17K5,
        // all one msi-ec conf with StdRecipes); 17K7EMS1 itself is not in msi-ec (checked
        // 2026-11-24). Experimental on family evidence: the owner's capture (issue #372,
        // firmware .104, MSI Center 2.0.75) was taken without switching scenarios - every
        // column reads shift 0xD2=C4, fan 0xD4=0D, 0xEB=00 and only temperatures drift - so
        // the recipes are the family's, not measured on this board. What the capture does
        // show matches the siblings: shift / fan at 0xD2 / 0xD4, charge limit 0xD7 (BC = 60 %),
        // factory fan tables at 0x72-0x78 / 0x8A-0x90.
        //   Curve VERIFIED (#373): the test curve (CPU 25/35/45/55/65/75, GPU 20/30/40/50/60/70)
        //   sits byte-for-byte at the shipped 0x72/0x8A on both fans.
        //   RPM: live single-byte divisors at 0xC9/0xCB with high bytes 00 in the curve dump
        //   (E1/EA = ~2120/2040 rpm), the 17K3/17K4 format.
        //   TESTED (4 Dec 2026): two clean power tests by the same owner (#380 standard, #381
        //   extended; app 1.47.0, CPU+GPU load, every phase's bytes read back as the recipes,
        //   2 % / 1 % drift). Silent did Balanced's work (99 %) on far slower fans (~2700 vs
        //   ~3800-4300 rpm) - the "quieter, not slower" trait; Extreme = Balanced (100-101 %)
        //   under the combined load (the shared-budget pattern).
        //   Two-table test (#382, two fans): fan 1 (CPU) follows the HIGHER of the two tables
        //   (25/25 2148, 25/45 2699, 45/25 2724 rpm; 0 % in either table changes nothing while the
        //   other holds 45 %), fan 2 (GPU) follows table 2 only. The owner's MSI Center accepts 0 %
        //   on every point (both fans stopped, 0 rpm) and the fans peaked near 5800 rpm.
        //   Recipes measured on this board (issue #390, a second owner, firmware .102, MSI Center
        //   2.0.48 with a real Silent): the first GP77 capture with the scenarios switched -
        //   0xD2 C1/C1/C4/C2, 0xD4 1D/0D/0D/0D, 0xEB 00/00/00/0F, StdRecipes 1:1. 0xD6 read
        //   05/05/03/05 (not written on this board; observation only).
        //   The same owner's power test (#392, firmware .102, app 1.47.0, CPU+GPU load, Windows
        //   plan Balanced) is clean (bytes read back as the recipes, 3 % drift) and here Silent
        //   caps the board: 95 % of Balanced's work, 45 vs 52 W, 4447 vs 4697 MHz, fans ~2700 vs
        //   4730/3850 rpm; Extreme 98 % with the fans at ~5130 rpm. Why it caps here and did not
        //   in #380/#381 (.104) is not known. The curve report (#394, MSI Center 2.0.48) found the
        //   test curve byte-for-byte at 0x72 / 0x8A again, so the curve holds on .102 too.
        new() { Name = "MSI Vector GP77 13VG",              FirmwarePrefixes = new[] { "17K7EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "stimul14, fabrika41rus", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/372",
                CreditIssues = Issues("stimul14:372,373,380,381,382; fabrika41rus:390,392,394") },
        // Alpha 17 C7VF / C7VG (17KKIMS1) - owner-verified (issues #152/#153, MSI Center 2.0.48,
        // app 1.36.0, firmware .115), the first Alpha-line board confirmed on real hardware.
        // Curve VERIFIED (#152): the test curve sits byte-for-byte at the shipped 0x72/0x8A on
        // BOTH fans. TESTED on his power test (#153): the run tripped the 99-C guard in Extreme
        // (thermally tight chassis - the safety cutoff working, noted, not a defect), but the
        // data is clean (own share an even 93 throughout): Silent delivers 89% of Balanced's
        // work at 76 vs 85 C on slower fans (57 vs 80% duty) - a real cap - and Extreme ran
        // +16% before the cutoff, with every phase reading its bytes back intact.
        //   RPM: live single-byte divisors at 0xC9/0xCB with high bytes 00 (Silent loaded
        //   A3 = ~2930 rpm, Extreme loaded 60 = ~4980) - the Katana-family scheme; owner
        //   asked to cross-check against HWiNFO64.
        //   Super Battery: no 0xEB write - the owner's per-scenario capture (issue #151, four
        //   distinct columns, recipes 1:1 otherwise) shows 0xEB at 00 in EVERY column including
        //   Super Battery, the same no-limiter pattern as the other AMD boards (Bravo 15/17,
        //   Raider A18). 0x34 reads 01 everywhere (left alone), and 0xD6 read 03 only under
        //   the vendor's Extreme (the #52 observation).
        //   A second owner (issue #402, firmware .115, MSI Center 2.0.48, Silent check ticked; #401
        //   was his first try without the full dump): 0xD2 C1/C1/C4/C2, 0xD4 1D/0D/0D/0D and 0xEB
        //   00 in every column - the recipes 1:1 again.
        new() { Name = "MSI Alpha 17 C7VF / C7VG",          FirmwarePrefixes = new[] { "17KKIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "Liuwins, yuan7s", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/152",
                CreditIssues = Issues("Liuwins:151,152,153,161; yuan7s:401,402") },
        // Katana GF76 11UC / 11UD (17L2EMS1) - owner per-scenario dump (issue #165, MSI Center
        // 2.0.61, app 1.36.0) matches StdRecipes 1:1 with a real Silent column and four distinct
        // columns; no hardware checks yet, so the tier stays Experimental until his power test.
        // RPM: CPU tach live as a single-byte divisor at 0xC9 (D0-D5 = ~2250 rpm) with 0xCB at
        // 00 in every column (GPU fan parked at idle, the GF63 pattern) - CPU address ships,
        // owner asked to cross-check against HWiNFO64.
        //   Second owner (issues #325 + #326, SHAFIJAN, Katana GF76 11UD, .108, MSI Center 2.0.75
        //   with a real Silent tile): the per-scenario capture matches StdRecipes 1:1 again (Fan
        //   Boost was on in his Extreme column, 0x98=82), and the curve wizard found both test
        //   curves byte for byte at the shipped 0x72 / 0x8A - curve VERIFIED. Both owners credited
        //   for correct reports; the tier still waits for a power test. GPU tach on as the
        //   0xCA:0xCB pair (database 20261209): his 0xCB was live in every scenario (7B/B0/48/8D).
        new() { Name = "MSI Katana GF76 11UC / 11UD",       FirmwarePrefixes = new[] { "17L2EMS1" }, Tier = Tier.Experimental,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "VictorNIK-ghost, SHAFIJAN", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/165",
                CreditIssues = Issues("VictorNIK-ghost:165; SHAFIJAN:325,326") },
        // Crosshair 17 B12UGZ / Katana GF76 12UE (17L3EMS1) - the twin lines share the
        // MS-17L3 board (the reporter's machine in issue #217 is a Katana GF76 12UE-655XRU,
        // caught in the "Actual model" field; board id confirmed via MS-17L3 service parts).
        // His per-scenario capture (MSI Center 2.0.48, firmware .108) matches StdRecipes 1:1
        // in all four scenarios, real Silent column and eco 0xEB=0F included. Still
        // Experimental: his power test (#218) could not be scored (21% drift, the machine sat
        // thermally saturated at 84-86 C through every phase). RPM: 0xC9/0xCB moved per
        // scenario but every reading sat above ~1870 rpm where the single-byte and 16-bit
        // formats coincide (TECHNICAL 16) - left off until an idle reading classifies it.
        new() { Name = "MSI Crosshair 17 B12UGZ, Katana GF76 12UE", FirmwarePrefixes = new[] { "17L3EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "knyaz-ostrov", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/217",
                CreditIssues = Issues("knyaz-ostrov:217,218") },
        new() { Name = "MSI Katana GF76 12UC",              FirmwarePrefixes = new[] { "17L4EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Katana 17 B12UCXK / B12VGK (17L5EMS2) - fan curve VERIFIED (issue #125): the B12VGK
        // owner's test curve sits byte-for-byte at the shipped 0x72/0x8A. Tier stays
        // Experimental: his scenario capture (issue #124) holds identical bytes in all four
        // columns, and his power test (issue #126) ran with Fan Boost ON and 8% drift.
        // Three owners' captures on this board (#58 all Super Battery, #124 and #277 all
        // Extreme, firmware .115, MSI Center 2.0.46/2.0.48) came out with one scenario in every
        // column; the cause is not known, so a power test (which switches by itself) is the
        // way to promote it. B12VEK (issue #277, bel5656) is the same MS-17L5 board (parts
        // catalogues list B12VGK/B12VFK/B12VEK together), hence the third name. RPM stays off on purpose: the sibling
        // 17L5EMS1 reports fan speed as 16-bit wide-tach pairs, and one dump with
        // low-byte-only values cannot rule that out here - a dump with a live 0xC8 would.
        //   First capture with the scenarios coming through (issue #319, bel5656 again, .115,
        //   MSI Center 2.0.48): four distinct columns matching StdRecipes 1:1 - shift C1/C1/C4/C2,
        //   fan 1D/0D/0D/0D with the real Silent, 0xEB=0F only in Super Battery. The recipes are
        //   confirmed by the vendor's own writes; the tier waits for the power test. No full dump
        //   came with it, so the RPM question above stays open.
        //   Fourth owner (Kamiliukass, B12VGK, .115, MSI Center 2.0.75, issues #332/#333): Balanced
        //   C1/0D and Extreme C4 match (0xD4=8D there with the Advanced curve on); the "Silent" tile
        //   wrote the Super Battery state C2/0D/EB=0F; a fourth column (0x34=01, C1/0D) matches no
        //   scenario. The curve check found the test curve at 0x72/0x8A again. Its full dump read
        //   0xC8:0xC9 / 0xCA:0xCB = 00:84 / 00:95 (~3620 / ~3210 rpm, the coinciding zone), so RPM
        //   stays off.
        //   TESTED by measurement (AiM-lab-owl, firmware .111, MSI Center 2.0.48, app 1.48.0): his
        //   capture (#419) switched all four scenarios and matches StdRecipes 1:1 (real Silent 1D,
        //   0xEB=0F only in Super Battery; Extreme 0xD4=8D = his own Advanced curve), all three checks
        //   ticked; his extended power test (#421, CPU+GPU load) is clean - every phase read back as
        //   written, Balanced 100/101/101: Silent 90% of Balanced's work at 4194 vs ~4660 MHz, 30 vs
        //   37 W, CPU 79 vs 94 C; Extreme 105% at 4903 MHz, 42 W. His curve check (#420) found the
        //   test curve at 0x72/0x8A once more.
        //   RPM ON as 16-bit wide-tach pairs: the #420 dump reads 0xC8:0xC9 = 01:0F and 0xCA:0xCB =
        //   01:3D (~1760 / ~1510 rpm) - the live high byte the note above was waiting for, the
        //   sibling 17L5EMS1 format. 0x34 read 00/00/01/00 in #419 - observation only.
        new() { Name = "MSI Katana 17 B12UCXK / B12VGK / B12VEK", FirmwarePrefixes = new[] { "17L5EMS2" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Dkrimz, bel5656, Kamiliukass, AiM-lab-owl", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/421",
                CreditIssues = Issues("Dkrimz:124,125,126; bel5656:277,319; Kamiliukass:332,333; AiM-lab-owl:419,420,421") },
        // Katana 17 HX B14WGK (17L7EMS1) - fan curve VERIFIED (issue #266, kaszaslevi04, firmware
        // .106, MSI Center 2.0.48): the test curve sits byte for byte at the shipped 0x72/0x8A. His
        // scenario capture (issue #265) matches StdRecipes 1:1 with a real Silent (0xD4=1D), zero
        // hardware checks, so the tier stays Experimental until a power test. RPM stays off: 0xC8 and
        // 0xCA read 00 next to live 0xC9/0xCB (A6/AE), and the sibling 17L5EMS1 reports fan speed as
        // 16-bit pairs - one idle dump cannot tell the two schemes apart (as in issue #232).
        // B14WFK (issue #269, brnxt0, firmware .106, MSI Center 2.0.48) is the same MS-17L7 board
        // (msi.com lists WGK/WFK/WEK on one spec page; parts catalogues file B14WFK under MS-17L7).
        // His capture matches StdRecipes again, 0x34 included; Extreme read 0xD4=8D, i.e. the
        // vendor's fan setting was on Advanced in that scenario - a setting, not another recipe.
        // TESTED (issues #409/#410, AiM-lab-owl, firmware .106, MSI Center 2.0.48, app 1.47.0): all
        // three hardware checks confirmed (Silent quieter or lower power than Balanced, Extreme full
        // power, stable switching with the profile read back as selected). That scenario capture held
        // the same values in all four columns (C4/0D, 0x34=00), so the recipes rest on #265 and #269.
        // The curve report found the CPU table at 0x72 byte for byte; the GPU table at 0x8A read
        // 20/30/40/49/60/70 against a test curve of 20/30/40/50/60/70. RPM stays off (0xC8/0xCA 00
        // next to live 0xC9/0xCB again).
        new() { Name = "MSI Katana 17 HX B14WGK / B14WFK",  FirmwarePrefixes = new[] { "17L7EMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "kaszaslevi04, brnxt0, AiM-lab-owl", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/266",
                CreditIssues = Issues("kaszaslevi04:265,266; brnxt0:269; AiM-lab-owl:409,410") },
        new() { Name = "MSI Stealth GS76 11UG",             FirmwarePrefixes = new[] { "17M1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Creator 17 B11UE (17M1EMS2) - owner's capture (issue #346, MSI Center Pro) matches the recipes
        // in Silent, Balanced and Super Battery; its High Performance wrote 0xD2=C0 / 0xD4=4D where our
        // Extreme writes C4 / 0D - open until a power test.
        new() { Name = "MSI Creator 17 B11UE",              FirmwarePrefixes = new[] { "17M1EMS2" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "urbanitesinaframe", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/346",
                CreditIssues = Issues("urbanitesinaframe:346") },
        // Creator Z17 (17N1EMS1) — fan curve VERIFIED (issue #77): tracer speeds set in MSI Center
        // sit byte-for-byte at the shipped 0x72 / 0x8A. Tier stays Experimental: the same report's
        // power test ran thermally saturated (94-95 C in every phase), so Silent is unconfirmed.
        //   Second owner (issue #456, ZuwaiiVR, firmware .109, MSI Center Pro 2.1.42): the test curve
        //   sits byte for byte at 0x72 / 0x8A again. Observation: 0xD2=C0 and 0xD4=4D under that
        //   program, the values its High Performance writes on 17M1EMS2 (#346).
        //   His per-scenario capture (issue #461, firmware .109, MSI Center Pro 2.1.42): Silent C1/1D,
        //   Balanced C1/0D and Super Battery C2/0D with 0xEB=0F are the standard recipes; High
        //   Performance writes shift 0xD2 = C0, not the family's C4, with fan 0xD4 = 4D while the test
        //   curve was active. The first owner's machine held C0 before its power test (#77). Extreme
        //   mirrors the vendor (C0), and ShiftTurboValue makes detection report C0 as Extreme, as on
        //   14D3EMS1 (#170). Extreme with C0 has not been through a power test on this board yet.
        new() { Name = "MSI Creator Z17 A12UGST",           FirmwarePrefixes = new[] { "17N1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurveVerified,
                ShiftTurboValue = 0xC0,
                Recipes = new()
                {
                    [ProfileId.Silent]       = new (byte, byte)[] { (0xD2, 0xC1), (0xD4, 0x1D), (0xEB, 0x00) },
                    [ProfileId.Balanced]     = new (byte, byte)[] { (0xD2, 0xC1), (0xD4, 0x0D), (0xEB, 0x00) },
                    [ProfileId.Extreme]      = new (byte, byte)[] { (0xD2, 0xC0), (0xD4, 0x0D), (0xEB, 0x00) },
                    [ProfileId.SuperBattery] = new (byte, byte)[] { (0xD2, 0xC2), (0xD4, 0x0D), (0xEB, 0x0F) },
                },
                Credit = "oscarschulzbongert-oss, ZuwaiiVR", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/77",
                CreditIssues = Issues("oscarschulzbongert-oss:77; ZuwaiiVR:456,461") },
        new() { Name = "MSI Stealth GS77 12U",              FirmwarePrefixes = new[] { "17P1EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Stealth 17 Studio A13VI (17P2EMS1) - owner's capture (issue #82) matches StdRecipes 1:1 and the
        // power test (#83, -4% drift) read every profile back as written; Silent and Balanced did the
        // same work under the combined load, so the tier waits for the owner's ear.
        new() { Name = "MSI Stealth 17 Studio A13VI",       FirmwarePrefixes = new[] { "17P2EMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Sheidy007", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/82",
                CreditIssues = Issues("Sheidy007:82,83") },
        new() { Name = "MSI Titan GT77 12UHS",              FirmwarePrefixes = new[] { "17Q1IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB) },
        // Titan GT77HX 13VH (17Q2IMS1) - first owner's capture (issue #438, Halbouny, firmware .10E,
        // MSI Center 2.0.77 without a real Silent): Balanced C1/0D, Extreme C4/0D and Super Battery
        // C2/0D with 0xEB=0F match the recipes; the "Silent" column is the Super Battery state. Silent
        // and Extreme checks ticked, stable switching not - Tested once the owner confirms it.
        new() { Name = "MSI Titan GT77HX 13VH",             FirmwarePrefixes = new[] { "17Q2IMS1" }, Tier = Tier.Experimental, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Halbouny", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/438",
                CreditIssues = Issues("Halbouny:438") },
        // Sword 17 HX B14VGKG (17T2EMS1) - owner report and verification (issue #139, MSI Center
        // 2.0.72, app 1.36.0). Curve VERIFIED: his test curve (CPU 25/35/45/55/65/75, GPU
        // 20/30/40/50/60/70) sits byte-for-byte at the shipped 0x72/0x8A.
        // TESTED on his power test, read with the run's own caveat: it is heat-limited (86 C
        // ceiling, 17% end-to-end drift), so Extreme and Balanced converge and cannot be ranked
        // apart. Silent still shows a real cap - it ran first, when the machine was coolest and
        // therefore fastest, yet delivered 88% of Balanced's work at 5 C lower CPU (72% vs 80%
        // CPU load), and every phase read its bytes back intact. No fan RPM in the capture (both
        // tachometer columns blank), so RPM stays off until a dump shows it.
        new() { Name = "MSI Sword 17 HX B14VGKG",           FirmwarePrefixes = new[] { "17T2EMS1" }, Tier = Tier.Tested,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "GalacticPasha", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/139",
                CreditIssues = Issues("GalacticPasha:139") },
        // Pulse 17 AI C1VGKG / C1VFKG (17T3EMS1) - NEW prefix, absent from msi-ec; added from
        // an owner's per-scenario snapshot (issue #182; name confirmed on msi.com: Ultra 7
        // 155H + RTX 4070/4060, the Pulse 16 AI's 17-inch sibling). Balanced C1, Extreme C4,
        // Super Battery C2 + 0xEB=0F; the "Silent" column showed the Super Battery set (the
        // MSI Center 2.0.71 lineup trap).
        //   Tested via the same owner's power test (issue #195): the run tripped the 99 C
        //   safety fuse during Extreme (thermally tight chassis - the Alpha 17 pattern,
        //   recorded here, protection working as designed), but the data before the cutoff
        //   is decisive: Silent at 82% of Balanced's work on far quieter fans (duty 35 vs
        //   60, 78 vs 92 C) - and Silent ran FIRST, in the coolest phase, so the cut is
        //   drift-resistant even though the aborted run has no baseline repeat. Extreme
        //   measured +8% on the five samples before the cutoff. Switching stable with clean
        //   byte readbacks in all three phases, which also confirms the assumed Silent fan
        //   byte 0x1D on real hardware.
        //   RPM: 16-bit wide-tach pairs 0xC8:0xC9 / 0xCA:0xCB. The power-test dumps all sat
        //   above ~1870 rpm, where the raw divisor fits in one byte and the two formats
        //   coincide (84/83 then 55/57 rising with load, high bytes 00); the curve capture
        //   (#196) caught the GPU fan slower and settles the format: 0xCA:0xCB = 01:10 =
        //   272 = ~1757 rpm, high byte non-zero. Owner asked to cross-check HWiNFO64 once
        //   the 16-bit readout ships.
        //   Curve VERIFIED (#196): his test curve sits byte-for-byte at the shipped
        //   0x72/0x8A on both fans.
        new() { Name = "MSI Pulse 17 AI C1VGKG / C1VFKG",   FirmwarePrefixes = new[] { "17T3EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "SorgZZ", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/195",
                CreditIssues = Issues("SorgZZ:182,195,196") },
        // Crosshair 17 HX AI D2XW (17T4EMS1) - owner per-scenario dump (issue #148, MSI Center
        // 2.0.48, app 1.36.0, firmware .103) matches StdRecipes 1:1: shift 0xD2 C1/C1/C4/C2,
        // fan 0xD4 1D/0D/0D/0D with a real Silent column, 0xEB=0F only in Super Battery, four
        // distinct columns. All three hardware checks confirmed - the Tested bar. 0x34 reads
        // 01 in every scenario (the GE78 HX 14VHG pattern), so the recipes leave it alone.
        //   RPM: live single-byte divisors at 0xC9/0xCB with the high bytes 0xC8/0xCA at 00
        //   in every column (C2/C3 = ~2460 rpm idle in Silent) - the Katana-family scheme;
        //   owner asked to cross-check against HWiNFO64.
        //   Kbd backlight observation: 0xD3 read 83 in every column but 80 in the vendor's
        //   Super Battery (the 1583 pattern). Not wired up - 17T4EMS1 is absent from msi-ec,
        //   so the register stays observation-only until an owner write-check.
        //   Second owner (issues #356-#358, juniorventer1200-byte, firmware .107, MSI Center
        //   2.0.75, app 1.46.0): fan curve VERIFIED (#357) - his test curve sits byte-for-byte
        //   at 0x72/0x8A on both fans. His power test (#358) is clean (4 % drift, bytes read
        //   back intact): under the combined CPU+GPU load Silent does Balanced's work (104 %,
        //   4960 vs 4786 MHz) on far slower fans (2449 vs 3608 rpm) - "quieter, not slower";
        //   Extreme 105 % with the fans at ~4980 rpm. The tachs are 16-bit pairs: the high
        //   bytes read 01 at the slower speeds (0xC8:C9 = 01:03 = ~1850 rpm), matching the
        //   rpm the test reported. His snapshot (#356) held identical columns (C1/0D).
        new() { Name = "MSI Crosshair 17 HX AI D2XW",       FirmwarePrefixes = new[] { "17T4EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "SpeedPlayzz, juniorventer1200-byte", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/148",
                CreditIssues = Issues("SpeedPlayzz:148; juniorventer1200-byte:356,357,358") },
        // Titan 18 HX A14V / Raider 18 HX A14V (1822EMS1) - owner-verified (issue #239, MSI Center
        // 2.0.48 with the real Silent tile, firmware .312). Per-scenario capture matches
        // StdRecipes 1:1 in all four scenarios (shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D,
        // 0xEB=0F only in Super Battery) and all three hardware checks confirmed - the Tested
        // bar. The owner's machine is sold as the Raider 18 HX A14V while msi-ec lists this
        // firmware under the Titan 18 HX A14V; the sibling board 1824 is shared the same way
        // (Titan 18 HX Dragon Edition / Raider 18 HX AI), so the entry carries both names.
        //   RPM: 16-bit wide-tach pairs 0xC8:0xC9 / 0xCA:0xCB. Proven directly on the idle
        //   capture: the CPU pair read 01:1C / 01:1B in every column (~1700 rpm), a high byte
        //   a single-byte scheme never sets; the GPU pair read 00:00 (fan stopped at idle),
        //   enabled alongside as on every other carrier of this format.
        //   0xD6 flips 05 -> 03 under the vendor's Extreme on its own (17th board of the #52
        //   observation); 0x34 = 00 throughout, left alone. Curve tables hold the family layout
        //   at the shipped addresses, no test curve run yet - curve stays unverified.
        new() { Name = "MSI Titan 18 HX A14V, Raider 18 HX A14V", FirmwarePrefixes = new[] { "1822EMS1" }, Tier = Tier.Tested,
                // Fan curve VERIFIED (issue #260, same owner, firmware .312, MSI Center 2.0.74): the test
                // curve sits byte-for-byte at 0x72 / 0x8A on both fans; the GPU pair read 01:32 (high byte
                // set), the 16-bit format once more.
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "se-240717038", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/239",
                CreditIssues = Issues("se-240717038:239,260") },
        // Raider A18 HX A7VIG (182KIMS1) — owner per-scenario dump (issue #50) matches StdRecipes on
        // shift 0xD2 C1/C1/C4/C2 and fan 0xD4 1D/0D/0D/0D, and all three hardware checks passed, so
        // Tested. Super battery: upstream msi-ec maps 0xEB for CONF_G2_10, but MSI Center on this AMD
        // board leaves 0xEB=00 even in Super Battery (same as the Crosshair / AMD Bravos), so we drop
        // the write and mirror what MSI Center actually does. RPM: 0xC9/0xCB vary per scenario
        // (C8/C8 → 96/7D ≈ 2400-3800 RPM), the usual G2 layout. Fan curve VERIFIED (issue #55): the
        // owner's wizard capture shows the MSI Center test curve exactly at 0x72 (CPU: 19 23 2D 37 41
        // 4B) and 0x8A (GPU: 14 1E 28 32 3C 46), with 0xD4=8D — the shipped ModernCurve addresses.
        //   Second owner (issues #349 + #350, Shadeqrn, firmware .113, MSI Center 2.0.48): the capture
        //   matches byte for byte (0xEB 00 in every column again; tachs 0xC9/0xCB live with the high
        //   bytes 00), and his power test is clean (3 % drift, bytes read back intact): Silent does
        //   Balanced's work (103 %, 4375 vs 4259 MHz) on far slower fans (2352 vs 3546 rpm, 80 vs 88 C)
        //   - the "quieter, not slower" trait; Extreme under the combined CPU+GPU load equals Balanced
        //   with the fans at 4469 rpm (the shared-budget pattern).
        new() { Name = "MSI Raider A18 HX A7VIG", FirmwarePrefixes = new[] { "182KIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "afk789, Shadeqrn", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/50",
                CreditIssues = Issues("afk789:50,55; Shadeqrn:349,350") },

        // Raider A16 HX B8WH (265KIMS1) - NEW prefix, absent from msi-ec; added from one owner's
        // paired reports (issues #360/#361, warenbe, firmware .305, MSI Center 2.0.48 with the
        // real Silent tile, app 1.46.0). Name and board confirmed on msi.com (Ryzen 9 8940HX +
        // RTX 5070 Ti, SKU 9S7-265K22). Per-scenario capture matches StdRecipes 1:1: shift 0xD2
        // C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D, and 0xEB=00 in every column, Super Battery included
        // (the AMD Raider A18 pattern), so the 0xEB write is dropped. No hardware checks ticked
        // - Experimental until a power test. Fan curve VERIFIED (#361): the test curve sits
        // byte-for-byte at 0x72 (19 23 2D 37 41 4B) and 0x8A (14 1E 28 32 3C 46), 0xD4=8D.
        // RPM: 16-bit pairs 0xC8:C9 / 0xCA:CB (Super Battery 01:38 = ~1540 rpm, high byte set).
        // Observations only: 0xD3 82 -> 80 in Super Battery (the 1583 pattern), 0xF5/0xF7
        // change with every scenario.
        //   TESTED (21 Nov 2026): the owner's power test (#360, app 1.46.0, CPU+GPU load, 0 %
        //   drift, every phase's bytes read back intact) shows Silent capping the board: 84 W
        //   vs 105 W, 3645 vs 4027 MHz, 90 % of Balanced's work on fans at 1680 vs 3370 rpm;
        //   Extreme 107 % at 136 W with the fans at ~3985 rpm.
        //   Apex (issue #360 follow-up, 27 Dec 2026, app 1.51.0): the owner's MSI Center has the
        //   switch, and the diagnostic package saved with it on reads 0xD2 = C5 with 0xD4 = 0D,
        //   recorded in FourthMode. 0xD9 read 01 there, bit 4 clear - observation only.
        new() { Name = "MSI Raider A16 HX B8WH", FirmwarePrefixes = new[] { "265KIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                FourthMode = new FourthModeSpec("Apex", 0xC5),
                Credit = "warenbe", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/360",
                CreditIssues = Issues("warenbe:360,361") },

        // Crosshair A16 HX E8WGXK (265LIMS1) - NEW prefix, absent from msi-ec; added from one owner's
        // paired reports (issues #404/#405, kern068, firmware .102, MSI Center 2.0.48 with the real
        // Silent tile, app 1.47.0). Name on msi.com (Crosshair A16 HX E8WX series, E8WGXK = RTX 5070);
        // only E8WGXK is confirmed on this board. The 265K sibling's picture again: the per-scenario
        // capture matches StdRecipes 1:1 - shift 0xD2 C1/C1/C4/C2, fan 0xD4 1D/0D/0D/0D - and 0xEB=00
        // in every column, Super Battery included, so the 0xEB write is dropped. No hardware checks
        // ticked - Experimental until a power test. Fan curve VERIFIED (#405): the test curve sits
        // byte-for-byte at 0x72 (19 23 2D 37 41 4B) and 0x8A (14 1E 28 32 3C 46), 0xD4=8D.
        // RPM: pairs 0xC8:C9 / 0xCA:CB as on 265KIMS1 (00:F3 / 00:FB in the capture, high bytes 00).
        // Observations only: 0xD3 83 -> 80 in Super Battery, 0xF5/0xF7 change with the scenario.
        //   TESTED (11 Dec 2026): the same owner's power test (#426, app 1.48.0, CPU+GPU load, every
        //   phase read back as the recipes, 4 % drift): Silent 95 % of Balanced's work at 76 vs 85 W
        //   on fans at 2931 vs 3990 rpm; Extreme 108 % at 114 W, fans 4423 rpm.
        new() { Name = "MSI Crosshair A16 HX E8WGXK", FirmwarePrefixes = new[] { "265LIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "kern068", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/404",
                CreditIssues = Issues("kern068:404,405,426") },

        // Vector A18 HX A9WHG (182LIMS1) — owner dump (issue #54) shows the same picture as its Raider
        // sibling: recipe matches, 0xEB stays 00 in Super Battery → dropped. All three hardware
        // checks confirmed by the first owner → promoted to Tested.
        //   Second owner (issues #166/#167/#168, firmware .111, MSI Center 2.0.71): his machine
        //   is a RAIDER A18 HX A9WIG (msi.com line, RTX 5080 config 1:1) on the same MS-182L
        //   board - dual name added. Fan curve VERIFIED (#167): the test curve sits
        //   byte-for-byte at the shipped 0x72/0x8A on both fans. His power test (#168) is the
        //   cleanest run on record for this board: 1% drift, Silent a hard cap at 25% of
        //   Balanced's work (830 vs 3300 MHz), Extreme +30% with fan duty reading 150%, every
        //   phase's bytes read back intact. RPM enabled: both tachs live as single-byte
        //   divisors at 0xC9/0xCB, varying per scenario (9F-C8 = ~2390-3000 rpm) - unlike the
        //   first owner's constant reads; asked to cross-check HWiNFO64. His snapshot columns
        //   were shifted one tile (2.0.71 has no Silent), which the power test supersedes.
        //   0xD6 read 03 under the vendor's Extreme column - the #52 observation, first AMD
        //   board on that list.
        //   Third retail name (issue #172): a Raider A18 HX A9WJG (9955HX3D + RTX 5090, the
        //   line exists on msi.com) runs the same firmware. That owner's capture is also the
        //   first on this board with a REAL Silent column (MSI Center 2.0.48): recipes 1:1,
        //   0xEB=00 in every column re-confirmed, 0xD6=03 under the vendor's Extreme again.
        //   Issue #62 (stark23x, Vector, firmware .103, MSI Center 2.0.48): the same capture, 1:1 with
        //   a real Silent. His package power during a 4K video was 19-22 W in Silent and 18.5-20 W in
        //   Balanced; the cap of #168 shows under full load.
        new() { Name = "MSI Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG", FirmwarePrefixes = new[] { "182LIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "Skullkidsrevenge, bnjhdaskghsnlh, UzaydaGezen, stark23x", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/54",
                CreditIssues = Issues("Skullkidsrevenge:54; bnjhdaskghsnlh:166,167,168; UzaydaGezen:172; stark23x:62") },
        // Stealth A18 AI+ A3XWHG / A3XWJG (183KIMS1) - NEW prefix, added from an owner's read-only
        // per-scenario report (issue #369, D4rXiD3, an A3XWJG = Ryzen AI 9 HX 370 + RTX 5090,
        // firmware .105, MSI Center 2.0.48, app 1.48.0; both model names taken from the reports
        // in that issue). Four switched columns with a real Silent: shift 0xD2 C1/C1/C4/C2 and
        // fan 0xD4 1D/0D/0D/0D; 0xEB reads 00 in every column including Super Battery, so the
        // eco recipe is the mode byte alone (the AMD pattern).
        //   Observations: 0xD6 reads 03 only under the vendor's Extreme (the #52 observation);
        //   0xD3 reads 83 / 83 / 83 / 80, the 80 in Super Battery; 0x33 / 0x34 read 05 / 00 in
        //   all four scenarios of that report and 0D / 01 under Extreme with Cooler Boost in his
        //   second one - not written here.
        //   RPM: the second report (Extreme with Cooler Boost, 0x98 07 -> 87) holds live
        //   tachometers at 0xC9 / 0xCB (59 = ~5390 rpm, high bytes 00); the A3XWHG owner's
        //   capture in the same issue reads AD / 93 there (~2770 / ~3270 rpm).
        //   The fan tables are laid out as on the GE78HX: six thresholds at 0x6A-0x6F / 0x82-0x87,
        //   the first speed (0x72 / 0x8A) below the first of them, the six others at 0x73-0x78 /
        //   0x8B-0x90; 0x79 / 0x91 hold one more value past the table. The per-second samples of
        //   issue #464 follow this map: the GPU fan in 481 of 484, the CPU fan in 397 of 484. No
        //   wizard run here yet, so the map stays unverified.
        //   TESTED on the same owner's two power tests (issue #464, app 1.48.0, extended runs,
        //   23 Dec 2026): every phase's bytes read back, Balanced 100/101/100 and 100/100/100.
        //   With graphics load Silent ran at 53 W / 3371 MHz / ~2430 rpm / 63 C against
        //   Balanced's 91 W / 3733 MHz / ~2810 rpm / 75 C (90 % of its work), Extreme at 122 W /
        //   ~3940 rpm / 90 C (103 %). Processor only: Silent 54 W with both fans standing still
        //   for the whole phase at 52 C (91 %), Extreme 127 W (103 %). 0xD6 read 03 in the
        //   Extreme phase and 05 in the others, GhostDeck writing only 0xD2 / 0xD4.
        new() { Name = "MSI Stealth A18 AI+ A3XWHG / A3XWJG", FirmwarePrefixes = new[] { "183KIMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, CpuRpmAddr = 0xC9, GpuRpmAddr16 = 0xCA, GpuRpmAddr = 0xCB, FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "D4rXiD3", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/369",
                CreditIssues = Issues("D4rXiD3:369,464,484") },

        // Stealth 18 HX AI A2XW (1833EMS1) - NEW prefix, absent from msi-ec; added from one
        // owner's paired reports (issues #179/#180, an A2XWJG = Ultra 9 275HX + RTX 5090;
        // name confirmed on msi.com, which also lists an A2XWHG line). Per-scenario snapshot:
        // Balanced C1, Extreme C4, Super Battery C2 + 0xEB=0F - and the "Silent" column ALSO
        // reads C2 + 0xEB=0F, i.e. his MSI Center 2.0.73 tile writes the Super Battery set
        // (the lineup trap; the same version showed a real Silent on a Vector 17 HX AI in
        // #171, so the lineup follows the machine, not the version). StdRecipes regardless.
        //   Curve VERIFIED: his test curve sits byte-for-byte at the shipped 0x72/0x8A.
        //   Board quirk from his per-scenario diff: the Advanced curve tables live in the EC
        //   only while the Extreme scenario is active - MSI Center restores the factory
        //   tables in the other scenarios (observation only; our curve writes are direct).
        //   RPM: joins the wide-tach carriers - 16-bit pairs 0xC8:0xC9 / 0xCA:0xCB, both
        //   proven at idle (01:12 = 274 = ~1745 rpm, high byte non-zero).
        //   Tested via a second owner's clean power test (issue #202, an A2XW with the
        //   RTX 5080, firmware .310, drift 4%): Silent is a deep real cap - 71% of
        //   Balanced's work at duty 48/48 vs 56/56 and 17 C cooler - and Extreme measured
        //   +5%, a modest jump right at the drift bar (recorded as such; the CPU sat at
        //   89 C there). Switching stable with clean byte readbacks in all four phases.
        //   Credit shared: the first owner built the entry (registration, verified curve,
        //   the wide-tach discovery), the second delivered the deciding run.
        //   Third owner (issue #455, mzdyb, firmware .105, MSI Center 2.0.77): the test curve sits
        //   byte for byte at 0x72 / 0x8A again.
        new() { Name = "MSI Stealth 18 HX AI A2XW",         FirmwarePrefixes = new[] { "1833EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "funcompsition-hash, SorgZZ, mzdyb", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/180",
                CreditIssues = Issues("funcompsition-hash:179,180; SorgZZ:201,202; mzdyb:455") },

        // Crosshair 18 HX AI A2XW (1841EMS1) - NEW prefix, absent from msi-ec; added from an
        // owner's per-scenario dump set (issue #183; name confirmed on msi.com, Ultra 9
        // 275HX). MSI Center 2.0.48 with a REAL Silent column: shift 0xD2 C1/C1/C4/C2, fan
        // 0xD4 1D/0D/0D/0D, four distinct columns - and 0xEB reads 00 in every column
        // including Super Battery, so the eco recipe is the mode byte alone (the Alpha 17 /
        // A18 pattern, here on an Intel board). 0x34 reads 01 everywhere - left alone.
        //   RPM: joins the wide-tach carriers - 16-bit pairs 0xC8:0xC9 / 0xCA:0xCB. The GPU
        //   pair is proven at idle (01:00 and 01:01 = raw 256-257 = ~1860 rpm, high byte
        //   non-zero); the CPU pair read 00:FB there (the formats coincide above ~1870 rpm)
        //   and follows the board's format.
        //   Tested via the owner's CPU-only power test (issue #197, firmware .108): a
        //   complete run with the drift check - it ended 9% faster than it started, so
        //   profile gaps under 9% carry that caveat. Silent sits far beyond it: 63% of
        //   Balanced's work at 58 vs 66 C, and Silent ran first, in the run's slowest
        //   stretch, so the cut is real. Extreme measured +14%. Switching stable with
        //   clean byte readbacks in all four phases. Curve stays unverified (no curve
        //   capture yet).
        new() { Name = "MSI Crosshair 18 HX AI A2XW",       FirmwarePrefixes = new[] { "1841EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FanCurve = ModernCurve, Recipes = StdRecipes(0xD2, 0xD4, null),
                Credit = "sw1n3flu80085", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/197",
                CreditIssues = Issues("sw1n3flu80085:183,197") },

        // Stealth 16 AI+ B3WI (2631EMS1) - the first board in this table with a documented FOURTH
        // shift-mode value. It is NOT in msi-ec's conf table, so every address below comes from the
        // owner's own captures (issues #66 / #67), not from the driver.
        //   0xD2 across the four captures: C1, C4, C2 (with 0xEB=0F beside it) and C5. The first three
        //   are the comfort / turbo / eco values StdRecipes already writes, so the standard G2 recipe
        //   applies unchanged. C5 is the extra value, recorded in FourthMode.
        //   Fan curve VERIFIED: the wizard found the MSI Center test curve byte-for-byte at 0x72 (CPU:
        //   19 23 2D 37 41 4B) and 0x8A (GPU: 14 1E 28 32 3C 46) - the shipped ModernCurve addresses.
        //   RPM: 16-bit wide-tach pairs 0xC8:0xC9 / 0xCA:0xCB (#205). Every earlier reading sat
        //   above ~1870 rpm, where the raw divisor fits in one byte and the two formats coincide
        //   (high bytes 00); an idle Status screenshot settled the format - "7353 rpm" at 20%
        //   fan duty is the low byte alone (0x41 = 65), i.e. the pair 01:41 = 321 = ~1489 rpm.
        //   Owner asked to cross-check against HWiNFO64 once the 16-bit readout ships.
        //   Tested via a second owner (issues #185-#189, a Stealth 16 AI+ B3WH - name confirmed
        //   on msi.com, hence the second name): his snapshot shows the real Silent fan byte
        //   0x1D (MSI Center 2.0.48), and his clean power test (#189, 0% drift) measures
        //   Silent doing exactly Balanced's work on clearly slower fans (3376 vs 4401 rpm)
        //   with clean byte readbacks across all five phases. Extreme = Balanced's CPU work
        //   in both his runs - recorded, not held against promotion; both ran with the
        //   graphics load on, and a combined load appears to share one power budget
        //   (unverified). First Apex (C5) measurement on this board: accepted, correctly
        //   reverted, performs like Extreme - the Extreme recipe stays at the standard turbo
        //   value, the Vector 16 HX AI verdict. His curve capture re-confirms both tables
        //   (GPU slider 4 stored as 49 for a requested 50 - a snap, not a mismatch).
        //   Extended power test (#376, the same owner, app 1.47.0, CPU+GPU load, Balanced phases
        //   100/100/100/98, every profile read back as written): Silent 108% of Balanced's work at
        //   30 vs 22 W CPU and 81 vs ~73 C on slower fans (3392 vs 4430 rpm); Extreme 100% at
        //   Balanced's clock and power; Apex accepted, reverted, and 115% at 7.24 GHz / 30 W - in
        //   the September runs Apex matched Extreme. One run, so the Extreme recipe stays as it is.
        new() { Name = "MSI Stealth 16 AI+ B3WI / B3WH", FirmwarePrefixes = new[] { "2631EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                FourthMode = new FourthModeSpec("Apex", 0xC5),
                Credit = "SteppinStone, AiM-lab-owl", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/66",
                CreditIssues = Issues("SteppinStone:66,67,73; AiM-lab-owl:185,186,187,188,189,205,376,489") },

        // Raider 16 Max HX B2WJ (2651EMS1) - NEW prefix, absent from msi-ec; added from an
        // owner's per-scenario capture (issue #221, MSI Center 2.0.71, firmware .111; retail
        // name confirmed - the B2WJ line ships Core Ultra 9 275HX + RTX 50). His capture
        // confirms Balanced C1, Extreme C4 and eco C2 + 0xEB=0F; the "Silent" column holds
        // the Super Battery byte set (on MSI Center 2.0.7x the tile named Silent writes the
        // eco state), so the real Silent fan byte 0x1D is the family assumption - his power
        // test's readbacks will verify it (the Cyborg 15 C13WEO pattern, #174).
        //   RPM: 16-bit wide-tach pairs 0xC8:0xC9 / 0xCA:0xCB, proven directly from his IDLE
        //   capture - high bytes non-zero (01:39 / 01:37 = ~1530 / ~1540 rpm), the reading
        //   the TECHNICAL 16 rule asks for. Eleventh carrier; readout ships with the next
        //   release.
        //   THREE fans (Cooler Boost Trinity: two full-size + one small centre fan, 5
        //   exhausts / 6 heatpipes - MSI's own spec and the B2WJ teardown): a THIRD 16-bit
        //   tach pair sits at 0xCC:0xCD (01:3A = ~1520 rpm at idle, moves per scenario in
        //   both captures) - the small fan's tachometer. The database carries two readouts,
        //   so it stays a recorded observation; MSI Center exposes only two curve slider
        //   sets, so the third fan looks firmware-managed.
        //   Apex (issue #221 follow-up): the "Extreme Performance + Apex Mode" tile writes
        //   0xD2 = C5 - captured by the owner clicking that tile during a wizard step. Same
        //   value as the Stealth 16 AI+ / Vector 16 HX AI fourth modes; recorded in
        //   FourthMode so detection accepts it and the power test measures it. Eco C2 +
        //   0xEB=0F confirmed by both captures (his MSI Center, 2.0.71 then 2.0.74, names
        //   the eco tile "Eco-Silent" and has no real Silent - the Silent fan byte stays
        //   the family assumption pending his power test's readbacks).
        //   Curve VERIFIED (issue #225): his test curves sit byte-for-byte at the shipped
        //   0x72/0x8A on both (main) fans.
        //   Power test (issue #226, 0% drift, clean readbacks in every phase): the FIRST
        //   board where the fourth mode outperforms the turbo value - Apex measured +34%
        //   over Balanced at 6969 MHz and 98 C, against Extreme's +16% (on the Stealth 16
        //   AI+ and Vector 16 HX AI the same C5 measured level with C4). The Extreme recipe
        //   stays on the vendor's own Extreme value C4; Apex remains the vendor tile's
        //   state. That stock-settings run is the entry's reference measurement.
        //   SILENT TRAIT (second run, #226): Silent lowers fan speed only - it does NOT cap
        //   power on this board. Run 1 (stock, cold start): Silent 114% of Balanced. Run 2
        //   (machine warm, CPU+Ring undervolted -50 mV in BIOS, 0% drift): Silent 102%, and
        //   all four profiles level at 99-102 - the undervolted CPU no longer reaches the
        //   ceilings Extreme/Apex lift, which cannot mask a Silent CAP: the 22-thread load
        //   still exceeds any aggressive limit, so a capped Silent would have dropped in
        //   both runs. Two runs, no cap either time. The run-2 readbacks also confirm the
        //   real Silent fan byte 0x1D on this board (closing the family assumption above).
        //   A second owner (issue #406, a Raider 16 HX B2WI - the non-Max line on the same board and
        //   EC firmware line, hence the second name; firmware .306, MSI Center 2.0.48 with a real Silent, all three
        //   checks ticked): shift C1/C1/C4/C2 and fan 1D/0D/0D/0D, the recipes 1:1. Observations
        //   only, recipes unchanged: 0xEB read 00 in his Super Battery column (2.0.71/2.0.74 set
        //   0F on the first owner's board), 0x34 read 03 everywhere, 0xED C2 -> DA in Extreme and
        //   Super Battery.
        new() { Name = "MSI Raider 16 Max HX B2WJ, Raider 16 HX B2WI",  FirmwarePrefixes = new[] { "2651EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA,
                FourthMode = new FourthModeSpec("Apex", 0xC5),
                FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "Giperzvuk, eksprestren", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/221",
                CreditIssues = Issues("Giperzvuk:221,225,226; eksprestren:406") },

        // Crosshair 16 HX E14WGK (2653EMS1) - NEW prefix; added from one owner's reports (issues
        // #428/#430, AiM-lab-owl, firmware .104, MSI Center 2.0.48 with the real Silent tile, app
        // 1.48.0). The per-scenario capture matches StdRecipes 1:1: shift 0xD2 C1/C1/C4/C2, fan 0xD4
        // 1D/0D/8D/0D (8D in Extreme = the vendor's Advanced fan setting), 0xEB 00/00/00/0F. Fan
        // curve VERIFIED (#430): the test curve sits byte for byte at 0x72 and 0x8A. RPM: pairs
        // 0xC8:C9 / 0xCA:CB, high byte non-zero on the second fan (01:0D, 01:2B). The hardware
        // checks in that first report predate write support for this board.
        //   TESTED on the same owner's extended power test (issue #488, app 1.51.0, CPU + GPU load,
        //   on mains) and the three hardware checks made with the app (#486): every phase read back
        //   as the recipes. Silent ~2765 rpm on both fans with 107 % of Balanced's work (47 W),
        //   Balanced ~3985 rpm (41-44 W), Extreme ~4590 rpm with 115 % (51 W). Silent = quieter,
        //   not slower, on this board. The Balanced phases read 100 / 98 / 110, so the two around
        //   Extreme differ by 12 %. A second capture (#486) and a second curve report (#487) match
        //   the first ones. Apex: 0xC5 was not seen in any capture, no FourthMode on record.
        new() { Name = "MSI Crosshair 16 HX E14WGK", FirmwarePrefixes = new[] { "2653EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "AiM-lab-owl", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/428",
                CreditIssues = Issues("AiM-lab-owl:428,430,486,487,488") },

        // Vector 16 HX AI A2XWGG (15M4EMS1) - NEW prefix; added from one owner's reports (issues
        // #477/#478, josebot1195-ux, firmware .107, MSI Center 2.0.48 with the real Silent tile, app
        // 1.51.0). The per-scenario capture matches StdRecipes 1:1: shift 0xD2 C1/C1/C4/C2, fan 0xD4
        // 1D/0D/0D/0D, 0xEB 00/00/00/0F; 0x34 = 01 throughout, 0xD6 = 03 in Extreme and 05 elsewhere.
        // Fan curve VERIFIED (#478): the test curve sits byte for byte at 0x72 and 0x8A. RPM: both
        // tachs are alive and follow the fan duty (0xC9 / 0xCB: 9E/9D = ~3040 rpm on the factory curve,
        // D9/E7 = ~2210/2080 rpm on the slower test curve). The hardware checks in the report predate
        // write support for this board.
        //   TESTED on the same owner's power test (issue #482, app 1.51.0, CPU + GPU load, on
        //   mains): every phase read back as the recipes. Silent 45 W / ~3070 and ~3390 rpm with
        //   95 % of Balanced's work, Balanced 55 W / ~3950 rpm, Extreme 65 W / ~5820 and ~5900 rpm
        //   with 107 %. The run reports 29 % drift: in the closing Balanced phase the processor
        //   fell from about 55 W to about 30 W at second 14 and stayed there (cause not known);
        //   the first 13 seconds of that phase matched the opening Balanced, and the three
        //   profiles were measured before the fall.
        new() { Name = "MSI Vector 16 HX AI A2XWGG", FirmwarePrefixes = new[] { "15M4EMS1" }, Tier = Tier.Tested,
                CpuRpmAddr16 = 0xC8, GpuRpmAddr16 = 0xCA, FanCurve = ModernCurveVerified, Recipes = StdRecipes(0xD2, 0xD4, 0xEB),
                Credit = "josebot1195-ux", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/477",
                CreditIssues = Issues("josebot1195-ux:477,478,480,481,482") },

        // G1 family (shift 0xF2 / fan 0xF4 / charge 0xEF) — older boards; super-batt addr unknown (null) unless noted.
        new() { Name = "MSI Prestige 14 A10SC", FirmwarePrefixes = new[] { "14C1EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Modern 14 B10MW", FirmwarePrefixes = new[] { "14D1EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Modern 14 B4MW", FirmwarePrefixes = new[] { "14DKEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Modern 14 B5M", FirmwarePrefixes = new[] { "14DLEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Modern 14 C5M", FirmwarePrefixes = new[] { "14JKEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // GE66 Raider 10SF (1541EMS1) - backup WMI path (issue #303, chopin312, BIOS E1541IMS.10A,
        // Dragon Center 2.0.158): the firmware refuses MSI_ACPI, and the owner's block report shows
        // the Dragon Center-era layout (System 21 / CPU 19 / VGA 18 / AP 8 instances). Switching
        // Dragon Center scenarios moved System[7] C1/C1/C4/C2 and System[9] 1D/0D/0D/0D - this
        // entry's recipes 1:1. Layout added so the path test can run.
        //   Path test PASSED on 1 Nov 2026 (issue #303, app 1.42.0, Dragon Center services
        //   running): every profile read back as written right after the write and after the
        //   hold, the original state confirmed afterwards, Super Battery 41 % of Extreme's work
        //   (926 vs 2188 MHz). Tested once the owner confirms the two checks the test cannot make.
        new() { Name = "MSI GE66 Raider 10SF", FirmwarePrefixes = new[] { "1541EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #303
                // Fan curve VERIFIED by the same path test: with every speed slot of the CPU table
                // raised to 80 (table 0 50 57 64 71 78 85 | 0 40 48 56 64 72 80) and the fan mode at
                // 0x8D, the fan went 2394 -> 4192 RPM while the CPU cooled, in the comfort shift
                // mode already (4748 in turbo). On the backup path the table is addressed by block
                // slot (BlockCurveSpec), so the EC addresses here only name the pairs the editor
                // shows - as on the GF65 Thin 10UE.
                FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true),
                Credit = "chopin312", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/303",
                CreditIssues = Issues("chopin312:303") },
        new() { Name = "MSI GP66 Leopard 10UG / 10UE / 10UH", FirmwarePrefixes = new[] { "1542EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Modern 15 A10M", FirmwarePrefixes = new[] { "1551EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Modern 15 A5M", FirmwarePrefixes = new[] { "155LEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // Bravo 15 B5DD (158KEMS1) - backup WMI path (issue #453, merdow, EC .111, BIOS E158KAMS.118,
        // MSI Center 2.0.48, app 1.48.0): no MSI_ACPI methods; block report in the Dragon Center-era
        // layout (System 21 / CPU 19 / VGA 18 / AP 8 instances, all four markers). System[7] read
        // C1/C1/C1/C4 and System[9] 0D/1D/0D/0D - the recipes of Balanced, Silent, Balanced and
        // Extreme, one column late, so Super Battery is not on record. Layout added so the path test
        // can run. The hardware checks were ticked while the app showed the model as unsupported.
        //   Path test PASSED on 23 Dec 2026 (issue #453, app 1.50.0, no MSI software running):
        //   every profile read back as written right after the write and after the hold, Super
        //   Battery's C2 / 0D included, the original state confirmed afterwards, Super Battery
        //   61 % of Extreme's work (1989 vs 3244 MHz).
        //   TESTED (issue #453): on 23 Dec 2026 the owner confirmed the two checks the path test
        //   cannot make - Silent clearly quieter than Balanced under a light load, and switching
        //   stable.
        new() { Name = "MSI Bravo 15 B5DD", FirmwarePrefixes = new[] { "158KEMS1" }, Tier = Tier.Tested,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #453
                // Fan curve VERIFIED by the same path test: with every speed slot of the CPU table
                // raised to 85 (table 0 55 64 73 76 82 88 | 38 43 48 54 60 70 85) and the fan mode at
                // 0x8D, the fan went 2303 -> 5106 RPM while the CPU cooled, in the comfort shift
                // mode already (5088 in turbo). Addressed by block slot as on the GE66 Raider 10SF.
                FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true),
                Credit = "merdow", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/453",
                CreditIssues = Issues("merdow:453") },
        new() { Name = "MSI Alpha 15 B5EE / B5EEK", FirmwarePrefixes = new[] { "158LEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Bravo 15 B5ED", FirmwarePrefixes = new[] { "158MEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // Delta 15 A5EFK (15CKEMS1) - backup WMI path; layout from SavAlexander's diagnostic package
        // (issue #48). Path test PASSED on 31 Oct 2026 (FabioBros28, issue #48 / discussion #241,
        // app 1.43.0, BIOS E15CKAMS.110, MSI Center services running): every profile read back as
        // written right after the write and after the hold, the original state confirmed, Super
        // Battery 75 % of Extreme's work (3147 vs 4140 MHz). The recipes are msi-ec's; no MSI
        // Center capture of this board has switched scenarios yet (issue #314: four identical
        // columns). Tested once the owner confirms the two checks the test cannot make.
        new() { Name = "MSI Delta 15 A5EFK", FirmwarePrefixes = new[] { "15CKEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block dump in the diagnostic package of issue #48
                // Fan curve VERIFIED by the same path test: with every speed slot of the CPU table
                // raised to 80 (table 0 55 60 70 78 85 90 | 0 45 60 70 75 80 80) and the fan mode at
                // 0x8D, the controller's own duty readback said 80 at 61 C in the comfort shift
                // mode, where its table asks for 60, and 80 at 56-60 C in turbo (table: 45); the
                // rpm rose 3366 -> 4192 and 4748. That fits the owner's measurement in #48 (the
                // table is followed outside the two power-saving shift modes). Addressed by block
                // slot as on the GF65 Thin 10UE.
                //   Two-table test and fan sweep (issue #352, stilnovina30 = the #48 owner's second
                //   account, app 1.46.0, two fans): fan 1 follows table 1 alone (25/25 and 25/45 ->
                //   2287 rpm, 45/25 and 45/45 -> 2711); fan 2 follows table 2 (25/25 -> 2171,
                //   25/45 -> 2705) but 45/45 gave 3162, so table 1 adds to it; a table 2 of all
                //   zeros sent fan 2 to full speed (45/0 -> 3834 rpm), a table 1 of all zeros stopped
                //   fan 1. Sweep: 30/45/60/80/100/150 % = 2628/2706/3077/3504/3934/3913 rpm (CPU)
                //   and 2408/2618/3031/3404/3769/3809 (GPU): nothing above 100 %, reaction 1-2 s.
                //   Third owner (issue #367, tanjamado, BIOS E15CKAMS.103, MSI Center 2.0.75): the first
                //   MSI Center capture from this board with the scenarios switched - System[7]
                //   C2/C1/C4/C2, System[9] 0D throughout: Balanced / Extreme / Super Battery match the
                //   recipes, the vendor's Silent tile is the Super Battery state. Path test PASSED on
                //   10 Dec 2026 (app 1.48.0, MSI services running): every profile read back as written,
                //   Super Battery 73 % of Extreme's work. System[8] read 80 in Silent / Super Battery and
                //   83 in Balanced / Extreme, and the owner confirms the keyboard light turns off in the
                //   vendor's eco mode - an observation only; no backlight slot without the level steps.
                //   Fourth owner (issue #441, yavorskyivan2009-oss, EC .108, MSI Center 2.0.48): the first
                //   capture with the real Silent tile - System[7] C1/C1/C4/C2, System[9] 1D/0D/0D/0D, all
                //   four recipes 1:1. System[8] 83/83/83/80.
                FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true),
                Credit = "FabioBros28, SavAlexander, stilnovina30, tanjamado, yavorskyivan2009-oss", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/48",
                CreditIssues = Issues("FabioBros28:48; SavAlexander:48; stilnovina30:352; tanjamado:367; yavorskyivan2009-oss:441") },
        new() { Name = "MSI Modern 15 B7M", FirmwarePrefixes = new[] { "15HKEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // GS65 Stealth Thin 8RF (issue #408, tinguspingus8, EC 16Q2EMS1.T40, BIOS E16Q2IMS.112,
        // MSI Center 2.0.48): firmware without MSI_ACPI, block report in the Dragon Center-era
        // layout (System 21 / CPU 19 / VGA 18 / AP 8 instances, all four markers). All four
        // columns were identical (shift 0x80, fan 0x8C, both outside the recipe set), so the
        // capture confirms no recipe. Layout added from the report; switching stays locked, and the
        // path test refuses to start while the fan slot reads a ?C value, so the owner was asked
        // for a report with Dragon Center switching the modes (as #366). Two fans (MSI_AP[2] and
        // MSI_AP[4] both live).
        new() { Name = "MSI GS65 Stealth Thin 8RE / 8RF", FirmwarePrefixes = new[] { "16Q2EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks },   // block report in issue #408
        new() { Name = "MSI P65 Creator 8RE", FirmwarePrefixes = new[] { "16Q3EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI GF63 8RC-249", FirmwarePrefixes = new[] { "16R1EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // GF63 Thin 9SC (issue #344, Heroofdarkness7788, EC 16R3EMS1.104, MSI Center 2.0.49):
        // block report in the Dragon Center-era slots. Switching MSI Center scenarios moved
        // MSI_System[9] 1D/0D/0D/0D = the recipes, while MSI_System[7] stayed C4 in all four
        // columns, so the shift recipe is not confirmed by the capture. Layout added so the path
        // test can run; it checks the shift byte on this board. One fan (MSI_AP[4] always 00).
        //   Path test PASSED on 11 Nov 2026 (issue #344, app 1.44.0, BIOS E16R3IMS.108): every
        //   profile read back as written (shift C1/C1/C4/C2, fan 1D/0D/0D/0D), the original state
        //   confirmed, Super Battery 42 % of Extreme's work (1196 vs 2901 MHz). Curve step
        //   inconclusive: duty already 85 (the table's top value) at 95 C before the raise, so no
        //   FanCurve. Tested on 12 Nov 2026: the owner confirmed Silent audibly quiet and switching
        //   stable (no crashes, no stuck fans) - the two checks the test cannot make.
        //   Second owner (issue #368, kilimon, the same EC version and BIOS, no MSI software at
        //   all): path test PASSED on 6 Dec 2026 (app 1.48.0, cold boot, start value 0x80 accepted
        //   and restored): every profile read back as written, Super Battery 29 % of Extreme's
        //   work. Fan curve VERIFIED by the same run: with every speed slot of the CPU table raised
        //   to 62 (table 0 55 64 73 76 82 88 | 35 38 42 45 50 55 62) and the fan mode at 0x8D, the
        //   fan went 3106 -> 3701 RPM in the comfort shift mode while the CPU cooled 8 C, and 3720
        //   in turbo. Block-slot addressing as on the GE66 Raider 10SF and the GS66 10UE / 10UH.
        //   SingleFan from model database 20270126 (one fan, see above): one curve in the editor,
        //   the Fan 1 tables only, and the owner's "Write to both fan tables" switch, as on every
        //   other single-fan entry.
        new() { Name = "MSI GF63 Thin 9SC", FirmwarePrefixes = new[] { "16R3EMS1" }, Tier = Tier.Tested,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #344
                FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true, SingleFan: true),
                Credit = "Heroofdarkness7788, kilimon", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/344",
                CreditIssues = Issues("Heroofdarkness7788:344; kilimon:368") },
        new() { Name = "MSI GF63 Thin 10SCX / 10SCS", FirmwarePrefixes = new[] { "16R4EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        // GF63 Thin 9SCSR (issue #469, ling2e, EC 16R4EMS2.102, BIOS E16R4IMS.505, Dragon Center
        // 2.0.158): firmware without MSI_ACPI, block report in the Dragon Center-era layout (System
        // 21 / CPU 19 / VGA 18 / AP 8 instances, all four markers). One idle reading with Dragon
        // Center's services paused (shift 0x80, fan 0D), so it confirms no recipe; the recipes are
        // msi-ec's and the layout is added so the path test can run. The second tachometer slot
        // reads 0, as on the single-fan GF63 Thin 9SC.
        new() { Name = "MSI GF63 Thin 9SCSR", FirmwarePrefixes = new[] { "16R4EMS2" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #469
                Credit = "ling2e", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/469",
                CreditIssues = Issues("ling2e:469") },
        // 10UC added on an owner's report (issue #86, GF63 Thin 10UC on 16R5EMS1): the machine
        // ships with Dragon Center (no MSI Center, so no per-scenario capture is possible), yet
        // two of the three hardware checks passed - Silent audibly quiets the machine and
        // profile switching is stable with the app state matching. That makes it the only
        // behavioural confirmation of the whole G1 register set so far. Tier stays Experimental
        // and no credit yet: promotion was publicly tied to a power-test run that has not
        // arrived, and we hold no dump from this generation at all.
        // GF63 Thin 10SC (issue #345, cameronmrobbins-design, EC 16R5EMS1.102, BIOS E16R5IMS.104,
        // Dragon Center 2): firmware without MSI_ACPI, block report in the Dragon Center-era
        // layout (System 21 / CPU 19 / VGA 18 / AP 8 instances). All four columns were identical
        // (shift C4, fan 0D), so the capture confirms no recipe; the layout is added so the path
        // test can run.
        new() { Name = "MSI GF63 Thin 10U / 10SC / 10UC", FirmwarePrefixes = new[] { "16R5EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks },   // block report in issue #345
        // Alpha 15 A3DDK (issue #403, awesome772, EC 16U6EMS1.102, BIOS E16U6AMS.10C, AMD): a
        // board in neither the database nor msi-ec until now. Firmware without MSI_ACPI, block
        // report in the Dragon Center-era layout (System 21 / CPU 19 / VGA 18 / AP 8 instances).
        // The capture was taken with MSI Center 2.0.48 and no block slot moved with the
        // scenarios, although the owner reports the fans reacting to them; Dragon Center no
        // longer installs there. The recipes are this generation's standard ones, confirmed by
        // no capture; the layout is added so the path test can run (as #345).
        new() { Name = "MSI Alpha 15 A3DDK", FirmwarePrefixes = new[] { "16U6EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks },   // block report in issue #403
        new() { Name = "MSI PS63 MODERN 8RD", FirmwarePrefixes = new[] { "16S1EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Prestige 15 A10SC", FirmwarePrefixes = new[] { "16S3EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Creator 15 A10SD", FirmwarePrefixes = new[] { "16V2EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, 0xD5) },
        // GS66 Stealth 10UH (issue #354, bankarbengt, EC 16V3EMS1.105, BIOS E16V3IMS.111, Dragon
        // Center 2.0.157, app 1.46.0): no MSI_ACPI methods; the block report shows the Dragon
        // Center-era layout with every fingerprint marker, and the scenarios moved System[7] /
        // System[9] as C1/1D (Silent), C1/0D (Balanced), C4/0D (Extreme) - the recipes. The Super
        // Battery column repeated Silent's values, so that tile was most likely not switched and
        // Super Battery (C2/0D, msi-ec) stays unconfirmed. Layout added so the path test can run.
        //   Path test PASSED on 15 Nov 2026 (issue #354, app 1.46.0): every profile read back as
        //   written, Super Battery C2/0D included, the original state confirmed afterwards, Super
        //   Battery 64 % of Extreme's work (1709 vs 2208 MHz). Tested once the owner confirms the
        //   two checks the test cannot make.
        //   Second owner (issue #415, paehler, a GS66 Stealth 10UH with BIOS E16V3INV.102 and, by
        //   the owner, EC 16V3ENV1.100; Dragon Center 2.0.158): block report with all four
        //   scenarios switched - System[7] C1/C1/C4/C2, System[9] 1D/0D/0D/0D, the recipes 1:1,
        //   Super Battery included (the first capture that confirms it here); System[8] 83/83/83/80
        //   as in #354. The "INV" BIOS shape was not recognised before (EcBlocks.BiosPattern), so
        //   that unit showed as unsupported; the board code 16V3 now leads it to this entry. The
        //   16V3ENV1 line is deliberately not added as a second prefix: with two prefixes on one
        //   board a machine whose EC version cannot be read would no longer be identified.
        //   TESTED (10 Dec 2026, issue #354): the first owner confirmed the two checks the path
        //   test cannot make - Silent noticeably quieter than Balanced under a light load, and
        //   switching stable with all four profiles working. The same owner reached Cooler Boost
        //   by writing EC 0x98 bit 7 (0x02 off / 0x82 on) through a kernel driver (PawnIO); GhostDeck
        //   loads no driver and the data blocks expose no such slot, so Fan Boost stays off here.
        new() { Name = "MSI GS66 Stealth 10UE / 10UH", FirmwarePrefixes = new[] { "16V3EMS1" }, Tier = Tier.Tested,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #354
                // Fan curve VERIFIED by the same path test: with every speed slot of the CPU table
                // raised to 130 (table 0 55 60 65 70 90 95 | 30 45 60 75 110 130 100) and the fan
                // mode at 0x8D, the fan went 2840 -> 4736 RPM in the comfort shift mode and 6516 in
                // turbo. Block-slot addressing as on the GE66 Raider 10SF.
                FanCurve = new FanCurveSpec(0x8D, CpuTempBase: 0x69, CpuSpeedBase: 0x72, GpuTempBase: 0x81, GpuSpeedBase: 0x8A, Points: 6, Verified: true),
                Credit = "bankarbengt, paehler", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/354",
                CreditIssues = Issues("bankarbengt:354; paehler:415") },
        // GL65 Leopard 10SFK (issue #362, nogitjusthub, EC 16U7EMS1.106, Dragon Center 2.0.126,
        // app 1.46.0): no MSI_ACPI methods; block report in the Dragon Center-era layout (System
        // 21 / CPU 19 / VGA 18 / AP 8 instances). Switching Dragon Center scenarios moved
        // System[7] C1/C1/C4/C2 and System[9] 1D/0D/0D/0D - the standard recipes, with a real
        // Silent fan value. msi-ec files this prefix under CONF_G1_1, which lists no Silent fan
        // mode, so the weekly sync had parked it; the owner's capture shows the Silent value on
        // this board. Names from msi-ec's list for 16U7EMS1. Layout added so the path test can run.
        new() { Name = "MSI GL65 / GP65 Leopard 10S, GL65 Leopard 9SD", FirmwarePrefixes = new[] { "16U7EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #362
                Credit = "nogitjusthub", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/362",
                CreditIssues = Issues("nogitjusthub:362") },
        // GF65 Thin 9SD (16W1EMS1) - backup WMI path (issue #458, paiva310-del, EC .102, BIOS
        // E16W1IMS.10C, Dragon Center 2.0, app 1.48.0): no MSI_ACPI methods; block report in the Dragon
        // Center-era layout (System 21 / CPU 19 / VGA 18 / AP 8 instances, all four markers). System[7]
        // read C2/C0/C4/C4 and System[9] 4D/8D/8D/8D: the eco and turbo mode values are the recipes',
        // C0 is the vendor's Sport, the fan values its Basic and Advanced settings. Comfort and the
        // Silent fan value 1D are not on record. Layout added so the path test can run.
        new() { Name = "MSI GF65 Thin 9SE / 9SD", FirmwarePrefixes = new[] { "16W1EMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #458
                Credit = "paiva310-del", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/458",
                CreditIssues = Issues("paiva310-del:458") },
        // GF65 Thin 10SDR (issue #339, thangktv2, BIOS E16W1IMS.50C, EC 16W1EMS2.103 as the owner
        // gave it): no MSI_ACPI methods, block report with the scenarios coming through:
        // MSI_System[7] C1/C1/C4/C2 and [9] 1D/0D/0D/0D = the recipes, in the Dragon Center-era
        // slots. The board code 16W1 has two EC lines, so the app tells them apart by the SMBIOS
        // model name (Devices.PickByProductName).
        //   Second owner (issue #436, drivesave01plm-gif, a GF65 Thin 10SER - hence the added name;
        //   EC .103, Dragon Center 2.0.157): System[7] C1/C1/C4/C2 and [9] 1D/0D/0D/0D again, the
        //   recipes 1:1. System[8] read 81, and 80 in Super Battery - observation only. No path test
        //   on this board yet.
        new() { Name = "MSI GF65 Thin 10SCSXR / 10SD / 10SDR / 10SE / 10SER", FirmwarePrefixes = new[] { "16W1EMS2" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null),
                BlockPath = DragonEraBlocks,   // block report in issue #339
                Credit = "thangktv2, drivesave01plm-gif", CreditUrl = "https://github.com/wygodad/ghostdeck/issues/339",
                CreditIssues = Issues("thangktv2:339; drivesave01plm-gif:436") },
        new() { Name = "MSI Bravo 15 A4DDR", FirmwarePrefixes = new[] { "16WKEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Bravo 17 A4DDR / A4DDK", FirmwarePrefixes = new[] { "17FKEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
        new() { Name = "MSI Alpha 17 B5EEK", FirmwarePrefixes = new[] { "17LLEMS1" }, Tier = Tier.Experimental,
                ShiftMode = 0xF2, FanMode = 0xF4, ChargeCtrl = 0xEF, Recipes = StdRecipes(0xF2, 0xF4, null) },
    };

    // Runs after the field initialisers above: stamps the compiled table with its history dates.
    static Devices() => ModelHistory.Apply(BuiltIn, onlyMissing: false);

    public static DeviceProfile? Detect(string firmware) =>
        All.FirstOrDefault(d => d.Matches(firmware));

    /// <summary>
    /// The model's backup-path layout. A downloaded database written before the key existed
    /// carries none, so the compiled entry with the same firmware prefix fills in.
    /// </summary>
    public static BlockPathSpec? BlockPathOf(DeviceProfile d) =>
        d.BlockPath ?? BuiltIn.FirstOrDefault(b => b.BlockPath != null &&
            b.FirmwarePrefixes.Any(p => d.FirmwarePrefixes.Contains(p, StringComparer.OrdinalIgnoreCase)))?.BlockPath;

    /// <summary>
    /// Every EC firmware prefix in the database that starts with the given board code (the
    /// four characters MSI shares between the BIOS version and the EC version, e.g. "16W2").
    /// Used to name the EC line when only the BIOS version can be read. The caller requires
    /// exactly one hit: a board code can carry two EC lines (16W1EMS1 / 16W1EMS2), and the
    /// BIOS string cannot tell those apart.
    /// </summary>
    /// <summary>
    /// Names the EC line of a board code that carries two of them, from the laptop's own model
    /// name (SMBIOS, e.g. "GF65 Thin 10SDR"): the entry whose name lists that exact variant and
    /// every other word of the model name. No match, or more than one, returns null and the
    /// board stays unidentified - this never picks a line by guesswork.
    /// </summary>
    public static (DeviceProfile Dev, string Prefix)? PickByProductName(IEnumerable<(DeviceProfile Dev, string Prefix)> hits, string product)
    {
        var words = product.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        var found = hits.Where(h =>
        {
            var name = new HashSet<string>(h.Dev.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            return words.All(name.Contains);
        }).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    public static List<(DeviceProfile Dev, string Prefix)> PrefixesForBoard(string board)
    {
        var hits = new List<(DeviceProfile, string)>();
        if (board.Length != 4) return hits;
        foreach (var d in All)
            foreach (var p in d.FirmwarePrefixes)
                if (p.StartsWith(board, StringComparison.OrdinalIgnoreCase)) hits.Add((d, p));
        return hits;
    }
}
