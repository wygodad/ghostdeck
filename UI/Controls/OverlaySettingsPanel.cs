using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GhostDeck;

/// <summary>
/// Full-width gaming-overlay settings block laid out like the mockup: a "what to show" checkbox grid,
/// opacity/size sliders, layout + position + hotkey, and an options group — in two responsive columns.
/// </summary>
public sealed class OverlaySettingsPanel : Panel
{
    private readonly MainDeps _d;
    private readonly ToggleSwitch _enable, _optTop, _optClick, _optAccent, _optBold, _bgToggle, _sessPopup;
    private readonly Slider _opacity, _scale, _bgOpacity;
    private readonly SegControl _layout, _opacityPre, _scalePre, _bgOpacityPre;
    private readonly ThemedComboBox _position, _monitor, _sessSecs, _sessKeep, _lowFps;
    private readonly MonitorPicker _monitors;
    private readonly Button _bgColor, _restore;
    private static readonly int[] OpacityPresets = { 60, 75, 90, 100 };
    private static readonly int[] ScalePresets = { 90, 100, 120, 140 };
    private static readonly int[] BgOpacityPresets = { 0, 40, 70, 100 };
    private static readonly int[] SessSecsVals = { 20, 30, 40, 50, 60, 0 };   // 0 = until closed
    private static readonly int[] SessKeepVals = { 5, 10, 20, 30, 40, 50 };
    private static readonly int[] LowFpsVals = { 0, 30, 45, 60, 90, 120 };   // (#3) 0 = off
    private readonly List<(CheckItem item, OverlayMetric metric)> _metrics = new();
    private readonly List<(string text, Rectangle rect, int kind)> _texts = new();
    private readonly List<int> _dividers = new();
    private int _w;

    private static int Ceil(float v) => (int)Math.Ceiling(v);

    public OverlaySettingsPanel(MainDeps d)
    {
        _d = d;
        DoubleBuffered = true;
        var s = d.Settings;

        _enable = new ToggleSwitch { Checked = s.OverlayEnabled };
        _enable.Toggled += v => d.SetOverlay(v);
        Controls.Add(_enable);

        void AddMetric(string key, OverlayMetric m)
        {
            var it = new CheckItem(Lang.T(key), s.HasMetric(m));
            it.Toggled += v => { s.SetMetric(m, v); d.SaveSettings(); d.ApplyOverlaySettings(); };
            _metrics.Add((it, m));
            Controls.Add(it);
        }
        AddMetric("ov_m_fps", OverlayMetric.Fps);
        AddMetric("ov_m_frametime", OverlayMetric.FrameTime);
        AddMetric("ov_m_framechart", OverlayMetric.FrameChart);
        AddMetric("ov_m_temp", OverlayMetric.CpuTemp | OverlayMetric.GpuTemp);
        AddMetric("ov_m_ssd", OverlayMetric.SsdTemp);
        AddMetric("ov_m_diskwrite", OverlayMetric.DiskWrite);
        AddMetric("ov_m_rpm", OverlayMetric.CpuRpm | OverlayMetric.GpuRpm);
        AddMetric("ov_m_profile", OverlayMetric.Profile);
        AddMetric("ov_m_fanpct", OverlayMetric.FanPct);
        AddMetric("ov_m_load", OverlayMetric.CpuLoad);
        AddMetric("ov_m_gpuusage", OverlayMetric.GpuUsage);
        if (Perf.HasIgpu) AddMetric("ov_m_igpu", OverlayMetric.IgpuUsage);   // two-card laptops only
        AddMetric("ov_m_cpuclock", OverlayMetric.CpuClock);
        if (Perf.HasCpuWatts) AddMetric("ov_m_cpuwatts", OverlayMetric.CpuWatts);   // processors with energy counters only
        AddMetric("ov_m_cpuname", OverlayMetric.CpuName);
        AddMetric("ov_m_ram", OverlayMetric.Ram);
        AddMetric("ov_m_vram", OverlayMetric.Vram);
        AddMetric("ov_m_cooler", OverlayMetric.CoolerBoost);
        AddMetric("ov_m_battery", OverlayMetric.Battery);
        AddMetric("ov_m_batttime", OverlayMetric.BatteryTime);
        AddMetric("ov_m_charge", OverlayMetric.ChargeLimit);

        // Opacity & size each get BOTH quick preset chips and a free-drag slider.
        void SetOpacity(int v) { s.OverlayOpacity = v; _opacityPre!.Selected = Array.IndexOf(OpacityPresets, v); d.SaveSettings(); d.ApplyOverlaySettings(); Relayout(_w); }
        void SetScale(int v) { s.OverlayScale = v; _scalePre!.Selected = Array.IndexOf(ScalePresets, v); d.SaveSettings(); d.ApplyOverlaySettings(); Relayout(_w); }

        _opacity = new Slider(40, 100, s.OverlayOpacity, 1, "%") { ShowValue = false };
        _opacity.ValueChanged += SetOpacity;
        Controls.Add(_opacity);
        _opacityPre = new SegControl(OpacityPresets.Select(p => p + "%").ToArray(), Array.IndexOf(OpacityPresets, s.OverlayOpacity));
        _opacityPre.SelectedChanged += i => { _opacity.Value = OpacityPresets[i]; SetOpacity(OpacityPresets[i]); };
        Controls.Add(_opacityPre);

        _scale = new Slider(80, 160, s.OverlayScale, 5, "%") { ShowValue = false };
        _scale.ValueChanged += SetScale;
        Controls.Add(_scale);
        _scalePre = new SegControl(ScalePresets.Select(p => p + "%").ToArray(), Array.IndexOf(ScalePresets, s.OverlayScale));
        _scalePre.SelectedChanged += i => { _scale.Value = ScalePresets[i]; SetScale(ScalePresets[i]); };
        Controls.Add(_scalePre);

        _layout = new SegControl(new[] { Lang.T("ov_layout_card"), Lang.T("ov_layout_bar") },
            string.Equals(s.OverlayLayout, "Bar", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        _layout.SelectedChanged += i => { s.OverlayLayout = i == 1 ? "Bar" : "Card"; d.SaveSettings(); d.ApplyOverlaySettings(); };
        Controls.Add(_layout);

        _position = new ThemedComboBox();
        _position.Items.AddRange(new object[] { Lang.T("ov_pos_pick"), Lang.T("ov_pos_tl"), Lang.T("ov_pos_tr"), Lang.T("ov_pos_bl"), Lang.T("ov_pos_br") });
        _position.SelectedIndex = 0;
        _position.SelectedIndexChanged += (_, _) => { if (_position.SelectedIndex > 0) { d.SnapOverlay(_position.SelectedIndex - 1); _position.SelectedIndex = 0; } };
        Controls.Add(_position);

        // (#20) which monitor; dragging the overlay to another one changes the same setting
        _monitors = new MonitorPicker(mons => MonitorPlacement.OverlayChoices(s, mons), d.SetOverlayMonitor);
        _monitor = _monitors.Field;
        _monitors.Changed += () => { if (_w > 0) _monitor.Width = MonitorWidth(); };
        Controls.Add(_monitor);

        // Options use toggle switches (consistent with the rest of the app), not checkboxes.
        ToggleSwitch OptToggle(bool on, Action<bool> onChange) { var t = new ToggleSwitch { Checked = on }; t.Toggled += v => onChange(v); Controls.Add(t); return t; }
        _optTop = OptToggle(s.OverlayAlwaysTop, v => { s.OverlayAlwaysTop = v; d.SaveSettings(); d.ApplyOverlaySettings(); });
        _optClick = OptToggle(s.OverlayClickThrough, v => { s.OverlayClickThrough = v; d.SaveSettings(); d.ApplyOverlaySettings(); });
        _optAccent = OptToggle(s.OverlayAccentFromProfile, v => { s.OverlayAccentFromProfile = v; d.SaveSettings(); d.ApplyOverlaySettings(); });
        _optBold = OptToggle(s.OverlayBoldText, v => { s.OverlayBoldText = v; d.SaveSettings(); d.ApplyOverlaySettings(); });

        // Background: on/off toggle + colour swatch.
        _bgToggle = new ToggleSwitch { Checked = s.OverlayBgEnabled };
        _bgToggle.Toggled += v => { s.OverlayBgEnabled = v; d.SaveSettings(); d.ApplyOverlaySettings(); };
        Controls.Add(_bgToggle);

        void SetBgOpacity(int v) { s.OverlayBgOpacity = v; _bgOpacityPre!.Selected = Array.IndexOf(BgOpacityPresets, v); d.SaveSettings(); d.ApplyOverlaySettings(); Relayout(_w); }
        _bgOpacity = new Slider(0, 100, s.OverlayBgOpacity, 1, "%") { ShowValue = false };
        _bgOpacity.ValueChanged += SetBgOpacity;
        Controls.Add(_bgOpacity);
        _bgOpacityPre = new SegControl(BgOpacityPresets.Select(p => p + "%").ToArray(), Array.IndexOf(BgOpacityPresets, s.OverlayBgOpacity));
        _bgOpacityPre.SelectedChanged += i => { _bgOpacity.Value = BgOpacityPresets[i]; SetBgOpacity(BgOpacityPresets[i]); };
        Controls.Add(_bgOpacityPre);

        _bgColor = new Button { FlatStyle = FlatStyle.Flat, Text = "", TabStop = false };
        _bgColor.FlatAppearance.BorderSize = 1;
        try { _bgColor.BackColor = ColorTranslator.FromHtml(s.OverlayBgColor); } catch { _bgColor.BackColor = Color.FromArgb(0x16, 0x18, 0x1D); }
        _bgColor.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = _bgColor.BackColor, FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _bgColor.BackColor = dlg.Color;
                s.OverlayBgColor = ColorTranslator.ToHtml(dlg.Color);
                d.SaveSettings(); d.ApplyOverlaySettings();
            }
        };
        Controls.Add(_bgColor);

        // Game-session report: popup after a game exits + how many sessions Status → Gaming keeps.
        // Lives here (not under Notifications) because it belongs to the gaming feature set.
        _sessPopup = new ToggleSwitch { Checked = s.SessionPopupEnabled };
        _sessPopup.Toggled += v => { s.SessionPopupEnabled = v; d.SaveSettings(); };
        Controls.Add(_sessPopup);
        _sessSecs = new ThemedComboBox { Width = 190 };
        _sessSecs.Items.AddRange(SessSecsVals.Select(x => (object)(x == 0 ? Lang.T("sess_always") : x + " s")).ToArray());
        _sessSecs.SelectedIndex = Math.Max(0, Array.IndexOf(SessSecsVals, s.SessionPopupSeconds));
        _sessSecs.SelectedIndexChanged += (_, _) => { s.SessionPopupSeconds = SessSecsVals[Math.Max(0, _sessSecs.SelectedIndex)]; d.SaveSettings(); };
        Controls.Add(_sessSecs);
        _sessKeep = new ThemedComboBox { Width = 190 };
        _sessKeep.Items.AddRange(SessKeepVals.Select(x => (object)x.ToString()).ToArray());
        _sessKeep.SelectedIndex = Math.Max(0, Array.IndexOf(SessKeepVals, s.GameSessionKeep));
        _sessKeep.SelectedIndexChanged += (_, _) => { s.GameSessionKeep = SessKeepVals[Math.Max(0, _sessKeep.SelectedIndex)]; d.SaveSettings(); d.SettingsChanged(); };
        Controls.Add(_sessKeep);

        // (#3) low-FPS alert threshold; the alert itself runs in the tray off the FPS monitor's tick
        _lowFps = new ThemedComboBox { Width = 190 };
        _lowFps.Items.AddRange(LowFpsVals.Select(x => (object)(x == 0 ? Lang.T("gen_off") : x + " FPS")).ToArray());
        _lowFps.SelectedIndex = Math.Max(0, Array.IndexOf(LowFpsVals, s.LowFpsAlert));
        _lowFps.SelectedIndexChanged += (_, _) => { s.LowFpsAlert = LowFpsVals[Math.Max(0, _lowFps.SelectedIndex)]; d.SaveSettings(); };
        Controls.Add(_lowFps);

        _restore = new Button { Text = Lang.T("ov_restore"), AutoSize = false };
        Ui.StyleGhost(_restore);
        _restore.Click += (_, _) => { s.RestoreOverlayDefaults(); d.SaveSettings(); d.ApplyOverlaySettings(); RefreshFromSettings(); Relayout(_w); };
        Controls.Add(_restore);
    }

    public void SyncMonitors() => _monitors.Sync();

    private int _monitorMax;   // the column's width
    private int MonitorWidth() => Math.Min(_monitorMax, Math.Max(Ceil(170 * Dpi.Of(this) / 96f), _monitor.PreferredFieldWidth));

    // Reflect the current settings onto every control (after "restore defaults").
    private void RefreshFromSettings()
    {
        SyncMonitors();
        var s = _d.Settings;
        foreach (var (item, m) in _metrics) item.Checked = s.HasMetric(m);
        _opacity.Value = s.OverlayOpacity; _opacityPre.Selected = Array.IndexOf(OpacityPresets, s.OverlayOpacity);
        _scale.Value = s.OverlayScale; _scalePre.Selected = Array.IndexOf(ScalePresets, s.OverlayScale);
        _layout.Selected = string.Equals(s.OverlayLayout, "Bar", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        _optTop.Checked = s.OverlayAlwaysTop; _optClick.Checked = s.OverlayClickThrough; _optAccent.Checked = s.OverlayAccentFromProfile;
        _optBold.Checked = s.OverlayBoldText;
        _bgToggle.Checked = s.OverlayBgEnabled;
        _bgOpacity.Value = s.OverlayBgOpacity; _bgOpacityPre.Selected = Array.IndexOf(BgOpacityPresets, s.OverlayBgOpacity);
        try { _bgColor.BackColor = ColorTranslator.FromHtml(s.OverlayBgColor); } catch { }
        _sessPopup.Checked = s.SessionPopupEnabled;
        _sessSecs.SelectedIndex = Math.Max(0, Array.IndexOf(SessSecsVals, s.SessionPopupSeconds));
        _sessKeep.SelectedIndex = Math.Max(0, Array.IndexOf(SessKeepVals, s.GameSessionKeep));
        _lowFps.SelectedIndex = Math.Max(0, Array.IndexOf(LowFpsVals, s.LowFpsAlert));
    }

    // Fully DPI-aware: every offset is scaled by the current display scaling, and captions/labels are
    // built into the draw list here so nothing overlaps at 100% / 125% / 150% etc.
    public void Relayout(int width)
    {
        _w = width; Width = width;
        _texts.Clear(); _dividers.Clear();
        float k = Dpi.Of(this) / 96f;
        int pad = Ceil(22 * k), colGap = Ceil(40 * k), capH = Ceil(20 * k), gap = Ceil(24 * k), blockGap = Ceil(24 * k);
        var s = _d.Settings;

        // header: the switch and its caption on the title's middle line, the caption as wide as its text
        int hy = Ceil(22 * k);
        int headerH = Math.Max(_enable.Height, Ceil(30 * k));
        _enable.Location = new Point(width - pad - _enable.Width, hy + (headerH - _enable.Height) / 2);
        int showW;
        using (var showF = Dpi.Font("Segoe UI", 10f)) showW = TextRenderer.MeasureText(Lang.T("ov_show"), showF).Width + Ceil(4 * k);
        int showX = _enable.Left - Ceil(10 * k) - showW;
        _texts.Add((Lang.T("overlay_title"), new Rectangle(pad + Ceil(42 * k), hy - Ceil(2 * k), Math.Max(Ceil(120 * k), showX - pad - Ceil(52 * k)), headerH), 0));
        _texts.Add((Lang.T("ov_show"), new Rectangle(showX, hy, showW, headerH), 4));
        int y = hy + headerH + Ceil(14 * k);
        _dividers.Add(y); y += Ceil(18 * k);

        // "what to show" checkbox grid
        _texts.Add((Lang.T("ov_metrics"), new Rectangle(pad, y, Ceil(300 * k), capH), 1));
        int gridTop = y + Ceil(28 * k);
        // as many columns as the longest metric name allows, so no name ends in "..."
        int itemW = Math.Max(Ceil(200 * k), _metrics.Count == 0 ? 0 : _metrics.Max(m => m.item.PreferredWidth) + Ceil(14 * k));
        int cols = Math.Max(1, (width - pad * 2) / itemW);
        int cellW = (width - pad * 2) / cols;
        int itemH = Ceil(30 * k), rowH = itemH + Ceil(6 * k);
        for (int i = 0; i < _metrics.Count; i++)
        {
            int c = i % cols, r = i / cols;
            _metrics[i].item.SetBounds(pad + c * cellW, gridTop + r * rowH, cellW - Ceil(14 * k), itemH);
        }
        int rows = (int)Math.Ceiling(_metrics.Count / (double)cols);
        y = gridTop + rows * rowH + Ceil(12 * k);
        _dividers.Add(y); y += Ceil(18 * k);

        // two columns
        int colW = (width - pad * 2 - colGap) / 2;
        int leftX = pad, rightX = pad + colW + colGap;
        int sliderH = Ceil(22 * k), segH = Ceil(34 * k);
        int yL = y, yR = y;

        int presetH = Ceil(30 * k), presetW = Ceil(210 * k), capGap = Ceil(6 * k);

        // opacity (left) & size (right): caption + preset chips + free slider
        _texts.Add(($"{Lang.T("ov_opacity")} - {s.OverlayOpacity}%", new Rectangle(leftX, yL, colW, capH), 2)); yL += capH + capGap;
        _texts.Add(($"{Lang.T("ov_scale")} - {s.OverlayScale}%", new Rectangle(rightX, yR, colW, capH), 2)); yR += capH + capGap;
        _opacityPre.SetBounds(leftX, yL, presetW, presetH); yL += presetH + Ceil(8 * k);
        _scalePre.SetBounds(rightX, yR, presetW, presetH); yR += presetH + Ceil(8 * k);
        _opacity.SetBounds(leftX, yL, colW, sliderH); yL += sliderH + blockGap;
        _scale.SetBounds(rightX, yR, colW, sliderH); yR += sliderH + blockGap;

        // layout (left) & position (right)
        _texts.Add((Lang.T("ov_layout"), new Rectangle(leftX, yL, colW, capH), 2)); yL += capH + capGap;
        _texts.Add((Lang.T("ov_position"), new Rectangle(rightX, yR, colW, capH), 2)); yR += capH + capGap;
        _layout.SetBounds(leftX, yL, Ceil(210 * k), segH); yL += segH + blockGap;
        _position.SetBounds(rightX, yR, Ceil(170 * k), _position.Height);
        _texts.Add((Lang.T("ov_drag_hint"), new Rectangle(rightX + Ceil(184 * k), yR, colW - Ceil(184 * k), Math.Max(_position.Height, capH)), 3));
        yR += Math.Max(_position.Height, Ceil(30 * k)) + blockGap;

        // monitor (right): the list, and under it what happens when that monitor is not there
        _texts.Add((Lang.T("ov_monitor"), new Rectangle(rightX, yR, colW, capH), 2)); yR += capH + capGap;
        _monitorMax = colW;
        _monitor.SetBounds(rightX, yR, MonitorWidth(), _monitor.Height);
        yR += Math.Max(_monitor.Height, Ceil(30 * k)) + capGap;
        using (var hintF = Dpi.Font("Segoe UI", 9f))
        {
            int hintH = TextRenderer.MeasureText(Lang.T("ov_mon_hint"), hintF, new Size(colW, 0), TextFormatFlags.WordBreak).Height + Ceil(4 * k);
            _texts.Add((Lang.T("ov_mon_hint"), new Rectangle(rightX, yR, colW, hintH), 6));
            yR += hintH + blockGap;
        }

        // background (left): toggle + colour swatch + label
        _texts.Add((Lang.T("ov_bg"), new Rectangle(leftX, yL, colW, capH), 2)); yL += capH + capGap;
        int bgRowH = Math.Max(_bgToggle.Height, Ceil(28 * k)), swW = Ceil(52 * k), swH = Ceil(28 * k);
        _bgToggle.Location = new Point(leftX, yL + (bgRowH - _bgToggle.Height) / 2);
        _bgColor.SetBounds(leftX + _bgToggle.Width + Ceil(16 * k), yL + (bgRowH - swH) / 2, swW, swH);
        _texts.Add((Lang.T("ov_bg_color"), new Rectangle(_bgColor.Right + Ceil(12 * k), yL, colW, bgRowH), 5));
        yL += bgRowH + Ceil(12 * k);
        // background opacity (independent of content) — preset chips + free-drag slider
        _texts.Add(($"{Lang.T("ov_bg_opacity")} - {s.OverlayBgOpacity}%", new Rectangle(leftX, yL, colW, capH), 2)); yL += capH + capGap;
        _bgOpacityPre.SetBounds(leftX, yL, presetW, presetH); yL += presetH + Ceil(8 * k);
        _bgOpacity.SetBounds(leftX, yL, colW, sliderH); yL += sliderH + blockGap;

        // options group (right) — toggle rows: label left, switch right
        _texts.Add((Lang.T("ov_options"), new Rectangle(rightX, yR, colW, capH), 1)); yR += capH + capGap;
        int oy = yR;
        void OptRow(ToggleSwitch t, string label)
        {
            int rh = Math.Max(t.Height, capH);
            t.Location = new Point(rightX + colW - t.Width, oy + (rh - t.Height) / 2);
            _texts.Add((label, new Rectangle(rightX, oy, colW - t.Width - Ceil(10 * k), rh), 5));
            oy += rh + Ceil(12 * k);
        }
        OptRow(_optTop, Lang.T("ov_ontop"));
        OptRow(_optClick, Lang.T("ov_lock_row"));
        OptRow(_optAccent, Lang.T("ov_accent"));
        OptRow(_optBold, Lang.T("ov_bold"));
        yR = oy;

        // ---- game-session report section (full width, under both columns) ----
        int sy = Math.Max(yL, yR) + Ceil(6 * k);
        _dividers.Add(sy); sy += Ceil(16 * k);
        _texts.Add((Lang.T("gm_sess_title"), new Rectangle(pad, sy, width - pad * 2, capH), 1));
        sy += capH + capGap;
        // what the feature does - without this nobody discovers the popup / session history
        var descFont = Dpi.Font("Segoe UI", 9f);
        int descW = width - pad * 2;
        int descH = TextRenderer.MeasureText(Lang.T("set_sess_desc"), descFont, new Size(descW, 0),
            TextFormatFlags.WordBreak).Height + Ceil(4 * k);
        descFont.Dispose();
        _texts.Add((Lang.T("set_sess_desc"), new Rectangle(pad, sy, descW, descH), 6));
        sy += descH + Ceil(10 * k);
        void SessRow(Control c, string label)
        {
            int rh = Math.Max(c.Height, capH);
            c.Location = new Point(width - pad - c.Width, sy + (rh - c.Height) / 2);
            _texts.Add((label, new Rectangle(pad, sy, width - pad * 2 - c.Width - Ceil(10 * k), rh), 5));
            sy += rh + Ceil(12 * k);
        }
        SessRow(_sessPopup, Lang.T("set_sess_popup"));
        SessRow(_sessSecs, Lang.T("set_sess_secs"));
        SessRow(_sessKeep, Lang.T("set_sess_keep"));

        // ---- low-FPS alert (#3): caption, the threshold row, one help line ----
        sy += Ceil(2 * k);
        _dividers.Add(sy); sy += Ceil(16 * k);
        _texts.Add((Lang.T("lfa_title"), new Rectangle(pad, sy, width - pad * 2, capH), 1));
        sy += capH + capGap;
        _lowFps.Width = Math.Max(_sessSecs.Width, _lowFps.PreferredFieldWidth);
        SessRow(_lowFps, Lang.T("lfa_row"));
        using (var helpFont = Dpi.Font("Segoe UI", 9f))
        {
            int helpH = TextRenderer.MeasureText(Lang.T("lfa_desc"), helpFont, new Size(descW, 0),
                TextFormatFlags.WordBreak).Height + Ceil(4 * k);
            _texts.Add((Lang.T("lfa_desc"), new Rectangle(pad, sy - Ceil(4 * k), descW, helpH), 6));
            sy += helpH + Ceil(4 * k);
        }

        // restore-defaults button, bottom-right
        int by = sy + Ceil(4 * k);
        _restore.SetBounds(width - pad - Ceil(190 * k), by, Ceil(190 * k), Ceil(34 * k));
        Height = by + Ceil(34 * k) + pad;
        Invalidate();
    }

    // Pull control states from settings so this panel stays in sync when the overlay is toggled
    // elsewhere (Scenarios brick, tray menu, hotkey). Checked/value setters don't fire events.
    public void SyncFromSettings()
    {
        var s = _d.Settings;
        SyncMonitors();
        _enable.Checked = s.OverlayEnabled;
        foreach (var (item, metric) in _metrics) item.Checked = s.HasMetric(metric);
        _optTop.Checked = s.OverlayAlwaysTop;
        _optClick.Checked = s.OverlayClickThrough;
        _optAccent.Checked = s.OverlayAccentFromProfile;
        _optBold.Checked = s.OverlayBoldText;
        Invalidate();
    }

    public void ApplyThemeColors()
    {
        BackColor = Theme.Card;
        foreach (Control c in Controls)
        {
            if (c is ThemedComboBox) c.Invalidate();   // reads the theme when it paints
            c.Invalidate();
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Card);
        float k = Dpi.Of(this) / 96f;
        int pad = Ceil(22 * k);
        using (var pen = new Pen(Theme.Border))
        using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 12))
            g.DrawPath(pen, path);

        var acc = Theme.Accent;
        int isz = Ceil(26 * k);
        var iconR = new Rectangle(pad, Ceil(20 * k), isz, isz);
        using (var pen = new Pen(acc, 1.7f))
        using (var ip = Theme.RoundRect(new RectangleF(iconR.X + 0.5f, iconR.Y + 0.5f, iconR.Width - 1, iconR.Height - 1), 6))
            g.DrawPath(pen, ip);
        using (var gf = Dpi.Font("Segoe UI Symbol", 11f)) Ui.CenterGlyph(g, "▦", gf, acc, iconR);

        foreach (var (text, rect, kind) in _texts)
        {
            var (font, color, flags) = kind switch
            {
                0 => (Dpi.Font("Segoe UI", 13.5f, FontStyle.Bold), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left),
                1 => (Dpi.Font("Segoe UI", 9.5f, FontStyle.Bold), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left),
                3 => (Dpi.Font("Segoe UI", 9f), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left),
                4 => (Dpi.Font("Segoe UI", 10f), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right),
                5 => (Dpi.Font("Segoe UI", 10.5f), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis),   // dpi-ok: metric names in the overlay list rows; last resort for a very long translation
                6 => (Dpi.Font("Segoe UI", 9f), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak),
                _ => (Dpi.Font("Segoe UI", 10f), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left),
            };
            TextRenderer.DrawText(g, text, font, rect, color, flags);
            font.Dispose();
        }

        using var dp = new Pen(Theme.Border);
        foreach (int dy in _dividers) g.DrawLine(dp, pad, dy, Width - pad, dy);
    }
}
