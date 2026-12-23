using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace GhostDeck;

/// <summary>
/// A scrolled part of a painted card: where it is, how tall its content is and how far it is
/// scrolled, with the bar at its right edge. The wheel and a drag of the bar move it.
/// </summary>
internal sealed class CardScroll
{
    private int _total, _grab;
    private float _k = 1f;
    private Point _origin;

    /// <summary>The visible part, in the coordinates it is painted in.</summary>
    public Rectangle View { get; private set; }
    public int Offset { get; private set; }
    public bool Dragging { get; private set; }
    public bool Needed => _total > View.Height;

    /// <summary>The room the bar takes at the right edge, with the gap before it.</summary>
    public static int BarRoom(float k) => (int)Math.Ceiling(14 * k);

    /// <summary><paramref name="origin"/> = what to add to a painted point to get the window's.</summary>
    public void Set(Rectangle view, Point origin, int total, float k)
    {
        View = view; _origin = origin; _total = total; _k = k;
        Offset = Math.Clamp(Offset, 0, Math.Max(0, total - view.Height));
    }

    public void Reset() { Offset = 0; Dragging = false; }

    public bool ScrollBy(int px)
    {
        int to = Math.Clamp(Offset + px, 0, Math.Max(0, _total - View.Height));
        if (to == Offset) return false;
        Offset = to;
        return true;
    }

    public bool Wheel(int delta) => ScrollBy(-(int)Math.Round(delta / 120f * 60 * _k));

    /// <summary>Scrolls just far enough to show this stretch of the content.</summary>
    public bool Show(int top, int bottom) =>
        top < Offset ? ScrollBy(top - Offset) : bottom > Offset + View.Height && ScrollBy(bottom - Offset - View.Height);

    private Rectangle Track => new(View.Right - (int)Math.Ceiling(8 * _k), View.Top, (int)Math.Ceiling(8 * _k), View.Height);

    private Rectangle Thumb
    {
        get
        {
            var t = Track;
            int h = Math.Max((int)Math.Ceiling(28 * _k), (int)((long)t.Height * t.Height / Math.Max(1, _total)));
            int y = t.Top + (int)((long)(t.Height - h) * Offset / Math.Max(1, _total - View.Height));
            return new Rectangle(t.X, y, t.Width, h);
        }
    }

    public void Paint(Graphics g)
    {
        if (!Needed) return;
        var t = Track;
        var th = Thumb;
        float w = 5 * _k, x = t.Right - w;
        using (var tp = Theme.RoundRect(new RectangleF(x, t.Y, w, t.Height), w / 2))
        using (var tb = new SolidBrush(Color.FromArgb(18, 243, 247, 255)))
            g.FillPath(tb, tp);
        using var hp = Theme.RoundRect(new RectangleF(x, th.Y, w, th.Height), w / 2);
        using var hb = new SolidBrush(Color.FromArgb(Dragging ? 255 : 170, 0x5B, 0x92, 0xFF));
        g.FillPath(hb, hp);
    }

    private Point Local(Point p) => new(p.X - _origin.X, p.Y - _origin.Y);

    /// <summary>A window point on the bar (with some air beside it).</summary>
    public bool OnBar(Point p) => Needed && Rectangle.Inflate(Track, (int)(3 * _k), 0).Contains(Local(p));

    public bool Over(Point p) => View.Contains(Local(p));

    /// <summary>A press on the bar: on the thumb it grabs it, beside it the thumb jumps there first.</summary>
    public void Grab(Point p)
    {
        var q = Local(p);
        var th = Thumb;
        _grab = q.Y >= th.Top && q.Y < th.Bottom ? q.Y - th.Top : th.Height / 2;
        Dragging = true;
        Drag(p);
    }

    public bool Drag(Point p)
    {
        var t = Track;
        int room = Math.Max(1, t.Height - Thumb.Height);
        return ScrollBy((int)((long)(Local(p).Y - _grab - t.Top) * (_total - View.Height) / room) - Offset);
    }

    public void Release() => Dragging = false;
}

/// <summary>
/// The crosshairs as tiles, a few in a row, each drawn as it looks on the screen with its name
/// under it. There can be twenty of them, so the part scrolls. Painted inside a card: the
/// owner passes the mouse on.
/// </summary>
internal sealed class CrosshairGrid : IDisposable
{
    /// <summary>One tile. A tile without a look carries a glyph-like mark instead ("not set").</summary>
    public sealed record Tile(string Name, CrosshairStyle? Look, bool Off = false);

    private static readonly Color White = Color.FromArgb(0xF3, 0xF7, 0xFF), Muted = Color.FromArgb(0xA4, 0xAD, 0xBD),
                                  Cyan = Color.FromArgb(0x3D, 0xE3, 0xFF);

    private readonly CrosshairThumbs _thumbs = new();
    private readonly int _cols;
    private int _cellW, _cellH, _gap, _icon, _textH;
    private Point _origin;

    public CardScroll Scroll { get; } = new();
    public List<Tile> Tiles { get; set; } = new();

    public CrosshairGrid(int cols) { _cols = cols; }

    private static StringFormat NameFmt() => new() { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };

    /// <summary>Lays the tiles out in the width and returns the height all of them take.</summary>
    public int Measure(Graphics g, int width, float k)
    {
        int Ce(float v) => (int)Math.Ceiling(v);
        _gap = Ce(8 * k);
        _icon = Ce(36 * k);
        _cellW = (width - CardScroll.BarRoom(k) - _gap * (_cols - 1)) / _cols;
        using var f = NameFont(k);
        using var fmt = NameFmt();
        // one line when every name fits in one, two otherwise: the tiles of a card are all alike
        float one = f.GetHeight(g);
        bool two = Tiles.Any(t => g.MeasureString(t.Name, f, _cellW - Ce(8 * k), fmt).Height > one * 1.6f);
        _textH = Ce(one * (two ? 2.1f : 1.1f));
        _cellH = Ce(9 * k) + _icon + Ce(5 * k) + _textH + Ce(7 * k);
        int rows = (Tiles.Count + _cols - 1) / _cols;
        return Math.Max(0, rows * (_cellH + _gap) - _gap);
    }

    private static Font NameFont(float k) => Dpi.Font("Segoe UI Semibold", 12f * k, FontStyle.Regular, GraphicsUnit.Pixel);

    /// <summary>The height that shows this many rows, a part of the next one included: it says that there is more.</summary>
    public int RowsHeight(float rows) => (int)Math.Ceiling(rows * (_cellH + _gap));

    private Rectangle Cell(int i) => new(Scroll.View.X + i % _cols * (_cellW + _gap), Scroll.View.Y - Scroll.Offset + i / _cols * (_cellH + _gap), _cellW, _cellH);

    /// <summary>Brings a tile into view (the one picked now, when the card opens; the next one on an arrow key).</summary>
    public bool Show(int i)
    {
        if (i < 0) return false;
        int y = i / _cols * (_cellH + _gap);
        return Scroll.Show(y, y + _cellH);
    }

    public void Paint(Graphics g, Rectangle view, Point origin, int total, int selected, int hot, float k)
    {
        _origin = origin;
        Scroll.Set(view, origin, total, k);
        using var f = NameFont(k);
        using var fmt = NameFmt();
        var state = g.Save();
        g.SetClip(view, CombineMode.Intersect);
        int Ce(float v) => (int)Math.Ceiling(v);
        for (int i = 0; i < Tiles.Count; i++)
        {
            var c = Cell(i);
            if (c.Bottom < view.Top || c.Top > view.Bottom) continue;
            var t = Tiles[i];
            bool sel = i == selected;
            using (var p = Theme.RoundRect(new RectangleF(c.X + 1, c.Y + 1, c.Width - 2, c.Height - 2), 7 * k))
            {
                using var b = new SolidBrush(sel ? Color.FromArgb(0x0F, 0x26, 0x33) : i == hot ? Color.FromArgb(0x20, 0x29, 0x3C) : Color.FromArgb(0x16, 0x1D, 0x2B));
                g.FillPath(b, p);
                using var pen = new Pen(sel ? Cyan : i == hot ? Color.FromArgb(0x4A, 0x58, 0x74) : Color.FromArgb(0x29, 0x33, 0x47), sel ? Math.Max(1.4f, 1.6f * k) : 1f);
                g.DrawPath(pen, p);
            }
            var box = new RectangleF(c.X + (c.Width - _icon) / 2f, c.Y + Ce(9 * k), _icon, _icon);
            if (t.Look != null) _thumbs.Draw(g, t.Look, box, k);
            else
            {
                using var mp = new Pen(Muted, Math.Max(1.4f, 1.8f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                float mx = box.X + box.Width / 2f, my = box.Y + box.Height / 2f, r = box.Width * 0.26f;
                if (t.Off) { g.DrawEllipse(mp, mx - r, my - r, r * 2, r * 2); g.DrawLine(mp, mx - r * 0.7f, my + r * 0.7f, mx + r * 0.7f, my - r * 0.7f); }
                else for (int d = -1; d <= 1; d++) g.FillEllipse(mp.Brush, mx + d * r * 0.8f - 1.6f * k, my - 1.6f * k, 3.2f * k, 3.2f * k);
            }
            using var tb = new SolidBrush(sel ? Cyan : White);
            float th = g.MeasureString(t.Name, f, c.Width - Ce(8 * k), fmt).Height;
            g.DrawString(t.Name, f, tb, new RectangleF(c.X + Ce(4 * k), box.Bottom + Ce(5 * k) + Math.Max(0, (_textH - th) / 2f), c.Width - Ce(8 * k), _textH), fmt);
        }
        g.Restore(state);
        Scroll.Paint(g);
    }

    /// <summary>The tile at a window point, -1 = none.</summary>
    public int HitTest(Point p)
    {
        if (!Scroll.Over(p) || Scroll.OnBar(p)) return -1;
        var q = new Point(p.X - _origin.X, p.Y - _origin.Y);
        for (int i = 0; i < Tiles.Count; i++) if (Cell(i).Contains(q)) return i;
        return -1;
    }

    /// <summary>The tile an arrow key leads to from this one.</summary>
    public int Step(int from, Keys key)
    {
        if (Tiles.Count == 0) return -1;
        if (from < 0) return 0;
        int to = from + key switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => -_cols, Keys.Down => _cols, _ => 0 };
        return to < 0 || to >= Tiles.Count ? from : to;
    }

    public void Dispose() => _thumbs.Dispose();
}

/// <summary>A GhostDeck card with one scrolled part. The subclass names it; the wheel and the bar work by themselves.</summary>
public abstract class ScrollCardForm : GhostCardForm
{
    private protected ScrollCardForm(string scanTag, string heading, string body, string ackLabel, string laterLabel)
        : base(scanTag, heading, body, ackLabel, laterLabel, () => { }) { }

    private protected abstract CardScroll? ActiveScroll { get; }

    private protected void WheelBy(int delta) { if (ActiveScroll is { } s && s.Wheel(delta)) Rerender(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        WheelBy(e.Delta);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && ActiveScroll is { } s && s.OnBar(e.Location)) { s.Grab(e.Location); Rerender(); return; }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (ActiveScroll is { Dragging: true } s) { if (s.Drag(e.Location)) Rerender(); return; }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (ActiveScroll is { Dragging: true } s) { s.Release(); Rerender(); return; }
        base.OnMouseUp(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.PageDown or Keys.PageUp && ActiveScroll is { } s)
        {
            if (s.ScrollBy((keyData == Keys.PageDown ? 1 : -1) * Math.Max(1, s.View.Height * 4 / 5))) Rerender();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------------- shared painters ----------------

    /// <summary>A push button inside the card. Filled = the main action of the view.</summary>
    private protected void PaintButton(Graphics g, Rectangle r, string text, bool hot, bool filled = false, Color? tint = null)
    {
        float k = UiScale;
        using (var p = RoundPath(r, (int)Math.Ceiling(8 * k)))
        {
            using var b = new SolidBrush(filled ? hot ? Color.FromArgb(0x5B, 0x92, 0xFF) : Fill : Color.FromArgb(hot ? 34 : 13, 255, 255, 255));
            g.FillPath(b, p);
            if (!filled)
            {
                using var pen = new Pen(tint is { } t ? Color.FromArgb(hot ? 255 : 150, t) : Color.FromArgb(hot ? 90 : 40, 243, 247, 255), 1f);
                g.DrawPath(pen, p);
            }
        }
        using var tb = new SolidBrush(filled ? Color.White : tint ?? (hot ? White : Ink));
        g.DrawString(text, CellFont, tb, r, CenterText);
    }

    private protected int ButtonW(Graphics g, string text) => (int)Math.Ceiling(g.MeasureString(text, CellFont).Width + 26 * UiScale);
    private protected int ButtonH => (int)Math.Ceiling(Math.Max(32 * UiScale, CellFont.Height + 12 * UiScale));
}

/// <summary>
/// The list of crosshairs of a painted select field (the scene editor's row), as tiles instead of
/// names: an owned, borderless window in the card palette. Closes on a pick, on Esc and when it
/// loses activation, like <see cref="CardPopupList"/>.
/// </summary>
internal sealed class CrosshairPopup : Form
{
    private const int Cols = 4;
    private static readonly Color Back = Color.FromArgb(0x12, 0x18, 0x24), Edge = Color.FromArgb(0x3D, 0xE3, 0xFF);
    private static object? _lastKey;
    private static DateTime _closedAt = DateTime.MinValue;

    private readonly CrosshairGrid _grid = new(Cols);
    private readonly int _selected, _pad, _total;
    private readonly float _k;
    private readonly object _key;
    private readonly Action<int> _onPick;
    private int _hot;
    private bool _closing;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private CrosshairPopup(List<CrosshairGrid.Tile> tiles, int selected, float k, int width, int maxHeight, object key, Action<int> onPick)
    {
        _selected = _hot = selected; _k = k; _key = key; _onPick = onPick;
        _pad = (int)Math.Ceiling(10 * k);
        _grid.Tiles = tiles;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = Back;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        using var probe = new Bitmap(1, 1);
        using var g = Graphics.FromImage(probe);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        _total = _grid.Measure(g, width - _pad * 2, k);
        int h = Math.Min(Math.Min(_total, _grid.RowsHeight(3.35f)), Math.Max(_grid.RowsHeight(1.35f), maxHeight - _pad * 2));
        ClientSize = new Size(width, h + _pad * 2);
        _grid.Scroll.Set(View, Point.Empty, _total, k);
        _grid.Show(selected);
    }

    private Rectangle View => Rectangle.Inflate(ClientRectangle, -_pad, -_pad);

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; }   // WS_EX_TOOLWINDOW
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;   // DWMWCP_ROUND; Windows 10 has no such attribute and keeps square corners
        try { DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)); } catch { }
    }

    /// <summary>Opens under <paramref name="anchor"/> (screen coordinates), its right edge on the field's; a click on the field that closed it does not open it again.</summary>
    public static void Open(Form owner, Rectangle anchor, List<CrosshairGrid.Tile> tiles, int selected, float k, object key, Action<int> onPick)
    {
        if (ReferenceEquals(_lastKey, key) && (DateTime.UtcNow - _closedAt).TotalMilliseconds < 250) { _lastKey = null; return; }
        var wa = Screen.FromRectangle(anchor).WorkingArea;
        int gap = (int)Math.Ceiling(4 * k), width = Math.Min((int)Math.Ceiling(440 * k), wa.Width - gap * 2);
        int below = wa.Bottom - anchor.Bottom - gap * 3, above = anchor.Top - wa.Top - gap * 3;
        var p = new CrosshairPopup(tiles, selected, k, width, Math.Max(below, above), key, onPick);
        int y = p.Height <= below || below >= above ? anchor.Bottom + gap : anchor.Top - gap - p.Height;
        p.Location = new Point(Math.Clamp(anchor.Right - width, wa.Left + gap, Math.Max(wa.Left + gap, wa.Right - gap - width)), y);
        p.Show(owner);
        p.Activate();
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); CloseOnce(); }

    private void CloseOnce() { if (_closing) return; _closing = true; Close(); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        _lastKey = _key;
        _closedAt = DateTime.UtcNow;
        _grid.Dispose();
    }

    private void Pick(int i)
    {
        if (_closing || i < 0) return;
        CloseOnce();
        _onPick(i);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grid.Scroll.Dragging) { if (_grid.Scroll.Drag(e.Location)) Invalidate(); return; }
        int i = _grid.HitTest(e.Location);
        Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        if (i != _hot) { _hot = i; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && _grid.Scroll.OnBar(e.Location)) { _grid.Scroll.Grab(e.Location); Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_grid.Scroll.Dragging) { _grid.Scroll.Release(); Invalidate(); return; }
        if (e.Button == MouseButtons.Left) Pick(_grid.HitTest(e.Location));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_grid.Scroll.Wheel(e.Delta)) { _hot = _grid.HitTest(e.Location); Invalidate(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: CloseOnce(); return true;
            case Keys.Enter: case Keys.Space: Pick(_hot); return true;
            case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                _hot = _grid.Step(_hot, keyData);
                _grid.Show(_hot);
                Invalidate();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.Clear(Back);
        using (var ep = new Pen(Color.FromArgb(150, Edge))) g.DrawRectangle(ep, 0, 0, Width - 1, Height - 1);
        _grid.Paint(g, View, Point.Empty, _total, _selected, _hot, _k);
    }
}
