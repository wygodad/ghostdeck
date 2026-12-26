using System.Text;

namespace GhostDeck;

/// <summary>One read of the laptop's graphics switch: the status, or why there is none.</summary>
public sealed record GpuRead(GpuStatus? Status, string? Error)
{
    /// <summary>The switches made on this laptop so far (the file next to the settings).</summary>
    public IReadOnlyList<GpuHistoryEntry> History { get; init; } = Array.Empty<GpuHistoryEntry>();
    /// <summary>The journal of a switch that is not settled yet, if there is one.</summary>
    public GpuJournal? Journal { get; init; }
    /// <summary>The laptop's firmware versions at this read (EC firmware and BIOS), for the line that says which versions the full test was made on.</summary>
    public string Firmware { get; init; } = "";
    public string Bios { get; init; } = "";
}

/// <summary>
/// What the Settings card, the model report and the diagnostic package show about the graphics
/// mode switch. Everything here only reads.
/// </summary>
public static class GpuSwitchInfo
{
    /// <summary>
    /// Reads the switch through the real doors. In the preview started with a forced firmware
    /// string there is no laptop to ask, so nothing is read.
    /// </summary>
    public static GpuRead Read(bool simulating)
    {
        if (simulating) return new GpuRead(null, "preview mode");
        try
        {
            using var acpi = new GpuAcpiWmi();
            var service = new GpuSwitchService(new GpuVarWindows(), acpi, new GpuPowerWindows(), new GpuJournalFile());
            // the one-shot status command: it prints no history, so the history file is not opened at all
            return new GpuRead(service.Status(), null) { Journal = service.OpenJournal() };
        }
        catch (Exception ex)
        {
            return new GpuRead(null, ex.Message);
        }
    }

    /// <summary>
    /// The read the Settings card, the bar and the widget use. With <paramref name="settle"/> a
    /// switch that ended with a restart is settled first (the history gets its entry and the
    /// journal goes), so the card never shows a finished switch as one that still waits, even when
    /// the check at the program's start could not run. Without it nothing is settled and no file
    /// is touched: the read of the status command.
    /// </summary>
    public static GpuRead Read(bool simulating, string firmware, string bios, string app, bool settle = true)
    {
        if (simulating) return new GpuRead(null, "preview mode");
        try
        {
            return GpuSwitchApp.Run(firmware, bios, app, flow =>
            {
                if (settle && GpuSwitchApp.JournalOnDisk) flow.Settle();
                return new GpuRead(flow.Status(), null) { History = flow.History(), Journal = flow.Service.OpenJournal(), Firmware = firmware, Bios = bios };
            }, look: !settle);   // a look reads the history file as it is: a damaged one is not set aside
        }
        catch (Exception ex)
        {
            return new GpuRead(null, ex.Message);
        }
    }

    /// <summary>
    /// The feature's name with the word most people look for: "Graphics mode (MUX)". For headings
    /// and lists where the name stands alone; the small Dashboard tile keeps the short name.
    /// </summary>
    public static string TitleMux => Lang.T("gs_title") + " (MUX)";

    /// <summary>The mode in one word, for places with little room (a segment, a node of the diagram, a Dashboard tile).</summary>
    public static string ShortName(GpuMode mode) => Lang.T(mode switch
    {
        GpuMode.Hybrid => "gs_short_hybrid",
        GpuMode.Discrete => "gs_short_discrete",
        _ => "gs_short_integrated",
    });

    /// <summary>
    /// What is said about a switch that stopped past its signal, from the reason its journal keeps
    /// and the mode that switch asked for. One place, so the card at the next start and the
    /// Settings card say the same about the same switch. Null: nothing special, the request
    /// simply waits for a shutdown.
    /// </summary>
    public static string? StopText(GpuStop stop, GpuMode? target)
    {
        string to = target is { } t ? ModeName(t) : "?";
        return stop switch
        {
            GpuStop.WakeUnconfirmed => Lang.T("gx_wake"),
            // nothing was sent from here: another program's signal may have carried this switch's request
            GpuStop.OtherSignal => string.Format(Lang.T("ga_other_signal"), to),
            GpuStop.NoAnswer or GpuStop.NotReady or GpuStop.VarChanged or GpuStop.VarUnread => string.Format(Lang.T("ga_unsure"), to),
            _ => null,
        };
    }

    public static string ModeName(GpuMode mode) => Lang.T(mode switch
    {
        GpuMode.Hybrid => "gs_mode_hybrid",
        GpuMode.Discrete => "gs_mode_discrete",
        _ => "gs_mode_integrated",
    });

    /// <summary>
    /// The state as one line of JSON, for `--gpu-mode status`. Words, not numbers, and English
    /// whatever the language of the window: a script reads it.
    /// </summary>
    public static string StatusJson(GpuRead read, bool enabled, bool boardConfirmed)
    {
        static string Word(GpuMode m) => m.ToString().ToLowerInvariant();
        var s = read.Status;
        GpuVarState? v = s is { Family: GpuFamily.ThreeMode, Var: { Known: true } known } ? known : null;
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            @switch = s == null ? "unknown" : s.Family switch
            {
                GpuFamily.ThreeMode => "three-mode",
                GpuFamily.TwoModeOlder => "older-two-mode",
                _ => "none",
            },
            current = v is { } a ? Word(a.Current) : null,
            requested = v is { } b ? Word(b.Requested) : null,
            waitingForRestart = v?.Pending,
            modes = s?.Modes.Select(Word).ToArray() ?? Array.Empty<string>(),
            ready = s?.CanSwitch ?? false,
            blockedBy = s == null || s.Block == GpuBlock.None ? null : s.Block.ToString(),
            enabled,
            boardConfirmed,
            error = read.Error,
        });
    }

    /// <summary>The same facts as plain English lines, for the model report and the diagnostic package.</summary>
    public static string Report(GpuRead read)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Graphics mode switch (read only)");
        if (read.Status is not { } s)
        {
            sb.AppendLine("  not read: " + (read.Error ?? "unknown"));
            return sb.ToString();
        }
        sb.AppendLine("  switch: " + s.Family switch
        {
            GpuFamily.ThreeMode => "three-mode",
            GpuFamily.TwoModeOlder => "older two-mode (shown only)",
            _ => "none reported",
        });
        if (s.Var is { } v)
        {
            sb.AppendLine($"  variable: {s.VarLength} bytes, attributes 0x{s.VarAttributes:X8}, bytes 0-7: {s.VarHead}");
            sb.AppendLine($"  byte 5: 0x{v.Raw:X2}  now {Raw(v.CurrentRaw)}, asked for {Raw(v.RequestedRaw)}, "
                          + $"three-mode bit {YesNo(v.NewSwitch)}, integrated offered {YesNo(v.IntegratedOffered)}, dedicated offered {YesNo(v.DiscreteOffered)}");
        }
        else sb.AppendLine(s.VarLength > 0 ? $"  variable: {s.VarLength} bytes, too short" : "  variable: not readable");
        sb.AppendLine(s.Endpoint is { } e
            ? $"  method interface: {e.Instance}, version {e.Major}.{e.Minor}"
            : "  method interface: no instance answered with version 2 or later");
        if (s.Endpoint != null) sb.AppendLine(s.ApGood ? $"  Get_AP byte 1: 0x{s.ApByte:X2}" : "  Get_AP: no answer");
        if (s.OlderDiscrete is { } older) sb.AppendLine("  older switch: the panel is on the " + (older ? "dedicated" : "integrated") + " card");
        sb.AppendLine("  modes offered: " + (s.Modes.Count == 0 ? "none" : string.Join(", ", s.Modes)));
        sb.AppendLine("  verdict: " + (s.CanSwitch ? "ready" : s.Block + (s.Detail != null ? " (" + s.Detail + ")" : "")));
        return sb.ToString();
    }

    private static string Raw(int mode) => mode <= 2 ? ((GpuMode)mode).ToString() : "unknown (3)";

    private static string YesNo(bool value) => value ? "yes" : "no";
}
