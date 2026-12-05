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
///
/// An entry longer than the control (a folder path) is not cut: it breaks into lines at the
/// path's separators and the chip grows. With the keyboard: Tab reaches the list, the arrows
/// move from chip to chip, Delete takes the chip in focus off the list, Enter or Space on the
/// last chip adds an entry.
/// </summary>
internal sealed class ChipList : Control
{
    private static readonly Font F = Dpi.Font("Segoe UI", 10f);
    private const TextFormatFlags One = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly List<string> _items = new();
    private readonly string _addText;
    // Index -1 = the chip that adds; Lines = the entry as it is drawn, one string per line
    private readonly List<(Rectangle Chip, Rectangle Cross, int Index, string[] Lines)> _zones = new();
    private int _hot = -2;        // the chip under the mouse: an index, -1 = the adding chip, -2 = none
    private bool _hotCross;
    private int _focus;           // the chip the keyboard is on: an entry's index, or the count for the adding chip

    /// <summary>The cross of an entry was clicked, or Delete was pressed on it.</summary>
    public event Action<string>? RemoveClicked;
    /// <summary>The adding chip was clicked, or Enter / Space was pressed on it.</summary>
    public event Action? AddClicked;

    public ChipList(string addText, IEnumerable<string> items)
    {
        _addText = addText;
        _items.AddRange(items);
        _focus = _items.Count;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.List;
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
        _focus = Math.Clamp(_focus, 0, _items.Count);
        Fit();
        Invalidate();
    }

    private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);

    private static int TextW(string s) => TextRenderer.MeasureText(s, F, Size.Empty, One).Width;

    // An entry as lines no wider than `room`: one line when it fits, else broken after the path
    // separators (and spaces), and inside a part only when a single part is wider than the room.
    private static string[] Wrap(string text, int room)
    {
        if (TextW(text) <= room) return new[] { text };
        var lines = new List<string>();
        string line = "";
        int at = 0;
        while (at < text.Length)
        {
            int cut = text.IndexOfAny(new[] { '\\', ' ', '/' }, at);
            string part = cut < 0 ? text[at..] : text[at..(cut + 1)];
            at += part.Length;
            if (line.Length > 0 && TextW(line + part) > room) { lines.Add(line); line = ""; }
            while (TextW(part) > room && part.Length > 1)
            {
                // one part wider than the room: as many characters as fit, the rest goes on
                int n = part.Length - 1;
                while (n > 1 && TextW(part[..n]) > room) n--;
                lines.Add(part[..n]);
                part = part[n..];
            }
            line += part;
        }
        if (line.Length > 0) lines.Add(line);
        return lines.ToArray();
    }

    // Lays the chips out for the current width; returns the height they take.
    private int Place()
    {
        _zones.Clear();
        int gap = S(8), padX = S(12), padY = S(5), cross = S(22), x = 0, y = 0, rowH = 0, room = Math.Max(S(80), Width);
        for (int i = 0; i <= _items.Count; i++)
        {
            bool add = i == _items.Count;
            int side = add ? padX : S(4) + cross;
            var lines = add ? new[] { _addText } : Wrap(_items[i], room - padX - side);
            int w = Math.Min(room, padX + lines.Max(TextW) + side), h = lines.Length * F.Height + padY * 2;
            if (x > 0 && x + w > room) { x = 0; y += rowH + gap; rowH = 0; }
            var chip = new Rectangle(x, y, w, h);
            _zones.Add((chip, add ? Rectangle.Empty : new Rectangle(chip.Right - cross - S(2), y, cross, h), add ? -1 : i, lines));
            x += w + gap;
            rowH = Math.Max(rowH, h);
        }
        return y + rowH;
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
        int padX = S(12), padY = S(5);
        for (int z = 0; z < _zones.Count; z++)
        {
            var (chip, cross, index, lines) = _zones[z];
            bool add = index < 0, hot = _hot == index, focused = Focused && _focus == (add ? _items.Count : index);
            var r = new RectangleF(chip.X + 0.5f, chip.Y + 0.5f, chip.Width - 1, chip.Height - 1);
            // a chip of one line is a pill; a taller one keeps the same corner, so its text has room
            using (var path = Theme.RoundRect(r, Math.Min(chip.Height, F.Height + padY * 2) / 2f))
            {
                using var fill = new SolidBrush(add ? Theme.Card : Theme.RowAlt);
                g.FillPath(fill, path);
                using var pen = new Pen(focused ? Theme.Accent : add ? (hot ? Theme.Accent : Theme.BorderStrong) : Theme.Border, focused ? Math.Max(1.6f, Dpi.Of(this) / 96f * 1.6f) : 1f);
                g.DrawPath(pen, path);
            }
            for (int i = 0; i < lines.Length; i++)
                TextRenderer.DrawText(g, lines[i], F, new Rectangle(chip.X + padX, chip.Y + padY + i * F.Height, chip.Width - padX, F.Height), add ? Theme.Accent : Theme.Text, One);
            if (add) continue;
            // the cross: two short strokes, red under the mouse
            float cx = cross.X + cross.Width / 2f, cy = cross.Y + cross.Height / 2f, s = S(4);
            using var stroke = new Pen(hot && _hotCross ? Theme.Red : Theme.Muted, Math.Max(1.4f, Dpi.Of(this) / 96f * 1.4f));
            g.DrawLine(stroke, cx - s, cy - s, cx + s, cy + s);
            g.DrawLine(stroke, cx - s, cy + s, cx + s, cy - s);
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    // the arrows move inside the list instead of leaving it
    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left: case Keys.Up:
                _focus = Math.Max(0, _focus - 1); Invalidate(); e.Handled = true; break;
            case Keys.Right: case Keys.Down:
                _focus = Math.Min(_items.Count, _focus + 1); Invalidate(); e.Handled = true; break;
            case Keys.Delete: case Keys.Back:
                if (_focus < _items.Count) { RemoveClicked?.Invoke(_items[_focus]); e.Handled = true; }
                break;
            case Keys.Enter: case Keys.Space:
                if (_focus >= _items.Count) { AddClicked?.Invoke(); e.Handled = true; }
                break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hot = -2; bool onCross = false;
        foreach (var (chip, cross, index, _) in _zones)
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
        foreach (var (chip, cross, index, _) in _zones)
        {
            if (!chip.Contains(e.Location)) continue;
            _focus = index < 0 ? _items.Count : index;
            if (index < 0) AddClicked?.Invoke();
            else if (cross.Contains(e.Location)) RemoveClicked?.Invoke(_items[index]);
            else Invalidate();
            return;
        }
    }
}
