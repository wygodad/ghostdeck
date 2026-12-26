using System.Drawing.Drawing2D;

namespace GhostDeck;

// =====================================================================
//  Settings -> Experimental -> "Graphics mode (experimental)"
//  What the laptop reports about its graphics switch: the mode it is in, the modes its
//  firmware offers, and whether GhostDeck knows this switch. Until the owner has turned
//  switching on (the consent card), the card only reads. After that it carries the mode tiles:
//  a click on another mode goes to GpuSwitchHub, which asks first and then runs the whole
//  switch off the window's thread. The read also runs there (a firmware variable and three
//  firmware calls) and fills the rows in place when it comes back; the card is never rebuilt.
// =====================================================================
public sealed partial class SettingsPage
{
    private Action? _syncGpuSwitch;
    private Action? _styleGpuSwitch;   // the colours of its buttons, again after the page took a theme
    private GpuRead? _gpuRead;       // the last read; null until the first one is back
    private bool _gpuReading;

    private CardSection BuildGpuSwitchCard()
    {
        // one pair of brackets: "Graphics mode (MUX, experimental)"
        var card = new CardSection(Lang.T("gs_title") + " (MUX, " + Lang.T("tc_exp").Trim('(', ')', '\uFF08', '\uFF09') + ")", "\uE7F4");   // MDL2 TVMonitor
        float k = Dpi.Of(this) / 96f;
        // this card is read, not skimmed: its lines are as large as a row's label (owner, 2026-12-26);
        // only the technical line at the bottom keeps the small size of a footnote
        static Label Note(string text, float size = 10.5f) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(360, 0), Font = Dpi.Font("Segoe UI", size), Tag = "muted",
        };
        static Button Btn(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 0, 8, 4) };
        // The card has groups (what the laptop says, the modes, the consent, the buttons, the
        // history). A little empty row between them gives each group air: without it everything
        // stood at one even distance and read as cramped (owner, 2026-12-26).
        Control Air() => new Control { Name = "wp-wide", Height = (int)Math.Ceiling(4 * k), TabStop = false };

        var now = new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 10.5f, FontStyle.Bold) };
        card.AddRow(Lang.T("gs_now"), now);
        var modes = Note("");
        card.AddRow(null, modes);
        var verdict = Note("");
        card.AddRow(null, verdict);
        var readOnly = Note(Lang.T("gs_readonly_note"));
        card.AddRow(null, readOnly);
        // the modes as tiles, once switching is on: a click on another mode asks first
        var airStrip = Air();
        card.AddRow(null, airStrip);
        var strip = new GpuModeStrip { Name = "wp-wide" };
        strip.Picked += mode => GpuSwitchHub.Pick(mode, FindForm());
        card.AddRow(null, strip);
        // the consent: off until the owner has gone through the card with the guide, the bundle,
        // the acknowledgements and the typed phrase (Forms/GpuConsentForm.cs)
        var airConsent = Air();
        card.AddRow(null, airConsent);
        var consent = new GpuStateBox { Name = "wp-wide" };
        card.AddRow(null, consent);
        // the look of the bar on the Scenarios tab, where that bar is shown
        var gradientSwitch = Toggle(D.Settings.GpuBarGradient, v =>
        {
            if (D.Settings.GpuBarGradient == v) return;   // set from the bar itself: nothing to store again
            D.Settings.GpuBarGradient = v;
            D.SaveSettings();
            GpuSwitchHub.Notify();
        });
        var gradient = new GpuToggleRow(string.Format(Lang.T("gs_bar_gradient"), Lang.T("tab_scenarios")), gradientSwitch) { Name = "wp-wide" };
        card.AddRow(null, gradient);
        // the buttons side by side; the ones that ask for care (turning the switch on, withdrawing
        // a request that waits) are amber
        var airButtons = Air();
        card.AddRow(null, airButtons);
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty };
        var stayBtn = Btn(Lang.T("gs_stay_btn"));
        stayBtn.Click += (_, _) => GpuSwitchHub.Stay(FindForm());
        var consentBtn = Btn("");
        consentBtn.Click += (_, _) => { if (D.Settings.GpuSwitchOnFor(D.Firmware())) SetGpuConsent(null); else OpenGpuConsent(); };
        var again = Btn(Lang.T("gs_refresh"));
        again.Click += (_, _) => ReadGpuSwitch();
        var reportBtn = Btn(Lang.T("gs_report_btn"));
        foreach (var b in new[] { stayBtn, consentBtn, again, reportBtn }) Ui.ReadableWhenOff(b);
        reportBtn.Click += (_, _) => { OpenGpuReport(); _syncGpuSwitch?.Invoke(); };   // the button stops asking for attention once it was used
        bool reportDue = false;
        buttons.Controls.AddRange(new Control[] { stayBtn, consentBtn, again, reportBtn });
        card.AddRow(null, buttons);
        // every direction between the modes, with what is known about it on this laptop
        var rule = new SepLine();
        card.AddRow(null, rule);
        var directions = new GpuDirectionsBox { Name = "wp-wide" };
        card.AddRow(null, directions);
        var tech = Note("", 9f);
        card.AddRow(null, tech);
        _styleGpuSwitch = () =>
        {
            // Each button in the colour of what it does (owner, 2026-12-26: "przyciski powinny mieć
            // odpowiednie kolory"): amber asks for care (turning switching on, withdrawing a request
            // that waits), red turns the feature off, the plain one only reads, and the report is the
            // accent once it is due. A button that cannot be used now is plain and greyed.
            if (stayBtn.Enabled) Ui.StyleWarn(stayBtn); else Ui.StyleGhost(stayBtn);
            bool on = D.Settings.GpuSwitchOnFor(D.Firmware());
            if (!consentBtn.Enabled) Ui.StyleGhost(consentBtn);
            else if (on) Ui.StyleDanger(consentBtn);
            else Ui.StyleWarn(consentBtn);
            Ui.StyleGhost(again);
            // every direction is done and the report has not been sent since: the report is what puts the model on the list
            if (reportDue) Ui.StylePrimary(reportBtn); else Ui.StyleGhost(reportBtn);
        };

        bool built = false;
        _syncGpuSwitch = () =>
        {
            string nowText = "-", modesText = "", verdictText, techText = "";
            bool warn = false, busy = GpuSwitchHub.Busy;
            var read = _gpuRead;
            var s = read?.Status;
            // the three-mode switch with a mode byte GhostDeck understands: the only case with tiles and a consent
            GpuVarState? v = s is { Family: GpuFamily.ThreeMode, Var: { Known: true } known } ? known : null;
            bool on = D.Settings.GpuSwitchOnFor(D.Firmware()), waiting = false;
            GpuMode? waitingFor = null;
            if (read == null) verdictText = Lang.T("gs_reading");
            else if (s == null)
            {
                verdictText = string.Format(Lang.T("gs_not_read"), read.Error ?? "");
                warn = true;
            }
            else
            {
                if (v is { } state)
                {
                    nowText = GpuSwitchInfo.ModeName(state.Current);
                    modesText = string.Format(Lang.T("gs_modes"), string.Join(", ", s.Modes.Select(GpuSwitchInfo.ModeName)));
                    var note = read.Journal;
                    // The last operation is through and only GhostDeck's own files are behind: a
                    // switch that worked (its journal still there), or a withdrawal the laptop
                    // confirmed. Nothing waits, so nothing is offered to be withdrawn.
                    bool worked = note is { Unreadable: false, Kind: GpuJournalKind.Switch } && !state.Pending && state.Current == note.To;
                    bool through = worked || (note is { StayConfirmed: true } && !state.Pending && state.Current == note!.From);
                    // of a switch that worked: whether the history has it (then only the journal could not be removed)
                    bool inHistory = worked && read.History.Any(e => e.StartedUtc == note!.StartedUtc && e.Result == GpuHistoryResult.Applied);
                    waiting = (state.Pending || note != null) && !through;
                    if (state.Pending)
                    {
                        waitingFor = state.Requested;
                        string asked = GpuSwitchInfo.ModeName(state.Requested);
                        // The same as was said when the switch stopped. A switch of ours that stopped
                        // before its signal says so, while the request there is still its own; one
                        // that stopped without the laptop's word says that it is not known; any
                        // other request (another program's too) waits for a shutdown.
                        // The switch is named by the mode IT asked for, the same as on the card after
                        // a start; a request that stands in the variable now and is another one
                        // (another program's) is said after it, as what it is.
                        string? stopped = note is { Unreadable: false, Kind: GpuJournalKind.Switch } ? GpuSwitchInfo.StopText(note.Stop, note.To) : null;
                        verdictText =
                            note is { Unreadable: false, PastTrigger: false, Kind: GpuJournalKind.Switch, Stop: GpuStop.None or GpuStop.PutBackFailed } && note.To == state.Requested
                                ? string.Format(Lang.T("gs_b_stopped"), asked)
                            : stopped != null ? stopped + (note!.To != state.Requested ? " " + string.Format(Lang.T("gs_pending"), asked) : "")
                            : string.Format(Lang.T("gs_pending"), asked);
                        warn = true;
                    }
                    else if (through)
                    {
                        // worked and not in the history: the history could not be written. Otherwise
                        // only the note is left to remove.
                        verdictText = string.Format(Lang.T(worked && !inHistory ? "gs_b_history" : "gs_b_tidy"), Lang.T("gs_refresh"));
                        warn = true;
                    }
                    else if (note is { } open)
                    {
                        // A note that cannot be read, a withdrawal that was not confirmed, or a switch
                        // that went out. The last says why it stopped, the same as the card after a
                        // start, also when the variable asks for the mode the laptop is in again
                        // (another program wrote that): what the laptop will do is still not known.
                        verdictText = open.Unreadable ? string.Format(Lang.T("gs_b_journal_bad"), Lang.T("gs_stay_btn"))
                            : open.Kind == GpuJournalKind.Stay ? string.Format(Lang.T("gs_b_stay_open"), Lang.T("gs_stay_btn"))
                            : GpuSwitchInfo.StopText(open.Stop, open.To) ?? Lang.T("gs_b_armed");
                        warn = true;
                    }
                    else if (s.CanSwitch) verdictText = Lang.T("gs_v_ready");
                    else
                    {
                        verdictText = GpuBlockText(s);
                        warn = true;
                    }
                }
                else if (s.Family == GpuFamily.ThreeMode)
                {
                    verdictText = string.Format(Lang.T("gs_b_layout"), s.Block);
                    warn = true;
                }
                else if (s.Family == GpuFamily.TwoModeOlder)
                {
                    nowText = GpuSwitchInfo.ModeName(s.OlderDiscrete == true ? GpuMode.Discrete : GpuMode.Hybrid);
                    verdictText = Lang.T("gs_v_older");
                }
                else verdictText = Lang.T("gs_v_none");

                var parts = new List<string>();
                if (s.Endpoint is { } e) parts.Add($"WMI {e.Major}.{e.Minor}");
                if (s.Var is { } raw) parts.Add($"0x{raw.Raw:X2}");
                if (s.VarLength > 0) parts.Add($"{s.VarLength} B");
                if (s.VarHead.Length > 0) parts.Add(s.VarHead);
                techText = string.Join("  \u00B7  ", parts);
            }
            if (busy) { verdictText = Lang.T("gs_switching"); warn = true; }

            bool three = v != null;
            var history = read?.History ?? Array.Empty<GpuHistoryEntry>();
            // What is shown is decided from what was read, in plain variables. A control's Visible is
            // never read back here: it answers false whenever the card is not on the screen at that
            // moment (another sub-tab, another page, the window still hidden), whatever was just
            // assigned, and the card then came up without its tiles (owner's test, 2026-12-26).
            bool showStrip = three && on, showReport = three && (on || history.Count > 0);
            // The bar and the widget are open where the model is on the confirmed list, or where
            // this laptop has been through every direction itself.
            bool listed = GpuConsent.BoardConfirmed(D.Firmware());
            var progress = three ? GpuHistory.Progress(s!.Modes, history) : default;
            bool showBarLook = showStrip && (listed || progress.Complete);
            var lastWorked = history.Where(h => h.Result == GpuHistoryResult.Applied).Select(h => (DateTime?)h.ResultUtc).Max();
            reportDue = showReport && progress.Complete && !listed
                        && !(D.Settings.GpuSwitchReportUtc is { } sent && lastWorked is { } done && sent >= done);
            now.Text = nowText;
            // the tiles say which modes there are; the sentence is for the card without tiles
            airStrip.Visible = strip.Visible = showStrip;
            if (showStrip) strip.Set(s!.Modes, v!.Value.Current, waitingFor, s.CanPick && !busy);
            modes.Text = modesText;
            modes.Visible = modesText.Length > 0 && !showStrip;
            verdict.Text = verdictText;
            verdict.Tag = warn ? "warn" : "muted";
            verdict.ForeColor = warn ? Theme.Amber : Theme.Muted;
            readOnly.Visible = !showStrip;
            tech.Text = techText;
            tech.Visible = techText.Length > 0;
            again.Enabled = !_gpuReading && !busy;
            // withdrawing a request is offered whenever one waits, with or without the consent: it only takes back
            stayBtn.Visible = three && waiting;
            stayBtn.Enabled = !busy;
            reportBtn.Visible = showReport;
            // A report says "every direction works on this laptop", so it can be sent once that is
            // so (owner, 2026-12-26: the button is to be active when everything has been tested).
            reportBtn.Enabled = progress.Complete;
            rule.Visible = directions.Visible = showReport;
            if (showReport) directions.Set(GpuHistory.Directions(s!.Modes, history), v!.Value.Current, listed, on, read!.Firmware, read.Bios);
            gradient.Visible = showBarLook;
            // the look can also be changed on the Scenarios bar itself: the switch here follows
            if (gradientSwitch.Checked != D.Settings.GpuBarGradient) gradientSwitch.Checked = D.Settings.GpuBarGradient;
            // the consent rows exist only where there is a switch GhostDeck would use
            var st = D.Settings;
            airConsent.Visible = consent.Visible = consentBtn.Visible = three;
            airButtons.Visible = three;
            if (three)
            {
                if (on)
                    consent.Set(string.Format(Lang.T("gs_on"), (st.GpuSwitchConsentUtc ?? DateTime.UtcNow).ToLocalTime().ToString("d")),
                        st.GpuSwitchBundleDir.Length > 0 ? string.Format(Lang.T("gs_bundle_at"), st.GpuSwitchBundleDir) : "", true);
                else consent.Set(Lang.T("gs_off"), Lang.T("gs_off_hint"), false);
                consentBtn.Text = Lang.T(on ? "gs_disable_btn" : "gs_enable_btn");
                consentBtn.Enabled = !busy && (on || s!.CanPick);
            }
            _styleGpuSwitch?.Invoke();
            // a text that wrapped onto another line, or a row coming or going, moves the rows
            // below: one layout pass, once the page exists
            if (built) Layout2();
        };
        _syncGpuSwitch();
        built = true;
        // A read made anywhere (here, at the program's start, after a switch from the Scenarios bar
        // or the Dashboard) and the start or end of a switch reach the card through the hub.
        void OnHub()
        {
            if (IsDisposed) return;
            if (GpuSwitchHub.Last is { } last) _gpuRead = last;
            _syncGpuSwitch?.Invoke();
            RefreshTiles();
        }
        GpuSwitchHub.Changed += OnHub;
        card.Disposed += (_, _) => GpuSwitchHub.Changed -= OnHub;
        // The laptop is asked again each time the card comes onto the screen (its sub-tab chosen,
        // the Settings page entered on that sub-tab, the window brought back): the mode can have
        // changed since, and a read that came back while the card was hidden laid it out unseen.
        card.VisibleChanged += (_, _) => { if (card.Visible) ReadGpuSwitch(); };
        ReadGpuSwitch();
        return card;
    }

    // The filled-in report opens in the browser; the owner reads it and sends it. Only the click is remembered.
    private void OpenGpuReport()
    {
        try
        {
            var read = _gpuRead;
            string url = GpuSwitchApp.ReportUrl(Smbios.ProductName(), D.Firmware(), EcBlocks.BiosVersion(), D.AppVersion(),
                                                read?.Status, read?.History ?? Array.Empty<GpuHistoryEntry>());
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            D.Settings.GpuSwitchReportUtc = DateTime.UtcNow;
            D.SaveSettings();
        }
        catch { }
    }

    /// <summary>Opens the consent card; the feature turns on only when it was completed.</summary>
    private void OpenGpuConsent()
    {
        string firmware = D.Firmware();
        // The consent is tied to this laptop. Where the laptop cannot be told (no firmware name, no
        // identifier of the Windows installation), it could be given and would never count: said
        // before the card opens, not after.
        if (GpuConsent.MachineMark(Devices.BoardOf(firmware)).Length == 0)
        {
            using var no = new GhostCardForm("//GPU-SWITCH", Lang.T("gs_title"), Lang.T("gc_no_identity"), Lang.T("gen_ok"), "", () => { });
            no.ShowOver(FindForm());
            return;
        }
        using var card = new GpuConsentForm(GpuConsent.BoardConfirmed(firmware), GpuConsent.SystemDriveEncrypted() != false,
            OpenGpuGuide, CreateGpuBundle, SetGpuConsent);
        card.ShowOver(FindForm());
    }

    // null = turned off; a bundle = the consent card was completed with it
    private void SetGpuConsent(GpuConsentForm.Bundle? bundle)
    {
        var st = D.Settings;
        st.GpuSwitchConsent = bundle == null ? 0 : GpuConsent.Version;
        st.GpuSwitchConsentUtc = bundle == null ? null : DateTime.UtcNow;
        st.GpuSwitchConsentBoard = bundle == null ? "" : Devices.BoardOf(D.Firmware());   // the consent is for this laptop:
        st.GpuSwitchConsentMachine = bundle == null ? "" : GpuConsent.MachineMark(st.GpuSwitchConsentBoard);   // this board, this Windows installation
        if (bundle is { Dir: { } dir, Hash: { } hash })
        {
            st.GpuSwitchBundleDir = dir;
            st.GpuSwitchBundleHash = hash;
            st.GpuSwitchBundleUtc = bundle.Utc;
        }
        D.SaveSettings();
        _syncGpuSwitch?.Invoke();
        GpuSwitchHub.Notify();   // the Scenarios bar and the Dashboard widget come and go with the consent
    }

    // The guide is a text file next to the settings, opened in the program Windows uses for
    // text; the recovery bundle carries the same text.
    private static bool OpenGpuGuide()
    {
        try
        {
            string path = Path.Combine(AppSettings.Dir, "gpu-switch-safety-guide.txt");
            File.WriteAllText(path, GpuRecoveryBundle.GuideText.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch { return false; }
    }

    // Asks where, reads the variable as it is now and writes the bundle into a new folder there.
    private GpuConsentForm.Bundle CreateGpuBundle(IWin32Window owner)
    {
        using var pick = new FolderBrowserDialog { Description = Lang.T("gc_bundle_pick"), UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (pick.ShowDialog(owner) != DialogResult.OK) return new GpuConsentForm.Bundle(null, null, default, null);
        var variable = new GpuVarWindows().Read(out string? error);
        if (variable == null) return new GpuConsentForm.Bundle(null, null, default, error ?? "");
        // The bundle is the state to come back to, so it is made only from a settled one: the
        // switch GhostDeck knows, a mode it has a name for, and no change waiting (one asked for
        // by other software since the card was opened would be saved as if it were the normal state).
        var saved = GpuSwitchCodec.Decode(variable.Data);
        if (saved is not { NewSwitch: true, Known: true })
            return new GpuConsentForm.Bundle(null, null, default, string.Format(Lang.T("gs_b_layout"), "mode byte"));
        if (saved.Value.Pending)
            return new GpuConsentForm.Bundle(null, null, default, string.Format(Lang.T("gc_bundle_pending"), Lang.T("gs_stay_btn")));
        var utc = DateTime.UtcNow;
        string dir = Path.Combine(pick.SelectedPath, GpuRecoveryBundle.FolderName(utc));
        var info = new GpuBundleInfo(Smbios.ProductName(), EcBlocks.BiosVersion(), D.Firmware(), D.AppVersion(), utc);
        return GpuRecoveryBundle.Write(dir, GpuRecoveryBundle.Build(variable, info), out error)
            ? new GpuConsentForm.Bundle(dir, GpuRecoveryBundle.Sha256(variable.Data), utc, null)
            : new GpuConsentForm.Bundle(null, null, default, error ?? "");
    }

    private static string GpuBlockText(GpuStatus s) => s.Block switch
    {
        GpuBlock.JournalOpen => Lang.T("gs_b_armed"),
        GpuBlock.ReadyAlreadySet => Lang.T("gs_b_taken"),
        GpuBlock.NoAc => Lang.T("gx_block_ac"),
        GpuBlock.NoVariable or GpuBlock.ShortVariable or GpuBlock.UnknownMode => string.Format(Lang.T("gs_b_layout"), s.Detail ?? s.Block.ToString()),
        _ => string.Format(Lang.T("gs_b_talk"), s.Detail ?? s.Block.ToString()),
    };

    /// <summary>The line on the Start tile: the mode the laptop is in, once a read is back.</summary>
    private string GpuTileState()
    {
        string title = Lang.T("gs_title");
        if (_gpuRead?.Status is not { } s) return title;
        if (s.Family == GpuFamily.ThreeMode && s.Var is { Known: true } v) return title + ": " + GpuSwitchInfo.ModeName(v.Current);
        if (s.Family == GpuFamily.TwoModeOlder && s.OlderDiscrete is { } discrete)
            return title + ": " + GpuSwitchInfo.ModeName(discrete ? GpuMode.Discrete : GpuMode.Hybrid);
        return title;
    }

    /// <summary>Asks the laptop again, off the window's thread; the rows follow when the answer is back.</summary>
    private void ReadGpuSwitch()
    {
        var read = D.GpuSwitch;
        if (read == null || _gpuReading) return;
        _gpuReading = true;
        _syncGpuSwitch?.Invoke();
        void Done(GpuRead result)
        {
            _gpuReading = false;
            if (IsDisposed) return;
            _gpuRead = result;
            GpuSwitchHub.Publish(result);   // the card follows through the hub, like the other views
        }
        var ui = SynchronizationContext.Current;
        if (ui == null)
        {
            Done(SafeRead(read));
            return;
        }
        Task.Run(() =>
        {
            var result = SafeRead(read);
            ui.Post(_ => Done(result), null);
        });
    }

    private static GpuRead SafeRead(Func<GpuRead> read)
    {
        try { return read(); }
        catch (Exception ex) { return new GpuRead(null, ex.Message); }
    }

    /// <summary>
    /// A switch with its sentence as one full-width row that can come and go: the sentence at
    /// the left, folding where the card is narrow, the switch at the right. (A labelled row of a
    /// card keeps its label when its control is hidden, so a row that is only sometimes there is
    /// one control.)
    /// </summary>
    private sealed class GpuToggleRow : Control
    {
        private static readonly Font FText = Dpi.Font("Segoe UI", 10.5f);
        private const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        private readonly string _text;
        private readonly Control _toggle;

        public GpuToggleRow(string text, Control toggle)
        {
            _text = text;
            _toggle = toggle;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AccessibleName = text;
            Controls.Add(toggle);
            Width = S(360);
        }

        private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);
        private int TextW => Math.Max(S(60), Width - _toggle.Width - S(16));

        private void Fit()
        {
            int textH = TextRenderer.MeasureText(_text, FText, new Size(TextW, int.MaxValue), Wrap).Height;
            int h = Math.Max(textH, _toggle.Height);
            if (Height != h) Height = h;
            _toggle.Location = new Point(Width - _toggle.Width, (h - _toggle.Height) / 2);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Fit();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
            int textH = TextRenderer.MeasureText(_text, FText, new Size(TextW, int.MaxValue), Wrap).Height;
            TextRenderer.DrawText(e.Graphics, _text, FText, new Rectangle(0, (Height - textH) / 2, TextW, textH), Theme.Text, Wrap);
        }
    }

    /// <summary>
    /// Whether switching is turned on, as a marked block and not one more grey line: an amber
    /// rail, a dot (a ring = off, filled = on), the state in amber and one line of detail under
    /// it. The look of <see cref="NoteBox"/>, with texts that change. It takes the width it is
    /// given and sets its own height (a "wp-wide" row of a card); colours are read from
    /// <see cref="Theme"/> while painting.
    /// </summary>
    private sealed class GpuStateBox : Control
    {
        private static readonly Font FState = Dpi.Font("Segoe UI Semibold", 11f);
        private static readonly Font FDetail = Dpi.Font("Segoe UI", 10f);
        // TextBoxControl: a folder path has no spaces and must fold inside the block all the same
        private const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl
                                             | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        private string _state = "", _detail = "";
        private bool _on;

        public GpuStateBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Width = S(360);
        }

        public void Set(string state, string detail, bool on)
        {
            if (state == _state && detail == _detail && on == _on) return;
            _state = state; _detail = detail; _on = on;
            AccessibleName = detail.Length > 0 ? state + ". " + detail : state;
            FitHeight();
            Invalidate();
        }

        private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);
        private int Dot => S(10);
        private int PadY => S(14);
        private int TextX => S(18) + Dot + S(10);
        private int TextW => Math.Max(S(60), Width - TextX - S(16));

        private static int TextH(string text, Font f, int width) =>
            text.Length == 0 ? 0 : TextRenderer.MeasureText(text, f, new Size(width, int.MaxValue), Wrap).Height;

        private void FitHeight()
        {
            int h = PadY * 2 + TextH(_state, FState, TextW) + (_detail.Length > 0 ? S(5) + TextH(_detail, FDetail, TextW) : 0);
            if (Height != h) Height = h;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            FitHeight();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color card = Theme.Card, amber = Theme.Amber;
            float t = _on ? 0.14f : 0.07f;   // turned on = more amber in the surface
            var tint = Color.FromArgb((int)(card.R + (amber.R - card.R) * t), (int)(card.G + (amber.G - card.G) * t), (int)(card.B + (amber.B - card.B) * t));
            using (var bb = new SolidBrush(tint)) g.FillRectangle(bb, ClientRectangle);
            using (var rb = new SolidBrush(amber)) g.FillRectangle(rb, 0, 0, Math.Max(3, S(3)), Height);
            int y = PadY, w = TextW, stateH = TextH(_state, FState, w);
            // the dot beside the first line of the state
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float lineH = TextRenderer.MeasureText("Ag", FState, new Size(int.MaxValue, int.MaxValue), Wrap).Height, d = Dot;
            var dot = new RectangleF(S(18), y + (lineH - d) / 2f + 1, d, d);
            if (_on) { using var fb = new SolidBrush(amber); g.FillEllipse(fb, dot); }
            else { using var rp = new Pen(amber, Math.Max(1.5f, S(2) * 0.8f)); g.DrawEllipse(rp, dot.X + 1, dot.Y + 1, d - 2, d - 2); }
            TextRenderer.DrawText(g, _state, FState, new Rectangle(TextX, y, w, stateH), amber, Wrap);
            if (_detail.Length > 0)
                TextRenderer.DrawText(g, _detail, FDetail, new Rectangle(TextX, y + stateH + S(5), w, TextH(_detail, FDetail, w)), Theme.Text, Wrap);
        }
    }

    /// <summary>
    /// The switches made on this laptop as a picture and a list. The picture: the modes as
    /// points and an arrow for every direction between them, green where the switch worked,
    /// amber where it did not apply, grey and dashed where nobody has tried it yet. The list
    /// beside it gives the date of each, one row per direction with a fine rule between rows.
    /// One drawn control that takes the width it is given and sets its own height; on a narrow
    /// card the list goes under the picture.
    /// </summary>
    private sealed class GpuDirectionsBox : Control
    {
        private static readonly Font FTitle = Dpi.Font("Segoe UI Semibold", 10.5f);
        private static readonly Font FCount = Dpi.Font("Segoe UI", 10f);
        private static readonly Font FRow = Dpi.Font("Segoe UI", 10.5f);
        private static readonly Font FNode = Dpi.Font("Segoe UI Semibold", 10f);
        private const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        private const TextFormatFlags Plain = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        private const string Arrow = "\u2192";
        private IReadOnlyList<GpuDirection> _rows = Array.Empty<GpuDirection>();
        private List<GpuMode> _modes = new();
        private GpuMode? _current;
        private bool _listed, _on;
        private string _tested = "", _versionsNow = "";   // the firmware versions the confirmed directions were made on, and the laptop's versions now
        private bool _testedEarlier;                      // none of the confirmed directions was made on the versions the laptop has now

        public GpuDirectionsBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Width = S(360);
        }

        /// <param name="listed">The model is on the confirmed list.</param>
        /// <param name="on">Switching is turned on: the words that invite to go on are shown only then.</param>
        /// <param name="firmware">The laptop's EC firmware and BIOS now: a test made on earlier versions is shown as that.</param>
        public void Set(IReadOnlyList<GpuDirection> rows, GpuMode? current, bool listed, bool on, string firmware = "", string bios = "")
        {
            _rows = rows;
            _modes = rows.Select(r => r.From).Distinct().ToList();
            _current = current;
            _listed = listed;
            _on = on;
            var tested = GpuHistory.TestedOn(rows);
            _tested = string.Join("; ", tested.Select(t => GpuHistory.Versions(t.Firmware, t.Bios)));
            _versionsNow = GpuHistory.Versions(firmware, bios);
            // "earlier" only when the laptop's versions are known and none of the tested pairs is them
            // (a BIOS that could not be read now is not held against a test that has one)
            _testedEarlier = tested.Count > 0 && firmware.Trim().Length > 0
                && !tested.Any(t => string.Equals(t.Firmware, firmware.Trim(), StringComparison.OrdinalIgnoreCase)
                                    && (bios.Trim().Length == 0 || t.Bios.Length == 0 || string.Equals(t.Bios, bios.Trim(), StringComparison.OrdinalIgnoreCase)));
            FitHeight();
            Invalidate();
        }

        private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);

        // ---- the parts and their places ----
        private bool Side => Width >= S(700);                                     // the picture left of the list
        // the picture is kept narrow enough for a direction with its two pictures and its result to
        // stand on one line beside it at the card's usual width
        private Size Picture => new(Math.Min(Width, S(340)), _modes.Count >= 3 ? S(206) : S(84));
        private int ListX => Side ? Picture.Width + S(28) : 0;
        private int ListW => Width - ListX;
        // A row is a direction at the left and its result at the right edge, on one line where the
        // row has room for its own two (the results end at the same edge, so they need no common
        // column). A row without that room puts its result under the direction; the others stay.
        private int StatusWOf(GpuDirection d) => TextW(Result(d).Text, FRow) + S(4);
        private bool Wide(GpuDirection d) => LabelW(d) + S(14) + StatusWOf(d) <= ListW;
        private int HeadH => Math.Max(TextRenderer.MeasureText("Ag", FTitle).Height, TextRenderer.MeasureText("Ag", FCount).Height) + S(16);

        // ---- a direction: each mode with its picture, an arrow between them ----
        // On one line where it fits; otherwise the mode it leads to goes under the mode it starts from.
        private int IconS => S(16);
        private int IconGap => S(6);
        private int LineH => TextRenderer.MeasureText("Ag", FRow, Size.Empty, TextFormatFlags.NoPadding).Height;
        private static int TextW(string text, Font f) => TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        private int ModeW(GpuMode m) => IconS + IconGap + TextW(GpuSwitchInfo.ShortName(m), FRow);
        private int ArrowW => S(8) + TextW(Arrow, FRow) + S(8);
        private int LabelW(GpuDirection d) => ModeW(d.From) + ArrowW + ModeW(d.To);
        private int LabelH(GpuDirection d, int width) => LabelW(d) <= width ? LineH : LineH * 2 + S(3);

        private void PaintLabel(Graphics g, GpuDirection d, int x, int y, int width)
        {
            int lineH = LineH;
            int Mode(GpuMode m, int px, int py)
            {
                GpuModeIcons.Draw(g, new RectangleF(px, py + (lineH - IconS) / 2f, IconS, IconS), m, GpuModeIcons.ColorOf(m));
                string name = GpuSwitchInfo.ShortName(m);
                int w = TextW(name, FRow);
                TextRenderer.DrawText(g, name, FRow, new Rectangle(px + IconS + IconGap, py, w + S(2), lineH), Theme.Text, Plain);
                return px + IconS + IconGap + w;
            }
            int after = Mode(d.From, x, y);
            TextRenderer.DrawText(g, Arrow, FRow, new Rectangle(after + S(8), y, TextW(Arrow, FRow) + S(2), lineH), Theme.Muted, Plain);
            if (LabelW(d) <= width) Mode(d.To, after + ArrowW, y);
            else Mode(d.To, x, y + lineH + S(3));
        }

        private static string Date(GpuHistoryEntry e) => e.ResultUtc.ToLocalTime().ToString("d");

        // what is known about one direction, and how it is coloured: 0 = nothing yet, 1 = worked, 2 = to mind
        private static (string Text, int Tone) Result(GpuDirection d)
        {
            if (d.LastApplied is { } ok)
                return d.LaterFailure is { } bad
                    ? (string.Format(Lang.T("gs_dir_ok"), Date(ok)) + "; " + string.Format(Lang.T("gs_dir_bad"), Date(bad)), 2)
                    : (string.Format(Lang.T("gs_dir_ok"), Date(ok)), 1);
            return d.LaterFailure is { } failed ? (string.Format(Lang.T("gs_dir_bad"), Date(failed)), 2) : (Lang.T("gs_dir_none"), 0);
        }

        private static Color ToneColor(int tone) => tone == 1 ? Theme.Green : tone == 2 ? Theme.Amber : Theme.Muted;

        private static int TextH(string text, Font f, int width) => TextRenderer.MeasureText(text, f, new Size(Math.Max(1, width), int.MaxValue), Wrap).Height;

        // ---- the full test: a bar with a part per direction, and what the rest of the way brings ----
        private GpuProgress Progress => new(_rows.Count(r => Result(r).Tone == 1), _rows.Count);

        // The first sentence says where the laptop stands, the second what a report adds. On a
        // model that is on the list already there is nothing to unlock and nothing to ask for.
        private (string Lead, string More, bool Good) ProgressWords()
        {
            if (!_on) return ("", "", false);
            string scenarios = Lang.T("tab_scenarios"), dashboard = Lang.T("tab_dashboard"), models = Lang.T("tab_models");
            var p = Progress;
            if (_listed) return (string.Format(Lang.T("gs_prog_listed"), scenarios, dashboard), "", false);
            if (p.Complete) return (string.Format(Lang.T("gs_prog_done"), scenarios, dashboard), string.Format(Lang.T("gs_prog_send"), models), true);
            string more = string.Format(Lang.T("gs_prog_list"), models);
            if (_rows.Any(r => Result(r).Tone == 2)) more = Lang.T("gs_prog_failed") + " " + more;
            return (string.Format(Lang.T("gs_prog_go"), scenarios, dashboard, p.Left), more, false);
        }

        // Which firmware the confirmed directions were made on. The test is the laptop's history:
        // after a firmware update it still counts, and this line says that it was made earlier.
        private string FirmwareWords() =>
            _tested.Length == 0 ? ""
            : string.Format(Lang.T("gs_prog_fw"), _tested) + (_testedEarlier ? " " + string.Format(Lang.T("gs_prog_fw_now"), _versionsNow) : "");

        private int BarH => S(10);

        private int ProgressH
        {
            get
            {
                var (lead, more, _) = ProgressWords();
                string fw = FirmwareWords();
                int h = S(2) + BarH + S(14);
                if (lead.Length > 0) h += TextH(lead, FRow, Width) + S(4);
                if (more.Length > 0) h += TextH(more, FRow, Width) + S(4);
                if (fw.Length > 0) h += TextH(fw, FRow, Width) + S(4);
                return h + S(12);
            }
        }

        private void PaintProgress(Graphics g, int top)
        {
            // one part per direction: the ones that worked first, then the ones to mind, then the rest
            var tones = _rows.Select(r => Result(r).Tone).OrderBy(t => t == 1 ? 0 : t == 2 ? 1 : 2).ToList();
            int n = tones.Count, gap = S(4);
            float w = (Width - gap * (n - 1)) / (float)n;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < n; i++)
            {
                var part = new RectangleF(i * (w + gap), top + S(2), w, BarH);
                using var path = Theme.RoundRect(part, BarH / 2f);
                using var fill = new SolidBrush(tones[i] == 1 ? Theme.Green : tones[i] == 2 ? Theme.Amber : Theme.Surface);
                g.FillPath(fill, path);
                if (tones[i] == 0) { using var edge = new Pen(Theme.BorderStrong); g.DrawPath(edge, path); }
            }
            g.SmoothingMode = old;
            var (lead, more, good) = ProgressWords();
            int y = top + S(2) + BarH + S(14);
            if (lead.Length > 0)
            {
                int h = TextH(lead, FRow, Width);
                TextRenderer.DrawText(g, lead, FRow, new Rectangle(0, y, Width, h), good ? Theme.Green : Theme.Text, Wrap);
                y += h + S(4);
            }
            if (more.Length > 0)
            {
                int h = TextH(more, FRow, Width);
                TextRenderer.DrawText(g, more, FRow, new Rectangle(0, y, Width, h), Theme.Muted, Wrap);
                y += h + S(4);
            }
            string fw = FirmwareWords();
            if (fw.Length > 0)
                TextRenderer.DrawText(g, fw, FRow, new Rectangle(0, y, Width, TextH(fw, FRow, Width)), _testedEarlier ? Theme.Amber : Theme.Muted, Wrap);
        }

        private int RowH(GpuDirection d)
        {
            int pad = S(10) * 2;
            if (Wide(d)) return LineH + pad;
            return LabelH(d, ListW) + S(3) + TextH(Result(d).Text, FRow, ListW) + pad;
        }

        private void FitHeight()
        {
            if (_rows.Count == 0) { if (Height != 0) Height = 0; return; }
            int list = _rows.Sum(RowH);
            int h = HeadH + ProgressH + (Side ? Math.Max(Picture.Height, list) : Picture.Height + S(14) + list);
            if (Height != h) Height = h;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            FitHeight();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Card);
            if (_rows.Count == 0) return;
            // the heading, with how many directions are confirmed at its right
            int worked = _rows.Count(r => r.LastApplied != null && r.LaterFailure == null);
            string count = string.Format(Lang.T("gs_dir_count"), worked, _rows.Count);
            int countW = TextRenderer.MeasureText(count, FCount, Size.Empty, TextFormatFlags.NoPadding).Width;
            int titleW = TextRenderer.MeasureText(Lang.T("gs_dir_title"), FTitle, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, Lang.T("gs_dir_title"), FTitle, new Rectangle(0, 0, Width, HeadH), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            // the count only where it has room beside the heading: it repeats what the rows say
            if (titleW + countW + S(16) <= Width)
                TextRenderer.DrawText(g, count, FCount, new Rectangle(Width - countW, S(1), countW, HeadH), Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

            PaintProgress(g, HeadH);
            int below = HeadH + ProgressH;

            var pic = Picture;
            int picX = Side ? 0 : (Width - pic.Width) / 2;
            PaintPicture(g, new Rectangle(picX, below, pic.Width, pic.Height));

            // the list: one row per direction, a fine rule above each across the whole list
            int y = below + (Side ? 0 : pic.Height + S(14));
            using var line = new Pen(Theme.Border);
            foreach (var d in _rows)
            {
                int h = RowH(d), top = y + S(10);
                g.DrawLine(line, ListX, y, Width, y);
                var (text, tone) = Result(d);
                if (Wide(d))
                {
                    int statusW = StatusWOf(d);
                    PaintLabel(g, d, ListX, top, ListW);
                    TextRenderer.DrawText(g, text, FRow, new Rectangle(Width - statusW, top, statusW, h - S(20)), ToneColor(tone),
                        TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
                else
                {
                    int nameH = LabelH(d, ListW);
                    PaintLabel(g, d, ListX, top, ListW);
                    TextRenderer.DrawText(g, text, FRow, new Rectangle(ListX, top + nameH + S(3), ListW, h - S(20) - nameH - S(3)), ToneColor(tone), Wrap);
                }
                y += h;
            }
        }

        // The modes as boxes (three: one above, two below; two: side by side) and the arrows between them.
        private void PaintPicture(Graphics g, Rectangle area)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int nw = Math.Min(S(132), (area.Width - S(30)) / 2), nh = S(36);
            var node = new Dictionary<GpuMode, RectangleF>();
            if (_modes.Count >= 3)
            {
                node[_modes[0]] = new RectangleF(area.X + (area.Width - nw) / 2f, area.Y + S(2), nw, nh);
                node[_modes[1]] = new RectangleF(area.X + S(2), area.Bottom - nh - S(4), nw, nh);
                node[_modes[2]] = new RectangleF(area.Right - nw - S(2), area.Bottom - nh - S(4), nw, nh);
            }
            else if (_modes.Count == 2)
            {
                float cy = area.Y + (area.Height - nh) / 2f;
                node[_modes[0]] = new RectangleF(area.X + S(2), cy, nw, nh);
                node[_modes[1]] = new RectangleF(area.Right - nw - S(2), cy, nw, nh);
            }
            else return;

            foreach (var d in _rows)
            {
                if (!node.TryGetValue(d.From, out var a) || !node.TryGetValue(d.To, out var b)) continue;
                var ca = new PointF(a.X + a.Width / 2f, a.Y + a.Height / 2f);
                var cb = new PointF(b.X + b.Width / 2f, b.Y + b.Height / 2f);
                float dx = cb.X - ca.X, dy = cb.Y - ca.Y, len = MathF.Sqrt(dx * dx + dy * dy);
                if (len < 1) continue;
                float ux = dx / len, uy = dy / len;
                // the two directions of a pair run side by side: each is moved to its own right
                float ox = -uy * S(7), oy = ux * S(7);
                var from = Edge(a, ux, uy, S(5));
                var to = Edge(b, -ux, -uy, S(7));
                int tone = Result(d).Tone;
                using var pen = new Pen(tone == 0 ? Theme.Faint : ToneColor(tone), Math.Max(1.6f, S(2)));
                using var cap = new AdjustableArrowCap(3.2f, 4.2f, true);
                pen.CustomEndCap = cap;
                if (tone == 0) pen.DashStyle = DashStyle.Dash;
                g.DrawLine(pen, from.X + ox, from.Y + oy, to.X + ox, to.Y + oy);
            }

            foreach (var (mode, r) in node)
            {
                bool now = mode == _current;
                using var path = Theme.RoundRect(r, S(8));
                using var fill = new SolidBrush(now ? Theme.AccentSoft : Theme.Surface);
                g.FillPath(fill, path);
                using var edge = new Pen(now ? Theme.Accent : Theme.BorderStrong, now ? 1.6f : 1f);
                g.DrawPath(edge, path);
                // the mode's picture left of its name, the two centred as one; a name too long for
                // that keeps the box to itself
                string name = GpuSwitchInfo.ShortName(mode);
                var box = Rectangle.Round(r);
                int icon = S(16), gap = S(6), tw = TextW(name, FNode);
                if (icon + gap + tw <= box.Width - S(12))
                {
                    int gx = box.X + (box.Width - (icon + gap + tw)) / 2;
                    GpuModeIcons.Draw(g, new RectangleF(gx, box.Y + (box.Height - icon) / 2f, icon, icon), mode, GpuModeIcons.ColorOf(mode));
                    TextRenderer.DrawText(g, name, FNode, new Rectangle(gx + icon + gap, box.Y, tw + S(2), box.Height), Theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
                else
                    TextRenderer.DrawText(g, name, FNode, box, Theme.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        // Where a line leaving the middle of a box in direction (ux, uy) crosses its edge, a little beyond it.
        private static PointF Edge(RectangleF r, float ux, float uy, float beyond)
        {
            float tx = Math.Abs(ux) < 0.001f ? float.MaxValue : r.Width / 2f / Math.Abs(ux);
            float ty = Math.Abs(uy) < 0.001f ? float.MaxValue : r.Height / 2f / Math.Abs(uy);
            float t = Math.Min(tx, ty) + beyond;
            return new PointF(r.X + r.Width / 2f + ux * t, r.Y + r.Height / 2f + uy * t);
        }
    }
}
