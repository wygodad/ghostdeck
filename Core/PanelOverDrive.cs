namespace GhostDeck;

/// <summary>
/// Which built-in screens may have OverDrive switched, and in which of the two strengths.
///
/// The controller says whether the LAPTOP can do it (0x2F bit 4). That is not enough: the same
/// board ships with different panels, and MSI's own software offers the switch only for the panels
/// on its list, in two groups that differ in one more bit (0x2E bit 5). The list below is that set
/// of panel identifiers, as facts about hardware; a panel that is not on it gets no switch here
/// either. Details: TECHNICAL §94.
/// </summary>
internal static class PanelOverDrive
{
    // 0x2E bit 5 clear
    private static readonly HashSet<string> Group1 = new(StringComparer.OrdinalIgnoreCase)
    {
        "AUO0FA7", "AUO15A7", "AUO26A9", "AUO2E9A", "AUO348E", "AUO409D", "AUO41A2", "AUO429D", "AUO4ADD", "AUO4DAA",
        "AUO509D", "AUO80ED", "AUO84A6", "AUO8EA6", "AUO9996", "AUOA0ED", "AUOA9A6", "AUOC0ED", "AUOC199", "AUODE95",
        "AUOE295", "BOE08B3", "BOE09B9", "BOE09BC", "BOE09C2", "BOE0A19", "BOE0A45", "BOE0C3E", "CMN152A", "CMN1540",
        "CMN1760", "CMN176E", "CSO1702", "LGD0625", "LGD065B", "SHP14C5", "SHP14E1", "SHP14EC", "SHP1514", "SHP153F",
        "SHP1544", "SHP1559", "SHP155B", "SHP155D", "SHP1574", "AUO46A7", "AUOC5AC", "AUO07B2", "TMA2021", "BOE0C64",
        "AUO7DB2", "CSW163A", "AUO61B6", "AUO4AB6", "BOE0D84", "BOE3840", "CSW167F", "CSW1816", "CSW1805", "CSW1651",
    };

    // 0x2E bit 5 set
    private static readonly HashSet<string> Group2 = new(StringComparer.OrdinalIgnoreCase)
    {
        "BOE0973", "BOE0974", "BOE0977", "BOE09F9", "BOE0AB7", "BOE0B6F", "CMN154C", "CMN1616",
        "CMN1617", "CMN162F", "CMN175C", "SHP153C", "AUOC8A7", "AUOEAC0", "AUODFC0", "TMA2045",
    };

    private static Func<string?>? _madeUp = null;   // set only by the tests: a screen that exists only there

    /// <summary>The identifier of the active built-in screen ("AUO84A6"), or null when it is off
    /// (lid closed, "second screen only") or Windows does not name it.</summary>
    public static string? PanelId()
    {
        if (_madeUp is { } made) return made();
        // \\?\DISPLAY#AUO84A6#4&a65e876&0&UID8388688#{e6f07b5f-...}
        foreach (string path in Display.BuiltInPaths())
            if (path.Split('#') is { Length: >= 3 } p && p[1].Length > 0) return p[1];
        return null;
    }

    /// <summary>1 or 2 = the panel's group, 0 = not on the list.</summary>
    public static int GroupOf(string? panel) =>
        panel == null ? 0 : Group1.Contains(panel) ? 1 : Group2.Contains(panel) ? 2 : 0;
}
