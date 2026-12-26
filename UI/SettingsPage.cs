using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GhostDeck;

// =====================================================================
//  Settings (grouped cards; real controls = DPI-safe text)
// =====================================================================
public sealed partial class SettingsPage : ThemedPage
{
    private static readonly (string key, string label)[] Acts =
    {
        ("Silent", "Silent"), ("Balanced", "Balanced"),
        ("Extreme", "Extreme"), ("SuperBattery", "Super Battery"), ("Cycle", "Cycle"),
        ("CoolerBoost", "Fan Boost"), ("Overlay", "Gaming overlay"), ("OverlayLock", "Lock overlay"),
        ("PanicReset", "Panic reset"), ("KbdLight", "Keyboard backlight"), ("Webcam", "Webcam"),
        ("EcView", "EC live view"), ("WinLock", "Windows key lock"), ("Touchpad", "Touchpad"),
        ("Mic", "Microphone"), ("Crosshair", "Crosshair"), ("FpsSnapshot", "FPS snapshot"),
    };
    private static readonly int[] ChargeVals = { 0, 60, 80, 100 };
    private const int Pad = 28, Gutter = 24, TitleTop = 22;

    // Sub-tab groups: 0 = Start (tiles), then the six content groups. The active one is
    // persisted (AppSettings.SettingsSubTab), so Settings reopens where the user left off,
    // across app restarts too.
    private const int SubHome = 0, SubGeneral = 1, SubPower = 2, SubNotif = 3, SubGaming = 4, SubHotkeys = 5, SubSystem = 6, SubLab = 7;
    private const int GroupCount = 8;
    private readonly List<CardSection>[] _gLeft = new List<CardSection>[GroupCount];
    private readonly List<CardSection>[] _gRight = new List<CardSection>[GroupCount];
    private SubTabs? _subTabs;
    private readonly List<GroupTile> _tiles = new();
    private HomeHeader? _homeHeader;   // Start: model + tier + version + "update available" chip
    private Label? _whatsNew;          // Start: "What's new in vX" -> Updates with the notes expanded
    private int _cur;
    private readonly Dictionary<string, HotkeyBox> _boxes = new();
    // the font MainForm gives every page; composite rows size their controls with it up front,
    // before the controls are parented and pick it up themselves
    private static readonly Font PageFont = Dpi.Font("Segoe UI", 10f);
    private readonly Dictionary<string, ToggleSwitch> _hkToggles = new();
    private ToggleSwitch? _hkMaster;
    private readonly Dictionary<string, List<Panel>> _swatches = new();
    private OverlaySettingsPanel? _overlayPanel;
    private SegControl? _themeSeg;             // kept to re-point after a theme change from the header button
    private CardSection? _scenVisCard;         // "Scenarios tab" visibility card (flash target for the gear)
    private CardSection? _hkCard;              // the shortcuts card (flash target of the crosshair card's button)
    private static readonly Color FlashPink = Color.FromArgb(0xEC, 0x48, 0x99);   // highlight frame color
    private Label? _refreshNow;                // live current panel refresh rate (Settings → Power → Display)
    private Action? _syncRefreshMan;           // re-points the manual rate picker at the live rate
    private List<int> _dispRates = new();      // snapshot the Display card was built from...
    private (bool Internal, string? Name) _dispTarget;   // ...compared in OnDisplayChanged
    private string _uiLang = Lang.CurrentCode; // language the form was built with
    private ProfileId[] _builtOrder = Profiles.Shown;   // profile order the lists were built with (discussion #101)
    // re-fill only what follows the profile order - no page rebuild; Owner = the card an entry
    // belongs to, so a card rebuilt on its own takes its entries with it (null = the page)
    private readonly List<(CardSection? Owner, Action Sync)> _orderSync = new();
    private bool _orderSyncing;                         // list handlers stay quiet while their items are swapped
    // Cards whose rows come and go while the page lives are rebuilt one at a time (RebuildCard).
    // Their builders are local functions of BuildForm, kept here for the events that arrive
    // from outside the card.
    private CardSection? _powerCard, _dispCard;
    private Func<CardSection>? _buildPower, _buildDisp, _buildScenVis;
    private bool _builtRefreshRow;             // the Scenarios-visibility card carries the refresh-rate row
    private string _builtDeviceSig = "";       // what this machine can do, as the form was built (OnDeviceDbChanged)
    private Action? _syncDbVersion;            // re-reads the model-database version row
    private bool _builtTravelOn;               // travel/charge snapshot the Power card was built from...
    private int _builtCharge;                  // ...compared in SyncTravelRow (rebuild only on a real change)
    private Action? _syncPowerCard;            // re-reads the live Windows-power card values (#141)
    private readonly Label _title = new() { AutoSize = true, Font = Dpi.Font("Segoe UI", 18f, FontStyle.Bold) };

    public SettingsPage(MainDeps d) : base(d)
    {
        _cur = Math.Clamp(d.Settings.SettingsSubTab, 0, GroupCount - 1);
        _title.Location = new Point(Pad, TitleTop);
        Controls.Add(_title);
        BuildForm();
        Resize += (_, _) => Layout2();
        // The effective power mode arrives on a native callback thread; hop to the UI thread
        // and refresh the card. Wired once - BuildForm re-points _syncPowerCard itself.
        PowerPlan.EffectiveModeChanged += () =>
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => _syncPowerCard?.Invoke()); }
            catch { }
        };
        // A True Color switch from the tray, a scene or the CLI: the card's state lines follow.
        TrueColor.Changed += () =>
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => _syncTrueColor?.Invoke()); }
            catch { }
        };
    }

    private IEnumerable<CardSection> AllCards() =>
        _gLeft.Concat(_gRight).Where(l => l != null).SelectMany(l => l);

    private void SelectSub(int i, bool save)
    {
        _cur = Math.Clamp(i, 0, GroupCount - 1);
        _subTabs?.SetActive(_cur);
        if (save && D.Settings.SettingsSubTab != _cur) { D.Settings.SettingsSubTab = _cur; D.SaveSettings(); }
        AutoScrollPosition = Point.Empty;   // each sub-page starts at its top
        if (_cur == SubLab) ReadGpuSwitch();   // the card shows what the laptop says now
        ApplyVisibility();
        Layout2();
        // Layout2 re-enters itself through Resize when a child resize creates the vertical
        // scrollbar mid-pass (the overlay panel sets its own Width/Height), and the layout the
        // AutoScrollMinSize setter asks for is then dropped. One settled pass from HERE - never
        // from inside Layout2, which itself runs from Resize - recomputes the scroll extent.
        PerformLayout();
        Invalidate();
    }

    private void ApplyVisibility()
    {
        for (int gi = 1; gi < GroupCount; gi++)
        {
            foreach (var c in _gLeft[gi]) c.Visible = gi == _cur;
            foreach (var c in _gRight[gi]) c.Visible = gi == _cur;
        }
        foreach (var t in _tiles) t.Visible = _cur == SubHome;
        if (_homeHeader != null) _homeHeader.Visible = _cur == SubHome;
        if (_whatsNew != null) _whatsNew.Visible = _cur == SubHome;
        // Gaming is four views behind one segment switch: the Start tiles, the overlay panel, the crosshair cards, the games
        if (_overlayPanel != null) _overlayPanel.Visible = _cur == SubGaming && GamingSub == GamingOverlay;
        if (_gamesPanel != null) _gamesPanel.Visible = _cur == SubGaming && GamingSub == GamingGames;
        if (_gamingSeg != null) _gamingSeg.Visible = _cur == SubGaming;
        foreach (var t in _gamingTiles) t.Visible = _cur == SubGaming && GamingSub == GamingStart;
        foreach (var c in _gLeft[SubGaming]) c.Visible = _cur == SubGaming && GamingSub == GamingCrosshair;
        foreach (var c in _gRight[SubGaming]) c.Visible = _cur == SubGaming && GamingSub == GamingCrosshair;
    }

    public override void OnEnter()
    {
        // opt-in (discussion #9): land on the Start dashboard every time instead of resuming
        // the sub-tab you left. FocusScenVisibility runs AFTER OnEnter, so the gear deep link
        // from the Scenarios tab still wins - do not reorder those two.
        if (D.Settings.SettingsAlwaysStart && _cur != SubHome) SelectSub(SubHome, save: false);
        // the list of the disk write alert's exceptions can have changed while another tab was shown (a row's menu on Status → Disks, the alert's card)
        SyncTravelRow(); SyncPauseCard(); SyncExternal(); _syncPowerCard?.Invoke(); _overlayPanel?.SyncFromSettings(); SyncCrosshairCards(); SyncGames(); SyncDiskAlert(); RefreshTiles(); Layout2(); Invalidate();
    }

    // Thin themed rule between unrelated option groups inside one card (the Notifications
    // card hosts three of them). Reads Theme at paint time, so a theme switch needs no rewiring.
    private sealed class SepLine : Control
    {
        public SepLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 9;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
            using var p = new Pen(Theme.Border);
            int y = Height / 2;
            e.Graphics.DrawLine(p, 0, y, Width, y);
        }
    }

    // Travel mode and the charge limit can change outside this page (CLI, a scene, the expiry
    // itself) and the Power-card rows are a build-time snapshot - rebuild that card when it went stale.
    // (roadmap #75) the pause card follows a pause that ended on its own while the page was open
    private CardSection? _pauseCard;
    private Func<CardSection>? _buildPause;
    private bool _builtPaused;
    private void SyncPauseCard()
    {
        if (_builtPaused == (D.Settings.AutomationPausedUntil > DateTime.Now)) return;
        if (_pauseCard != null && _buildPause != null) _pauseCard = RebuildCard(_pauseCard, _buildPause);
    }

    private void SyncTravelRow()
    {
        if (_builtTravelOn == (D.Settings.TravelUntil != DateTime.MinValue) &&
            _builtCharge == D.Settings.ChargeLimit) return;
        if (_powerCard != null && _buildPower != null) _powerCard = RebuildCard(_powerCard, _buildPower);
    }

    /// <summary>
    /// Builds one card anew and puts it in the old one's place (same column slot, same tab
    /// position). A full BuildForm recreates every window of the page; this recreates one card.
    /// </summary>
    private CardSection RebuildCard(CardSection old, Func<CardSection> build)
    {
        CardSection fresh = old;
        Ui.BatchRedraw(this, () =>
        {
            _orderSync.RemoveAll(e => e.Owner == old);
            fresh = build();
            foreach (var col in _gLeft.Concat(_gRight))
            {
                int i = col.IndexOf(old);
                if (i >= 0) col[i] = fresh;
            }
            int z = Controls.GetChildIndex(old, false);
            fresh.TabIndex = old.TabIndex;
            Controls.Add(fresh);
            if (z >= 0) Controls.SetChildIndex(fresh, z);
            Controls.Remove(old);
            ApplyVisibility();
            fresh.ApplyTheme();
            Layout2();
        });
        // The rebuild usually runs inside a click handler of a control on the old card, so the
        // old card goes away only after that handler has returned.
        if (IsHandleCreated) BeginInvoke(old.Dispose); else old.Dispose();
        RefreshTiles();
        return fresh;
    }

    /// <summary>Clicking the Settings tab while already on it goes back to the Start dashboard.</summary>
    public override void OnReenter() => SelectSub(SubHome, save: true);

    // A new model database changes this page only when it changes what this machine can do,
    // because that decides which cards and rows exist. Otherwise the version row is all there
    // is to refresh.
    public override void OnDeviceDbChanged()
    {
        if (DeviceSig() != _builtDeviceSig)
        {
            Ui.BatchRedraw(this, () => { BuildForm(); Layout2(); });
            return;
        }
        _syncDbVersion?.Invoke();
        RefreshTiles();
    }

    // Everything BuildForm asks the detected device before it adds a card or a row.
    private string DeviceSig()
    {
        string fw = D.Firmware();
        var det = Devices.Detect(fw);
        var own = D.OwnSchema?.Invoke();   // the card of GhostDeck's own description: there or not, and which button
        return string.Join("|", det is { Tier: Tier.Experimental } ? det.MatchedPrefix(fw) : "",
            D.KbdLevel() >= 0, D.WebcamState() >= 0, D.TouchpadState() >= 0, D.MicState() >= 0, D.FnLeft() >= 0, D.FnSwapOnly(),
            D.Status().Known || D.Hw().CpuTemp > 0,
            own?.Present, own?.Leftover, own?.InUse, own?.CanAdd);
    }

    // The Display card is a snapshot of the target's mode list; a display-mode switch
    // (dock/undock, "second screen only") invalidates it, so that card is rebuilt - but ONLY
    // then: the app's own SetRefresh also raises the system event. The Scenarios-visibility
    // card follows when its refresh-rate row has to appear or go.
    public override void OnDisplayChanged()
    {
        _overlayPanel?.SyncMonitors();
        _chMonitor?.Sync();
        if (Display.SupportedRates().SequenceEqual(_dispRates) && Display.Target() == _dispTarget)
        {
            SyncExternal();
            return;
        }
        if (_dispCard != null && _buildDisp != null) _dispCard = RebuildCard(_dispCard, _buildDisp);
        if (_scenVisCard != null && _buildScenVis != null && _builtRefreshRow != (Display.SupportedRates().Count > 1))
            _scenVisCard = RebuildCard(_scenVisCard, _buildScenVis);
    }
    // Sync overlay toggles from settings (they can change via the Scenarios brick / tray / hotkey);
    // no re-layout here, which would reset the scroll position mid-edit.
    public override void LiveRefresh() { SyncTravelRow(); SyncExternal(); _overlayPanel?.SyncFromSettings(); SyncCrosshairCards(); SyncGames(); SyncDiskAlert(); RefreshTiles(); }

    // ---- Disk write alert (Settings → Automation) ----
    // The card of the alert that Status → Disks feeds: a note of what it does, its switch, the
    // two limits, the two channels, and the list of programs and folders it leaves alone. The
    // list can change from outside this page (the alert's card, a row's menu on Status → Disks),
    // so the chips and the "needs tracking" line follow the settings on every refresh.
    private ChipList? _daChips;
    private Label? _daNeedTrack;
    private CardSection? _daCard;              // flash target for "Disk write alert: settings" on Status → Disks

    /// <summary>A row menu on Status → Disks: open Automation, bring the alert's card into view and flash it.</summary>
    public void FocusDiskAlert()
    {
        SelectSub(SubNotif, save: true);
        if (_daCard is not { IsDisposed: false } card) return;
        ScrollControlIntoView(card);
        card.Flash(FlashPink, 30);
    }

    // "+ Add" on the list of exceptions. Nobody should have to guess what to type: the programs seen
    // writing in the last thirty days are offered by name, largest first; the last line asks for a
    // name or a folder path by hand (a program that has not written yet, a folder).
    private void AddDiskAlertSkip(ChipList chips)
    {
        void Add(string? name)
        {
            name = name?.Trim().Trim('"');
            if (string.IsNullOrEmpty(name) || D.Settings.DiskAlertSkip.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
            D.Settings.DiskAlertSkip.Add(name);
            DiskAlertSaved();
            chips.SetItems(D.Settings.DiskAlertSkip);
            Layout2();
        }
        void Ask() => Add(InputDialog.Ask(FindForm(), Lang.T("da_skip"), Lang.T("da_add_label"), "", t => t.Length == 0 ? "" : null, "//DISK-WRITE"));

        var seen = DiskWrites.Programs(DiskWrites.RangeMonth, 40).Programs
            .Select(p => p.Program)
            .Where(p => p != "System" && !DiskWrites.AlertSkipped(D.Settings.DiskAlertSkip, p, folder: false))
            .Take(15).ToList();
        if (seen.Count == 0) { Ask(); return; }
        var menu = new ContextMenuStrip();
        var head = new ToolStripLabel(Lang.T("da_add_seen")) { Font = Dpi.Font("Segoe UI", 9) };
        ThemedMenu.Tone(head, MenuTone.Muted);
        menu.Items.Add(head);
        foreach (string p in seen)
        {
            var it = new ToolStripMenuItem(p);
            it.Click += (_, _) => Add(p);
            menu.Items.Add(it);
        }
        menu.Items.Add(new ToolStripSeparator());
        var other = new ToolStripMenuItem(Lang.T("da_add_type"));
        other.Click += (_, _) => Ask();
        menu.Items.Add(other);
        ThemedMenu.ShowNear(menu, chips, chips.AddBounds, rightEdge: false);   // closes and disposes the menu too
    }

    // the alert's switch, a limit or the list changed: saved and handed to the engine, without the heavy "settings changed" pass (hotkeys, tray menu)
    private void DiskAlertSaved()
    {
        D.SaveSettings();
        if (D.DiskAlertChanged is { } changed) changed(); else D.SettingsChanged();
    }
    private static readonly int[] DaHourGb = { 0, 1, 2, 5, 10, 20, 50, 100 };
    private static readonly int[] DaDayGb = { 0, 10, 20, 50, 100, 200, 500 };
    private static readonly int[] DaDiskGb = { 0, 30, 50, 100, 200, 500, 1000 };

    private CardSection BuildDiskAlert()
    {
        var da = new CardSection(Lang.T("da_enable"), "");   // MDL2 HardDrive, the glyph of Status → Disks
        da.AddRow(null, new NoteBox(Lang.T("da_box_title"),
            new[] { Lang.T("da_box_counts"), Lang.T("da_box_warns"), Lang.T("da_box_disk"), Lang.T("da_box_only") }) { Name = "wp-wide" });
        // programs are known only while files are tracked: say so where the alert is switched on
        _daNeedTrack = new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 9f), Tag = "warn", Text = "⚠  " + string.Format(Lang.T("da_need_track"), Lang.T("menu_status"), Lang.T("st_sub_disks"), Lang.T("dw_track")), Visible = !D.Settings.DiskTrackFiles };
        da.AddRow(null, _daNeedTrack);
        da.AddRow(Lang.T("da_enable"), Toggle(D.Settings.DiskAlertEnabled, v => { D.Settings.DiskAlertEnabled = v; DiskAlertSaved(); RefreshTiles(); }));
        string Gb(int v) => v == 0 ? Lang.T("gen_off") : v + " GB";
        int Nearest(int[] vals, int v) => Array.IndexOf(vals, vals.OrderBy(x => Math.Abs(x - v)).First());
        var hour = Combo(DaHourGb.Select(Gb).ToArray(), Nearest(DaHourGb, D.Settings.DiskAlertHourGb));
        hour.SelectedIndexChanged += (_, _) => { D.Settings.DiskAlertHourGb = DaHourGb[Math.Max(0, hour.SelectedIndex)]; DiskAlertSaved(); };
        da.AddRow(Lang.T("da_hour"), hour);
        var day = Combo(DaDayGb.Select(Gb).ToArray(), Nearest(DaDayGb, D.Settings.DiskAlertDayGb));
        day.SelectedIndexChanged += (_, _) => { D.Settings.DiskAlertDayGb = DaDayGb[Math.Max(0, day.SelectedIndex)]; DiskAlertSaved(); };
        da.AddRow(Lang.T("da_day"), day);
        // a disk's whole day, whoever wrote: the one limit here that needs no file tracking
        var whole = Combo(DaDiskGb.Select(Gb).ToArray(), Nearest(DaDiskGb, D.Settings.DiskAlertDiskGb));
        whole.SelectedIndexChanged += (_, _) => { D.Settings.DiskAlertDiskGb = DaDiskGb[Math.Max(0, whole.SelectedIndex)]; DiskAlertSaved(); };
        da.AddRow(Lang.T("da_disk"), whole);
        da.AddRow(Lang.T("alert_osd"), Toggle(D.Settings.DiskAlertOsd, v => { D.Settings.DiskAlertOsd = v; D.SaveSettings(); }));
        da.AddRow(Lang.T("alert_card"), Toggle(D.Settings.DiskAlertCard, v => { D.Settings.DiskAlertCard = v; D.SaveSettings(); }));
        da.AddRow(null, new SepLine());
        da.AddRow(null, new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 10.5f), Text = Lang.T("da_skip") });
        var chips = new ChipList("+ " + Lang.T("da_add"), D.Settings.DiskAlertSkip) { Name = "wp-wide", AccessibleName = Lang.T("da_skip") };
        chips.RemoveClicked += entry =>
        {
            D.Settings.DiskAlertSkip.RemoveAll(s => s.Equals(entry, StringComparison.OrdinalIgnoreCase));
            DiskAlertSaved();
            chips.SetItems(D.Settings.DiskAlertSkip);
            Layout2();
        };
        chips.AddClicked += () => AddDiskAlertSkip(chips);
        da.AddRow(null, chips);
        _daChips = chips;
        return da;
    }

    // "Weekly disk summary": the card that comes once a week, its switch and a look at it now.
    private ToggleSwitch? _dwkOn;
    private CardSection BuildDiskWeek()
    {
        var dw = new CardSection(Lang.T("dwk_set"), "\uE9F9");   // MDL2 ReportDocument
        dw.AddRow(null, new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 9f), Tag = "muted", Text = Lang.T("dwk_desc") });
        _dwkOn = Toggle(D.Settings.DiskWeekCard, v =>
        {
            D.Settings.DiskWeekCard = v;
            // switched on today: the first card is for the week that is running, not for one that ended before it
            if (v) D.Settings.DiskWeekShown = DiskWrites.DayKey(DiskWrites.LastWeek());
            D.SaveSettings();
        });
        dw.AddRow(Lang.T("dwk_enable"), _dwkOn);
        var show = new Button { Text = Lang.T("dwk_show"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        Ui.StyleGhost(show);
        show.Click += (_, _) => D.ShowDiskWeek?.Invoke();
        dw.AddRow("", show);
        return dw;
    }

    private void SyncDiskAlert()
    {
        bool moved = false;
        if (_dwkOn is { IsDisposed: false } week && week.Checked != D.Settings.DiskWeekCard) week.Checked = D.Settings.DiskWeekCard;   // switched off on the card itself
        if (_daChips is { IsDisposed: false } chips && !chips.Items.SequenceEqual(D.Settings.DiskAlertSkip))
        {
            int before = chips.Height;
            chips.SetItems(D.Settings.DiskAlertSkip);
            moved |= chips.Height != before;
        }
        if (_daNeedTrack is { IsDisposed: false } note && note.Visible == D.Settings.DiskTrackFiles)
        {
            note.Visible = !D.Settings.DiskTrackFiles;
            moved = true;
        }
        if (moved) Layout2();
    }

    // The Start page is a dashboard: every tile carries a live third line with the group's
    // current values, so all of it must be re-read whenever the page shows or state changes.
    private void RefreshTiles()
    {
        if (_tiles.Count < 6) return;
        var s = D.Settings;
        int li = Math.Max(0, Array.IndexOf(Lang.Codes, s.Language));
        _tiles[0].SetState(Lang.T(Theme.Dark ? "set_theme_dark" : "set_theme_light") + " · " + Lang.Names[li], null);

        string p = AppSettings.ChargeManaged(s.ChargeLimit) ? string.Format(Lang.T("st2_limit_on"), s.ChargeLimit) : Lang.T("st2_limit_off");
        // Windows power (the card on this tab): the mode that is lit there, read live, and
        // turbo only when it is off - the state worth noticing from the dashboard
        string? winMode = s.PowerModeSync ? "Auto"
            : PowerPlan.TryGetUserPowerMode(out var mAc, out var mDc) && mAc == mDc && PowerPlan.ModeGroup(mAc) is >= 0 and <= 2 and var mg
                ? Lang.T(mg == 0 ? "pw_seg_eff" : mg == 1 ? "pw_seg_bal" : "pw_seg_perf")
                : null;
        if (winMode != null) p += " · Windows: " + winMode;
        uint bAc = 1, bDc = 1;
        bool turboOff = PowerPlan.TryGetActiveScheme(out var scheme) && PowerPlan.TryReadBoost(scheme, out bAc, out bDc) && (bAc == 0 || bDc == 0);
        if (turboOff)   // off on one source only = named, e.g. "Turbo off (Battery)"
            p += " · Turbo " + Lang.T("st_off") + (bAc == 0 && bDc == 0 ? "" : " (" + Lang.T(bAc == 0 ? "pw_ac" : "pw_dc") + ")");
        if (s.AutoSwitchEnabled &&
            Enum.TryParse<ProfileId>(s.ProfileOnAC, out var pa) && Enum.TryParse<ProfileId>(s.ProfileOnBattery, out var pb))
            p += " · " + Profiles.Get(pa).Label + " / " + Profiles.Get(pb).Label;
        if (s.RefreshSwitchEnabled && s.RefreshOnAC > 0 && s.RefreshOnBattery > 0)
            p += " · " + string.Format(Lang.T("st2_hz"), s.RefreshOnAC, s.RefreshOnBattery);
        if (Display.Current() is > 0 and var curHz) p += " · " + curHz + " Hz";   // live panel rate
        _tiles[1].SetState(p, AppSettings.ChargeManaged(s.ChargeLimit) || s.RefreshSwitchEnabled || s.PowerModeSync || turboOff);

        // Automation: what runs on its own right now - active schedule rules, the two alerts -
        // and the OSD time; a part that is off is left out rather than spelled as "off"
        var auto = new List<string>();
        int rules = s.ScheduleEnabled ? s.Schedules.Count(r => r.Enabled) : 0;
        if (rules > 0) auto.Add(string.Format(Lang.T("st2_sched"), rules));
        if (s.TempAlertEnabled) auto.Add($"{s.TempAlertDegrees} °C / {s.TempAlertSeconds} s");
        if (s.SsdAlertEnabled) auto.Add($"SSD {s.SsdAlertDegrees} °C");
        if (s.DiskAlertEnabled) auto.Add(Lang.T("da_enable"));
        if (auto.Count == 0) auto.Add(Lang.T("gen_off"));
        auto.Add($"OSD {s.OsdSeconds} s");
        _tiles[2].SetState(string.Join(" · ", auto), rules > 0 || s.TempAlertEnabled || s.SsdAlertEnabled || s.DiskAlertEnabled);

        int mc = Enum.GetValues<OverlayMetric>().Count(m => s.HasMetric(m));
        _tiles[3].SetState("Overlay " + Lang.T(s.OverlayEnabled ? "st_on" : "st_off") + " · " + string.Format(Lang.T("st2_metrics"), mc),
            s.OverlayEnabled);

        int en = Acts.Count(a => !s.Hotkeys.TryGetValue(a.key, out var hd) || hd.Enabled);
        _tiles[4].SetState(s.HotkeysEnabled ? string.Format(Lang.T("st2_hotkeys"), en, Acts.Length) : Lang.T("gen_off"),
            s.HotkeysEnabled);

        string sys = string.Format(Lang.T("st2_system"),
            Lang.T(s.Autostart ? "st_on" : "st_off"), Lang.T(s.UpdateCheckEnabled ? "st_on" : "st_off"));
        var homeFw = D.Firmware();
        if (s.ExperimentalWriteAllowedFor(Devices.Detect(homeFw)?.MatchedPrefix(homeFw)))
            sys += " · " + Lang.T("st2_exp");   // worth surfacing: it gates EC writes on this machine
        _tiles[5].SetState(sys, s.Autostart);
        if (_tiles.Count > 6) _tiles[6].SetState(GpuTileState(), null);

        foreach (var t in _tiles) t.SyncToggle();
        _homeHeader?.Invalidate();
        if (_whatsNew != null) { _whatsNew.ForeColor = Theme.Accent; _whatsNew.BackColor = Theme.Surface; }
    }

    // The page must always show the LIVE state: the language can change from the tray menu and
    // the theme from the header moon button while this page exists (built controls keep their
    // build-time values otherwise). Language drift = full rebuild (every label changes anyway);
    // theme drift = re-point the segment (Selected does not raise SelectedChanged, so no loop).
    private ToggleSwitch? _odToggle;   // the OverDrive switch on the Display card, null = not offered here
    private SegControl? _fnSeg;         // which side the Fn key is on, null = the card is not here or names no side
    private void SyncExternal()
    {
        if (_uiLang != Lang.CurrentCode)
        {
            Ui.BatchRedraw(this, () => { BuildForm(); Layout2(); });
            return;
        }
        if (!ReferenceEquals(_builtOrder, Profiles.Shown)) SyncProfileOrder();
        if (_themeSeg is { } ts) ts.Selected = Theme.Dark ? 1 : 0;
        if (_refreshNow is { IsDisposed: false })
            _refreshNow.Text = Display.Current() > 0 ? Display.Current() + " Hz" : "-";
        _syncRefreshMan?.Invoke();
        // the side the controller holds, also after a swap it did not take
        if (_cur == SubSystem && _fnSeg is { IsDisposed: false } fns && D.FnLeft() is >= 0 and var left) fns.Selected = left == 1 ? 0 : 1;
        // OverDrive can change outside this page (MSI Center has the same switch)
        if (_cur != SubPower) return;
        int od = D.OverDriveState();
        if ((od != -1) != (_odToggle != null))   // the row has to appear or go: the first reads failed, or the screen changed
        {
            if (_dispCard != null && _buildDisp != null) _dispCard = RebuildCard(_dispCard, _buildDisp);
            return;
        }
        if (_odToggle is not { IsDisposed: false } odt) return;
        if (odt.Enabled != (od >= 0)) odt.Enabled = od >= 0;   // a state that cannot be read keeps the row, greyed out
        if (od >= 0 && odt.Checked != (od == 1)) odt.Checked = od == 1;
    }

    // (discussion #101) A new profile order touches four colour rows and a handful of lists.
    // Those are re-filled in place: a full BuildForm of this page recreates every control on
    // it, which takes seconds and leaves the page blank meanwhile.
    private void SyncProfileOrder()
    {
        _builtOrder = Profiles.Shown;
        _orderSyncing = true;
        try { foreach (var (_, sync) in _orderSync) sync(); }
        finally { _orderSyncing = false; }
        Layout2();
    }

    private static void Refill(ThemedComboBox c, string[] items, int sel)
    {
        c.BeginUpdate();
        c.Items.Clear();
        c.Items.AddRange(items);
        c.SelectedIndex = Math.Clamp(sel, 0, items.Length - 1);
        c.EndUpdate();
    }

    public override void ApplyTheme()
    {
        base.ApplyTheme();
        _title.ForeColor = Theme.Text;
        _title.BackColor = Theme.Surface;
        if (_themeSeg is { } ts) ts.Selected = Theme.Dark ? 1 : 0;   // follow the header toggle
        foreach (var c in AllCards()) c.ApplyTheme();
        _styleGpuSwitch?.Invoke();   // its amber button is not a card colour
        _subTabs?.Invalidate();
        foreach (var t in _tiles) t.Invalidate();
        _overlayPanel?.ApplyThemeColors();
        _gamingSeg?.Invalidate();
        _gamesPanel?.Invalidate();
        foreach (var t in _gamingTiles) t.Invalidate();
        Invalidate();
    }

    // No custom OnPaint: the title is a child Label and everything else is a child control, so the page
    // scrolls natively (smooth, no title/blit mismatch). The base clears to Theme.Surface.

    // Wrapped so the scroll extent is recomputed after the pass and the re-entrant Resize it used
    // to fight with is dropped - see ThemedPage.LayoutAndSyncScroll. SelectSub already did the
    // PerformLayout part by hand; now every entry point gets it, resize included.
    private void Layout2() => LayoutAndSyncScroll(Layout2Pass);

    private void Layout2Pass()
    {
        if (_subTabs == null) return;
        // Manual layout inside an AutoScroll panel: WinForms physically shifts children by the scroll
        // delta, so child Location must be expressed in *content* coordinates offset by AutoScrollPosition
        // (which is <= 0). Positioning at absolute content coords while the page is scrolled desynced the
        // scrollbar from the children — resizing the window width (which changes the overlay panel height,
        // as its checkboxes rewrap) then scrolling back up left a large empty gap. See docs/RENDERING.md.
        int ox = AutoScrollPosition.X, oy = AutoScrollPosition.Y;
        _title.Text = Lang.T("menu_settings");
        _title.ForeColor = Theme.Text;
        _title.BackColor = Theme.Surface;
        _title.Location = new Point(Pad + ox, TitleTop + oy);
        int colW = Math.Max(320, (ClientSize.Width - Pad * 2 - Gutter) / 2);
        int fullW = colW * 2 + Gutter;
        int top = TitleTop + _title.Height + 14;   // content coords throughout; offset applied at Location

        // The strip does not fit at the minimum window size in any language - let it collapse to
        // icons (the active one keeps its label, the hovered one expands in place) instead of
        // pushing a horizontal scrollbar onto the whole page.
        _subTabs.FitTo(ClientSize.Width - Pad * 2);
        _subTabs.Location = new Point(Pad + ox, top + oy);
        top += _subTabs.Height + 28;   // breathing room between the strip and the content

        if (_cur == SubHome)
        {
            // Start: status header, then one tile per group (3 per row, 2 on a narrow window),
            // then the "What's new" link
            float k = Dpi.Of(this) / 96f;
            int gap = (int)(14 * k), th = (int)(110 * k);
            if (_homeHeader != null)
            {
                _homeHeader.SetBounds(Pad + ox, top + oy, fullW, (int)(44 * k));
                top += _homeHeader.Height + gap;
            }
            int cols = fullW < (int)(760 * k) ? 2 : 3;
            int tw = (fullW - gap * (cols - 1)) / cols;
            for (int i = 0; i < _tiles.Count; i++)
                _tiles[i].SetBounds(Pad + i % cols * (tw + gap) + ox, top + i / cols * (th + gap) + oy, tw, th);
            int rows = (_tiles.Count + cols - 1) / cols;
            int bottom = top + rows * (th + gap);
            if (_whatsNew != null) _whatsNew.Location = new Point(Pad + ox, bottom + oy);
            AutoScrollMinSize = new Size(0, bottom + (_whatsNew?.Height ?? 0) + 16);
            return;
        }

        if (_cur == SubGaming && _gamingSeg != null)
        {
            // the overlay | crosshair switch heads the group; the overlay view is the one
            // full-width panel, the crosshair view the usual two columns of cards below
            _gamingSeg.FitTo(fullW);
            _gamingSeg.Location = new Point(Pad + ox, top + oy);
            top += _gamingSeg.Height + 18;
            if (GamingSub == GamingStart)
            {
                float k = Dpi.Of(this) / 96f;
                int gap = (int)(14 * k), th = (int)(110 * k);
                int tw = (fullW - gap) / 2;
                for (int i = 0; i < _gamingTiles.Count; i++)
                    _gamingTiles[i].SetBounds(Pad + i % 2 * (tw + gap) + ox, top + i / 2 * (th + gap) + oy, tw, th);
                int rows = (_gamingTiles.Count + 1) / 2;
                AutoScrollMinSize = new Size(0, top + rows * (th + gap) + 16);
                return;
            }
            if (GamingSub == GamingOverlay && _overlayPanel != null)
            {
                _overlayPanel.Relayout(fullW);
                _overlayPanel.Location = new Point(Pad + ox, top + oy);
                AutoScrollMinSize = new Size(0, top + _overlayPanel.Height + 20);
                return;
            }
            if (GamingSub == GamingGames && _gamesPanel != null)
            {
                _gamesPanel.Relayout(fullW);
                _gamesPanel.Location = new Point(Pad + ox, top + oy);
                AutoScrollMinSize = new Size(0, top + _gamesPanel.Height + 20);
                return;
            }
        }

        int yL = top, yR = top;
        foreach (var c in _gLeft[_cur]) { c.Relayout(colW); c.Location = new Point(Pad + ox, yL + oy); yL += c.Height + 16; }
        foreach (var c in _gRight[_cur]) { c.Relayout(colW); c.Location = new Point(Pad + colW + Gutter + ox, yR + oy); yR += c.Height + 16; }
        // Setting AutoScrollMinSize after positioning lets WinForms clamp AutoScrollPosition to the new
        // content extent and shift the children by that same delta, keeping everything consistent.
        // Width 0 = the horizontal extent comes from the children. Pinning it to Pad*2 + fullW made
        // it exactly the client width, so the 17 px the vertical scrollbar takes was always enough
        // to trip the horizontal one (the page had zero horizontal slack).
        AutoScrollMinSize = new Size(0, Math.Max(yL, yR) + 20);
    }

    // ---------------- build ----------------
    private void BuildForm()
    {
        // The replaced cards are released, not just taken off the page - and only after the
        // handler that asked for the rebuild (often a control on one of them) has returned.
        var oldCards = AllCards().ToList();
        foreach (var c in oldCards) Controls.Remove(c);
        if (oldCards.Count > 0)
        {
            if (IsHandleCreated) BeginInvoke(() => { foreach (var c in oldCards) c.Dispose(); });
            else foreach (var c in oldCards) c.Dispose();
        }
        if (_overlayPanel != null) { Controls.Remove(_overlayPanel); _overlayPanel.Dispose(); _overlayPanel = null; }
        if (_gamesPanel != null) { Controls.Remove(_gamesPanel); _gamesPanel.Dispose(); _gamesPanel = null; }
        if (_gamingSeg != null) { Controls.Remove(_gamingSeg); _gamingSeg.Dispose(); _gamingSeg = null; }
        foreach (var t in _gamingTiles) { Controls.Remove(t); t.Dispose(); }
        _gamingTiles.Clear();
        if (_subTabs != null) { Controls.Remove(_subTabs); _subTabs.Dispose(); _subTabs = null; }
        foreach (var t in _tiles) { Controls.Remove(t); t.Dispose(); }
        _tiles.Clear();
        if (_homeHeader != null) { Controls.Remove(_homeHeader); _homeHeader.Dispose(); _homeHeader = null; }
        if (_whatsNew != null) { Controls.Remove(_whatsNew); _whatsNew.Dispose(); _whatsNew = null; }
        for (int gi = 0; gi < GroupCount; gi++)
        {
            (_gLeft[gi] ??= new()).Clear();
            (_gRight[gi] ??= new()).Clear();
        }
        _boxes.Clear(); _swatches.Clear(); _orderSync.Clear();
        _uiLang = Lang.CurrentCode;   // the form now reflects this language (see SyncExternal)
        _builtOrder = Profiles.Shown; // ...and this profile order
        _builtDeviceSig = DeviceSig();

        // ---- left column ----
        var look = new CardSection(Lang.T("set_grp_look"), "");
        var theme = new SegControl(new[] { Lang.T("set_theme_light"), Lang.T("set_theme_dark") }, Theme.Dark ? 1 : 0) { Size = new Size(220, 34) };   // dpi-ok: SegControl's MinimumSize grows it to its labels
        theme.SelectedChanged += i => { Theme.Set(i == 1); D.Settings.DarkMode = Theme.Dark; D.SaveSettings(); };
        _themeSeg = theme;
        look.AddRow(Lang.T("set_theme"), theme);
        var lang = Combo(Lang.Names, Math.Max(0, Array.IndexOf(Lang.Codes, D.Settings.Language)));
        lang.SelectedIndexChanged += (_, _) =>
        {
            D.Settings.Language = Lang.Codes[Math.Max(0, lang.SelectedIndex)];
            Lang.Set(D.Settings.Language); D.SaveSettings(); D.SettingsChanged();
            // batch the full rebuild into one repaint - it used to blank the page for a second
            Ui.BatchRedraw(this, () => { BuildForm(); Layout2(); });
        };
        look.AddRow(Lang.T("set_language"), lang);
        var swatchRows = new Dictionary<ProfileId, Control>();
        foreach (var id in Profiles.Shown) { swatchRows[id] = BuildSwatches(id); look.AddRow(Profiles.Get(id).Label, swatchRows[id]); }
        _orderSync.Add((look, () => look.OrderRows(Profiles.Shown.Select(id => swatchRows[id]).ToList())));
        var resetColors = new Button { Text = Lang.T("set_colors_reset"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        Ui.StyleGhost(resetColors);
        resetColors.Click += (_, _) =>
        {
            foreach (var pid in Profiles.Order) D.Settings.Colors.Remove(Profiles.Get(pid).Key);
            D.SaveSettings(); D.SettingsChanged();
            foreach (var lst in _swatches.Values) foreach (var p in lst) p.Invalidate();
        };
        look.AddRow("", resetColors);
        _gLeft[SubGeneral].Add(look);

        var start = new CardSection(Lang.T("set_grp_start"), "");
        start.AddRow(Lang.T("set_autostart"), Toggle(D.Settings.Autostart, v => { D.Settings.Autostart = v; try { Autostart.Set(v); } catch { } D.SaveSettings(); }));
        // ghostdeck:// links (roadmap #89): the registration lives in the user's registry hive
        start.AddRow(Lang.T("set_protocol"), Toggle(D.Settings.ProtocolLinks, v =>
        {
            D.Settings.ProtocolLinks = v; D.SaveSettings();
            if (v) Protocol.Register(); else Protocol.Unregister();
        }));
        start.AddRow(null, new Label
        {
            Text = Lang.T("set_protocol_note"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        });
        // Per-model consent: the row exists only when the detected machine is experimental,
        // and the consent is keyed to the matched firmware prefix (see DeviceProfile.MatchedPrefix).
        {
            string fw = D.Firmware();
            var det = Devices.Detect(fw);
            string? expFw = det is { Tier: Tier.Experimental } ? det.MatchedPrefix(fw) : null;
            if (expFw != null)
                start.AddRow(string.Format(Lang.T("experimental_enable_fw"), expFw),
                    Toggle(D.Settings.ExperimentalWriteAllowedFor(expFw), v =>
                    {
                        if (v) { if (!D.Settings.ExperimentalWriteAllowedFor(expFw)) D.Settings.ExperimentalWriteFw.Add(expFw); }
                        else D.Settings.ExperimentalWriteFw.RemoveAll(x => string.Equals(x, expFw, StringComparison.OrdinalIgnoreCase));
                        D.SaveSettings(); D.SettingsChanged();
                    }));
        }
        _gLeft[SubSystem].Add(start);

        // one array for the items and for the lookups - the lists stay consistent with themselves;
        // a new profile order swaps the array first, then every list re-fills from it (see SyncProfileOrder)
        var order = Profiles.Shown;
        string[] ProfileNames() => order.Select(id => Profiles.Get(id).Label).ToArray();
        _orderSync.Add((null, () => order = Profiles.Shown));

        // ---- Power group: battery card + display card ----
        // The battery card is rebuilt on its own (RebuildCard) when the Custom slider or the
        // travel rows come or go - nothing else on the page depends on them.
        CardSection BuildPower()
        {
            var power = new CardSection(Lang.T("set_grp_power"), "");
            // The three presets are the values MSI Center exposes and the only ones verified on real
            // hardware, so they stay one click away; "Custom" opens a slider for any threshold the
            // register accepts (20-100). The custom value is remembered, so switching 80 % <-> 73 %
            // is a click, not another aim with the mouse.
            bool chargeCustom = AppSettings.ChargeManaged(D.Settings.ChargeLimit) && !AppSettings.ChargeVerified(D.Settings.ChargeLimit);
            int chargeIdx = chargeCustom ? 4 : Math.Max(0, Array.IndexOf(ChargeVals, D.Settings.ChargeLimit));
            var charge = new SegControl(new[] { Lang.T("gen_off_short"), "60%", "80%", "100%", Lang.T("charge_custom") }, chargeIdx) { Size = new Size(360, 34) };   // dpi-ok: SegControl's MinimumSize grows it to its labels
            charge.SelectedChanged += i =>
            {
                bool wasTravel = D.Settings.TravelUntil != DateTime.MinValue;
                bool wasCustom = chargeCustom;
                D.SetChargeLimit(i == 4 ? D.Settings.ChargeCustom : ChargeVals[i]);
                // a manual limit cancels a pending travel revert - flip the travel row back too;
                // entering or leaving Custom adds/removes the slider row, so rebuild the card for that too
                if ((wasTravel && D.Settings.TravelUntil == DateTime.MinValue) || wasCustom != (i == 4))
                    _powerCard = RebuildCard(power, BuildPower);
            };
            power.AddRow(Lang.T("set_charge"), charge);
            if (chargeCustom)
            {
                var slider = new Slider(AppSettings.ChargeMin, AppSettings.ChargeMax, D.Settings.ChargeLimit, 5, "%") { Width = 300 };
                slider.ValueChanged += v => { D.Settings.ChargeCustom = v; D.SetChargeLimit(v); };
                power.AddRow(Lang.T("charge_custom_row"), slider);
                // Tag "warn" is the card convention: ApplyTheme paints it amber and Relayout rewraps it
                // to the card width. A hand-set ForeColor is overwritten on the next theme pass, and a
                // fixed MaximumSize keeps the text in a narrow column - both were wrong here.
                var warn = new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 9f), Tag = "warn", Text = "\u26A0  " + Lang.T("charge_custom_warn") };
                power.AddRow(null, warn);
            }

            // Travel mode: one-shot "charge to 100% until a date", then the previous limit comes
            // back on its own. State lives in TravelUntil, so the picker only chooses the length.
            bool travelOn = D.Settings.TravelUntil != DateTime.MinValue;
            _builtTravelOn = travelOn;                    // snapshot for SyncTravelRow
            _builtCharge = D.Settings.ChargeLimit;
            var travelBtn = new Button { Text = Lang.T(travelOn ? "travel_stop" : "travel_start"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
            Ui.StyleGhost(travelBtn);
            // the help dot rides in a flow panel with the button, so it shows in both states
            Control WithTravelHelp(Control main)
            {
                var flow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
                main.Margin = new Padding(0);
                flow.Controls.Add(main);
                // the dot sits on the button's middle, whatever height the scale gives the button
                var dot = new HelpDot { TextProvider = () => Lang.T("travel_help") };
                dot.Margin = new Padding((int)Math.Ceiling(8 * Dpi.Of(this) / 96f), Math.Max(0, (main.GetPreferredSize(Size.Empty).Height - dot.Height) / 2), 0, 0);
                flow.Controls.Add(dot);
                return flow;
            }
            if (!travelOn)
            {
                int[] travelDays = { 3, 7, 14, 30 };
                var travelSel = Combo(travelDays.Select(x => string.Format(Lang.T("travel_days_fmt"), x)).ToArray(), 1);
                travelBtn.Click += (_, _) =>
                {
                    D.SetTravelDays(travelDays[Math.Max(0, travelSel.SelectedIndex)]);
                    _powerCard = RebuildCard(power, BuildPower);
                };
                power.AddRow(Lang.T("set_travel"), travelSel);
                power.AddRow("", WithTravelHelp(travelBtn));
            }
            else
            {
                var travelNote = new Label
                {
                    Text = string.Format(Lang.T("travel_note"), D.Settings.TravelUntil.ToShortDateString()),
                    AutoSize = true, MaximumSize = new Size(360, 0),
                    Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
                };
                travelBtn.Click += (_, _) =>
                {
                    D.SetTravelDays(0);
                    _powerCard = RebuildCard(power, BuildPower);
                };
                power.AddRow(Lang.T("set_travel"), WithTravelHelp(travelBtn));
                power.AddRow(null, travelNote);
            }
            power.AddRow(Lang.T("set_autoswitch"), Toggle(D.Settings.AutoSwitchEnabled, v => D.SetAutoSwitch(v)));
            var ac = Combo(ProfileNames(), ProfileIndex(order, D.Settings.ProfileOnAC));
            ac.SelectedIndexChanged += (_, _) => { if (_orderSyncing) return; D.Settings.ProfileOnAC = Profiles.Get(order[ac.SelectedIndex]).Key; D.SaveSettings(); };
            power.AddRow(Lang.T("on_ac"), ac);
            var bat = Combo(ProfileNames(), ProfileIndex(order, D.Settings.ProfileOnBattery));
            bat.SelectedIndexChanged += (_, _) => { if (_orderSyncing) return; D.Settings.ProfileOnBattery = Profiles.Get(order[bat.SelectedIndex]).Key; D.SaveSettings(); };
            power.AddRow(Lang.T("on_battery"), bat);

            // Some ECs wake from sleep/hibernation in Super Battery on their own — opt-in restore of
            // the chosen profile after resume and at startup (skipped while auto-switch manages profiles).
            power.AddRow(Lang.T("set_restore_profile"), Toggle(D.Settings.RestoreProfileOnResume,
                v => { D.Settings.RestoreProfileOnResume = v; D.SaveSettings(); }));
            // (#178) startup profile: "last used" (default) or a fixed pick that wins at app start;
            // the after-wake restore keeps bringing back the profile active before sleep
            string[] StartupNames() => new[] { Lang.T("set_startup_last") }.Concat(ProfileNames()).ToArray();
            int StartupIndex()
            {
                for (int i = 0; i < order.Length; i++)
                    if (Profiles.Get(order[i]).Key == D.Settings.StartupProfile) return i + 1;
                return 0;
            }
            var st = Combo(StartupNames(), StartupIndex());
            st.SelectedIndexChanged += (_, _) =>
            {
                if (_orderSyncing) return;
                D.Settings.StartupProfile = st.SelectedIndex <= 0 ? "" : Profiles.Get(order[st.SelectedIndex - 1]).Key;
                D.SaveSettings();
            };
            power.AddRow(Lang.T("set_startup_profile"), st);
            _orderSync.Add((power, () =>
            {
                Refill(ac, ProfileNames(), ProfileIndex(order, D.Settings.ProfileOnAC));
                Refill(bat, ProfileNames(), ProfileIndex(order, D.Settings.ProfileOnBattery));
                Refill(st, StartupNames(), StartupIndex());
            }));
            // (#49) restore the last active fan curve too - the EC loses it on every cold boot
            power.AddRow(Lang.T("set_restore_curve"), Toggle(D.Settings.RestoreCurveOnResume,
                v => { D.Settings.RestoreCurveOnResume = v; D.SaveSettings(); }));

            // (#51) Fan Boost auto-off: the one control users forget to switch back. Presets cover the
            // "quick blast" (30 s) and the "cool down after a session" (up to 15 min) cases; Custom…
            // asks for any value up to 2 h. Stored in seconds (AppSettings.FanBoostSeconds, 0 = never).
            int[] fbVals = { 0, 30, 60, 120, 180, 300, 600, 900 };
            string FbLabel(int sec) => sec == 0 ? Lang.T("fb_never")
                : sec < 60 ? string.Format(Lang.T("fb_secs"), sec)
                : string.Format(Lang.T("fb_mins"), sec / 60);
            var fbItems = fbVals.Select(FbLabel).Append(Lang.T("fb_custom")).ToArray();
            // a custom value keeps its own label in the list so the current setting is always visible
            (string[] Items, int Index) FbList()
            {
                int cur = D.Settings.FanBoostSeconds, idx = Array.IndexOf(fbVals, cur);
                return idx >= 0 ? (fbItems, idx)
                    : (fbVals.Select(FbLabel).Append(FbLabel(cur)).Append(Lang.T("fb_custom")).ToArray(), fbVals.Length);
            }
            var fb = Combo(FbList().Items, FbList().Index);
            fb.SelectedIndexChanged += (_, _) =>
            {
                if (fb.SelectedIndex == fb.Items.Count - 1)   // Custom…
                {
                    // a value outside 1-120 minutes marks the field and keeps the card open
                    string? txt = InputDialog.Ask(FindForm(), Lang.T("cooler_boost"), Lang.T("fb_custom_ask"),
                        (Math.Max(60, D.Settings.FanBoostSeconds) / 60).ToString(),
                        validate: t => int.TryParse(t, out int m) && m is >= 1 and <= 120 ? null : "", tag: "//FAN-BOOST");
                    if (int.TryParse(txt, out int mins) && mins is >= 1 and <= 120)
                    {
                        D.Settings.FanBoostSeconds = mins * 60;
                        D.SaveSettings();
                    }
                    Refill(fb, FbList().Items, FbList().Index);   // the new value's own label, or back to the current one
                    return;
                }
                if (fb.SelectedIndex < fbVals.Length) { D.Settings.FanBoostSeconds = fbVals[fb.SelectedIndex]; D.SaveSettings(); }
            };
            power.AddRow(Lang.T("set_fb_timer"), fb);

            // (roadmap #37) ...or once the laptop has cooled: the hotter of CPU and GPU below the
            // picked temperature. Works beside the timer, which stays the upper limit.
            int[] coolVals = { 0, 55, 60, 65, 70, 75, 80 };
            var cool = Combo(coolVals.Select(v => v == 0 ? Lang.T("fb_never") : string.Format(Lang.T("fb_cool_below"), v)).ToArray(),
                Math.Max(0, Array.IndexOf(coolVals, D.Settings.FanBoostUntilTemp)));
            cool.SelectedIndexChanged += (_, _) =>
            {
                if (cool.SelectedIndex < 0 || cool.SelectedIndex >= coolVals.Length) return;
                D.Settings.FanBoostUntilTemp = coolVals[cool.SelectedIndex];
                D.SaveSettings();
            };
            // the "?" after the label says what "cooled" means: both chips are watched, not the CPU alone
            power.AddRow(Lang.T("set_fb_cool"), cool, new HelpDot { TextProvider = () => Lang.T("fb_cool_help") });
            return power;
        }
        _buildPower = BuildPower;
        _gRight[SubPower].Add(_powerCard = BuildPower());   // top of the right column: the Windows power card is as tall as the other cards together and takes the left one

        // (discussion #141; roadmap #109 + #36) Windows power: the CPU turbo-boost switch of
        // the active plan and the Windows power mode. The whole body is ONE owner-drawn,
        // double-buffered control (UI/Controls/WinPowerBody.cs): the earlier composition out
        // of ~35 nested AutoSize containers made this tab draw itself element by element.
        // Everything is user-mode powrprof API (PowerPlan.cs) - no EC involved, so the card
        // works on unsupported firmware too.
        var wp = new CardSection(Lang.T("pw_grp"), "\uE7E8");   // MDL2 PowerButton
        var wpBody = new WinPowerBody(D) { Name = "wp-wide" };
        wpBody.ContentHeightChanged += () => { if (wp.Parent != null) Layout2(); };
        wp.AddRow(null, wpBody);
        _syncPowerCard = wpBody.Sync;
        PowerPlan.EnsureEffectiveWatch();
        wpBody.Sync();
        _gLeft[SubPower].Add(wp);

        // (roadmap #75) Automation pause: the scene schedule and the battery rules do nothing until
        // the chosen moment, then come back on their own. Same one-shot shape as travel mode: a
        // length to pick and a button, or - while it runs - the end time and "Resume now".
        CardSection BuildPause()
        {
            var ap = new CardSection(Lang.T("ap_grp"), "");   // MDL2 Pause
            // the amber note says what the pause does: what stops, what keeps working, what happens at its end
            ap.AddRow(null, new NoteBox(Lang.T("ap_box_title"),
                new[] { Lang.T("ap_box_paused"), Lang.T("ap_box_keeps"), Lang.T("ap_box_after") }) { Name = "wp-wide" });
            var until = D.Settings.AutomationPausedUntil;
            bool paused = until > DateTime.Now;
            _builtPaused = paused;
            var btn = new Button { Text = Lang.T(paused ? "ap_resume" : "ap_start"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
            Ui.StyleGhost(btn);
            if (!paused)
            {
                // tomorrow morning = 8:00 on the next day; "Custom…" asks for a number of days
                var tomorrow = DateTime.Today.AddDays(1).AddHours(8);
                var opts = new List<(string Text, Func<DateTime> Until)>
                {
                    (string.Format(Lang.T("ap_hours"), 2), () => DateTime.Now.AddHours(2)),
                    (string.Format(Lang.T("ap_tomorrow"), tomorrow.ToShortTimeString()), () => DateTime.Today.AddDays(1).AddHours(8)),
                };
                foreach (int d in new[] { 3, 7, 14, 30 })
                {
                    int days = d;
                    opts.Add((string.Format(Lang.T("travel_days_fmt"), days), () => DateTime.Now.AddDays(days)));
                }
                var sel = Combo(opts.Select(o => o.Text).Append(Lang.T("fb_custom")).ToArray(), 1);
                btn.Click += (_, _) =>
                {
                    DateTime to;
                    if (sel.SelectedIndex >= opts.Count)   // Custom…
                    {
                        string? txt = InputDialog.Ask(FindForm(), Lang.T("ap_grp"), Lang.T("ap_custom_ask"), "7",
                            validate: t => int.TryParse(t, out int n) && n is >= 1 and <= 365 ? null : "", tag: "//AUTOMATION");
                        if (!int.TryParse(txt, out int daysIn) || daysIn is < 1 or > 365) return;
                        to = DateTime.Now.AddDays(daysIn);
                    }
                    else to = opts[Math.Max(0, sel.SelectedIndex)].Until();
                    D.PauseAutomation?.Invoke(to);
                    if (_pauseCard != null) _pauseCard = RebuildCard(_pauseCard, BuildPause);
                };
                ap.AddRow(Lang.T("ap_for"), sel);
                ap.AddRow("", btn);
            }
            else
            {
                ap.AddRow(null, new Label
                {
                    Text = string.Format(Lang.T("ap_note"), until.ToShortDateString() + " " + until.ToShortTimeString()),
                    AutoSize = true, MaximumSize = new Size((int)Math.Ceiling(520 * Dpi.Of(this) / 96f), 0),   // wraps only when the line is really long, at any scale
                    Font = Dpi.Font("Segoe UI", 9.5f, FontStyle.Bold),
                });
                btn.Click += (_, _) =>
                {
                    D.PauseAutomation?.Invoke(DateTime.MinValue);
                    if (_pauseCard != null) _pauseCard = RebuildCard(_pauseCard, BuildPause);
                };
                ap.AddRow("", btn);
            }
            return ap;
        }
        _buildPause = BuildPause;
        _pauseCard = BuildPause();   // placed under the alerts, below

        // Scene schedule: different settings for work hours, nights and weekends. Rules are
        // edited in a small dialog; the card alone is rebuilt after a change.
        CardSection schCard = null!;
        CardSection BuildSchedule()
        {
            var sch = new CardSection(Lang.T("sch_grp"), "");   // MDL2 Calendar
            var schInfo = new Label
            {
                Text = Lang.T("sch_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            sch.AddRow(null, schInfo);
            sch.AddRow(Lang.T("sch_enable"), Toggle(D.Settings.ScheduleEnabled,
                v => { D.Settings.ScheduleEnabled = v; D.SaveSettings(); }));
            string[] dayAbbr;
            try { dayAbbr = System.Globalization.CultureInfo.GetCultureInfo(Lang.CurrentCode).DateTimeFormat.AbbreviatedDayNames; }
            catch { dayAbbr = System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedDayNames; }
            void RebuildAfterRules() { D.SaveSettings(); schCard = RebuildCard(schCard, BuildSchedule); }
            for (int ri = 0; ri < D.Settings.Schedules.Count; ri++)
            {
                var r = D.Settings.Schedules[ri];
                int idx = ri;
                var scName = D.Settings.Scenes.FirstOrDefault(s => s.Id.Equals(r.SceneId, StringComparison.OrdinalIgnoreCase))?.Name ?? "?";
                // common day sets get a name; anything else lists the abbreviations
                string days = r.Days switch
                {
                    0x7F => Lang.T("sch_daily"),
                    0x1F => Lang.T("sch_weekdays"),
                    0x60 => Lang.T("sch_weekend"),
                    _ => string.Join(" ", Enumerable.Range(0, 7).Where(i => (r.Days >> i & 1) != 0).Select(i => dayAbbr[(i + 1) % 7])),
                };
                var tg = new ToggleSwitch { Checked = r.Enabled };
                tg.Toggled += v => { r.Enabled = v; D.SaveSettings(); };
                // plain labels nested in a panel are NOT themed by CardSection - color explicitly;
                // wide enough for the whole summary (user request: no truncation)
                var lblFont = Dpi.Font("Segoe UI", 9f);
                string summary = $"{scName} · {days} · {r.Start}-{r.End}";
                // #172: 330 x 24 px up to about 150 % scaling, then as large as the text
                var lblSize = TextRenderer.MeasureText(summary, lblFont);
                var lbl = new Label
                {
                    Text = summary, AutoEllipsis = true,
                    AutoSize = false, Size = new Size(Math.Max(330, lblSize.Width + 6), Math.Max(24, lblSize.Height)), Font = lblFont,
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = Theme.Text, BackColor = Theme.Card,
                };
                // flat glyph hotspots like the scene cards (no boxed buttons), just this size
                Button Mk(string glyph, Color? fixedColor = null)
                {
                    var gf = Dpi.Font("Segoe UI", 10f);
                    var gs = TextRenderer.MeasureText(glyph, gf);
                    var b = new Button
                    {
                        Text = glyph, Size = new Size(Math.Max(30, gs.Width + 10), Math.Max(28, gs.Height)), Font = gf,
                        FlatStyle = FlatStyle.Flat, BackColor = Theme.Card,
                        ForeColor = fixedColor ?? Theme.Muted, TabStop = false, Cursor = Cursors.Hand,
                    };
                    b.FlatAppearance.BorderSize = 0;
                    b.FlatAppearance.MouseOverBackColor = Theme.Card;
                    b.FlatAppearance.MouseDownBackColor = Theme.Card;
                    b.MouseEnter += (_, _) => { if (b.Enabled) b.ForeColor = fixedColor ?? Theme.Accent; };
                    b.MouseLeave += (_, _) => b.ForeColor = fixedColor ?? Theme.Muted;
                    return b;
                }
                var up = Mk("↑"); var down = Mk("↓"); var edit = Mk("✎"); var del = Mk("✕", Theme.Red);
                up.Enabled = idx > 0;
                down.Enabled = idx < D.Settings.Schedules.Count - 1;
                void Move(int dir)
                {
                    int j = idx + dir;
                    if (j < 0 || j >= D.Settings.Schedules.Count) return;
                    D.Settings.Schedules.RemoveAt(idx);
                    D.Settings.Schedules.Insert(j, r);
                    RebuildAfterRules();
                }
                up.Click += (_, _) => Move(-1);     // list order = priority on overlapping windows
                down.Click += (_, _) => Move(1);
                edit.Click += (_, _) =>
                {
                    var copy = r.Clone();
                    using var dlg = new ScheduleRuleForm(D, copy);
                    if (dlg.ShowOver(FindForm()) != DialogResult.OK) return;
                    r.SceneId = copy.SceneId; r.Days = copy.Days; r.Start = copy.Start; r.End = copy.End;
                    RebuildAfterRules();
                };
                del.Click += (_, _) => { D.Settings.Schedules.Remove(r); RebuildAfterRules(); };
                var row = new Panel
                {
                    Width = tg.Width + 8 + lbl.Width + 8 + new[] { up, down, edit, del }.Sum(b => b.Width + 4) - 4,
                    Height = Math.Max(32, Math.Max(lbl.Height, up.Height) + 4), BackColor = Theme.Card,
                };
                tg.Location = new Point(0, (row.Height - tg.Height) / 2);
                lbl.Location = new Point(tg.Width + 8, (row.Height - lbl.Height) / 2);
                int bx = tg.Width + 8 + lbl.Width + 8;
                foreach (var b in new[] { up, down, edit, del })
                {
                    b.Location = new Point(bx, (row.Height - b.Height) / 2);
                    bx += b.Width + 4;
                    row.Controls.Add(b);
                }
                row.Controls.Add(tg); row.Controls.Add(lbl);
                sch.AddRow(null, row);
            }
            if (D.Settings.Scenes.Count == 0)
            {
                var need = new Label
                {
                    Text = Lang.T("sch_need_scene"), AutoSize = true, MaximumSize = new Size(360, 0),
                    Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
                };
                sch.AddRow(null, need);
            }
            else
            {
                var add = new Button { Text = "+  " + Lang.T("sch_add"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
                Ui.StyleGhost(add);
                add.Click += (_, _) =>
                {
                    var nr = new ScheduleRule();
                    using var dlg = new ScheduleRuleForm(D, nr);
                    if (dlg.ShowOver(FindForm()) != DialogResult.OK) return;
                    D.Settings.Schedules.Add(nr);
                    RebuildAfterRules();
                };
                sch.AddRow(null, add);
            }
            return sch;
        }
        _gRight[SubNotif].Add(schCard = BuildSchedule());   // owner decision (2026-10-04): the schedule lives on the Automation sub-tab (SubNotif, the former Notifications), next to the alerts

        // Display refresh-rate auto-switch (discussion #18): pure Windows API, works on every
        // model. Pickers list only the modes the panel reports at its current resolution.
        // A display-mode switch rebuilds this card alone (OnDisplayChanged).
        CardSection BuildDisp()
        {
            var disp = new CardSection(Lang.T("set_grp_display"), "");
            var rates = Display.SupportedRates();
            _syncRefreshMan = null;   // re-pointed below when the panel offers a choice
            // live current panel rate first, so the switch rows below have a reference point
            _refreshNow = new Label { Text = Display.Current() > 0 ? Display.Current() + " Hz" : "-", AutoSize = true, Font = Dpi.Font("Segoe UI", 10.5f, FontStyle.Bold) };
            disp.AddRow(Lang.T("set_refresh_now"), _refreshNow);
            // which display the controls act on: the built-in panel when one is active, the
            // primary display otherwise (#69); EDID name appended when the panel reports one
            var target = Display.Target();
            _dispRates = rates; _dispTarget = target;   // snapshot compared in OnDisplayChanged
            var targetInfo = new Label
            {
                Text = target.Internal
                    ? Lang.T("ref_panel_internal") + (target.Name is null ? "" : " · " + target.Name)
                    : Lang.T("ref_panel_primary"),
                AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            disp.AddRow(null, targetInfo);
            // manual rate switch, same control as the Scenarios brick: a segmented button group
            // when the panel reports a handful of modes, a combo when there are many
            var manRates = Display.SupportedRates();
            if (manRates.Count > 1)
            {
                void ApplyMan(int hz)
                {
                    int before = Display.Current();
                    if (before != hz && Display.SetRefresh(hz))
                    {
                        ChangeLog.Add(ChangeSource.Display, $"{before} Hz → {hz} Hz");
                        if (_refreshNow is { IsDisposed: false }) _refreshNow.Text = hz + " Hz";
                    }
                }
                int manCur = Math.Max(0, manRates.IndexOf(Display.Current()));
                if (manRates.Count <= 4)
                {
                    var seg = new SegControl(manRates.Select(r => r + " Hz").ToArray(), manCur) { Size = new Size(Math.Min(280, 74 * manRates.Count), 34) };
                    seg.SelectedChanged += i => ApplyMan(manRates[i]);
                    _syncRefreshMan = () => { int i = manRates.IndexOf(Display.Current()); if (i >= 0) seg.Selected = i; };
                    disp.AddRow(Lang.T("set_refresh_set"), seg);
                }
                else
                {
                    var man = Combo(manRates.Select(r => r + " Hz").ToArray(), manCur);
                    man.SelectedIndexChanged += (_, _) => ApplyMan(manRates[Math.Max(0, man.SelectedIndex)]);
                    _syncRefreshMan = () => { int i = manRates.IndexOf(Display.Current()); if (i >= 0 && man.SelectedIndex != i) man.SelectedIndex = i; };
                    disp.AddRow(Lang.T("set_refresh_set"), man);
                }
            }
            disp.AddRow(Lang.T("set_refresh_toggle"), Toggle(D.Settings.RefreshSwitchEnabled, v => { D.Settings.RefreshSwitchEnabled = v; D.SaveSettings(); D.SettingsChanged(); }));
            string[] rateItems = new[] { Lang.T("ref_keep") }.Concat(rates.Select(r => r + " Hz")).ToArray();
            int RateIdx(int hz) { int i = rates.IndexOf(hz); return i < 0 ? 0 : i + 1; }
            var rAc = Combo(rateItems, RateIdx(D.Settings.RefreshOnAC));
            rAc.SelectedIndexChanged += (_, _) => { D.Settings.RefreshOnAC = rAc.SelectedIndex <= 0 ? 0 : rates[rAc.SelectedIndex - 1]; D.SaveSettings(); D.SettingsChanged(); };
            disp.AddRow(Lang.T("set_refresh_ac"), rAc);
            var rBat = Combo(rateItems, RateIdx(D.Settings.RefreshOnBattery));
            rBat.SelectedIndexChanged += (_, _) => { D.Settings.RefreshOnBattery = rBat.SelectedIndex <= 0 ? 0 : rates[rBat.SelectedIndex - 1]; D.SaveSettings(); D.SettingsChanged(); };
            disp.AddRow(Lang.T("set_refresh_batt"), rBat);
            if (rates.Count == 0) rAc.Enabled = rBat.Enabled = false;   // enumeration failed - leave visible but inert
            // HDR (advanced color) - same switch as Windows Settings → Display; only on capable
            // panels (or with MSIPS_FORCE_HDR=1 for UI testing). Scenes/CLI share the state.
            if (Hdr.Supported())
                disp.AddRow("HDR", Toggle(Hdr.Enabled(), v =>
                {
                    try { if (Hdr.Set(v)) ChangeLog.Add(ChangeSource.Panel, "HDR: " + Lang.T(v ? "st_on" : "st_off")); } catch { }
                }));
            // OverDrive of the built-in screen, only where the laptop and the panel have it; what it
            // does and what may be noticed is behind the "?"
            _odToggle = null;
            if (D.OverDriveState() is not -1 and var od)
            {
                disp.AddRow(Lang.T("od_title"), _odToggle = Toggle(od == 1, v => D.SetOverDrive(v)),
                    new HelpDot { TextProvider = () => Lang.T("od_help") });
                _odToggle.Enabled = od >= 0;
            }
            return disp;
        }
        _buildDisp = BuildDisp;
        _gRight[SubPower].Add(_dispCard = BuildDisp());

        // (#14) Battery health - read-only wear data from the root\wmi battery classes.
        var bh = BatteryHealth.Read();
        var batt = new CardSection(Lang.T("set_grp_batt"), "");
        Label BhVal(string txt) => new() { Text = txt, AutoSize = true, Font = Dpi.Font("Segoe UI", 10.5f, FontStyle.Bold) };
        batt.AddRow(Lang.T("bh_design"), BhVal(bh.DesignMWh > 0 ? $"{bh.DesignMWh / 1000f:0.0} Wh" : "-"));
        batt.AddRow(Lang.T("bh_full"), BhVal(bh.FullMWh > 0 ? $"{bh.FullMWh / 1000f:0.0} Wh" : "-"));
        batt.AddRow(Lang.T("bh_wear"), BhVal(bh.WearPct >= 0 ? $"{bh.WearPct} %" : "-"));
        batt.AddRow(Lang.T("bh_cycles"), BhVal(bh.Cycles > 0 ? bh.Cycles.ToString() : "-"));
        _gRight[SubPower].Add(batt);

        // Battery-level rules: e.g. below 30 % -> Super Battery, above 80 % -> Balanced.
        // Direction-aware and edge-triggered (see TrayContext.CheckBatteryRules).
        var brc = new CardSection(Lang.T("bat_rules_grp"), "");   // MDL2 LightningBolt
        var brInfo = new Label
        {
            Text = Lang.T("bat_rules_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        };
        brc.AddRow(null, brInfo);
        // master switch for the whole feature - some people simply don't want it running
        brc.AddRow(Lang.T("bat_enable"), Toggle(D.Settings.BattRulesEnabled,
            v => { D.Settings.BattRulesEnabled = v; D.SaveSettings(); }));
        string[] ActionVals() => order.Select(id => "P:" + Profiles.Get(id).Key)
            .Concat(D.Settings.Scenes.Select(s => "S:" + s.Id)).ToArray();
        string[] ActionNames() => order.Select(id => Profiles.Get(id).Label)
            .Concat(D.Settings.Scenes.Select(s => "▶ " + s.Name)).ToArray();
        var actionVals = ActionVals();
        var actionNames = ActionNames();
        var actCombos = new List<(ThemedComboBox Combo, bool Low)>();
        var pctVals = Enumerable.Range(1, 19).Select(i => i * 5).ToArray();   // 5..95
        Panel BattRow(bool low)
        {
            var tg = Toggle(low ? D.Settings.BattLowEnabled : D.Settings.BattHighEnabled, v =>
            {
                if (low) D.Settings.BattLowEnabled = v; else D.Settings.BattHighEnabled = v;
                D.SaveSettings();
            });
            var pct = new ThemedComboBox { Width = 84, Font = PageFont };
            pct.Items.AddRange(pctVals.Select(v => (object)(v + " %")).ToArray());
            pct.Width = Math.Max(84, pct.PreferredFieldWidth);   // #172: "35 %" was cut to "3..." at 200 %
            pct.SelectedIndex = Math.Max(0, Array.IndexOf(pctVals, low ? D.Settings.BattLowPct : D.Settings.BattHighPct));
            pct.SelectedIndexChanged += (_, _) =>
            {
                int v = pctVals[Math.Max(0, pct.SelectedIndex)];
                if (low) D.Settings.BattLowPct = v; else D.Settings.BattHighPct = v;
                D.SaveSettings();
            };
            var act = new ThemedComboBox { Width = 168, Font = PageFont };
            act.Items.AddRange(actionNames.Cast<object>().ToArray());
            act.Width = Math.Max(168, act.PreferredFieldWidth);
            act.SelectedIndex = Math.Max(0, Array.IndexOf(actionVals, low ? D.Settings.BattLowAction : D.Settings.BattHighAction));
            act.SelectedIndexChanged += (_, _) =>
            {
                if (_orderSyncing) return;
                string v = actionVals[Math.Max(0, act.SelectedIndex)];
                if (low) D.Settings.BattLowAction = v; else D.Settings.BattHighAction = v;
                D.SaveSettings();
            };
            actCombos.Add((act, low));
            var row = new Panel { Width = tg.Width + 8 + pct.Width + 8 + act.Width, Height = Math.Max(30, Math.Max(tg.Height, act.Height)) };
            tg.Location = new Point(0, (row.Height - tg.Height) / 2);
            pct.Location = new Point(tg.Width + 8, (row.Height - pct.Height) / 2);
            act.Location = new Point(tg.Width + 8 + pct.Width + 8, (row.Height - act.Height) / 2);
            row.Controls.Add(tg); row.Controls.Add(pct); row.Controls.Add(act);
            return row;
        }
        brc.AddRow(Lang.T("bat_below"), BattRow(true));
        brc.AddRow(Lang.T("bat_above"), BattRow(false));
        _orderSync.Add((brc, () =>   // runs after the page's own entry, which has already swapped `order`
        {
            actionVals = ActionVals();
            actionNames = ActionNames();
            foreach (var (combo, low) in actCombos)
                Refill(combo, actionNames, Math.Max(0, Array.IndexOf(actionVals, low ? D.Settings.BattLowAction : D.Settings.BattHighAction)));
        }));
        _gRight[SubPower].Add(brc);

        // Thermal notifications: an OSD toast and/or a GhostDeck card (each its own switch, both on)
        // when CPU/GPU stays above the threshold for the chosen time. Off by default — the user opts in.
        var alerts = new CardSection(Lang.T("set_grp_alerts"), "");
        bool alertsQuiet = false;   // the reset button sets the lists itself; their handlers stay out of it
        var taOn = Toggle(D.Settings.TempAlertEnabled, v => { D.Settings.TempAlertEnabled = v; D.SaveSettings(); });
        alerts.AddRow(Lang.T("ta_enable"), taOn);
        // 70/75 exist mainly so the alert can be tried out without heating the laptop up first.
        int[] degVals = { 70, 75, 80, 85, 90, 95, 100 };
        var deg = Combo(degVals.Select(x => x + " °C").ToArray(), Math.Max(0, Array.IndexOf(degVals, D.Settings.TempAlertDegrees)));
        deg.SelectedIndexChanged += (_, _) => { if (alertsQuiet) return; D.Settings.TempAlertDegrees = degVals[Math.Max(0, deg.SelectedIndex)]; D.SaveSettings(); };
        alerts.AddRow(Lang.T("ta_threshold"), deg);
        int[] secVals = { 5, 10, 20, 30, 60 };
        var secsCombo = Combo(secVals.Select(x => x + " s").ToArray(), Math.Max(0, Array.IndexOf(secVals, D.Settings.TempAlertSeconds)));
        secsCombo.SelectedIndexChanged += (_, _) => { if (alertsQuiet) return; D.Settings.TempAlertSeconds = secVals[Math.Max(0, secsCombo.SelectedIndex)]; D.SaveSettings(); };
        alerts.AddRow(Lang.T("ta_time"), secsCombo);
        alerts.AddRow(Lang.T("alert_osd"), Toggle(D.Settings.TempAlertOsd, v => { D.Settings.TempAlertOsd = v; D.SaveSettings(); }));
        alerts.AddRow(Lang.T("alert_card"), Toggle(D.Settings.TempAlertCard, v => { D.Settings.TempAlertCard = v; D.SaveSettings(); }));
        // SSD alert: same opt-in pattern, but the data comes from Windows storage APIs
        // (Perf.Disks), not the EC. Dwell is fixed (30 s) - disk heat moves slowly.
        alerts.AddRow(null, new SepLine());
        var ssdOn = Toggle(D.Settings.SsdAlertEnabled, v => { D.Settings.SsdAlertEnabled = v; D.SaveSettings(); });
        alerts.AddRow(Lang.T("ssd_enable"), ssdOn);
        int[] ssdVals = { 55, 60, 65, 70, 75, 80 };
        var ssdDeg = Combo(ssdVals.Select(x => x + " °C").ToArray(), Math.Max(0, Array.IndexOf(ssdVals, D.Settings.SsdAlertDegrees)));
        ssdDeg.SelectedIndexChanged += (_, _) => { if (alertsQuiet) return; D.Settings.SsdAlertDegrees = ssdVals[Math.Max(0, ssdDeg.SelectedIndex)]; D.SaveSettings(); };
        alerts.AddRow(Lang.T("ssd_threshold"), ssdDeg);
        alerts.AddRow(Lang.T("alert_osd"), Toggle(D.Settings.SsdAlertOsd, v => { D.Settings.SsdAlertOsd = v; D.SaveSettings(); }));
        alerts.AddRow(Lang.T("alert_card"), Toggle(D.Settings.SsdAlertCard, v => { D.Settings.SsdAlertCard = v; D.SaveSettings(); }));
        // Someone else moving the charge threshold (MSI Center and its installer do) is not a hardware
        // alarm, it is "your setting no longer applies" - opt-OUT, because silence there means the
        // app shows a limit that is not in the EC any more.
        alerts.AddRow(null, new SepLine());
        var chgOn = Toggle(D.Settings.ChargeExternalNotify, v => { D.Settings.ChargeExternalNotify = v; D.SaveSettings(); });
        alerts.AddRow(Lang.T("charge_ext_enable"), chgOn);
        // How long OSD toasts stay fully visible; the temperature alert enforces a 5 s minimum.
        alerts.AddRow(null, new SepLine());
        int[] osdVals = Enumerable.Range(1, 15).ToArray();
        var osdCombo = Combo(osdVals.Select(x => x + " s").ToArray(), Math.Max(0, Array.IndexOf(osdVals, D.Settings.OsdSeconds)));
        osdCombo.SelectedIndexChanged += (_, _) => { if (alertsQuiet) return; D.Settings.OsdSeconds = osdVals[Math.Max(0, osdCombo.SelectedIndex)]; D.SaveSettings(); D.SettingsChanged(); };
        alerts.AddRow(Lang.T("set_osd_secs"), osdCombo);
        // One button back to stock: with three alert groups in one card (and more to come),
        // undoing an experiment by hand means remembering six values.
        var alertsReset = new Button { Text = Lang.T("set_defaults"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        Ui.StyleGhost(alertsReset);
        alertsReset.Click += (_, _) =>
        {
            var d = new AppSettings();
            D.Settings.TempAlertEnabled = d.TempAlertEnabled;
            D.Settings.TempAlertDegrees = d.TempAlertDegrees;
            D.Settings.TempAlertSeconds = d.TempAlertSeconds;
            D.Settings.TempAlertOsd = d.TempAlertOsd;
            D.Settings.TempAlertCard = d.TempAlertCard;
            D.Settings.SsdAlertEnabled = d.SsdAlertEnabled;
            D.Settings.SsdAlertDegrees = d.SsdAlertDegrees;
            D.Settings.SsdAlertOsd = d.SsdAlertOsd;
            D.Settings.SsdAlertCard = d.SsdAlertCard;
            D.Settings.ChargeExternalNotify = d.ChargeExternalNotify;
            D.Settings.OsdSeconds = d.OsdSeconds;
            D.SaveSettings(); D.SettingsChanged();
            // the seven controls of this card follow in place (Checked's setter raises no event)
            alertsQuiet = true;
            try
            {
                taOn.Checked = d.TempAlertEnabled;
                ssdOn.Checked = d.SsdAlertEnabled;
                chgOn.Checked = d.ChargeExternalNotify;
                deg.SelectedIndex = Math.Max(0, Array.IndexOf(degVals, d.TempAlertDegrees));
                secsCombo.SelectedIndex = Math.Max(0, Array.IndexOf(secVals, d.TempAlertSeconds));
                ssdDeg.SelectedIndex = Math.Max(0, Array.IndexOf(ssdVals, d.SsdAlertDegrees));
                osdCombo.SelectedIndex = Math.Max(0, Array.IndexOf(osdVals, d.OsdSeconds));
            }
            finally { alertsQuiet = false; }
            RefreshTiles();
        };
        alerts.AddRow("", alertsReset);
        // two columns of about the same height: the alerts and the pause on the left; the schedule
        // (added above) and the two cards about the disks on the right
        _gLeft[SubNotif].Add(alerts);
        _gLeft[SubNotif].Add(_pauseCard);
        _gRight[SubNotif].Add(_daCard = BuildDiskAlert());
        _gRight[SubNotif].Add(BuildDiskWeek());
        // (the game-session report options live in the Gaming-overlay panel, next to the feature)

        var upd = new CardSection(Lang.T("set_grp_updates"), "");
        upd.AddRow(Lang.T("set_check_updates"), Toggle(D.Settings.UpdateCheckEnabled, v => { D.Settings.UpdateCheckEnabled = v; D.SaveSettings(); }));
        // Signed model database (ModelDb): which data is in effect, plus a manual fetch. The
        // check runs on its own cadence (every start, on the Models tab, and this button), so
        // the button itself reports the result of the last press: "Checking…", then the result for
        // a few seconds, then "Check now" again. (A note row under it changed the card's height
        // and ran into the card below.)
        ModelDbBlock? dbBlock = null;
        void DbVersionText()
        {
            // the same counts as the Models tab header (ModelsStats: every entry, Tier.Tested)
            var all = Devices.All;
            string sub = string.Format(Lang.T("set_modeldb_sub"), Devices.EffectiveDataVersion,
                                       all.Count, all.Count(x => x.Tier == Tier.Tested))
                       + (Devices.UsingOverride ? "  ·  " + Lang.T("modeldb_downloaded") : "");
            if (ModelDb.PendingVersion() is { } pend)
                sub += "  ·  " + string.Format(Lang.T("modeldb_pending"), pend);
            dbBlock?.SetText(Lang.T("set_modeldb"), sub);
        }
        _syncDbVersion = () => { DbVersionText(); Layout2(); };   // a newer database went live (OnDeviceDbChanged)
        var dbCheck = new Button { Text = Lang.T("modeldb_check"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(dbCheck);
        dbCheck.Click += (_, _) =>
        {
            if (dbBlock == null || dbBlock.Busy) return;   // one check at a time
            dbBlock.ShowBusy(Lang.T("modeldb_checking"));
            D.CheckModelDbNow(code =>
            {
                if (IsDisposed || dbBlock == null || dbBlock.IsDisposed) return;
                void Show()
                {
                    DbVersionText();
                    // short words on the button; the longer explanation, where there is one, as its tooltip
                    if (code == -2) dbBlock.ShowResult(Lang.T("modeldb_got"), Lang.T("modeldb_deferred"));
                    else if (code == -1) dbBlock.ShowResult(Lang.T("modeldb_failed_short"), Lang.T("modeldb_failed"));
                    else if (code > 0) dbBlock.ShowResult(Lang.T("modeldb_updated_short"), string.Format(Lang.T("modeldb_applied"), code));
                    else dbBlock.ShowResult(Lang.T("modeldb_current"));
                }
                if (InvokeRequired) BeginInvoke(Show); else Show();
            });
        };
        dbBlock = new ModelDbBlock(dbCheck, Lang.T("modeldb_check"), new[]
        {
            Lang.T("modeldb_checking"), Lang.T("modeldb_current"), Lang.T("modeldb_failed_short"), Lang.T("modeldb_got"),
            Lang.T("modeldb_updated_short"),
        });
        upd.AddRow(null, dbBlock);
        DbVersionText();
        _gLeft[SubSystem].Add(upd);

        // (1.44) anonymous weekly statistics: the switch and the report exactly as it would go out
        var stats = new CardSection(Lang.T("set_grp_stats"), "");
        stats.AddRow(null, new Label
        {
            Text = Lang.T("set_stats_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        });
        stats.AddRow(Lang.T("set_stats_share"), Toggle(D.Settings.StatsEnabled, v =>
        {
            // The switch is a consent to the current text (the card next to it says what is sent).
            if (v) Stats.Consent(D.Settings); else { D.Settings.StatsEnabled = false; D.Settings.StatsAsked = true; }
            D.SaveSettings();
            Stats.RaiseSummaryChanged();   // the Dashboard's Statistics view and catalogue follow the switch at once
            if (v) D.StatsChanged?.Invoke();
        }));
        var statsShow = new Button { Text = Lang.T("set_stats_show"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(statsShow);
        void ShowReport()
        {
            System.Text.Json.Nodes.JsonObject? report = null;
            string? error = null;
            try { report = Stats.BuildReport(D.Settings, D.Firmware(), D.AppVersion(), D.Current(), DateTime.Now); }
            catch (Exception ex) { error = ex.GetType().Name; }
            new StatsReportCard(report, error).Show();
        }
        statsShow.Click += (_, _) => ShowReport();
        // the consent card's explanation again, read-only (OK + sample report): what is and is not collected
        var statsInfo = new Button { Text = Lang.T("set_stats_info"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(statsInfo);
        statsInfo.ForeColor = Theme.Red;                    // the brand pink, outlined like the card buttons
        statsInfo.FlatAppearance.BorderColor = Theme.Red;
        statsInfo.Click += (_, _) => new StatsConsentCard(() => { }, ShowReport, infoOnly: true).Show();
        var statsRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), WrapContents = false };
        statsRow.Controls.Add(statsInfo); statsRow.Controls.Add(statsShow);
        stats.AddRow(null, statsRow);
        _gLeft[SubSystem].Add(stats);

        // Tray context-menu visibility toggles (discussion #9); all default on.
        var tray = new CardSection(Lang.T("set_grp_tray"), "");
        // (#23) Mouse actions on the tray icon itself: left / middle click and the scroll wheel.
        TrayAction[] actOrder =
        {
            TrayAction.None, TrayAction.CycleProfile, TrayAction.FanBoost, TrayAction.Overlay, TrayAction.Crosshair,
            TrayAction.ShowState, TrayAction.PanicReset, TrayAction.OpenDashboard, TrayAction.OpenScenarios, TrayAction.OpenStatus,
            TrayAction.OpenFanCurve, TrayAction.OpenSettings, TrayAction.OpenModels, TrayAction.OpenChangeLog,
        };   // the "Open:" entries follow the tab order, the Dashboard first since 1.44
        string ActName(TrayAction a) => a switch
        {
            TrayAction.None => Lang.T("act_none"),
            TrayAction.CycleProfile => Lang.T("cycle"),
            TrayAction.FanBoost => Lang.T("cooler_boost"),
            TrayAction.Overlay => Lang.T("overlay_title"),
            TrayAction.Crosshair => Lang.T("ch_title"),
            TrayAction.ShowState => Lang.T("act_show_state"),
            TrayAction.PanicReset => Lang.T("hk_panic"),
            TrayAction.OpenScenarios => string.Format(Lang.T("act_open"), Lang.T("tab_scenarios")),
            TrayAction.OpenStatus => string.Format(Lang.T("act_open"), Lang.T("menu_status")),
            TrayAction.OpenDashboard => string.Format(Lang.T("act_open"), Lang.T("tab_dashboard")),
            TrayAction.OpenFanCurve => string.Format(Lang.T("act_open"), Lang.T("fc_title")),
            TrayAction.OpenSettings => string.Format(Lang.T("act_open"), Lang.T("menu_settings")),
            TrayAction.OpenModels => string.Format(Lang.T("act_open"), Lang.T("tab_models")),
            TrayAction.OpenChangeLog => string.Format(Lang.T("act_open"), Lang.T("menu_log")),
            _ => "",
        };
        var actNames = actOrder.Select(ActName).ToArray();
        ThemedComboBox ActCombo(int cur, Action<int> set)
        {
            var c = Combo(actNames, Math.Max(0, Array.IndexOf(actOrder, (TrayAction)cur)));
            c.MaxDropDownItems = actNames.Length;   // all 14 actions at once; 8 rows hid "Open: Dashboard" behind a scroll
            c.SelectedIndexChanged += (_, _) => { set((int)actOrder[Math.Max(0, c.SelectedIndex)]); D.SaveSettings(); D.SettingsChanged(); };
            return c;
        }
        tray.AddRow(Lang.T("set_tray_left"), ActCombo(D.Settings.TrayClickLeft, v => D.Settings.TrayClickLeft = v));
        tray.AddRow(Lang.T("set_tray_mid"), ActCombo(D.Settings.TrayClickMiddle, v => D.Settings.TrayClickMiddle = v));
        var wheelModes = new[] { TrayWheelMode.None, TrayWheelMode.Profiles, TrayWheelMode.Scenes, TrayWheelMode.KbdLight };
        var wheelNames = new[] { Lang.T("act_none"), Lang.T("twa_profiles"), Lang.T("twa_scenes"), Lang.T("twa_kbd") };
        var wh = Combo(wheelNames, Math.Max(0, Array.IndexOf(wheelModes, (TrayWheelMode)D.Settings.TrayWheelMode)));
        wh.SelectedIndexChanged += (_, _) => { D.Settings.TrayWheelMode = (int)wheelModes[Math.Max(0, wh.SelectedIndex)]; D.SaveSettings(); D.SettingsChanged(); };
        tray.AddRow(Lang.T("set_tray_wheel"), wh);
        tray.AddRow(Lang.T("menu_status"), Toggle(D.Settings.TrayShowStatus, v => { D.Settings.TrayShowStatus = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("fc_title"), Toggle(D.Settings.TrayShowFanCurve, v => { D.Settings.TrayShowFanCurve = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("tab_models"), Toggle(D.Settings.TrayShowModels, v => { D.Settings.TrayShowModels = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("tray_report"), Toggle(D.Settings.TrayShowReport, v => { D.Settings.TrayShowReport = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("menu_log"), Toggle(D.Settings.TrayShowChangeLog, v => { D.Settings.TrayShowChangeLog = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("menu_feedback"), Toggle(D.Settings.TrayShowFeedback, v => { D.Settings.TrayShowFeedback = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("overlay_title"), Toggle(D.Settings.TrayShowOverlay, v => { D.Settings.TrayShowOverlay = v; D.SaveSettings(); D.SettingsChanged(); }));
        tray.AddRow(Lang.T("ch_title"), Toggle(D.Settings.TrayShowCrosshair, v => { D.Settings.TrayShowCrosshair = v; D.SaveSettings(); D.SettingsChanged(); }));
        _gRight[SubSystem].Add(tray);
        _gRight[SubSystem].Add(BuildTrueColorCard());   // MSI True Color, experimental (roadmap #119)

        // Interface: background grid on/off + which main tabs collapse to icon buttons on the
        // right of the strip (e.g. keep Models reachable but out of the tab row).
        var uiSec = new CardSection(Lang.T("set_grp_ui"), "");
        uiSec.AddRow(Lang.T("set_grid"), Toggle(D.Settings.ShowGrid, v =>
        {
            D.Settings.ShowGrid = v;
            D.SaveSettings(); D.SettingsChanged();
            Invalidate(true);
        }));
        foreach (var (id, nameKey) in new[]
        {
            ("Dashboard", "tab_dashboard"), ("Scenarios", "tab_scenarios"), ("Status", "menu_status"),
            ("FanCurve", "tab_fancurve"), ("Settings", "menu_settings"), ("Models", "tab_models"),
        })   // the tab order of the strip (the Dashboard first since 1.44)
        {
            string tid = id;
            uiSec.AddRow(string.Format(Lang.T("set_tab_as_icon"), Lang.T(nameKey)),
                Toggle(D.Settings.IconTabs.Contains(tid), v =>
                {
                    if (v) { if (!D.Settings.IconTabs.Contains(tid)) D.Settings.IconTabs.Add(tid); }
                    else D.Settings.IconTabs.Remove(tid);
                    D.SaveSettings(); D.SettingsChanged();
                }));
        }
        _gRight[SubGeneral].Add(uiSec);

        // Which quick-control bricks (and the Scenes section) the Scenarios tab shows - not
        // everyone wants the full wall of switches there.
        CardSection BuildScenVis()
        {
            var scenVis = new CardSection(Lang.T("set_grp_scen"), "");   // MDL2 Tiles glyph
            void VisRow(string key, string label)
            {
                scenVis.AddRow(label, Toggle(!D.Settings.ScenHidden.Contains(key), v =>
                {
                    if (v) D.Settings.ScenHidden.Remove(key);
                    else if (!D.Settings.ScenHidden.Contains(key)) D.Settings.ScenHidden.Add(key);
                    D.SaveSettings(); D.SettingsChanged();
                }));
            }
            // (discussion #101) the order of the four profiles: tiles, tray menu, lists, "next profile"
            var orderBtn = new Button { Text = Lang.T("scene_edit"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
            Ui.StyleGhost(orderBtn);
            orderBtn.Click += (_, _) =>
            {
                using var dlg = new ProfileOrderForm(D.Settings, D.ColorOf);
                if (dlg.ShowOver(FindForm()) != DialogResult.OK) return;
                D.SettingsChanged();   // the tray menu follows
                SyncProfileOrder();
            };
            scenVis.AddRow(Lang.T("po_title"), orderBtn);
            VisRow("fanboost", Lang.T("cooler_boost"));
            VisRow("overlay", Lang.T("overlay_title"));
            VisRow("crosshair", Lang.T("ch_title"));
            VisRow("charge", Lang.T("st_charge"));
            VisRow("autoswitch", Lang.T("scen_autoswitch"));
            _builtRefreshRow = Display.SupportedRates().Count > 1;   // snapshot for OnDisplayChanged
            if (_builtRefreshRow) VisRow("refresh", Lang.T("ref_title"));
            if (D.KbdLevel() >= 0) VisRow("kbd", Lang.T("kbd_title"));
            if (D.WebcamState() >= 0) VisRow("webcam", Lang.T("webcam_title"));
            VisRow("winlock", Lang.T("winlock_title"));
            if (D.TouchpadState() >= 0) VisRow("touchpad", Lang.T("tp_title"));
            if (D.MicState() >= 0) VisRow("mic", Lang.T("mic_title"));
            VisRow("panic", Lang.T("hk_panic"));
            VisRow("scenes", Lang.T("scene_title"));
            return scenVis;
        }
        _buildScenVis = BuildScenVis;
        // left column (user request; the right one is crowded); the gear on the Scenarios tab jumps here and flashes it
        _gLeft[SubGeneral].Add(_scenVisCard = BuildScenVis());

        // (discussion #9) Settings can land on the Start dashboard every time instead of
        // resuming the last sub-tab. Off by default = the behaviour people already know.
        var navCard = new CardSection(Lang.T("set_grp_nav"), "");
        var navInfo = new Label
        {
            Text = Lang.T("set_always_start_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        };
        navCard.AddRow(null, navInfo);
        navCard.AddRow(Lang.T("set_always_start"), Toggle(D.Settings.SettingsAlwaysStart,
            v => { D.Settings.SettingsAlwaysStart = v; D.SaveSettings(); }));
        // (1.44) Which tab the window opens on: Scenarios as always, or the Dashboard. Read
        // through MainForm.StartTabOf by the first show, the tray panel entry and a second launch.
        var startTab = new SegControl(new[] { Lang.T("tab_dashboard"), Lang.T("tab_scenarios") }, D.Settings.StartTab == 1 ? 0 : 1) { Size = new Size(220, 34) };   // dpi-ok: SegControl's MinimumSize grows it to its labels
        startTab.SelectedChanged += i => { D.Settings.StartTab = i == 0 ? 1 : 0; D.SaveSettings(); };
        navCard.AddRow(Lang.T("set_start_tab"), startTab);
        _gRight[SubGeneral].Add(navCard);

        // Settings backup: export = a copy of settings.json, import = adopt the preferences from
        // such a file. Machine-local state survives an import (see AppSettings.ImportFrom).
        var backup = new CardSection(Lang.T("set_grp_backup"), "");
        var expBtn = new Button { Text = Lang.T("set_export"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(expBtn);
        expBtn.Click += (_, _) => ExportSettings();
        var impBtn = new Button { Text = Lang.T("set_import"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(impBtn);
        impBtn.Click += (_, _) => ImportSettings();
        var bRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), WrapContents = false };
        bRow.Controls.Add(expBtn); bRow.Controls.Add(impBtn);
        backup.AddRow(null, bRow);
        // Copies kept in the app's own folder (taken at start, before an import, by hand, and of
        // a file that could not be read): pick one and put it back, or take one now.
        _bkList = new ThemedComboBox { Width = (int)(300 * Dpi.Of(this) / 96f), Font = PageFont };
        RefreshBackupList();
        backup.AddRow(Lang.T("bk_copies"), _bkList);
        var restoreBtn = new Button { Text = Lang.T("bk_restore"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(restoreBtn);
        restoreBtn.Click += (_, _) => RestoreBackup();
        var copyBtn = new Button { Text = Lang.T("bk_save_copy"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(copyBtn);
        copyBtn.Click += (_, _) =>
        {
            string? path = SettingsBackups.Take(SettingsBackups.Kind.Manual);
            RefreshBackupList();
            Card(Lang.T("set_grp_backup"), path != null ? Lang.T("bk_copy_saved") : string.Format(Lang.T("bk_err"), Lang.T("bk_none")));
        };
        var delBtn = new Button { Text = Lang.T("bk_delete"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(delBtn);
        delBtn.Click += (_, _) => DeleteBackup();
        var bRow2 = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), WrapContents = false };
        bRow2.Controls.Add(restoreBtn); bRow2.Controls.Add(copyBtn); bRow2.Controls.Add(delBtn);
        backup.AddRow(null, bRow2);
        // how many copies stay: the oldest go when a new one comes
        var keep = new ThemedComboBox { Width = (int)(84 * Dpi.Of(this) / 96f), Font = PageFont };
        foreach (int n in SettingsBackups.KeepChoices) keep.Items.Add(n.ToString());
        keep.SelectedIndex = Math.Max(0, Array.IndexOf(SettingsBackups.KeepChoices, D.Settings.BackupKeep));
        keep.SelectedIndexChanged += (_, _) =>
        {
            if (keep.SelectedIndex < 0) return;
            D.Settings.BackupKeep = SettingsBackups.KeepChoices[keep.SelectedIndex];
            SettingsBackups.Keep = D.Settings.BackupKeep;
            D.SaveSettings();
            SettingsBackups.Rotate();
            RefreshBackupList();
        };
        backup.AddRow(Lang.T("bk_keep"), keep);
        var keepInfo = new Label
        {
            Text = Lang.T("bk_keep_info"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        };
        backup.AddRow(null, keepInfo);
        _gLeft[SubSystem].Add(backup);   // left column (user request)

        // One-click diagnostics (#30 on the roadmap): everything a bug report needs, one zip.
        var diag = new CardSection(Lang.T("set_grp_diag"), "");
        var diagBtn = new Button { Text = Lang.T("diag_save"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(diagBtn);
        diagBtn.Click += (_, _) => SaveDiagnostics();
        // plain-sight description of exactly what gets collected (user request)
        var diagInfo = new Label
        {
            Text = Lang.T("diag_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        };
        diag.AddRow(null, diagInfo);
        diag.AddRow(null, diagBtn);
        _gRight[SubSystem].Add(diag);

        // GhostDeck's own description of the laptop's method interface (Core/OwnSchema.cs). The
        // card exists only where it has something to say: our classes are in Windows (so they
        // can be removed), or Windows has no description at all and adding ours is on offer.
        if (D.OwnSchema?.Invoke() is { Show: true } own)
        {
            var oc = new CardSection(Lang.T("own_title"), "\uE943");   // MDL2 Code
            string state = Lang.T(own.Present ? (own.InUse ? "own_state_inuse" : "own_state_spare")
                : own.Leftover ? "own_state_partial" : own.CanAdd ? "own_state_missing" : "own_state_none");
            var ocInfo = new Label
            {
                Text = state, AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            oc.AddRow(null, ocInfo);
            if (own.Present || own.Leftover || own.CanAdd)
            {
                // a part of ours that was left behind is removed first; "Add" comes back after it
                bool present = own.Present || own.Leftover;
                var ocBtn = new Button { Text = Lang.T(present ? "own_remove" : "own_add"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
                Ui.StyleGhost(ocBtn);
                ocBtn.Click += (_, _) => { if (present) D.OwnSchemaRemove?.Invoke(); else D.OwnSchemaAdd?.Invoke(); };
                oc.AddRow(null, ocBtn);
            }
            _gRight[SubSystem].Add(oc);
        }

        // (discussion #9) Temperature readouts in the notification area - two separate icons,
        // because a tray icon is 16x16 px at 100% scaling: room for two bold digits, not two
        // values. Hidden on machines we cannot read temperatures from.
        CardSection ttCard = null!;
        CardSection BuildTempTray()
        {
            var tt = new CardSection(Lang.T("temptray_grp"), "");
            var ttInfo = new Label
            {
                Text = Lang.T("temptray_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            tt.AddRow(null, ttInfo);
            var ttMirror = new Label
            {
                Text = Lang.T("temptray_mirror"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            tt.AddRow(null, ttMirror);
            tt.AddRow(Lang.T("st_cpu_temp"), Toggle(D.Settings.TempTrayCpu,
                v => { D.Settings.TempTrayCpu = v; D.SaveSettings(); D.SettingsChanged(); }));
            tt.AddRow(Lang.T("st_gpu_temp"), Toggle(D.Settings.TempTrayGpu,
                v => { D.Settings.TempTrayGpu = v; D.SaveSettings(); D.SettingsChanged(); }));
            tt.AddRow(Lang.T("st_ssd_temp"), Toggle(D.Settings.TempTraySsd,
                v => { D.Settings.TempTraySsd = v; D.SaveSettings(); D.SettingsChanged(); }));
            // amber, like the card's other notes: on a two-drive laptop the icon is the warmer one
            tt.AddRow(null, new Label
            {
                Text = Lang.T("temptray_ssd_note"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "warn",
            });
            // bar first (the default), then the two that cover a sliver of a digit at 16 px, then none
            var markStyles = new[] { TrayMarker.Underline, TrayMarker.Dot, TrayMarker.Corner, TrayMarker.None };
            var mark = Combo(new[] { Lang.T("tm_bar"), Lang.T("tm_dot"), Lang.T("tm_corner"), Lang.T("tm_none") },
                Math.Max(0, Array.IndexOf(markStyles, (TrayMarker)D.Settings.TempTrayMarkStyle)));
            mark.SelectedIndexChanged += (_, _) =>
            {
                D.Settings.TempTrayMarkStyle = (int)markStyles[Math.Max(0, mark.SelectedIndex)];
                D.SaveSettings(); D.SettingsChanged();
            };
            tt.AddRow(Lang.T("temptray_mark"), mark);
            tt.AddRow(null, ColorRow(
                ("CPU", () => D.Settings.TempTrayMarkCpu, v => D.Settings.TempTrayMarkCpu = v),
                ("GPU", () => D.Settings.TempTrayMarkGpu, v => D.Settings.TempTrayMarkGpu = v),
                ("SSD", () => D.Settings.TempTrayMarkSsd, v => D.Settings.TempTrayMarkSsd = v)));
            var warnVals = new[] { 50, 55, 60, 65, 70, 75, 80 };
            var warn = Combo(warnVals.Select(x => x + " °C").ToArray(), Math.Max(0, Array.IndexOf(warnVals, D.Settings.TempTrayWarn)));
            warn.SelectedIndexChanged += (_, _) =>
            {
                D.Settings.TempTrayWarn = warnVals[Math.Max(0, warn.SelectedIndex)];
                if (D.Settings.TempTrayHot <= D.Settings.TempTrayWarn) D.Settings.TempTrayHot = D.Settings.TempTrayWarn + 10;
                D.SaveSettings(); D.SettingsChanged();
            };
            tt.AddRow(Lang.T("temptray_warn"), warn);
            var hotVals = new[] { 75, 80, 85, 90, 95, 100 };
            var hot = Combo(hotVals.Select(x => x + " °C").ToArray(), Math.Max(0, Array.IndexOf(hotVals, D.Settings.TempTrayHot)));
            hot.SelectedIndexChanged += (_, _) =>
            {
                D.Settings.TempTrayHot = Math.Max(D.Settings.TempTrayWarn + 1, hotVals[Math.Max(0, hot.SelectedIndex)]);
                D.SaveSettings(); D.SettingsChanged();
            };
            tt.AddRow(Lang.T("temptray_hot"), hot);
            tt.AddRow(null, ColorRow(
                (Lang.T("temptray_ok"), () => D.Settings.TempTrayColorOk, v => D.Settings.TempTrayColorOk = v),
                (Lang.T("temptray_warn_c"), () => D.Settings.TempTrayColorWarn, v => D.Settings.TempTrayColorWarn = v),
                (Lang.T("temptray_hot_c"), () => D.Settings.TempTrayColorHot, v => D.Settings.TempTrayColorHot = v)));
            var ttReset = new Button { Text = Lang.T("temptray_reset"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
            Ui.StyleGhost(ttReset);
            ttReset.Click += (_, _) =>
            {
                var def = new AppSettings();
                D.Settings.TempTrayColorOk = def.TempTrayColorOk;
                D.Settings.TempTrayColorWarn = def.TempTrayColorWarn;
                D.Settings.TempTrayColorHot = def.TempTrayColorHot;
                D.Settings.TempTrayWarn = def.TempTrayWarn;
                D.Settings.TempTrayHot = def.TempTrayHot;
                D.Settings.TempTrayMarkStyle = def.TempTrayMarkStyle;
                D.Settings.TempTrayMarkCpu = def.TempTrayMarkCpu;
                D.Settings.TempTrayMarkGpu = def.TempTrayMarkGpu;
                D.Settings.TempTrayMarkSsd = def.TempTrayMarkSsd;
                D.SaveSettings(); D.SettingsChanged();
                ttCard = RebuildCard(ttCard, BuildTempTray);   // swatches + lists follow
            };
            tt.AddRow(null, ttReset);
            return tt;
        }
        if (D.Status().Known || D.Hw().CpuTemp > 0) _gRight[SubSystem].Add(ttCard = BuildTempTray());

        // (#27) Advanced privacy option: hard camera block (0x2F) - locks the camera off below
        // the Fn key and the Scenarios switch until lifted here (or by a panic reset).
        if (D.WebcamState() >= 0)
        {
            var priv = new CardSection(Lang.T("set_grp_privacy"), "");
            var privInfo = new Label
            {
                Text = "⚠  " + Lang.T("webcam_block_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "warn",
            };
            priv.AddRow(null, privInfo);
            // Two-step, no popup: flipping the toggle ON only ARMS the block - an inline confirm
            // button appears and the switch snaps back until it is pressed. OFF applies at once
            // (lifting a lock needs no friction). ToggleSwitch.Checked setter fires no event.
            var tgBlock = new ToggleSwitch { Checked = D.WebcamBlocked() };
            var confirm = new Button
            {
                Text = Lang.T("webcam_block_confirm"), AutoSize = true,
                Padding = new Padding(10, 2, 10, 2), Visible = false,
            };
            Ui.StyleGhost(confirm);
            confirm.ForeColor = Theme.Amber;
            tgBlock.Toggled += v =>
            {
                if (v) { tgBlock.Checked = false; confirm.Visible = true; }
                else { confirm.Visible = false; D.SetWebcamBlock(false); }
            };
            confirm.Click += (_, _) =>
            {
                confirm.Visible = false;
                D.SetWebcamBlock(true);
                tgBlock.Checked = true;
            };
            priv.AddRow(Lang.T("webcam_block"), tgBlock);
            priv.AddRow(null, confirm);
            _gLeft[SubSystem].Add(priv);
        }

        // Windows-key lock + touchpad: the same switches as the Scenarios bricks, mirrored
        // here so every input/device toggle also has a home in Settings (user request).
        var wlCard = new CardSection(Lang.T("winlock_title"), "");   // MDL2 Lock
        var wlInfo = new Label
        {
            Text = Lang.T("winlock_hint"), AutoSize = true, MaximumSize = new Size(360, 0),
            Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
        };
        wlCard.AddRow(null, wlInfo);
        wlCard.AddRow(Lang.T("winlock_title"), Toggle(D.WinLockOn(), v => D.SetWinLock(v)));
        _gLeft[SubSystem].Add(wlCard);

        if (D.TouchpadState() >= 0)
        {
            var tpCard = new CardSection(Lang.T("tp_title"), "");   // MDL2 TouchPad
            var tpInfo = new Label
            {
                Text = Lang.T("tp_hint"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            tpCard.AddRow(null, tpInfo);
            tpCard.AddRow(Lang.T("tp_title"), Toggle(D.TouchpadState() == 1, v => D.SetTouchpad(v)));
            _gLeft[SubSystem].Add(tpCard);
        }

        // (discussion #231) microphone: the mute flag of the default Windows recording device,
        // the same switch as the Scenarios brick and the hotkey. Right column - the left one
        // already carries the other device switches.
        if (D.MicState() >= 0)
        {
            var micCard = new CardSection(Lang.T("mic_title"), "\uE720");   // MDL2 Microphone
            var micInfo = new Label
            {
                Text = Lang.T("mic_hint"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            micCard.AddRow(null, micInfo);
            micCard.AddRow(Lang.T("mic_title"), Toggle(D.MicState() == 1, v => D.SetMic(v)));
            _gLeft[SubSystem].Add(micCard);
        }

        // Fn/Win key swap - EC-persisted layout switch (msi-ec fn_win_swap), only on mapped boards.
        _fnSeg = null;
        if (D.FnLeft() >= 0)
        {
            var fnCard = new CardSection(Lang.T("fnswap_grp"), "");
            var fnInfo = new Label
            {
                Text = Lang.T("fnswap_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            var fnSeg = new SegControl(new[] { Lang.T("fnswap_left"), Lang.T("fnswap_right") },
                D.FnLeft() == 1 ? 0 : 1) { Size = new Size(280, 34) };   // dpi-ok: SegControl's MinimumSize grows it to its labels
            fnSeg.SelectedChanged += i => D.SetFnLeft(i == 0);
            _fnSeg = fnSeg;
            fnCard.AddRow(null, fnInfo);
            fnCard.AddRow(null, fnSeg);
            _gLeft[SubSystem].Add(fnCard);
        }
        else if (D.FnSwapOnly())
        {
            var fnCard = new CardSection(Lang.T("fnswap_grp"), "");
            var fnInfo = new Label
            {
                Text = Lang.T("fnswap_swap_desc"), AutoSize = true, MaximumSize = new Size(360, 0),
                Font = Dpi.Font("Segoe UI", 9f), Tag = "muted",
            };
            var fnBtn = new Button { Text = Lang.T("fnswap_swap"), AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
            Ui.StyleGhost(fnBtn);
            fnBtn.Click += (_, _) => D.SwapFnWin();
            fnCard.AddRow(null, fnInfo);
            fnCard.AddRow(null, fnBtn);
            _gLeft[SubSystem].Add(fnCard);
        }

        var hk = new CardSection(Lang.T("set_hotkeys"), "");
        _hkCard = hk;
        // Second card so BOTH columns of the Hotkeys group are used: fixed actions on the
        // left, per-scene shortcuts on the right (the right half of a wide window used to
        // stay empty). Added only when at least one scene exists.
        var hkScenes = new CardSection(Lang.T("scene_title"), "");
        _hkToggles.Clear();
        _hkMaster = new ToggleSwitch { Checked = D.Settings.HotkeysEnabled };
        _hkMaster.Toggled += v => { D.Settings.HotkeysEnabled = v; UpdateHotkeyRowsEnabled(); D.SaveSettings(); D.SettingsChanged(); };
        hk.AddRow(Lang.T("hk_all"), _hkMaster);   // master on/off (#9), default on
        if (TrayContext.HotkeysRefused.Count > 0)
        {
            var warn = new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 9f), Tag = "warn", Text = "\u26A0  " + Lang.T("hk_refused_row") };
            hk.AddRow(null, warn);
        }
        // static actions + one row per scene (#21); scene rows label with the scene's name
        var hkRows = Acts.Select(a => (a.key, a.label, scene: false)).ToList();
        foreach (var s in D.Settings.Scenes) hkRows.Add((s.HotkeyKey, s.Name, true));
        foreach (var (key, label, isScene) in hkRows)
        {
            // fixed size so the row panel doesn't clip it: 200 x 28 px up to about 150 % scaling,
            // then as large as the longest shortcut text (#172: the text was cut at 200 %)
            var box = new HotkeyBox
            {
                Font = PageFont, AutoSize = false,
                Width = Math.Max(200, TextRenderer.MeasureText("Ctrl+Shift+Alt+F12", PageFont).Width + 16),
                Height = Math.Max(28, PageFont.Height + 3),
            };
            box.SetValue(D.Settings.Hotkeys.TryGetValue(key, out var hd) ? hd : new HotkeyDef());
            string k = key;
            var tg = new ToggleSwitch { Checked = D.Settings.Hotkeys.TryGetValue(k, out var hd2) ? hd2.Enabled : true };
            tg.Toggled += v =>
            {
                if (!D.Settings.Hotkeys.TryGetValue(k, out var cur)) { cur = new HotkeyDef(); D.Settings.Hotkeys[k] = cur; }
                cur.Enabled = v; box.Value.Enabled = v;
                D.SaveSettings(); D.SettingsChanged();
            };
            _hkToggles[key] = tg;
            box.Leave += (_, _) => { var def = box.Value.Clone(); def.Enabled = tg.Checked; D.Settings.Hotkeys[k] = def; D.SaveSettings(); D.SettingsChanged(); };
            _boxes[key] = box;
            var row = new Panel { Width = tg.Width + 12 + box.Width, Height = Math.Max(tg.Height, box.Height) + 4 };
            tg.Location = new Point(0, (row.Height - tg.Height) / 2);
            box.Location = new Point(tg.Width + 12, (row.Height - box.Height) / 2);
            row.Controls.Add(tg); row.Controls.Add(box);
            // A shortcut Windows refused (another app owns the combination) is marked right on
            // its row - it used to look identical to one that works (issue #92).
            string mark = TrayContext.HotkeysRefused.Contains(key) ? "  ⚠" : "";
            (isScene ? hkScenes : hk).AddRow(mark + (key == "Cycle" ? Lang.T("cycle") : key == "CoolerBoost" ? Lang.T("cooler_boost") : key == "Overlay" ? Lang.T("overlay_title") : key == "OverlayLock" ? Lang.T("ov_lock_menu") : key == "PanicReset" ? Lang.T("hk_panic") : key == "KbdLight" ? Lang.T("kbd_title") : key == "Webcam" ? Lang.T("webcam_title") : key == "EcView" ? Lang.T("ec_view_title") : key == "WinLock" ? Lang.T("winlock_title") : key == "Touchpad" ? Lang.T("tp_title") : key == "Mic" ? Lang.T("mic_title") : key == "Crosshair" ? Lang.T("ch_title") : key == "FpsSnapshot" ? Lang.T("fps_snap_title") : label), row);
        }
        var reset = new Button { Text = Lang.T("set_default"), AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        Ui.StyleGhost(reset);
        reset.Click += (_, _) => ResetHotkeys();
        hk.AddRow(null, reset);
        _gLeft[SubHotkeys].Add(hk);
        if (D.Settings.Scenes.Count > 0) _gRight[SubHotkeys].Add(hkScenes);
        UpdateHotkeyRowsEnabled();

        // Application icon: visual tiles; clicking one applies it immediately (#9).
        var iconCard = new CardSection(Lang.T("set_app_icon"), "");
        iconCard.AddRow(null, new IconStylePicker(D));
        _gRight[SubGeneral].Add(iconCard);

        _overlayPanel = new OverlaySettingsPanel(D);
        Controls.Add(_overlayPanel);
        // Gaming: Start | overlay | crosshair (roadmap #118); the choice is remembered like the sub-tab
        BuildGamingViews();

        // ---- Experimental: features that are still being checked on more laptops ----
        _gLeft[SubLab].Add(BuildGpuSwitchCard());

        // ---- sub-tab strip (Start + seven groups, MDL2 glyphs like the main tab strip) ----
        _subTabs = new SubTabs(
            new[]
            {
                Lang.T("set_sub_home"), Lang.T("set_sub_general"), Lang.T("set_grp_power"),
                Lang.T("set_sub_auto"), Lang.T("set_sub_gaming"), Lang.T("set_sub_hotkeys"),
                Lang.T("set_sub_system"), Lang.T("set_sub_lab"),
            },
            new[] { "", "", "", "", "", "", "", "\uEA80" });
        _subTabs.Changed += i => SelectSub(i, save: true);
        _subTabs.SetActive(_cur);
        Controls.Add(_subTabs);

        // ---- Start page: one clickable tile per group ----
        (int g, string glyph, string titleKey, string descKey)[] tiles =
        {
            (SubGeneral, "", "set_sub_general", "set_tile_general"),
            (SubPower,   "", "set_grp_power",   "set_tile_power"),
            (SubNotif,   "", "set_sub_auto",    "set_tile_notif"),
            (SubGaming,  "", "set_sub_gaming",  "set_tile_gaming"),
            (SubHotkeys, "", "set_sub_hotkeys", "set_tile_hotkeys"),
            (SubSystem,  "", "set_sub_system",  "set_tile_system"),
            (SubLab,     "\uEA80", "set_sub_lab",     "set_tile_lab"),
        };
        foreach (var t in tiles)
        {
            int gi = t.g;
            var tile = new GroupTile(t.glyph, Lang.T(t.titleKey), Lang.T(t.descKey), () => SelectSub(gi, save: true));
            _tiles.Add(tile);
            Controls.Add(tile);
        }
        // A quick master switch straight on a Start tile - only where the group has one obvious
        // main on/off (Gaming = overlay). Automation carries none: with a schedule and several
        // alerts behind the tile, one switch would not say what it turns off.
        _tiles[3].AttachToggle(() => D.Settings.OverlayEnabled,
            v => { D.SetOverlay(v); RefreshTiles(); });

        _homeHeader = new HomeHeader(D);
        Controls.Add(_homeHeader);

        _whatsNew = new Label { AutoSize = true, Font = Dpi.Font("Segoe UI", 9.5f), Cursor = Cursors.Hand };
        _whatsNew.Text = "✦  " + string.Format(Lang.T("st2_whatsnew"), D.AppVersion());
        _whatsNew.Click += (_, _) => D.OpenUpdates("v" + D.AppVersion());
        Controls.Add(_whatsNew);

        foreach (var c in AllCards()) Controls.Add(c);
        ApplyVisibility();
        RefreshTiles();
        Layout2(); ApplyTheme();
    }

    // ---------------- diagnostics package (#30) ----------------
    // One zip with everything issue triage keeps asking for piecemeal: a read-only EC dump (or
    // the exact error it produced - itself a diagnostic, see issue #48), settings, the change
    // history and errors.log. No personal data lives in any of these files.
    private void SaveDiagnostics()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "ZIP (*.zip)|*.zip",
            FileName = $"ghostdeck-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.zip",
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            var info = D.Status();
            Diagnostics.Save(dlg.FileName, D.AppVersion(), D.Firmware(), info.Device, info.TierText);
            Card(Lang.T("set_grp_diag"), string.Format(Lang.T("rep_saved_to"), dlg.FileName));
        }
        catch (Exception ex)
        {
            Card(Lang.T("set_grp_diag"), string.Format(Lang.T("bk_err"), ex.Message));
        }
    }

    // ---------------- settings backup ----------------
    /// <summary>
    /// A result of the backup / diagnostics actions as a GhostDeck card with one Close button
    /// (#212: user-facing messages are cards, not system message boxes).
    /// </summary>
    private void Card(string heading, string body)
    {
        using var card = new GhostCardForm("//SETTINGS", heading, body, Lang.T("set_close"), "", () => { });
        card.ShowOver(FindForm());
    }

    private void ExportSettings()
    {
        using var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "ghostdeck-settings.json" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            // the custom crosshair picture rides inside the exported file (and only there)
            try { if (CrosshairPainter.HasImage) D.Settings.CrosshairImageBase64 = Convert.ToBase64String(File.ReadAllBytes(CrosshairPainter.ImagePath)); }
            catch { D.Settings.CrosshairImageBase64 = null; }
            File.WriteAllText(dlg.FileName, D.Settings.ForExport());
        }
        catch (Exception ex)
        {
            Card(Lang.T("set_grp_backup"), string.Format(Lang.T("bk_err"), ex.Message));
        }
        finally { D.Settings.CrosshairImageBase64 = null; }
    }

    private ThemedComboBox? _bkList;
    private List<SettingsBackups.Entry> _bkEntries = new();

    private void RefreshBackupList()
    {
        if (_bkList == null) return;
        _bkEntries = SettingsBackups.List();
        _bkList.Items.Clear();
        foreach (var e in _bkEntries)
            _bkList.Items.Add($"{e.Time:yyyy-MM-dd HH:mm}  {Lang.T("bk_kind_" + e.Kind.ToString().ToLowerInvariant())}  ({Math.Max(1, e.Size / 1024)} KB)");
        if (_bkEntries.Count == 0) _bkList.Items.Add(Lang.T("bk_none"));
        _bkList.SelectedIndex = 0;
    }

    private void RestoreBackup()
    {
        if (_bkList == null || _bkEntries.Count == 0) return;
        int i = _bkList.SelectedIndex;
        if (i < 0 || i >= _bkEntries.Count) return;
        var e = _bkEntries[i];
        // a decision card, like every other question of the app: Restore / Cancel
        bool go = false;
        using (var ask = new GhostCardForm("//SETTINGS", Lang.T("set_grp_backup"),
                   string.Format(Lang.T("bk_restore_q"), e.Time.ToString("yyyy-MM-dd HH:mm")),
                   Lang.T("bk_restore"), Lang.T("gen_cancel"), () => go = true))
            ask.ShowOver(FindForm());
        if (!go) return;
        ImportFile(e.Path);
    }

    private void DeleteBackup()
    {
        if (_bkList == null || _bkEntries.Count == 0) return;
        int i = _bkList.SelectedIndex;
        if (i < 0 || i >= _bkEntries.Count) return;
        var e = _bkEntries[i];
        bool go = false;
        using (var ask = new GhostCardForm("//SETTINGS", Lang.T("set_grp_backup"),
                   string.Format(Lang.T("bk_delete_q"), e.Time.ToString("yyyy-MM-dd HH:mm")),
                   Lang.T("bk_delete"), Lang.T("gen_cancel"), () => go = true))
            ask.ShowOver(FindForm());
        if (!go) return;
        if (!SettingsBackups.Delete(e)) Card(Lang.T("set_grp_backup"), string.Format(Lang.T("bk_err"), e.Path));
        RefreshBackupList();
    }

    private void ImportSettings()
    {
        using var dlg = new OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        ImportFile(dlg.FileName);
    }

    /// <summary>
    /// Adopts the settings in <paramref name="file"/>: a copy of the current settings.json is
    /// taken first, the file is checked and rehearsed (all or nothing), then every page of the
    /// window is built again so scenes, presets and the rest show up at once, not after a restart.
    /// </summary>
    private void ImportFile(string file)
    {
        try
        {
            string txt = File.ReadAllText(file);
            AppSettings? imported = null;
            // Cheap shape check first: an arbitrary JSON object would otherwise deserialize
            // into a defaults instance and silently wipe the user's settings.
            using (var doc = JsonDocument.Parse(txt))
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("Language", out _))
                    imported = JsonSerializer.Deserialize<AppSettings>(txt);
            if (imported == null)
            {
                Card(Lang.T("set_grp_backup"), Lang.T("imp_err"));
                return;
            }
            // The current file is kept as a copy before anything changes, so an import of the
            // wrong file is one restore away.
            SettingsBackups.Take(SettingsBackups.Kind.Import);
            // All or nothing: a file that fails its checks or its rehearsal leaves every live
            // setting as it was, and nothing below runs (so nothing half-imported gets saved).
            if (!D.Settings.TryImportFrom(imported, out string why))
            {
                AppLifecycle.Note("settings import refused: " + why);
                Card(Lang.T("set_grp_backup"), Lang.T("imp_err"));
                return;
            }
            // the picture the file may carry, through the same limits as a normal picture import
            if (!string.IsNullOrEmpty(imported.CrosshairImageBase64))
            {
                try
                {
                    if (CrosshairPainter.ImportImageBytes(Convert.FromBase64String(imported.CrosshairImageBase64), out _) is { } imgErr)
                        AppLifecycle.Note("crosshair picture in the settings file not taken: " + imgErr);
                }
                catch (Exception ex) { AppLifecycle.Note("crosshair picture in the settings file not taken: " + ex.Message); }
            }
            Lang.Set(D.Settings.Language);
            Theme.Set(D.Settings.DarkMode);
            try { Autostart.Set(D.Settings.Autostart); } catch { }
            D.SaveSettings();
            D.SettingsChanged();          // hotkeys + tray menu + icons follow the imported values
            D.SetChargeLimit(D.Settings.ChargeLimit);
            D.ApplyOverlaySettings();
            D.SetOverlay(D.Settings.OverlayEnabled);
            Card(Lang.T("set_grp_backup"), Lang.T("imp_ok"));
            SettingsBackups.Keep = D.Settings.BackupKeep;   // the imported choice counts from now, not from the next start
            D.ReloadPages();   // this page included: it is built again from the imported settings
        }
        catch (JsonException)
        {
            Card(Lang.T("set_grp_backup"), Lang.T("imp_err"));
        }
        catch (Exception ex)
        {
            Card(Lang.T("set_grp_backup"), string.Format(Lang.T("bk_err"), ex.Message));
        }
    }

    private void ResetHotkeys()
    {
        var def = new AppSettings(); def.EnsureDefaults();
        foreach (var (key, box) in _boxes)
        {
            box.SetValue(def.Hotkeys[key]);
            D.Settings.Hotkeys[key] = def.Hotkeys[key].Clone();
            if (_hkToggles.TryGetValue(key, out var tg)) tg.Checked = true;   // defaults = all enabled
        }
        D.Settings.HotkeysEnabled = true;
        if (_hkMaster != null) _hkMaster.Checked = true;
        UpdateHotkeyRowsEnabled();
        D.SaveSettings(); D.SettingsChanged();
    }

    // Grey out and disable the per-shortcut toggles + capture boxes when the master switch is off.
    private void UpdateHotkeyRowsEnabled()
    {
        bool on = _hkMaster?.Checked ?? true;
        foreach (var tg in _hkToggles.Values) tg.Enabled = on;
        foreach (var box in _boxes.Values) box.Enabled = on;
    }

    private static int ProfileIndex(ProfileId[] order, string key)
    {
        for (int i = 0; i < order.Length; i++)
            if (Profiles.Get(order[i]).Key == key) return i;
        return Math.Max(0, Array.IndexOf(order, ProfileId.Balanced));
    }

    private FlowLayoutPanel BuildSwatches(ProfileId id)
    {
        string key = Profiles.Get(id).Key;
        // Single row of swatches (discussion #9): no wrap, no width cap.
        var flow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), WrapContents = false };
        var list = new List<Panel>(); _swatches[key] = list;
        float k = Dpi.Of(this) / 96f;   // swatches grow with the scale, like the text next to them
        foreach (var hex in Profiles.Palette)
        {
            var sw = new Panel { Size = new Size((int)Math.Ceiling(24 * k), (int)Math.Ceiling(22 * k)), BackColor = ColorTranslator.FromHtml(hex), Cursor = Cursors.Hand, Margin = new Padding(0, 0, (int)Math.Ceiling(4 * k), 0), Tag = hex };
            string ph = hex;
            sw.Paint += (s, e) =>
            {
                // compare against the live effective colour so a defaults-reset moves the marker too
                if (string.Equals(ColorTranslator.ToHtml(D.Settings.ColorFor(id)), ph, StringComparison.OrdinalIgnoreCase))
                {
                    using var p1 = new Pen(Color.White, 2); e.Graphics.DrawRectangle(p1, 2, 2, sw.Width - 5, sw.Height - 5);
                    using var p2 = new Pen(Color.FromArgb(80, 0, 0, 0), 1); e.Graphics.DrawRectangle(p2, 0, 0, sw.Width - 1, sw.Height - 1);
                }
            };
            sw.Click += (s, e) => { D.Settings.Colors[key] = ph; D.SaveSettings(); D.SettingsChanged(); foreach (var p in list) p.Invalidate(); };
            flow.Controls.Add(sw); list.Add(sw);
        }
        return flow;
    }

    private ThemedComboBox Combo(string[] items, int sel)
    {
        var c = new ThemedComboBox { Width = 220 };
        c.Items.AddRange(items);
        c.SelectedIndex = Math.Clamp(sel, 0, items.Length - 1);
        return c;
    }

    /// <summary>
    /// Four clickable icon-style tiles (preview + label); the selected one gets an accent frame.
    /// Clicking applies the style immediately (window/taskbar/tray) via SettingsChanged.
    /// </summary>
    private sealed class IconStylePicker : Control
    {
        private static readonly string[] LabelKeys = { "icon_logo", "icon_ghost_dark", "icon_ghost_light", "icon_gauge", "icon_ghost_cyan" };
        private readonly MainDeps D;
        private readonly int _cellW, _gap, _icon;
        private int _hover = -1;

        public IconStylePicker(MainDeps d)
        {
            D = d;
            DoubleBuffered = true; ResizeRedraw = true; Cursor = Cursors.Hand;
            float k = Dpi.Of(this) / 96f;
            _cellW = (int)(88 * k); _gap = (int)(8 * k); _icon = (int)(44 * k);
            Width = LabelKeys.Length * _cellW + (LabelKeys.Length - 1) * _gap;
            Height = (int)(104 * k);
        }

        private Rectangle Cell(int i) => new(i * (_cellW + _gap), 0, _cellW, Height);
        private int HitTest(Point p) { for (int i = 0; i < LabelKeys.Length; i++) if (Cell(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e) { int h = HitTest(e.Location); if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int i = HitTest(e.Location);
            if (i < 0 || i == D.Settings.IconStyle) return;
            D.Settings.IconStyle = i;
            TrayIconFactory.Style = i;
            D.SaveSettings(); D.SettingsChanged();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Card);
            using var lf = Dpi.Font("Segoe UI", 8.5f);
            for (int i = 0; i < LabelKeys.Length; i++)
            {
                var c = Cell(i);
                bool sel = D.Settings.IconStyle == i;
                using (var path = Theme.RoundRect(new RectangleF(c.X + 1f, c.Y + 1f, c.Width - 2, c.Height - 2), 8))
                {
                    if (sel) { using var b = new SolidBrush(Theme.AccentSoft); g.FillPath(b, path); }
                    using var pen = new Pen(sel ? Theme.Accent : _hover == i ? Theme.BorderStrong : Theme.Border, sel ? 2f : 1f);
                    g.DrawPath(pen, path);
                }
                int iy = (int)(12 * Dpi.Of(this) / 96f);
                TrayIconFactory.DrawStylePreview(g, i, c.X + (c.Width - _icon) / 2f, c.Y + iy, _icon);
                TextRenderer.DrawText(g, Lang.T(LabelKeys[i]), lf,
                    new Rectangle(c.X + 4, c.Y + iy + _icon + 6, c.Width - 8, c.Height - iy - _icon - 10),
                    sel ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);   // dpi-ok: dashboard / icon tile summaries wrap or sit on one line; the full settings are one click away
            }
        }
    }

    /// <summary>Open General and flash the Scenarios-visibility card so the user sees where it lives.</summary>
    public void FocusScenVisibility()
    {
        SelectSub(SubGeneral, save: true);
        _scenVisCard?.Flash(FlashPink, 30);
    }

    /// <summary>
    /// A row of colour swatches; clicking one opens the picker and stores the new hex.
    /// A FlowLayoutPanel that sizes ITSELF to its buttons - a hand-sized Panel kept clipping
    /// their bottom edge, and an auto-sizing container cannot get that wrong.
    /// </summary>
    private Control ColorRow(params (string label, Func<string> get, Action<string> set)[] items)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        foreach (var (label, get, set) in items)
        {
            // as wide and tall as its label needs, never smaller than 96 x 30 at 100 %
            var b = new Button { Text = label, AutoSize = true, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 0, 8, 0),
                                 MinimumSize = new Size((int)Math.Ceiling(96 * Dpi.Of(this) / 96f), (int)Math.Ceiling(30 * Dpi.Of(this) / 96f)) };
            Ui.StyleGhost(b);
            void Paint()
            {
                try { b.ForeColor = ColorTranslator.FromHtml(get()); } catch { b.ForeColor = Theme.Text; }
            }
            Paint();
            b.Click += (_, _) =>
            {
                using var dlg = new ColorDialog { FullOpen = true };
                try { dlg.Color = ColorTranslator.FromHtml(get()); } catch { }
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                set(ColorTranslator.ToHtml(dlg.Color));
                Paint();
                D.SaveSettings(); D.SettingsChanged();
            };
            row.Controls.Add(b);
        }
        return row;
    }

    private ToggleSwitch Toggle(bool on, Action<bool> onChange)
    {
        var t = new ToggleSwitch { Checked = on };
        t.Toggled += v => onChange(v);
        return t;
    }

    /// <summary>
    /// One tile on the Settings Start page: group glyph + name + short description.
    /// Clicking jumps to that group's sub-tab (same target as the strip above).
    /// </summary>
    private sealed class GroupTile : Control
    {
        private static readonly Font TitleF = Dpi.Font("Segoe UI", 11f, FontStyle.Bold);
        private static readonly Font DescF = Dpi.Font("Segoe UI", 9f);
        private static readonly Font StateF = Dpi.Font("Segoe UI", 8.75f);
        private static readonly Font GlyphF = Dpi.Font("Segoe MDL2 Assets", 15f);
        private readonly string _glyph, _desc;
        private bool _hover;
        private string? _state;            // live third line ("Limit 60% · …")
        private bool? _stateOn;            // green/gray dot; null = no dot
        private ToggleSwitch? _tgl;        // optional quick master switch (top-right)
        private Func<bool>? _tglGet;

        public GroupTile(string glyph, string title, string desc, Action onClick)
        {
            _glyph = glyph; _desc = desc; Text = title;
            DoubleBuffered = true; ResizeRedraw = true; Cursor = Cursors.Hand;
            BackColor = Theme.Card;   // the toggle child clears to Parent.BackColor
            Click += (_, _) => onClick();
        }

        public void SetState(string? text, bool? on) { _state = text; _stateOn = on; Invalidate(); }

        public void AttachToggle(Func<bool> get, Action<bool> set)
        {
            _tglGet = get;
            _tgl = new ToggleSwitch { Checked = get() };
            _tgl.Toggled += v => set(v);
            Controls.Add(_tgl);
            PlaceToggle();
        }

        // Checked's setter is silent (no Toggled), so re-syncing can't loop back into the action.
        public void SyncToggle() { if (_tgl != null && _tglGet != null) _tgl.Checked = _tglGet(); }

        // top-right, inside the same padding as the icon and on the icon's middle
        private void PlaceToggle()
        {
            if (_tgl == null) return;
            float k = Dpi.Of(this) / 96f;
            int pad = (int)(16 * k);
            _tgl.Location = new Point(Width - _tgl.Width - pad, (int)(12 * k) + Math.Max(0, (GlyphF.Height - _tgl.Height) / 2));
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceToggle(); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;   // room for the 1.4px hover stroke (no clipped AA)
            g.Clear(Theme.Surface);
            BackColor = _hover ? Theme.RowAlt : Theme.Card;
            using (var path = Theme.RoundRect(new RectangleF(1.2f, 1.2f, Width - 2.4f, Height - 2.4f), 10))
            {
                using var b = new SolidBrush(_hover ? Theme.RowAlt : Theme.Card);
                g.FillPath(b, path);
                using var pen = new Pen(_hover ? Theme.Accent : Theme.Border, _hover ? 1.4f : 1f);
                g.DrawPath(pen, path);
            }
            float k = Dpi.Of(this) / 96f;
            int pad = (int)(16 * k);
            const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, _glyph, GlyphF, new Point(pad, (int)(12 * k)), Theme.Accent, F);
            int titleY = (int)(12 * k) + GlyphF.Height + (int)(6 * k);
            TextRenderer.DrawText(g, Text, TitleF, new Point(pad, titleY), Theme.Text, F);
            int descY = titleY + TitleF.Height + (int)(3 * k);
            TextRenderer.DrawText(g, _desc, DescF, new Rectangle(pad, descY, Width - pad * 2, DescF.Height + 2),
                Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);   // dpi-ok: dashboard / icon tile summaries wrap or sit on one line; the full settings are one click away
            if (_state is { } st)
            {
                int sy = Height - (int)(13 * k) - StateF.Height;
                int sx = pad;
                if (_stateOn is { } on)
                {
                    int dd = (int)Math.Ceiling(7 * k);
                    using var b = new SolidBrush(on ? Theme.Green : Theme.Faint);
                    g.FillEllipse(b, sx, sy + (StateF.Height - dd) / 2f, dd, dd);
                    sx += dd + (int)Math.Ceiling(6 * k);
                }
                TextRenderer.DrawText(g, st, StateF, new Rectangle(sx, sy, Width - sx - pad, StateF.Height + 2),
                    Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);   // dpi-ok: dashboard / icon tile summaries wrap or sit on one line; the full settings are one click away
            }
        }
    }

    /// <summary>
    /// Start-page status strip: model + tier badge + firmware + app version, and (when the
    /// daily check found a newer release) a clickable "new version" chip that jumps to Updates.
    /// </summary>
    private sealed class HomeHeader : Control
    {
        private static readonly Font NameF = Dpi.Font("Segoe UI", 10.5f, FontStyle.Bold);
        private static readonly Font MetaF = Dpi.Font("Segoe UI", 9.5f);
        private static readonly Font ChipF = Dpi.Font("Segoe UI", 9f, FontStyle.Bold);
        private readonly MainDeps D;
        private Rectangle _chip;     // update-chip hit area (Empty = no update pending)
        private bool _chipHover;

        public HomeHeader(MainDeps d)
        {
            D = d;
            DoubleBuffered = true; ResizeRedraw = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool h = !_chip.IsEmpty && _chip.Contains(e.Location);
            Cursor = h ? Cursors.Hand : Cursors.Default;
            if (h != _chipHover) { _chipHover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_chipHover) { _chipHover = false; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!_chip.IsEmpty && _chip.Contains(e.Location) && D.UpdateAvail() is { } r)
                D.OpenUpdates(r.Tag);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);
            using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10))
            {
                using var b = new SolidBrush(Theme.Card); g.FillPath(b, path);
                using var pen = new Pen(Theme.Border); g.DrawPath(pen, path);
            }
            const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            var info = D.Status();
            int x = 18;
            int cy = Height / 2;

            TextRenderer.DrawText(g, info.Device, NameF, new Point(x, cy - NameF.Height / 2), Theme.Text, F);
            x += TextRenderer.MeasureText(g, info.Device, NameF, Size.Empty, F).Width + 22;

            // tier badge: a deliberately SMALL chip (the strip's Ui.Pill was too loud here)
            using (var bf = Dpi.Font("Segoe UI", 8f, FontStyle.Bold))
            {
                int tw = TextRenderer.MeasureText(g, info.TierText, bf, Size.Empty, F).Width;
                int cw = tw + 18, chh = bf.Height + 8;
                var pr = new RectangleF(x, cy - chh / 2f, cw, chh);
                using var path = Theme.RoundRect(pr, 6);   // house style: minimal rounding, not a full pill
                using var fill = new SolidBrush(Color.FromArgb(26, info.TierColor));
                g.FillPath(fill, path);
                using var pen = new Pen(info.TierColor, 1f);
                g.DrawPath(pen, path);
                TextRenderer.DrawText(g, info.TierText, bf, Rectangle.Round(pr), info.TierColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += cw + 26;
            }

            string meta = D.Firmware().Length > 0 ? D.Firmware() + "      ·      GhostDeck v" + D.AppVersion() : "GhostDeck v" + D.AppVersion();
            TextRenderer.DrawText(g, meta, MetaF, new Point(x, cy - MetaF.Height / 2), Theme.Muted, F);

            // right side: update chip only when the daily check found something newer
            _chip = Rectangle.Empty;
            if (D.UpdateAvail() is { } r)
            {
                string txt = string.Format(Lang.T("upd_available"), r.Version) + "  →";
                int tw = TextRenderer.MeasureText(g, txt, ChipF, Size.Empty, F).Width;
                int cw = tw + 24, ch = ChipF.Height + 10;
                _chip = new Rectangle(Width - 14 - cw, cy - ch / 2, cw, ch);
                using var path = Theme.RoundRect(new RectangleF(_chip.X, _chip.Y, _chip.Width, _chip.Height), 6);
                using var b = new SolidBrush(_chipHover ? Theme.Accent : Theme.AccentFill);
                g.FillPath(b, path);
                TextRenderer.DrawText(g, txt, ChipF, _chip, _chipHover ? Theme.Page : Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// Settings → System → Updates: the model database as one block, the way the Models tab
    /// header shows it - the name, and under it the version with the model counts (accent),
    /// with the check button on the right, centred on both lines. A full-width card row
    /// ("wp-wide"): the card sets the width, the block sets its own height from it.
    /// The button shows the check's state and result itself and keeps one width for all of
    /// them (the widest), so nothing around it moves.
    /// </summary>
    private sealed class ModelDbBlock : Panel
    {
        private readonly Button _btn;
        private readonly Font _titleFont = Dpi.Font("Segoe UI", 10.5f);
        private readonly Font _subFont = Dpi.Font("Segoe UI", 9.5f);
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        private string _title = "", _sub = "";
        private Rectangle _titleR, _subR;
        private readonly string _idle;
        private readonly string[] _states;
        private readonly System.Windows.Forms.Timer _back = new() { Interval = 4000 };
        private readonly ToolTip _tip = new();
        private int _widthDpi = -1;

        public ModelDbBlock(Button btn, string idle, string[] states)
        {
            Name = "wp-wide";
            DoubleBuffered = true;
            _btn = btn;
            _idle = idle;
            _states = states;
            Controls.Add(btn);
            _back.Tick += (_, _) => { _back.Stop(); _btn.Text = _idle; _tip.SetToolTip(_btn, null); Fit(); };
        }

        /// <summary>A check is running. The button stays enabled - a disabled flat button greys its
        /// text out to near-invisible on the dark card - and the click handler checks this instead.</summary>
        public bool Busy { get; private set; }

        public void ShowBusy(string text)
        {
            _back.Stop();
            Busy = true;
            _btn.Text = text;
            _tip.SetToolTip(_btn, null);
            Fit();
        }

        /// <summary>The result on the button for a few seconds; <paramref name="tip"/> = the longer explanation.</summary>
        public void ShowResult(string text, string? tip = null)
        {
            _btn.Text = text;
            Busy = false;
            _tip.SetToolTip(_btn, tip);
            Fit();
            _back.Stop(); _back.Start();
        }

        public void SetText(string title, string sub) { _title = title; _sub = sub; Fit(); Invalidate(); }

        /// <summary>A theme switch: the button's colours (the block paints the rest each time).</summary>
        public void ApplyTheme() { Ui.StyleGhost(_btn); Invalidate(); }

        private int S(int v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Fit(); }

        private void Fit()
        {
            // one width for every state: the widest text plus the button's own padding and frame,
            // measured once per DPI (a resize of the window must not re-measure six strings)
            if (_widthDpi != Dpi.Of(this))
            {
                _widthDpi = Dpi.Of(this);
                int widest = _states.Append(_idle).Max(t => TextRenderer.MeasureText(t, _btn.Font).Width);
                _btn.MinimumSize = new Size(widest + _btn.Padding.Horizontal + S(12), 0);
            }
            if (Width <= 0) return;
            int textW = Math.Max(S(60), Width - _btn.Width - S(16));
            int th = TextRenderer.MeasureText(_title, _titleFont, new Size(textW, int.MaxValue), Flags).Height;
            int sh = TextRenderer.MeasureText(_sub, _subFont, new Size(textW, int.MaxValue), Flags).Height;
            int textH = th + S(2) + sh;
            int h = Math.Max(textH, _btn.Height);
            int top = (h - textH) / 2;
            _titleR = new Rectangle(0, top, textW, th);
            _subR = new Rectangle(0, top + th + S(2), textW, sh);
            _btn.Location = new Point(Width - _btn.Width, (h - _btn.Height) / 2);
            if (Height != h) Height = h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
            TextRenderer.DrawText(e.Graphics, _title, _titleFont, _titleR, Theme.Text, Flags);
            TextRenderer.DrawText(e.Graphics, _sub, _subFont, _subR, Theme.Accent, Flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _titleFont.Dispose(); _subFont.Dispose(); _back.Dispose(); _tip.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // ---------------- card ----------------
    private sealed class CardSection : Panel
    {
        private readonly Label _head;
        private readonly string _glyph;
        private readonly List<(Label? label, Control ctl)> _rows = new();
        private readonly Dictionary<ThemedComboBox, int> _comboBase = new();   // the width each list was built with
        private readonly Dictionary<Slider, int> _sliderBase = new();          // the width each slider was built with
        private readonly Dictionary<Control, HelpDot> _labelHelp = new();       // a "?" right after a row's label
        private Color? _flash;                                  // temporary highlight frame (gear jump)
        private long _flashStart;
        private int _flashMs;
        private System.Windows.Forms.Timer? _flashTimer;

        /// <summary>
        /// Draw a colored 2 px frame that fades back to the normal border over the given time -
        /// "here are the settings you asked for", without an abrupt cut at the end.
        /// </summary>
        public void Flash(Color color, int seconds)
        {
            _flash = color;
            _flashStart = Environment.TickCount64;
            _flashMs = seconds * 1000;
            _flashTimer?.Stop();
            _flashTimer?.Dispose();
            _flashTimer = new System.Windows.Forms.Timer { Interval = 120 };   // repaint tick for the fade
            _flashTimer.Tick += (_, _) =>
            {
                if (Environment.TickCount64 - _flashStart >= _flashMs) { _flashTimer!.Stop(); _flash = null; }
                Invalidate();
            };
            _flashTimer.Start();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _flashTimer?.Dispose();
            base.Dispose(disposing);
        }

        public CardSection(string title, string glyph = "")
        {
            DoubleBuffered = true;
            // a card that grows or shrinks while it is shown (a note that takes another line) is
            // repainted whole: without this only the new strip was painted, and the old bottom
            // edge stayed across the last row
            ResizeRedraw = true;
            BackColor = Theme.Card;
            _glyph = glyph;
            _head = new Label { Text = Lang.Upper(title), AutoSize = true, UseMnemonic = false, Font = Dpi.Font("Segoe UI", 9.5f, FontStyle.Bold) };   // "Startup & tray" keeps its &
            Controls.Add(_head);
        }

        public void AddRow(string? label, Control ctl)
        {
            Label? l = null;
            if (label != null) { l = new Label { Text = label, AutoSize = true, Font = Dpi.Font("Segoe UI", 10.5f) }; Controls.Add(l); }
            Controls.Add(ctl);
            _rows.Add((l, ctl));
        }

        /// <summary>A row whose label carries a help dot: the "?" sits right after the label text,
        /// so the control keeps the same column and width as the rows around it.</summary>
        public void AddRow(string label, Control ctl, HelpDot help)
        {
            AddRow(label, ctl);
            Controls.Add(help);
            _labelHelp[ctl] = help;
        }

        /// <summary>
        /// Puts the rows holding these controls into the given sequence; they keep the slots
        /// they already occupy, every other row stays where it is.
        /// </summary>
        public void OrderRows(IReadOnlyList<Control> ctls)
        {
            var slots = Enumerable.Range(0, _rows.Count).Where(i => ctls.Contains(_rows[i].ctl)).ToList();
            if (slots.Count != ctls.Count) return;
            var moved = ctls.Select(c => _rows.First(r => r.ctl == c)).ToList();
            for (int i = 0; i < slots.Count; i++) _rows[slots[i]] = moved[i];
        }

        public void Relayout(int width)
        {
            Width = width;
            const int pad = 18;
            int y = 16;
            int hx = pad + (string.IsNullOrEmpty(_glyph) ? 0 : Ceil(26 * Dpi.Of(this) / 96f) + Ceil(10 * Dpi.Of(this) / 96f));
            _head.Location = new Point(hx, y + Ceil(4 * Dpi.Of(this) / 96f));
            y += Math.Max(_head.Height, Ceil(26 * Dpi.Of(this) / 96f)) + 14;
            // lists built with the same width keep one width within a card, so a column of them
            // still lines up when one grows to fit its longest value (#172)
            var groupWant = new Dictionary<int, int>();
            foreach (var (l, ctl) in _rows)
                if (l != null && ctl is ThemedComboBox gc)
                {
                    if (!_comboBase.TryGetValue(gc, out int gb)) _comboBase[gc] = gb = gc.Width;
                    groupWant[gb] = Math.Max(groupWant.TryGetValue(gb, out int gw) ? gw : gb, gc.PreferredFieldWidth);
                }
            // sliders beside labels form one column: one value column (the widest any of them
            // shows) and one width, so every track starts and ends at the same x
            int sliderValueW = 0, sliderRoom = int.MaxValue;
            foreach (var (l, ctl) in _rows)
                if (l != null && ctl is Slider sl && sl.ShowValue)
                {
                    if (!_sliderBase.ContainsKey(sl)) _sliderBase[sl] = sl.Width;
                    sliderValueW = Math.Max(sliderValueW, sl.NaturalValueWidth);
                    sliderRoom = Math.Min(sliderRoom, width - pad * 2 - LabelW(l, ctl) - Ceil(16 * Dpi.Of(this) / 96f));
                }
            foreach (var (l, ctl) in _rows)
            {
                // a hidden full-width row (conditional strips, the restore button) takes no
                // space - without this the card reserves blank gaps for invisible controls
                if (l == null && !ctl.Visible) continue;
                // a "wp-wide" row takes the card's content width and sizes its own height
                // from it (WinPowerBody lays itself out inside the Width setter)
                if (l == null && ctl.Name == "wp-wide") ctl.Width = width - pad * 2;
                // full-width note labels (Tag "muted", e.g. the diagnostics blurb) rewrap to the
                // card's current width instead of a fixed MaximumSize
                if (l == null && ctl is Label note && note.Tag as string is "muted" or "warn")
                    note.MaximumSize = new Size(width - pad * 2, 0);
                // group separators stretch with the card
                if (l == null && ctl is SepLine sep) sep.Width = width - pad * 2;
                // a wrapping button row (the crosshair card) folds at the card's content width
                if (l == null && ctl is FlowLayoutPanel { WrapContents: true } fw) fw.MaximumSize = new Size(width - pad * 2, 0);
                // #172: a list beside its label is as wide as its longest value (never narrower than
                // the width it was built with); when the card has no room for that, the value wraps
                // and the field grows downwards instead of ending in "..."
                if (l != null && ctl is ThemedComboBox cb)
                {
                    int baseW = _comboBase[cb];
                    int room = width - pad * 2 - LabelW(l, cb) - Ceil(16 * Dpi.Of(this) / 96f);
                    int want = groupWant[baseW];
                    bool wrap = want > room;
                    if (cb.WrapSelected != wrap) cb.WrapSelected = wrap;
                    int w = wrap ? Math.Max(Ceil(80 * Dpi.Of(this) / 96f), room) : want;
                    if (cb.Width != w) cb.Width = w;
                }
                // #172: the track keeps the length it was built with at 100 %, grown with the scale,
                // as long as the label column leaves room for it
                if (l != null && ctl is Slider sc && sc.ShowValue && _sliderBase.TryGetValue(sc, out int sb))
                {
                    if (sc.ValueWidth != sliderValueW) sc.ValueWidth = sliderValueW;
                    int w = Math.Max(Ceil(120 * Dpi.Of(this) / 96f), Math.Min(Ceil(sb * Dpi.Of(this) / 96f), sliderRoom));
                    if (sc.Width != w) sc.Width = w;
                }
                int rowH = Math.Max(l?.Height ?? 0, ctl.Height);
                if (l != null) l.Location = new Point(pad, y + (rowH - l.Height) / 2);
                if (l != null && _labelHelp.TryGetValue(ctl, out var hd))
                    hd.Location = new Point(l.Right + Ceil(6 * Dpi.Of(this) / 96f), y + (rowH - hd.Height) / 2);
                int cx = l != null ? Width - pad - ctl.Width : pad;
                ctl.Location = new Point(Math.Max(pad, cx), y + (rowH - ctl.Height) / 2);
                y += rowH + 16;
            }
            Height = y + 2;
        }

        // the label's width plus its help dot, when it has one
        private int LabelW(Label l, Control ctl) =>
            l.Width + (_labelHelp.TryGetValue(ctl, out var hd) ? Ceil(6 * Dpi.Of(this) / 96f) + hd.Width : 0);

        public void ApplyTheme()
        {
            BackColor = Theme.Card;
            _head.ForeColor = Theme.Accent; _head.BackColor = Theme.Card;
            foreach (var (l, ctl) in _rows)
            {
                if (l != null) { l.ForeColor = Theme.Text; l.BackColor = Theme.Card; }
                if (ctl is FlowLayoutPanel fp)
                {
                    fp.BackColor = Theme.Card;
                    // Refresh the surface/border of nested buttons, but NEVER their ForeColor -
                    // on the colour swatches that is the user's chosen colour, not a theme colour.
                    foreach (Control child in fp.Controls)
                    {
                        // nested value labels follow the same Tag convention as row labels
                        if (child is Label nl)
                        {
                            nl.ForeColor = nl.Tag as string == "muted" ? Theme.Muted
                                         : nl.Tag as string == "warn" ? Theme.Amber : Theme.Text;
                            nl.BackColor = Theme.Card;
                        }
                        if (child is Button swatch)
                        {
                            swatch.BackColor = Theme.Surface;
                            swatch.FlatAppearance.BorderColor = Theme.BorderStrong;
                            swatch.FlatAppearance.MouseOverBackColor = Theme.AccentSoft;
                            swatch.FlatAppearance.MouseDownBackColor = Theme.RowAlt;
                        }
                    }
                }
                // value labels (battery health) = Text; "muted"-tagged notes (diagnostics blurb) = Muted
                if (ctl is Label vl) { vl.ForeColor = vl.Tag as string == "muted" ? Theme.Muted : vl.Tag as string == "warn" ? Theme.Amber : Theme.Text; vl.BackColor = Theme.Card; }
                if (ctl is HotkeyBox hb) { hb.BackColor = Theme.Surface; hb.ForeColor = Theme.Text; }
                if (ctl is ThemedComboBox cb) cb.Invalidate();   // reads the theme when it paints
                if (ctl is ModelDbBlock mdb) mdb.ApplyTheme();
                // Composite hotkey row (Panel holding a ToggleSwitch + HotkeyBox): theme the nested box too.
                if (ctl is Panel p && ctl is not FlowLayoutPanel)
                {
                    p.BackColor = Theme.Card;
                    foreach (Control child in p.Controls)
                    {
                        if (child is HotkeyBox chb) { chb.BackColor = Theme.Surface; chb.ForeColor = Theme.Text; }
                        child.Invalidate();
                    }
                }
                ctl.Invalidate();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Card);
            using (var pen = new Pen(Theme.Border))
            using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10))
                g.DrawPath(pen, path);
            if (_flash is { } fc)
            {
                // highlight frame on top of the normal border, alpha falling linearly to zero
                float t = Math.Clamp((Environment.TickCount64 - _flashStart) / (float)Math.Max(1, _flashMs), 0f, 1f);
                int a = (int)(255 * (1f - t));
                if (a > 0)
                {
                    using var pen2 = new Pen(Color.FromArgb(a, fc), 2f);
                    using var path2 = Theme.RoundRect(new RectangleF(1f, 1f, Width - 2, Height - 2), 10);
                    g.DrawPath(pen2, path2);
                }
            }

            if (!string.IsNullOrEmpty(_glyph))
            {
                float k = Dpi.Of(this) / 96f;
                int isz = Ceil(26 * k);
                var iconR = new Rectangle(18, 14, isz, isz);
                using (var ap = new Pen(Theme.Accent, 1.7f))
                using (var ip = Theme.RoundRect(new RectangleF(iconR.X + 0.5f, iconR.Y + 0.5f, iconR.Width - 1, iconR.Height - 1), 6))
                    g.DrawPath(ap, ip);
                using var gf = Dpi.Font("Segoe MDL2 Assets", 10.5f);
                Ui.CenterGlyph(g, _glyph, gf, Theme.Accent, iconR);
            }
        }

        private static int Ceil(float v) => (int)Math.Ceiling(v);
    }
}
