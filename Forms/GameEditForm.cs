using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// What comes on when a game starts: a crosshair OR a scene, one of the two. A scene also has
/// the switch that puts everything back after the game. Works on the rule it is given and
/// writes into it only on Save; the caller puts the rule on the list.
/// </summary>
public sealed class GameEditForm : ScrollCardForm
{
    private const int Cols = 5;
    private readonly MainDeps _d;
    private readonly GameRule _rule;
    private readonly CrosshairGrid _grid = new(Cols);
    private readonly CrosshairThumbs _thumbs = new();
    private readonly CardScroll _sceneScroll = new();
    private readonly List<CrosshairChoices.Item> _looks;
    private readonly List<(Rectangle R, Action Run)> _zones = new();
    private bool _scene, _back, _missing, _placed;
    private int _look = -1;
    private string? _sceneId;

    /// <summary>A scene or a crosshair preset was added or changed on the way: the rest of the app has to follow.</summary>
    public bool OthersChanged { get; private set; }

    public GameEditForm(MainDeps d, GameRule rule)
        : base("//GAMES", rule.Name, Lang.T("gr_edit_q"), Lang.T("set_save"), Lang.T("gen_cancel"))
    {
        _d = d;
        _rule = rule;
        _looks = CrosshairChoices.Of(d.Settings);
        _grid.Tiles = _looks.Select(l => new CrosshairGrid.Tile(l.Name, l.Look)).ToList();
        _scene = rule.SceneId is { Length: > 0 };
        _back = rule.ReturnAfter;
        // a new game starts on the crosshair the user has now, so Save is one click away
        string? name = rule.CrosshairPreset ?? d.Settings.CrosshairActivePreset;
        _look = _looks.FindIndex(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (_look < 0) _look = _looks.FindIndex(l => l.ReadyMade ? l.Look.Kind == d.Settings.Crosshair.Kind : l.Look.LooksLike(d.Settings.Crosshair));
        if (_look < 0 && _looks.Count > 0) _look = 0;
        _sceneId = rule.SceneId ?? d.Settings.Scenes.FirstOrDefault()?.Id;
    }

    private List<SceneDef> Scenes => _d.Settings.Scenes;
    private SceneDef? Scene => Scenes.FirstOrDefault(s => s.Id.Equals(_sceneId, StringComparison.OrdinalIgnoreCase));

    protected override int CardWidth => 640;
    protected override int HeadingIconSize => 44;
    protected override void PaintHeadingIcon(Graphics g, Rectangle r) =>
        GameArt.PaintIcon(g, r, _rule.Name, _rule.Path, IconReady);
    private void IconReady() { if (!IsDisposed && IsHandleCreated) Rerender(); }
    private protected override CardScroll ActiveScroll => _scene ? _sceneScroll : _grid.Scroll;

    protected override bool Acknowledge()
    {
        if (_scene ? Scene == null : _look < 0) { _missing = true; Rerender(); return false; }
        if (_scene) { _rule.SceneId = Scene!.Id; _rule.CrosshairPreset = null; }
        else
        {
            var it = _looks[_look];
            OthersChanged |= it.ReadyMade;
            _rule.CrosshairPreset = CrosshairChoices.Take(_d.Settings, it);
            _rule.SceneId = null;
        }
        _rule.ReturnAfter = _back;
        DialogResult = DialogResult.OK;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _grid.Dispose(); _thumbs.Dispose(); }
        base.Dispose(disposing);
    }

    private void Mode(bool scene) { if (_scene == scene) return; _scene = scene; _missing = false; Rerender(); }

    private void EditScene(SceneDef? existing)
    {
        if (SceneEditForm.Edit(_d, existing, this) is not { } r) return;
        OthersChanged = true;
        if (r.Deleted) { if (Scene == null) _sceneId = Scenes.FirstOrDefault()?.Id; }
        else _sceneId = r.Scene.Id;
        Rerender();
    }

    // ---------------- painting ----------------

    private static int Ce(float v) => (int)Math.Ceiling(v);

    private Font NoteFont(float k) => Dpi.Font("Segoe UI Semibold", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
    private int SegH(float k) => Math.Max(Ce(28 * k), CellFont.Height + Ce(8 * k)) + Ce(6 * k);
    private int _gridTotal, _gridH, _sceneTotal, _sceneH, _noteH, _warnTextH, _backH;

    // A scene tile is as tall as the longest name needs, so no name is cut.
    private int _tileH;
    private int TileH(float k) => Math.Max(_tileH, Math.Max(Ce(46 * k), LabelFont.Height + Ce(20 * k)));
    private float SceneGlyphW(Graphics g, string glyph, float k)
    {
        if (glyph.Length == 0) return 0;
        using var gf = Dpi.Font("Segoe UI Emoji", 16f * k, FontStyle.Regular, GraphicsUnit.Pixel);
        return Ce(g.MeasureString(glyph, gf).Width + 6 * k);
    }
    private void MeasureTiles(Graphics g, float k, int width)
    {
        int tw = (width - CardScroll.BarRoom(k) - Ce(8 * k)) / 2, h = 0;
        foreach (var sc in Scenes)
        {
            var c = GameChoice.Of(sc, _d.Settings);
            int room = tw - Ce(28 * k) - (int)SceneGlyphW(g, c.Glyph, k) - (c.Cross != null ? Ce(34 * k) : 0);
            h = Math.Max(h, Ce(g.MeasureString(c.Text, LabelFont, Math.Max(1, room)).Height));
        }
        _tileH = h + Ce(20 * k);
    }
    private int WarnTextW(Graphics g, float k, int width) => width - Ce(28 * k);
    private int SwitchW(float k) => Ce(40 * k);

    protected override int MeasureContent(Graphics g, float k, int width)
    {
        using var noteF = NoteFont(k);
        int top = SegH(k) + Ce(12 * k);
        int room = ContentRoom == int.MaxValue ? int.MaxValue : Math.Max(Ce(120 * k), ContentRoom - top);
        if (!_scene)
        {
            _noteH = _looks.Any(l => l.ReadyMade) ? Ce(g.MeasureString(Lang.T("gr_ready_note"), noteF, width).Height) + Ce(8 * k) : 0;
            _gridTotal = _grid.Measure(g, width, k);
            _gridH = Math.Min(Math.Min(_gridTotal, _grid.RowsHeight(3.4f)), Math.Max(_grid.RowsHeight(1.4f), room - _noteH));
            return top + _noteH + _gridH + Ce(4 * k);
        }
        if (Scenes.Count == 0)
            return top + Ce(g.MeasureString(Lang.T("gr_no_scenes"), noteF, width).Height) + Ce(12 * k) + ButtonH + Ce(4 * k);
        MeasureTiles(g, k, width);
        bool warn = Scene is { Crosshair: null };
        _warnTextH = warn ? Ce(g.MeasureString(Lang.T("gr_warn"), noteF, WarnTextW(g, k, width)).Height) : 0;
        int warnH = warn ? Ce(12 * k) + Ce(10 * k) + _warnTextH + Ce(10 * k) + ButtonH + Ce(12 * k) : 0;
        _backH = Math.Max(Ce(34 * k), Ce(g.MeasureString(Lang.T("gr_return"), LabelFont, width - SwitchW(k) - Ce(16 * k)).Height) + Ce(8 * k));
        int rows = (Scenes.Count + 1) / 2, rowH = TileH(k) + Ce(8 * k);
        _sceneTotal = rows * rowH - Ce(8 * k);
        _sceneH = Math.Min(Math.Min(_sceneTotal, Ce(rowH * 4.45f)), Math.Max(Ce(rowH * 1.45f), room - warnH - _backH - Ce(16 * k)));
        return top + _sceneH + warnH + Ce(12 * k) + _backH + Ce(2 * k);
    }

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        _zones.Clear();
        Rectangle Win(Rectangle r) => new(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height);
        bool Zone(Rectangle r, Action run)
        {
            bool hot = HotZone == _zones.Count;
            _zones.Add((Win(r), run));
            return hot;
        }
        using var noteF = NoteFont(k);
        using var inkB = new SolidBrush(Ink);
        using var mutedB = new SolidBrush(Muted);
        using var whiteB = new SolidBrush(White);

        // ---- crosshair | scene ----
        int inset = Ce(3 * k), segH = SegH(k);
        var names = new[] { Lang.T("ch_title"), Lang.T("sch_scene") };
        int cellW = names.Max(n => Ce(g.MeasureString(n, CellFont).Width + 30 * k));
        var track = new Rectangle(area.X, area.Y, cellW * 2 + inset * 2, segH);
        PaintTrack(g, track, true);
        for (int i = 0; i < 2; i++)
        {
            bool sc = i == 1;
            var rc = new Rectangle(track.X + inset + i * cellW, track.Y + inset, cellW, segH - inset * 2);
            PaintCell(g, rc, names[i], _scene == sc, true, Zone(rc, () => Mode(sc)));
        }
        int y = track.Bottom + Ce(12 * k);

        if (!_scene)
        {
            if (_noteH > 0)
            {
                g.DrawString(Lang.T("gr_ready_note"), noteF, mutedB, new RectangleF(area.X, y, area.Width, _noteH));
                y += _noteH;
            }
            var view = new Rectangle(area.X, y, area.Width, _gridH);
            if (!_placed) { _grid.Scroll.Set(view, origin, _gridTotal, k); _grid.Show(_look); _placed = true; }
            // the tiles come after the zones above: their hot number starts where those end
            _grid.Paint(g, view, origin, _gridTotal, _look, HotZone >= _zones.Count ? HotZone - _zones.Count : -1, k);
            return;
        }

        if (Scenes.Count == 0)
        {
            string none = Lang.T("gr_no_scenes"), add = Lang.T("scene_add");
            int nh = Ce(g.MeasureString(none, noteF, area.Width).Height);
            using (var nb = new SolidBrush(_missing ? Amber : Ink)) g.DrawString(none, noteF, nb, new RectangleF(area.X, y, area.Width, nh + k));
            var btn = new Rectangle(area.X, y + nh + Ce(12 * k), ButtonW(g, add), ButtonH);
            PaintButton(g, btn, add, Zone(btn, () => EditScene(null)), filled: true);
            return;
        }

        // ---- the scenes, two in a row, each in its colour ----
        var sv = new Rectangle(area.X, y, area.Width, _sceneH);
        _sceneScroll.Set(sv, origin, _sceneTotal, k);
        int gap = Ce(8 * k), th = TileH(k), tw = (area.Width - (_sceneScroll.Needed ? CardScroll.BarRoom(k) : 0) - gap) / 2;
        if (!_scenePlaced) { int at = Scenes.FindIndex(s => s == Scene); if (at >= 0) _sceneScroll.Show(at / 2 * (th + gap), at / 2 * (th + gap) + th); _scenePlaced = true; }
        var seen = Win(sv);
        var state = g.Save();
        g.SetClip(sv, CombineMode.Intersect);
        for (int i = 0; i < Scenes.Count; i++)
        {
            var sc = Scenes[i];
            var rc = new Rectangle(sv.X + i % 2 * (tw + gap), sv.Y - _sceneScroll.Offset + i / 2 * (th + gap), tw, th);
            if (rc.Bottom < sv.Top || rc.Top > sv.Bottom) continue;
            bool hot = Zone(rc, () => { _sceneId = sc.Id; _missing = false; Rerender(); });
            _zones[^1] = (Rectangle.Intersect(_zones[^1].R, seen), _zones[^1].Run);
            PaintSceneTile(g, rc, sc, ReferenceEquals(sc, Scene), hot, k);
        }
        g.Restore(state);
        _sceneScroll.Paint(g);
        y = sv.Bottom;

        // ---- a scene that says nothing about the crosshair ----
        if (Scene is { Crosshair: null } bare)
        {
            y += Ce(12 * k);
            string edit = Lang.T("scene_edit_title");
            var box = new Rectangle(area.X, y, area.Width, Ce(10 * k) + _warnTextH + Ce(10 * k) + ButtonH + Ce(12 * k));
            using (var p = RoundPath(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), Ce(8 * k)))
            using (var b = new SolidBrush(Color.FromArgb(26, Amber)))
            using (var pen = new Pen(Color.FromArgb(200, Amber), 1f))
            { g.FillPath(b, p); g.DrawPath(pen, p); }
            using (var wb = new SolidBrush(Color.FromArgb(0xFF, 0xD5, 0x92)))
                g.DrawString(Lang.T("gr_warn"), noteF, wb, new RectangleF(box.X + Ce(14 * k), box.Y + Ce(10 * k), WarnTextW(g, k, area.Width), _warnTextH + k));
            var btn = new Rectangle(box.X + Ce(14 * k), box.Y + Ce(10 * k) + _warnTextH + Ce(10 * k), ButtonW(g, edit), ButtonH);
            PaintButton(g, btn, edit, Zone(btn, () => EditScene(bare)), tint: Amber);
            y = box.Bottom;
        }

        // ---- after the game ----
        y += Ce(12 * k);
        var line = new Rectangle(area.X, y, area.Width, _backH);
        Zone(line, () => { _back = !_back; Rerender(); });
        int sw = SwitchW(k), sh = Ce(22 * k);
        using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString(Lang.T("gr_return"), LabelFont, whiteB, new RectangleF(line.X, line.Y, line.Width - sw - Ce(16 * k), line.Height), fmt);
        PaintSwitch(g, new Rectangle(line.Right - sw, line.Y + (line.Height - sh) / 2, sw, sh), _back);
    }

    private bool _scenePlaced;

    private void PaintSceneTile(Graphics g, Rectangle rc, SceneDef sc, bool sel, bool hot, float k)
    {
        var look = GameChoice.Of(sc, _d.Settings);
        Color c = look.Color ?? Fill;
        using (var p = RoundPath(new RectangleF(rc.X + 1, rc.Y + 1, rc.Width - 2, rc.Height - 2), Ce(8 * k)))
        {
            using var b = new SolidBrush(sel ? Color.FromArgb(46, c) : Color.FromArgb(hot ? 26 : 12, 255, 255, 255));
            g.FillPath(b, p);
            if (!sel && look.Color != null)
            {
                // its colour on the left edge, cut by the rounded corners
                var st = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                using var eb = new SolidBrush(c);
                g.FillRectangle(eb, rc.X, rc.Y, 5 * k, rc.Height);
                g.Restore(st);
            }
            using var pen = new Pen(sel ? c : Color.FromArgb(hot ? 90 : 40, 243, 247, 255), sel ? Math.Max(1.5f, 2f * k) : 1f);
            g.DrawPath(pen, p);
        }
        int x = rc.X + Ce(16 * k), right = rc.Right - Ce(12 * k);
        if (look.Glyph.Length > 0)
        {
            using var gf = Dpi.Font("Segoe UI Emoji", 16f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            using var gb = new SolidBrush(look.Color ?? Cyan);
            float gw = SceneGlyphW(g, look.Glyph, k);
            g.DrawString(look.Glyph, gf, gb, new RectangleF(x, rc.Y, gw, rc.Height), LeftText);
            x += (int)gw;
        }
        if (look.Cross != null)
        {
            int s = Ce(28 * k);
            _thumbs.Draw(g, look.Cross, new RectangleF(right - s, rc.Y + (rc.Height - s) / 2f, s, s), k);
            right -= s + Ce(6 * k);
        }
        using var tb = new SolidBrush(White);
        using var fmt = new StringFormat { LineAlignment = StringAlignment.Center };
        g.DrawString(look.Text, LabelFont, tb, new RectangleF(x, rc.Y, right - x, rc.Height), fmt);
    }

    protected override int ContentHit(Point p)
    {
        if (ActiveScroll.OnBar(p)) return -1;
        for (int i = _zones.Count - 1; i >= 0; i--) if (_zones[i].R.Contains(p)) return i;
        if (!_scene && _grid.HitTest(p) is >= 0 and var t) return _zones.Count + t;
        return -1;
    }

    protected override void ContentClick(int zone)
    {
        if (zone < 0) return;
        if (zone < _zones.Count) { _zones[zone].Run(); return; }
        int t = zone - _zones.Count;
        if (_scene || t >= _looks.Count) return;
        _look = t;
        _missing = false;
        Rerender();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
        {
            if (!_scene) { _look = _grid.Step(_look, keyData); _grid.Show(_look); }
            else if (Scenes.Count > 0)
            {
                int i = Scenes.FindIndex(s => s == Scene);
                i = Math.Clamp(i + keyData switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => -2, _ => 2 }, 0, Scenes.Count - 1);
                _sceneId = Scenes[i].Id;
                _scenePlaced = false;   // the next paint brings it into view
            }
            _missing = false;
            Rerender();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
