namespace GhostDeck;

/// <summary>
/// The graphics modes of the laptop as tiles in one strip: the mode it is in carries a tag, a
/// mode that waits for a shutdown carries another, and a click on any other tile asks to switch
/// to it. The strip takes the width it is given and sets its own height (a "wp-wide" row of a
/// settings card); on a narrow card the tiles stand one under another. One drawn control, no
/// child windows; colours are read from <see cref="Theme"/> while painting.
/// </summary>
internal sealed class GpuModeStrip : Control
{
    private static readonly Font FName = Dpi.Font("Segoe UI Semibold", 10.5f);
    private static readonly Font FTag = Dpi.Font("Segoe UI", 8.5f, FontStyle.Bold);
    // a mode's name next to its picture: left-aligned, so the two can be centred in the tile as one
    private const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak
                                         | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private IReadOnlyList<GpuMode> _modes = Array.Empty<GpuMode>();
    private GpuMode? _current, _waiting;
    private bool _can;
    private int _hot = -1;
    private readonly List<Rectangle> _tiles = new();

    /// <summary>A tile other than the present mode was clicked while switching is possible.</summary>
    public event Action<GpuMode>? Picked;

    public GpuModeStrip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Width = S(360);
    }

    /// <param name="waiting">The mode a saved request asks for, when one waits for a shutdown.</param>
    /// <param name="canSwitch">False = the tiles only show the state (a request waits, or the laptop cannot switch now).</param>
    public void Set(IReadOnlyList<GpuMode> modes, GpuMode? current, GpuMode? waiting, bool canSwitch)
    {
        _modes = modes; _current = current; _waiting = waiting; _can = canSwitch;
        Fit();
        Invalidate();
    }

    private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);

    private static string TagText(bool current) => Lang.Upper(Lang.T(current ? "gs_tile_now" : "gs_tile_next"));

    private bool Stacked => _modes.Count > 0 && (Width - S(10) * (_modes.Count - 1)) / _modes.Count < S(128);

    private void Fit()
    {
        _tiles.Clear();
        int n = _modes.Count;
        if (n == 0 || Width <= 0) { if (Height != 0) Height = 0; return; }
        int gap = S(10), padY = S(14), tagH = TextRenderer.MeasureText("Ag", FTag).Height + S(2);
        bool stacked = Stacked;
        int tileW = stacked ? Width : (Width - gap * (n - 1)) / n;
        int textW = NameRoom(tileW);
        // every tile is as tall as the tallest name needs (and never lower than the picture), so the strip reads as one row
        int nameH = Math.Max(IconS, _modes.Max(m => TextRenderer.MeasureText(GpuSwitchInfo.ModeName(m), FName, new Size(textW, int.MaxValue), Wrap).Height));
        int tileH = padY + nameH + tagH + padY;
        for (int i = 0; i < n; i++)
            _tiles.Add(stacked ? new Rectangle(0, i * (tileH + gap), tileW, tileH) : new Rectangle(i * (tileW + gap), 0, tileW, tileH));
        int h = stacked ? n * tileH + (n - 1) * gap : tileH;
        if (Height != h) Height = h;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Fit();
    }

    // The picture of the mode stands left of its name, the same picture the Scenarios bar, the
    // Dashboard widget and the menu use.
    private int IconS => S(22);
    private int IconGap => S(10);
    private int NameRoom(int tileW) => Math.Max(S(40), tileW - S(12) * 2 - IconS - IconGap);

    private bool Clickable(int i) => _can && i >= 0 && i < _modes.Count && _modes[i] != _current;

    private int TileAt(Point p)
    {
        for (int i = 0; i < _tiles.Count; i++) if (_tiles[i].Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hot = TileAt(e.Location);
        if (!Clickable(hot)) hot = -1;
        Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
        if (hot != _hot) { _hot = hot; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot != -1) { _hot = -1; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int i = TileAt(e.Location);
        if (e.Button == MouseButtons.Left && Clickable(i)) Picked?.Invoke(_modes[i]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Card);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int padY = S(14), tagH = TextRenderer.MeasureText("Ag", FTag).Height + S(2);
        for (int i = 0; i < _tiles.Count && i < _modes.Count; i++)
        {
            var r = _tiles[i];
            var mode = _modes[i];
            bool now = mode == _current, next = !now && mode == _waiting, hot = i == _hot;
            Color edge = now ? Theme.Accent : next ? Theme.Amber : hot ? Theme.Accent : Theme.BorderStrong;
            Color fill = now || hot ? Theme.AccentSoft : Theme.Surface;
            using (var path = Theme.RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), S(8)))
            {
                using var fb = new SolidBrush(fill);
                g.FillPath(fb, path);
                using var pen = new Pen(edge, now || next ? 1.6f : 1f);
                g.DrawPath(pen, path);
            }
            // a tile that cannot be chosen now is read, not offered: its name and its picture go grey
            bool live = now || Clickable(i);
            Color ink = live ? Theme.Text : Theme.Muted;
            string name = GpuSwitchInfo.ModeName(mode);
            int room = NameRoom(r.Width);
            Size ns = TextRenderer.MeasureText(name, FName, new Size(room, int.MaxValue), Wrap);
            int nameW = Math.Min(ns.Width, room), blockH = r.Height - padY * 2 - tagH, groupH = Math.Max(ns.Height, IconS);
            int x0 = r.X + Math.Max(S(12), (r.Width - (IconS + IconGap + nameW)) / 2), top = r.Y + padY + Math.Max(0, (blockH - groupH) / 2);
            GpuModeIcons.Draw(g, new RectangleF(x0, top + (groupH - IconS) / 2f, IconS, IconS), mode, live ? GpuModeIcons.ColorOf(mode) : Theme.Muted);
            TextRenderer.DrawText(g, name, FName, new Rectangle(x0 + IconS + IconGap, top + (groupH - ns.Height) / 2, nameW + S(2), ns.Height), ink, Wrap);
            if (now || next)
                TextRenderer.DrawText(g, TagText(now), FTag, new Rectangle(r.X, r.Bottom - padY - tagH + S(2), r.Width, tagH), now ? Theme.Accent : Theme.Amber,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }
}
