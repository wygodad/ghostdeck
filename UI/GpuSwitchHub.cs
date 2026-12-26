using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// The graphics mode switch as the windows use it. Three places offer it (the card under
/// Settings, the bar on the Scenarios tab, the Dashboard widget), and all three go through
/// here: one last read of the laptop that they all show, one question before a switch, one
/// switch at a time, one card that says what came of it. Everything runs on the window's
/// thread except the read and the switch themselves.
/// </summary>
internal static class GpuSwitchHub
{
    private static MainDeps? _d;
    private static bool _reading;

    /// <summary>The last read of the laptop; null until the first one is back.</summary>
    public static GpuRead? Last { get; private set; }

    /// <summary>A switch (or "stay in the current mode") is running.</summary>
    public static bool Busy { get; private set; }

    /// <summary>A new read is in <see cref="Last"/>, or <see cref="Busy"/> changed. Raised on the window's thread.</summary>
    public static event Action? Changed;

    public static void Attach(MainDeps d)
    {
        _d = d;
        if (Last == null && d.Settings.GpuSwitchOnFor(d.Firmware())) Refresh();   // the bar and the widget need the mode before anyone opens Settings
    }

    public static bool GradientBar => _d?.Settings.GpuBarGradient == true;

    /// <summary>
    /// The laptop's own full test, from the last read: how many of the directions between the
    /// modes it offers have worked here. Null until a read has shown the three-mode switch.
    /// </summary>
    public static GpuProgress? OwnTest =>
        Last is { Status: { Family: GpuFamily.ThreeMode, Var: { Known: true } } s } read ? GpuHistory.Progress(s.Modes, read.History) : null;

    /// <summary>
    /// Whether the quick ways to switch are open on this laptop: its model is on the confirmed
    /// list (somebody went through every direction and reported it), or this very laptop has
    /// been through every direction itself.
    /// </summary>
    public static bool Unlocked => _d is { } d && (GpuConsent.BoardConfirmed(d.Firmware()) || OwnTest is { Complete: true });

    /// <summary>
    /// Whether the quick ways to switch are shown (the bar on Scenarios, the Dashboard widget):
    /// only with the consent given, once a read has shown the switch with a mode GhostDeck
    /// understands, and where they are unlocked. Everywhere else the card under Settings is the
    /// only way.
    /// </summary>
    public static bool Convenient =>
        _d is { } d && d.Settings.GpuSwitchOnFor(d.Firmware()) && Unlocked
        && Last?.Status is { Family: GpuFamily.ThreeMode, Var: { Known: true } };

    /// <summary>
    /// Switching is on and the switch is read, but the quick ways are still locked: how far the
    /// full test has got. Null in every other case.
    /// </summary>
    public static GpuProgress? Locked =>
        _d is { } d && d.Settings.GpuSwitchOnFor(d.Firmware()) && !Unlocked ? OwnTest : null;

    /// <summary>The mode a saved request asks for while it waits for a shutdown; null when nothing waits.</summary>
    public static GpuMode? Waiting => Last?.Status?.Var is { Known: true, Pending: true } v ? v.Requested : null;

    /// <summary>A read made elsewhere (the Settings card makes its own) becomes the one everybody shows.</summary>
    public static void Publish(GpuRead read)
    {
        Last = read;
        Changed?.Invoke();
    }

    /// <summary>Something the views draw from changed without a new read (a setting).</summary>
    public static void Notify() => Changed?.Invoke();

    /// <summary>Asks the laptop again, off the window's thread.</summary>
    public static void Refresh()
    {
        var read = _d?.GpuSwitch;
        var ui = SynchronizationContext.Current;
        if (read == null || ui == null || _reading) return;
        _reading = true;
        Task.Run(() =>
        {
            GpuRead result;
            try { result = read(); }
            catch (Exception ex) { result = new GpuRead(null, ex.Message); }
            ui.Post(_ => { _reading = false; Publish(result); }, null);
        });
    }

    /// <summary>Another mode was chosen: the question first, then the whole switch.</summary>
    public static void Pick(GpuMode target, Form? owner)
    {
        if (_d is not { } d || Busy || !d.Settings.GpuSwitchOnFor(d.Firmware())) return;
        if (Last?.Status is not { CanPick: true, Var: { Known: true } v } || v.Current == target) return;
        bool go = false;
        using (var ask = new GpuSwitchConfirmForm(target, () => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online,
                   GpuConsent.SystemDriveEncrypted() != false, () => go = true))
            ask.ShowOver(owner);
        if (go) Run(f => f.Switch(target), owner);
    }

    /// <summary>"Stay in the current mode": withdraws a request that waits.</summary>
    public static void Stay(Form? owner) => Run(f => f.Stay(), owner);

    // Off the window's thread: the firmware is waited for, for up to a few seconds. The views
    // show "working" meanwhile and get a fresh read after.
    private static void Run(Func<GpuSwitchFlow, GpuOutcome> work, Form? owner)
    {
        var ui = SynchronizationContext.Current;
        if (_d is not { } d || ui == null || Busy) return;
        Busy = true;
        Changed?.Invoke();
        string firmware = d.Firmware(), bios = EcBlocks.BiosVersion(), app = d.AppVersion();
        Task.Run(() =>
        {
            GpuOutcome? outcome = null;
            string? crash = null;
            try { outcome = GpuSwitchApp.Run(firmware, bios, app, work); }
            catch (Exception ex) { crash = ex.Message; }
            ui.Post(_ =>
            {
                Busy = false;
                Changed?.Invoke();
                Refresh();
                ShowOutcome(outcome, crash, owner);
            }, null);
        });
    }

    // What came of it, as a card. A switch that went all the way says nothing: Windows is shutting down.
    private static void ShowOutcome(GpuOutcome? outcome, string? crash, Form? owner)
    {
        string stay = Lang.T("gs_stay_btn");
        string? text = outcome == null ? string.Format(Lang.T("gx_crash"), crash ?? "") : outcome.Result switch
        {
            GpuResult.ShutdownRequested or GpuResult.AlreadyThere => null,
            GpuResult.Stayed => Lang.T("gx_stayed"),
            GpuResult.StayFailed => string.Format(Lang.T("gx_stay_failed"), outcome.Detail ?? outcome.Result.ToString()),
            // the laptop answered, and a request stood there again: not the same as no answer
            GpuResult.StayNotConfirmed when outcome.Stop == GpuStop.StayRequestAgain => string.Format(Lang.T("gx_stay_again"), stay),
            // the laptop answered and only the last look was missing: nothing to repeat, the next read closes it
            GpuResult.StayNotConfirmed when outcome.Stop == GpuStop.StayUnread => string.Format(Lang.T("gx_stay_unread"), Lang.T("gs_refresh")),
            GpuResult.StayNotConfirmed => string.Format(Lang.T("gx_stay_unsure"), stay),
            GpuResult.ResultNotRecorded => string.Format(Lang.T("gx_not_recorded"), Lang.T("gs_refresh")),
            GpuResult.Blocked when outcome.Block == GpuBlock.NoAc => Lang.T("gx_block_ac"),
            GpuResult.Blocked when outcome.Block == GpuBlock.VarChanged => Lang.T("gx_block_changed"),
            GpuResult.Blocked => string.Format(Lang.T("gx_block_other"), outcome.Detail ?? outcome.Block.ToString()),
            GpuResult.NothingChanged or GpuResult.PutBack => Lang.T("gx_nothing"),
            GpuResult.PutBackFailed => string.Format(Lang.T("gx_putback_failed"), stay),
            GpuResult.PutBackForeign => Lang.T("gx_foreign"),
            // Past the signal each case has its own sentence: what is known for certain, and what
            // to do. They differ in exactly that, so one sentence for all of them would be wrong
            // for most.
            GpuResult.PossiblyArmed => string.Format(Lang.T("gx_possibly"), stay),
            GpuResult.ArmedNotReady => string.Format(Lang.T("gx_not_ready"), stay),
            GpuResult.ArmedVarChanged => string.Format(Lang.T("gx_var_changed"), stay),
            GpuResult.ArmedVarUnread => string.Format(Lang.T("gx_var_unread"), stay),
            GpuResult.OtherSignal => string.Format(Lang.T("gx_other_signal"), stay),
            GpuResult.ArmedWakeUnconfirmed => Lang.T("gx_wake"),
            GpuResult.ArmedJournalFailed => string.Format(Lang.T("gx_journal"), stay),
            // Windows gave no word about the shutdown: not the same as Windows refusing it
            GpuResult.ArmedShutdownFailed when outcome.Stop == GpuStop.ShutdownUnconfirmed => string.Format(Lang.T("gx_shutdown_unsure"), stay),
            _ => string.Format(Lang.T("gx_armed_waiting"), stay),   // armed and ready, Windows did not shut down
        };
        if (text == null) return;
        using var card = new GhostCardForm("//GPU-SWITCH", Lang.T("gs_title"), text, Lang.T("gen_ok"), "", () => { });
        card.ShowOver(owner is { IsDisposed: false } ? owner : null);
    }
}

/// <summary>
/// The three graphics modes as small line drawings, the same wherever a mode is shown with a
/// picture: two chips side by side (hybrid), one large chip with its pins (the dedicated card),
/// one small chip (the integrated one). Drawn in a square of any size, in one colour.
/// </summary>
internal static class GpuModeIcons
{
    /// <summary>The colour a mode's picture takes where pictures are coloured by mode.</summary>
    public static Color ColorOf(GpuMode mode) => mode switch
    {
        GpuMode.Discrete => Theme.Red,
        GpuMode.Integrated => Theme.Green,
        _ => Theme.Accent,
    };

    public static void Draw(Graphics g, RectangleF box, GpuMode mode, Color color)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float u = Math.Min(box.Width, box.Height) / 30f;   // the drawings are laid out on a 30 x 30 grid
        float ox = box.X + (box.Width - 30 * u) / 2f, oy = box.Y + (box.Height - 30 * u) / 2f;
        using var pen = new Pen(color, Math.Max(1.2f, 1.7f * u)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var thin = new Pen(color, Math.Max(1f, 1.4f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        void Box(float x, float y, float w, float h, float r)
        {
            using var path = Theme.RoundRect(new RectangleF(ox + x * u, oy + y * u, w * u, h * u), r * u);
            g.DrawPath(pen, path);
        }
        void Line(float x1, float y1, float x2, float y2) => g.DrawLine(thin, ox + x1 * u, oy + y1 * u, ox + x2 * u, oy + y2 * u);
        switch (mode)
        {
            case GpuMode.Hybrid:
                Box(3, 9, 11, 12, 2);
                Box(16, 6, 11, 18, 2);
                Line(19, 11, 24, 11); Line(19, 15, 24, 15); Line(19, 19, 24, 19);
                break;
            case GpuMode.Discrete:
                Box(6, 5, 18, 20, 3);
                Line(10, 11, 20, 11); Line(10, 15, 20, 15); Line(10, 19, 20, 19);
                Line(2, 10, 6, 10); Line(2, 15, 6, 15); Line(2, 20, 6, 20);
                Line(24, 10, 28, 10); Line(24, 15, 28, 15); Line(24, 20, 28, 20);
                break;
            default:
                Box(9, 9, 12, 12, 2);
                Line(12, 5, 12, 9); Line(18, 5, 18, 9); Line(12, 21, 12, 25); Line(18, 21, 18, 25);
                Line(5, 12, 9, 12); Line(5, 18, 9, 18); Line(21, 12, 25, 12); Line(21, 18, 25, 18);
                break;
        }
        g.Restore(state);
    }
}
