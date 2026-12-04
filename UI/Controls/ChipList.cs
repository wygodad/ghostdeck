using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// A short list as chips that wrap: every entry with a cross that takes it off the list, and
/// one last chip that adds an entry. One drawn control with click zones, no child windows;
/// colours are read from <see cref="Theme"/> while painting.
///
/// The control takes the width it is given and sets its own height from the wrapped chips, so
/// a card lays it out as a full-width row (name it "wp-wide" in a CardSection). After
/// <see cref="SetItems"/> the height may have changed: the page lays the card out again.
/// </summary>
internal sealed class ChipList : Control
{
    private static readonly Font F = Dpi.Font("Segoe UI", 10f);
    private const TextFormatFlags One = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly List<string> _items = new();
    private readonly string _addText;
    private readonly List<(Rectangle Chip, Rectangle Cross, int Index)> _zones = new();   // Index -1 = the chip that adds
    private int _hot = -2;        // the chip under the mouse: an index, -1 = the adding chip, -2 = none
    private bool _hotCross;

    /// <summary>The cross of an entry was clicked.</summary>
    public event Action<string>? RemoveClicked;
    /// <summary>The adding chip was clicked.</summary>
    public event Action? AddClicked;

    public ChipList(string addText, IEnumerable<string> items)
    {
        _addText = addText;
        _items.AddRange(items);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Width = S(360);
        Fit();
    }

    public IReadOnlyList<string> Items => _items;

    /// <summary>Where the adding chip is, in the control's own coordinates (a menu opened by it hangs under it).</summary>
    public Rectangle AddBounds => _zones.Count > 0 ? _zones[^1].Chip : ClientRectangle;

    public void SetItems(IEnumerable<string> items)
    {
        var list = items.ToList();
        if (list.SequenceEqual(_items)) return;
        _items.Clear();
        _items.AddRange(list);
        Fit();
        Invalidate();
    }

    private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);

    private int ChipH => F.Height + S(10);

    // Lays the chips out for the current width; returns the height they take.
    private int Place()
    {
        _zones.Clear();
        int gap = S(8), padX = S(12), cross = S(22), x = 0, y = 0, h = ChipH, room = Math.Max(S(80), Width);
        for (int i = 0; i <= _items.Count; i++)
        {
            bool add = i == _items.Count;
            string text = add ? _addText : _items[i];
            int tw = TextRenderer.MeasureText(text, F, Size.Empty, One).Width;
            int w = Math.Min(room, padX + tw + (add ? padX : S(4) + cross));
            if (x > 0 && x + w > room) { x = 0; y += h + gap; }
            var chip = new Rectangle(x, y, w, h);
            _zones.Add((chip, add ? Rectangle.Empty : new Rectangle(chip.Right - cross - S(2), y, cross, h), add ? -1 : i));
            x += w + gap;
        }
        return y + h;
    }

    private void Fit()
    {
        int h = Place();
        if (Height != h) Height = h;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Fit();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var back = new SolidBrush(Theme.Card)) g.FillRectangle(back, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int padX = S(12);
        foreach (var (chip, cross, index) in _zones)
        {
            bool add = index < 0, hot = _hot == index;
            var r = new RectangleF(chip.X + 0.5f, chip.Y + 0.5f, chip.Width - 1, chip.Height - 1);
            using (var path = Theme.RoundRect(r, chip.Height / 2f))
            {
                using var fill = new SolidBrush(add ? Theme.Card : Theme.RowAlt);
                g.FillPath(fill, path);
                using var pen = new Pen(add ? (hot ? Theme.Accent : Theme.BorderStrong) : Theme.Border);
                g.DrawPath(pen, path);
            }
            var tr = new Rectangle(chip.X + padX, chip.Y, chip.Width - padX - (add ? padX : cross.Width + S(4)), chip.Height);
            TextRenderer.DrawText(g, add ? _addText : _items[index], F, tr, add ? Theme.Accent : Theme.Text,
                One | (add ? 0 : TextFormatFlags.PathEllipsis));   // dpi-ok: an entry may be a folder path longer than the card; it is shortened in the middle
            if (add) continue;
            // the cross: two short strokes, red under the mouse
            float cx = cross.X + cross.Width / 2f, cy = cross.Y + cross.Height / 2f, s = S(4);
            using var stroke = new Pen(hot && _hotCross ? Theme.Red : Theme.Muted, Math.Max(1.4f, Dpi.Of(this) / 96f * 1.4f));
            g.DrawLine(stroke, cx - s, cy - s, cx + s, cy + s);
            g.DrawLine(stroke, cx - s, cy + s, cx + s, cy - s);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hot = -2; bool onCross = false;
        foreach (var (chip, cross, index) in _zones)
            if (chip.Contains(e.Location)) { hot = index; onCross = index >= 0 && cross.Contains(e.Location); break; }
        Cursor = hot == -1 || onCross ? Cursors.Hand : Cursors.Default;
        if (hot == _hot && onCross == _hotCross) return;
        _hot = hot; _hotCross = onCross;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot == -2) return;
        _hot = -2; _hotCross = false;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        foreach (var (chip, cross, index) in _zones)
        {
            if (!chip.Contains(e.Location)) continue;
            if (index < 0) AddClicked?.Invoke();
            else if (cross.Contains(e.Location)) RemoveClicked?.Invoke(_items[index]);
            return;
        }
    }
}
