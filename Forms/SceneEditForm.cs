namespace GhostDeck;

/// <summary>
/// (#21) Scene editor, as a GhostDeck card: name + icon, then one row per orchestrated setting.
/// Each row has a switch ("set this") and a value picker - rows left off stay null on the
/// SceneDef, meaning the scene leaves that setting alone. Rows for hardware the model lacks
/// (curve tables, keyboard backlight, webcam) are simply not shown.
///
/// The card is a layered window, so everything is painted and hit-tested here: the switches,
/// the pickers (segments when every choice fits side by side, otherwise a select field that
/// opens a <see cref="CardPopupList"/>), and the frames of the two text fields. The text
/// itself is typed into real text boxes riding over those frames (<see cref="CardTextHost"/>).
/// Touching a picker of a row that is off switches the row on - one click, not two.
/// Keyboard: Enter saves, Esc cancels, Tab moves between the text fields; with the card
/// itself focused ↑/↓ pick a row, Space flips its switch, ←/→ change its value.
/// </summary>
public sealed class SceneEditForm : GhostCardForm
{
    private sealed class RowDef
    {
        public required string Label { get; init; }
        public required string[] Items { get; init; }
        public required Action<bool, int> Commit { get; init; }
        public bool On { get; set; }
        public int Sel { get; set; }
        /// <summary>
        /// Optional icon per item (the profile row shows the scenario icons); the flag says the
        /// icon sits on the selection fill, where it has to be white.
        /// </summary>
        public Func<int, Action<Graphics, RectangleF, bool>?>? Icon { get; init; }
        /// <summary>The crosshair row: its choices open as tiles. The first tile stands for "not set", the item i is tile i + 1.</summary>
        public List<CrosshairGrid.Tile>? Tiles { get; init; }
    }

    private enum ZoneKind { Toggle, Cell, Select, Name, Glyph, Color }
    private readonly record struct Zone(Rectangle R, ZoneKind Kind, int Row, int Idx);

    private readonly SceneDef _scene;
    private readonly AppSettings _s;
    private readonly bool _allowDelete;
    private readonly CrosshairThumbs _thumbs = new();
    private RowDef? _crossRow;
    private string? _color;                    // "#RRGGBB"; an older scene without one stays without until a colour is picked
    private readonly List<RowDef> _rows = new();
    private readonly List<Zone> _zones = new();
    private CardTextHost? _nameHost, _glyphHost;
    private Rectangle _nameRect, _glyphRect;   // text areas of the two fields, window coordinates
    private int _kbRow = -1;                   // keyboard row; its marker appears only once the arrows are used
    private bool _armed, _nameMissing;

    /// <summary>Set when the user pressed the delete button (only offered for existing scenes).</summary>
    public bool DeleteRequested { get; private set; }

    public SceneEditForm(MainDeps d, SceneDef scene, bool allowDelete = false)
        : base("//SCENE", Lang.T(allowDelete ? "scene_edit_title" : "scene_add"), Lang.T("scene_hint_unchecked"),
               Lang.T("set_save"), Lang.T("gen_cancel"), () => { })
    {
        _scene = scene;
        _s = d.Settings;
        _allowDelete = allowDelete;
        _color = scene.Color ?? (allowDelete ? null : NewColor);

        var order = Profiles.Shown;   // the list and its lookups read ONE array - see Profiles.Shown
        int profSel = Math.Max(0, Array.FindIndex(order, id => Profiles.Get(id).Key == scene.Profile));
        _rows.Add(new RowDef
        {
            Label = Lang.T("sc_profile"), Items = order.Select(id => Profiles.Get(id).Label).ToArray(),
            On = scene.Profile != null, Sel = profSel,
            Commit = (on, i) => _scene.Profile = on ? Profiles.Get(order[i]).Key : null,
            Icon = i => (g, r, onFill) => IconPainter.Scenario(g, order[i], r, onFill ? Color.White : d.ColorOf(order[i]), 1.6f * UiScale),
        });

        // "on" / "off" are lower-case words in the status texts they come from; a picker cell is a caption
        static string Cap(string t) => t.Length == 0 ? t : char.ToUpper(t[0], Lang.Culture) + t[1..];
        var onOff = new[] { Cap(Lang.T("st_on")), Cap(Lang.T("st_off")) };

        if (d.HasFanCurve())
        {
            var curveItems = new List<string> { Lang.T("fc_preset_auto") };
            curveItems.AddRange(d.Settings.CurvePresets.Select(p => p.Name));
            int cSel = scene.CurvePreset is { Length: > 0 } cp ? Math.Max(0, curveItems.IndexOf(cp)) : 0;
            Row(Lang.T("fc_title"), curveItems.ToArray(), scene.CurvePreset != null, cSel,
                (on, i) => _scene.CurvePreset = !on ? null : i == 0 ? "" : curveItems[i]);
        }

        // the turbo row follows the Windows plan, not the EC: offered whenever the plan's boost
        // setting can be read, and "Off" first-picked because switching turbo off is why a scene has it
        if (PowerPlan.TryGetActiveScheme(out var plan) && PowerPlan.TryReadBoost(plan, out _, out _))
            Row(Lang.T("pw_turbo_label"), onOff, scene.Turbo != null, scene.Turbo == true ? 0 : 1,
                (on, i) => _scene.Turbo = on ? i == 0 : null);

        var rates = Display.SupportedRates();
        if (rates.Count > 0)
        {
            int rSel = scene.RefreshHz is { } hz ? Math.Max(0, rates.IndexOf(hz)) : rates.Count - 1;
            Row(Lang.T("ref_title"), rates.Select(r => r + " Hz").ToArray(), scene.RefreshHz != null, rSel,
                (on, i) => { _scene.RefreshHz = on ? rates[i] : null; _scene.RefreshTarget = on ? Display.TargetPath() : null; });
        }

        if (Brightness.Supported)
        {
            var briVals = Enumerable.Range(1, 20).Select(i => i * 5).ToArray();   // 5..100 %
            int bSel = Math.Clamp((int)Math.Round((scene.BrightnessPct ?? 50) / 5.0) - 1, 0, briVals.Length - 1);
            Row(Lang.T("bri_title"), briVals.Select(v => v + " %").ToArray(), scene.BrightnessPct != null, bSel,
                (on, i) => _scene.BrightnessPct = on ? briVals[i] : null);
        }

        if (Hdr.Supported())
            Row("HDR", onOff, scene.Hdr != null, scene.Hdr == true ? 0 : 1, (on, i) => _scene.Hdr = on ? i == 0 : null);

        Row(Lang.T("overlay_title"), onOff, scene.Overlay != null, scene.Overlay == false ? 1 : 0,
            (on, i) => _scene.Overlay = on ? i == 0 : null);

        // MSI True Color (roadmap #119): the row exists when the application is installed, whatever
        // its version; a switched-off row = the scene leaves the profile alone. Names are True
        // Color's own (product names), so they stay untranslated.
        if (TrueColor.Detect(d.Settings.TrueColorUserVerified).Installed)
        {
            var tcIds = TrueColor.Profiles.Select(p => p.Id).ToArray();
            int tSel = scene.TrueColor is { } stc ? Math.Max(0, Array.IndexOf(tcIds, stc)) : 0;
            Row(Lang.T("tc_title"), TrueColor.Profiles.Select(p => p.Name).ToArray(), scene.TrueColor != null, tSel,
                (on, i) => _scene.TrueColor = on ? tcIds[i] : null);
        }

        // the crosshair: on with the current look, off, or on with one of the saved presets
        var chItems = new List<string> { onOff[0], onOff[1] };
        var chPresets = d.Settings.CrosshairPresets.Select(p => p.Name).ToList();
        chItems.AddRange(chPresets);
        int xSel = 0;
        if (scene.Crosshair == false) xSel = 1;
        else if (scene.Crosshair == true && scene.CrosshairPreset is { Length: > 0 } scp)
        {
            int pi = chPresets.FindIndex(n => n.Equals(scp, StringComparison.OrdinalIgnoreCase));
            if (pi >= 0) xSel = 2 + pi;
        }
        var chTiles = new List<CrosshairGrid.Tile>
        {
            new(Lang.T("gr_ch_unset"), null),
            new(onOff[0] + " " + Lang.T("ch_preset_custom"), d.Settings.Crosshair),
            new(onOff[1], null, Off: true),
        };
        chTiles.AddRange(d.Settings.CrosshairPresets.Select(p => new CrosshairGrid.Tile(p.Name, p)));
        _rows.Add(_crossRow = new RowDef
        {
            Label = Lang.T("ch_title"), Items = chItems.ToArray(), On = scene.Crosshair != null, Sel = xSel, Tiles = chTiles,
            Icon = i => chTiles[i + 1].Look is { } look ? (g, r, _) => _thumbs.Draw(g, look, r, UiScale) : null,
            Commit = (on, i) =>
            {
                _scene.Crosshair = on ? i != 1 : null;
                _scene.CrosshairPreset = on && i >= 2 ? chPresets[i - 2] : null;
            },
        });

        // The three presets plus, when one is in play, the custom threshold: the scene the user is
        // editing may already carry one, or their current setting may be custom - either way it has
        // to be selectable here, or saving the scene would silently round it to a preset.
        var chargeList = new List<int> { 0, 60, 80, 100 };
        int chargeExtra = scene.ChargeLimit is { } sc && !AppSettings.ChargeVerified(sc) && sc != 0 ? sc
                        : AppSettings.ChargeManaged(d.Settings.ChargeLimit) && !AppSettings.ChargeVerified(d.Settings.ChargeLimit) ? d.Settings.ChargeLimit
                        : 0;
        if (chargeExtra != 0) chargeList.Add(chargeExtra);
        int[] chargeVals = chargeList.ToArray();
        int chSel = scene.ChargeLimit is { } cl ? Math.Max(0, Array.IndexOf(chargeVals, cl)) : 2;
        Row(Lang.T("st_charge"), chargeVals.Select(v => v == 0 ? Lang.T("gen_off_short") : v + "%").ToArray(), scene.ChargeLimit != null, chSel,
            (on, i) => _scene.ChargeLimit = on ? chargeVals[i] : null);

        if (d.KbdLevel() >= 0)
            Row(Lang.T("kbd_title"), new[] { Lang.T("kbd_off"), Lang.T("kbd_low"), Lang.T("kbd_mid"), Lang.T("kbd_high") },
                scene.KbdLight != null, scene.KbdLight ?? 0, (on, i) => _scene.KbdLight = on ? i : null);

        if (d.WebcamState() >= 0)
            Row(Lang.T("webcam_title"), onOff, scene.Webcam != null, scene.Webcam == false ? 1 : 0,
                (on, i) => _scene.Webcam = on ? i == 0 : null);

        if (d.MicState() >= 0)
            Row(Lang.T("mic_title"), onOff, scene.Mic != null, scene.Mic == true ? 0 : 1,
                (on, i) => _scene.Mic = on ? i == 0 : null);

        Row(Lang.T("winlock_title"), onOff, scene.WinLock != null, scene.WinLock == true ? 0 : 1,
            (on, i) => _scene.WinLock = on ? i == 0 : null);

        if (d.TouchpadState() >= 0)
            Row(Lang.T("tp_title"), onOff, scene.Touchpad != null, scene.Touchpad == false ? 1 : 0,
                (on, i) => _scene.Touchpad = on ? i == 0 : null);

        Row(Lang.T("cooler_boost"), onOff, scene.FanBoost != null, scene.FanBoost == true ? 0 : 1,
            (on, i) => _scene.FanBoost = on ? i == 0 : null);
    }

    private void Row(string label, string[] items, bool set, int sel, Action<bool, int> commit) =>
        _rows.Add(new RowDef { Label = label, Items = items, On = set, Sel = Math.Clamp(sel, 0, items.Length - 1), Commit = commit });

    // ---------------- adding, changing and deleting a scene, for every place that offers it ----------------

    /// <summary>
    /// Opens the editor over a window and puts the result into the settings: a new scene at the
    /// end of the list, a changed one in its place, a deleted one out of it. Null = cancelled.
    /// </summary>
    public static (SceneDef Scene, bool Deleted)? Edit(MainDeps d, SceneDef? existing, Form? owner)
    {
        var copy = existing?.Clone() ?? new SceneDef();
        using var dlg = new SceneEditForm(d, copy, allowDelete: existing != null);
        if (dlg.ShowOver(owner) != DialogResult.OK) return null;
        if (dlg.DeleteRequested && existing != null) { Delete(d, existing); return (existing, true); }
        int i = existing == null ? -1 : d.Settings.Scenes.FindIndex(x => x.Id == existing.Id);
        if (i >= 0) d.Settings.Scenes[i] = copy; else d.Settings.Scenes.Add(copy);
        d.SaveSettings();
        d.SettingsChanged();   // tray submenu + per-scene hotkeys follow the edit
        return (copy, false);
    }

    /// <summary>Takes a scene off the list with its hotkey; a game that used it stays on the games list with nothing picked.</summary>
    public static void Delete(MainDeps d, SceneDef s)
    {
        d.Settings.Scenes.RemoveAll(x => x.Id == s.Id);
        d.Settings.Hotkeys.Remove(s.HotkeyKey);
        d.Settings.TidyGameRules();
        d.SaveSettings();
        d.SettingsChanged();
    }

    /// <summary>The colour a new scene starts with.</summary>
    private const string NewColor = "#3C7DFF";

    protected override void Dispose(bool disposing)
    {
        if (disposing) _thumbs.Dispose();
        base.Dispose(disposing);
    }

    // ---------------- card hooks ----------------

    protected override int CardWidth => 600;

    protected override string AuxLabel => !_allowDelete ? "" : Lang.T(_armed ? "scene_del_arm" : "scene_delete");
    protected override Color AuxColor => _armed ? Amber : SoftRed;

    /// <summary>Two-step delete, no popup: the first click arms the button, the second one deletes.</summary>
    protected override void AuxClick()
    {
        if (!_armed) { _armed = true; Rerender(); return; }
        DeleteRequested = true;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override bool Acknowledge()
    {
        string n = (_nameHost?.Box.Text ?? _scene.Name).Trim();
        if (n.Length == 0)
        {
            // a scene needs a name: mark the field and put the caret there instead of closing
            _nameMissing = true;
            Rerender();
            FocusField(_nameHost);
            return false;
        }
        _scene.Name = n;
        _scene.Glyph = (_glyphHost?.Box.Text ?? _scene.Glyph).Trim();
        _scene.Color = _color;
        foreach (var r in _rows) r.Commit(r.On, r.Sel);
        DialogResult = DialogResult.OK;
        return true;
    }

    protected override void CreateTextFields()
    {
        _nameHost = AddTextField(_scene.Name, HorizontalAlignment.Left, () => _nameRect);
        _glyphHost = AddTextField(_scene.Glyph, HorizontalAlignment.Center, () => _glyphRect);
        // the chip beside the colours shows the name and the icon as they are typed
        _nameHost.Box.TextChanged += (_, _) => { _nameMissing = false; Rerender(); };
        _glyphHost.Box.TextChanged += (_, _) => Rerender();
    }

    private static int Ce(float v) => (int)Math.Ceiling(v);
    private static int CapH(float k) => Ce(15 * k);
    private static int FieldH(float k) => Ce(36 * k);
    private static int SwatchH(float k) => Ce(26 * k);
    private static int NameBlockH(float k) => CapH(k) + Ce(6 * k) + FieldH(k) + Ce(12 * k) + CapH(k) + Ce(6 * k) + SwatchH(k) + Ce(14 * k);

    /// <summary>Rows shrink a little on a low screen so the whole card always fits.</summary>
    private int RowH(float k)
    {
        int screenH = Screen.FromRectangle(HostWindow?.Bounds ?? Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1600, 900)).WorkingArea.Height;
        int roomForRows = screenH - Ce(389 * k);   // header, heading, hint, name and colour blocks, buttons, margins
        return Math.Clamp(roomForRows / Math.Max(1, _rows.Count), Ce(32 * k), Ce(40 * k));
    }

    protected override int MeasureContent(Graphics g, float k, int width) => NameBlockH(k) + _rows.Count * RowH(k) + Ce(4 * k);

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        _zones.Clear();
        Rectangle Win(Rectangle r) => new(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height);
        using var whiteB = new SolidBrush(White);
        using var mutedB = new SolidBrush(Muted);
        using var hair = new Pen(Color.FromArgb(22, 243, 247, 255), 1f);

        // ---- name + icon: caption above, field below ----
        string capGlyph = Lang.T("scene_glyph");
        int glyphW = Ce(56 * k), capGlyphW = Ce(g.MeasureString(Lang.Upper(capGlyph), CaptionFont).Width);
        int glyphX = area.Right - Math.Max(glyphW, capGlyphW);
        int fy = area.Y + CapH(k) + Ce(6 * k), fh = FieldH(k);
        PaintCaption(g, Lang.T("scene_name"), area.X, area.Y);
        PaintCaption(g, capGlyph, glyphX, area.Y);
        var nameField = new Rectangle(area.X, fy, glyphX - Ce(20 * k) - area.X, fh);
        var glyphField = new Rectangle(glyphX, fy, glyphW, fh);
        _nameRect = Win(PaintField(g, nameField, IsFocused(_nameHost), _nameMissing));
        _glyphRect = Win(PaintField(g, glyphField, IsFocused(_glyphHost), padX: 6));
        _zones.Add(new Zone(Win(nameField), ZoneKind.Name, -1, 0));
        _zones.Add(new Zone(Win(glyphField), ZoneKind.Glyph, -1, 0));

        // ---- colour: the palette, and the scene as its chip looks on the games list ----
        int cy = fy + fh + Ce(12 * k), sy = cy + CapH(k) + Ce(6 * k), sw = SwatchH(k), sg = Ce(5 * k);
        PaintCaption(g, Lang.T("ch_color"), area.X, cy);
        for (int i = 0; i < Profiles.Palette.Length; i++)
        {
            string hex = Profiles.Palette[i];
            var rc = new Rectangle(area.X + i * (sw + sg), sy, sw, sw);
            bool sel = hex.Equals(_color, StringComparison.OrdinalIgnoreCase), hot = HotZone == _zones.Count;
            using (var p = RoundPath(new RectangleF(rc.X + 1, rc.Y + 1, rc.Width - 2, rc.Height - 2), Ce(5 * k)))
            {
                using var b = new SolidBrush(ColorTranslator.FromHtml(hex));
                g.FillPath(b, p);
                if (sel || hot) { using var pen = new Pen(Color.FromArgb(sel ? 255 : 130, 255, 255, 255), Math.Max(1.5f, (sel ? 2.4f : 1.4f) * k)); g.DrawPath(pen, p); }
            }
            _zones.Add(new Zone(Win(rc), ZoneKind.Color, -1, i));
        }
        int chipX = area.X + Profiles.Palette.Length * (sw + sg) + Ce(10 * k);
        PaintChip(g, new Rectangle(chipX, sy, area.Right - chipX, sw), k);

        // ---- rows: [switch] label ........ [picker] ----
        int rowH = RowH(k), y0 = area.Y + NameBlockH(k);
        int tgW = Ce(40 * k), tgH = Ce(22 * k), labelX = area.X + tgW + Ce(12 * k);
        int pickW = Ce(250 * k), pickX = area.Right - pickW, inset = Ce(3 * k);
        int trackH = Math.Min(Ce(32 * k), rowH - Ce(6 * k));
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            int y = y0 + i * rowH;
            g.DrawLine(hair, area.X, y, area.Right, y);

            PaintSwitch(g, new Rectangle(area.X, y + (rowH - tgH) / 2, tgW, tgH), row.On);
            // the whole left part of the row flips the switch - a bigger target than the knob
            _zones.Add(new Zone(Win(new Rectangle(area.X, y, pickX - Ce(8 * k) - area.X, rowH)), ZoneKind.Toggle, i, 0));
            g.DrawString(row.Label, LabelFont, row.On ? whiteB : mutedB, new RectangleF(labelX, y, pickX - Ce(12 * k) - labelX, rowH), LeftText);

            var track = new Rectangle(pickX, y + (rowH - trackH) / 2, pickW, trackH);
            int n = row.Items.Length;
            int cellW = (pickW - inset * 2) / Math.Max(1, n);
            bool segments = row.Tiles == null && n is >= 2 and <= 4 && row.Items.All(t => g.MeasureString(t, CellFont).Width + 8 * k <= cellW);
            if (segments)
            {
                PaintTrack(g, track, row.On, kbFocus: i == _kbRow);
                for (int j = 0; j < n; j++)
                {
                    var rc = new Rectangle(track.X + inset + j * cellW, track.Y + inset, cellW, trackH - inset * 2);
                    PaintCell(g, rc, row.Items[j], row.Sel == j, row.On, HotZone == _zones.Count);
                    _zones.Add(new Zone(Win(rc), ZoneKind.Cell, i, j));
                }
            }
            else
            {
                // the crosshair row says in words that the scene leaves the crosshair alone
                bool unset = row.Tiles != null && !row.On;
                PaintSelect(g, track, unset ? row.Tiles![0].Name : row.Items[row.Sel], row.On, HotZone == _zones.Count, i == _kbRow, unset ? null : row.Icon?.Invoke(row.Sel));
                _zones.Add(new Zone(Win(track), ZoneKind.Select, i, 0));
            }
        }
    }

    // The chip of this scene (GameChipPaint draws the same on the games list), right-aligned in the room beside the colours.
    private void PaintChip(Graphics g, Rectangle room, float k)
    {
        string name = _nameHost?.Box.Text.Trim() is { Length: > 0 } n ? n : _scene.Name, glyph = _glyphHost?.Box.Text.Trim() ?? _scene.Glyph;
        if (name.Length == 0) return;
        CrosshairStyle? look = _crossRow is { On: true } r ? r.Tiles![r.Sel + 1].Look : null;
        var c = new GameChoice(name, glyph, _color == null ? null : ColorTranslator.FromHtml(_color), look, true, true);
        int w = Math.Min(room.Width, GameChipPaint.Width(g, c, room.Height, k));
        GameChipPaint.Paint(g, new Rectangle(room.Right - w, room.Y, w, room.Height), c, _thumbs, k, dark: true);
    }

    protected override int ContentHit(Point p)
    {
        // pickers sit on top of the row-wide switch zone, so look from the end
        for (int i = _zones.Count - 1; i >= 0; i--) if (_zones[i].R.Contains(p)) return i;
        return -1;
    }

    protected override void ContentClick(int zone)
    {
        if (zone < 0 || zone >= _zones.Count) return;
        var z = _zones[zone];
        switch (z.Kind)
        {
            case ZoneKind.Name: FocusField(_nameHost); break;
            case ZoneKind.Glyph: FocusField(_glyphHost); break;
            case ZoneKind.Color: _color = Profiles.Palette[z.Idx]; Rerender(); break;
            case ZoneKind.Toggle:
                _rows[z.Row].On = !_rows[z.Row].On;
                Rerender();
                break;
            case ZoneKind.Cell:
                _rows[z.Row].Sel = z.Idx;
                _rows[z.Row].On = true;
                Rerender();
                break;
            case ZoneKind.Select:
                OpenList(z.Row, z.R);
                break;
        }
    }

    private void OpenList(int rowIndex, Rectangle field)
    {
        var row = _rows[rowIndex];
        if (row.Tiles is { } tiles)
        {
            CrosshairPopup.Open(this, new Rectangle(Left + field.X, Top + field.Y, field.Width, field.Height), tiles, row.On ? row.Sel + 1 : 0, UiScale, row, i =>
            {
                row.On = i > 0;
                if (i > 0) row.Sel = i - 1;
                Rerender();
            });
            return;
        }
        var items = row.Items.Select((t, i) => new CardPopupList.Item(t, row.Icon?.Invoke(i))).ToArray();
        CardPopupList.Open(this, new Rectangle(Left + field.X, Top + field.Y, field.Width, field.Height), items, row.Sel, UiScale, row, i =>
        {
            row.Sel = i;
            row.On = true;
            Rerender();
        });
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Up: case Keys.Down:
                _kbRow = _kbRow < 0 ? 0 : (_kbRow + (keyData == Keys.Down ? 1 : _rows.Count - 1)) % _rows.Count;
                Rerender();
                return true;
            case Keys.Left: case Keys.Right:
                if (_kbRow < 0) _kbRow = 0;
                else
                {
                    var r = _rows[_kbRow];
                    r.Sel = Math.Clamp(r.Sel + (keyData == Keys.Right ? 1 : -1), 0, r.Items.Length - 1);
                    r.On = true;
                }
                Rerender();
                return true;
            case Keys.Space:
                if (_kbRow < 0) _kbRow = 0;
                else _rows[_kbRow].On = !_rows[_kbRow].On;
                Rerender();
                return true;
            case Keys.Tab:
                FocusField(_nameHost);
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
