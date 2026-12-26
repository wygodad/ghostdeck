using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// Graphics mode: the modes the laptop offers, the one it is in marked, and a click on another
/// asks first and then switches (GpuSwitchHub, the same question as under Settings). Listed
/// only on a laptop the switch was confirmed on, with switching turned on. The widget reads
/// nothing itself: it shows the last read the hub holds.
///
/// Three ways to show it: "Tiles" (a tile per mode with its picture, the default), "Single
/// tile" (the present mode large; a click opens the list of modes), "List" (a row per mode
/// with its picture).
/// </summary>
internal sealed class GpuModeWidget : DashWidget
{
    private const string KView = "view";
    private static readonly string[] Views = { "tiles", "one", "list" };

    private readonly string _view;
    private string _painted = "";
    private readonly List<(Rectangle r, GpuMode mode)> _zones = new();
    private Rectangle _menuZone;

    public GpuModeWidget(DashWidgetDef def, DashOptions opt) : base(def, opt)
    {
        _view = opt.Choice(KView, "tiles", Views);
        if (_view == "one") Sizes = Sz((1, 1), (2, 1));
        // The list is one row of cells tall, one or two cells wide: three short rows fill that, and a
        // taller card only stood half empty (owner, 2026-12-26). Where the cells are small the title
        // gives its room to the rows.
        else if (_view == "list") Sizes = Sz((1, 1), (2, 1));
    }

    // The title is drawn where it leaves the modes enough room: always over the tiles, over the
    // list only on a card tall enough for three comfortable rows, never on the single tile.
    private bool HasTitle(Rectangle r, DashContext c)
    {
        if (_view == "tiles") return true;
        if (_view != "list") return false;
        var inner = Inner(r, c);
        // a title that would not fit across a one-cell card is left out rather than cut short
        return inner.Height >= c.S(140)
               && TextRenderer.MeasureText(Title, c.Font(11f, FontStyle.Bold), Size.Empty, TextFormatFlags.NoPadding).Width <= inner.Width;
    }

    // On the tile itself the short name (a single cell has no room for more); the owner's own
    // label wins, as on every widget. The gallery shows the widget's name with "(MUX)".
    private string Title => Opt.Text("label") is { Length: > 0 } t ? t.Replace("&", "&&") : Lang.T("gs_title");

    private static string Signature() =>
        (GpuSwitchHub.Last?.Status is { Var: { } v } s
            ? (GpuSwitchHub.Convenient ? "1" : "0") + v.Raw + "|" + (s.CanPick ? "1" : "0") + (GpuSwitchHub.Busy ? "b" : "") + Lang.CurrentCode
            : "none" + (GpuSwitchHub.Convenient ? "1" : "0") + Lang.CurrentCode)
        + (GpuSwitchHub.Locked is { } locked ? "L" + locked.Done + "/" + locked.Total : "");   // the words of the locked state carry the count

    public override bool LiveChanged(DashContext c) => Signature() != _painted;

    public override void PaintStatic(Graphics g, Rectangle r, DashContext c)
    {
        Frame(g, r);
        if (HasTitle(r, c)) DashPaint.Title(g, Inner(r, c), c, Title, Tint("labelc", Theme.Text));
    }

    public override void PaintLive(Graphics g, Rectangle r, DashContext c)
    {
        _zones.Clear();
        _menuZone = Rectangle.Empty;
        _painted = Signature();
        var inner = Inner(r, c);
        int titleH = HasTitle(r, c) ? c.Font(11f, FontStyle.Bold).Height + c.S(8) : 0;
        var body = new Rectangle(inner.Left, inner.Top + titleH, inner.Width, inner.Height - titleH);

        if (!GpuSwitchHub.Convenient || GpuSwitchHub.Last?.Status is not { Var: { Known: true } v } s)
        {
            // switching was turned off, or the laptop has not been read yet: say where to turn it on
            // ... or switching is on and this laptop has not been through every direction yet
            string off = GpuSwitchHub.Locked is { } locked
                ? string.Format(Lang.T("dash_gpu_locked"), Lang.T("menu_settings"), Lang.T("set_sub_lab"), locked.Done, locked.Total)
                : string.Format(Lang.T("dash_gpu_off"), Lang.T("menu_settings"), Lang.T("set_sub_lab"));
            TextRenderer.DrawText(g, off, c.Font(body.Width < c.S(130) ? 8f : 9.5f), body, Theme.Muted,   // a single cell: the tab's name is one long word
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            return;
        }
        var modes = new[] { GpuMode.Discrete, GpuMode.Hybrid, GpuMode.Integrated }.Where(s.Modes.Contains).ToList();
        bool can = s.CanPick && !GpuSwitchHub.Busy;
        GpuMode? waiting = v.Pending ? v.Requested : null;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_view == "one") PaintOne(g, r, inner, c, v.Current, can);
        else if (_view == "list") PaintList(g, body, c, modes, v.Current, waiting, can);
        else PaintTiles(g, inner, body, c, modes, v.Current, waiting, can);
    }

    // a tile's frame: the present mode in the accent, a waiting one in amber, the rest plain
    private static void TileFrame(Graphics g, Rectangle r, DashContext c, bool now, bool next)
    {
        using var path = Theme.RoundRect(r, c.Sf(8));
        using var fill = new SolidBrush(now ? Theme.AccentSoft : Theme.Surface);
        g.FillPath(fill, path);
        using var pen = new Pen(now ? Theme.Accent : next ? Theme.Amber : Theme.Border, now || next ? 1.6f : 1f);
        g.DrawPath(pen, path);
    }

    private void PaintTiles(Graphics g, Rectangle inner, Rectangle body, DashContext c, List<GpuMode> modes, GpuMode current, GpuMode? waiting, bool can)
    {
        int n = modes.Count, gap = c.S(8), tw = (body.Width - gap * (n - 1)) / n;
        var f = c.Font(9.5f, FontStyle.Bold);
        // On a narrow card the names do not fit under the pictures (one word cannot fold). The tiles
        // then carry the pictures alone and the present mode is named once, at the right of the title.
        bool names = modes.All(m => TextRenderer.MeasureText(GpuSwitchInfo.ShortName(m), f, Size.Empty, TextFormatFlags.NoPadding).Width <= tw - c.S(8));
        if (!names)
        {
            var tf = c.Font(10f);
            int captionW = TextRenderer.MeasureText(Title, c.Font(11f, FontStyle.Bold), Size.Empty, TextFormatFlags.NoPadding).Width;
            string nowName = GpuSwitchInfo.ShortName(current);
            int nowW = TextRenderer.MeasureText(nowName, tf, Size.Empty, TextFormatFlags.NoPadding).Width;
            int right = inner.Right - c.S(22);   // the corner is where the tile's menu button comes up on hover
            if (inner.Left + captionW + c.S(10) + nowW <= right)
                TextRenderer.DrawText(g, nowName, tf, new Rectangle(right - nowW, inner.Top, nowW + c.S(2), c.Font(11f, FontStyle.Bold).Height), Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        int icon = names ? Math.Min(c.S(30), Math.Max(c.S(16), body.Height - f.Height - c.S(20))) : Math.Min(c.S(32), Math.Max(c.S(16), body.Height - c.S(14)));
        for (int i = 0; i < n; i++)
        {
            var mode = modes[i];
            var tr = new Rectangle(body.Left + i * (tw + gap), body.Top, tw, body.Height);
            bool now = mode == current, clickable = can && !now;
            TileFrame(g, tr, c, now, !now && mode == waiting);
            int blockH = names ? icon + c.S(4) + f.Height : icon, top = tr.Top + Math.Max(c.S(4), (tr.Height - blockH) / 2);
            Color pic = now || clickable ? GpuModeIcons.ColorOf(mode) : Theme.Muted;
            GpuModeIcons.Draw(g, new RectangleF(tr.Left + (tr.Width - icon) / 2f, top, icon, icon), mode, pic);
            if (names)
                TextRenderer.DrawText(g, GpuSwitchInfo.ShortName(mode), f, new Rectangle(tr.Left, top + icon + c.S(4), tr.Width, f.Height), now || clickable ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (clickable) _zones.Add((tr, mode));
        }
    }

    private void PaintList(Graphics g, Rectangle body, DashContext c, List<GpuMode> modes, GpuMode current, GpuMode? waiting, bool can)
    {
        int n = modes.Count, gap = c.S(6);
        int rowH = Math.Min(c.S(48), (body.Height - gap * (n - 1)) / n);
        int icon = Math.Min(c.S(22), rowH - c.S(8));
        // The names in the usual size where the longest fits beside its picture, smaller where the
        // card is one narrow cell, and not at all where even small letters would not fit: the rows
        // then carry the pictures alone, centred.
        var f = c.Font(9.5f, FontStyle.Bold);
        int room = body.Width - c.S(9) - icon - c.S(8) - c.S(8);
        int longest = modes.Max(m => TextRenderer.MeasureText(GpuSwitchInfo.ShortName(m), f, Size.Empty, TextFormatFlags.NoPadding).Width);
        bool names = true;
        if (longest > room)
        {
            float px = c.Sf(9.5f * 96f / 72f) * room / longest * 0.97f;
            if (px >= c.Sf(10f)) f = c.PxFont(px, FontStyle.Bold); else names = false;
        }
        for (int i = 0; i < n; i++)
        {
            var mode = modes[i];
            var rr = new Rectangle(body.Left, body.Top + i * (rowH + gap), body.Width, rowH);
            bool now = mode == current, clickable = can && !now;
            TileFrame(g, rr, c, now, !now && mode == waiting);
            Color pic = now || clickable ? GpuModeIcons.ColorOf(mode) : Theme.Muted;
            float ix = names ? rr.Left + c.S(9) : rr.Left + (rr.Width - icon) / 2f;
            GpuModeIcons.Draw(g, new RectangleF(ix, rr.Top + (rr.Height - icon) / 2f, icon, icon), mode, pic);
            if (names)
                TextRenderer.DrawText(g, GpuSwitchInfo.ShortName(mode), f, new Rectangle(rr.Left + c.S(9) + icon + c.S(8), rr.Top, rr.Width - icon - c.S(22), rr.Height),
                    now || clickable ? Theme.Text : Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (clickable) _zones.Add((rr, mode));
        }
    }

    /// <summary>The single-tile look: the present mode's picture and name large, the widget's name under it; the whole card opens the list of modes.</summary>
    private void PaintOne(Graphics g, Rectangle r, Rectangle inner, DashContext c, GpuMode current, bool can)
    {
        var vf = c.PxFont(Math.Min(inner.Height * 0.20f, inner.Width * 0.15f), FontStyle.Bold);
        var lf = c.Font(9.5f);
        int icon = Math.Min(c.S(40), Math.Max(c.S(20), inner.Height - vf.Height - lf.Height * 2 - c.S(18)));
        // "click to change" after the name only where both fit on two lines; a single cell keeps the name alone
        string hint = Title, longer = Title + " \u00B7 " + Lang.T("dash_gpu_change");
        if (can && TextRenderer.MeasureText(longer, lf, new Size(inner.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height <= lf.Height * 2) hint = longer;
        int hintH = Math.Min(lf.Height * 2, TextRenderer.MeasureText(hint, lf, new Size(inner.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);
        int top = inner.Top + Math.Max(0, (inner.Height - (icon + c.S(6) + vf.Height + c.S(4) + hintH)) / 2);
        GpuModeIcons.Draw(g, new RectangleF(inner.Left + (inner.Width - icon) / 2f, top, icon, icon), current, GpuModeIcons.ColorOf(current));
        TextRenderer.DrawText(g, GpuSwitchInfo.ShortName(current), vf, new Rectangle(inner.Left, top + icon + c.S(6), inner.Width, vf.Height), Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, hint, lf, new Rectangle(inner.Left, top + icon + c.S(6) + vf.Height + c.S(4), inner.Width, hintH), Tint("labelc", Theme.Muted),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        if (can) _menuZone = r;
    }

    public override void Click(Point p, Rectangle r, DashContext c)
    {
        foreach (var (zr, mode) in _zones)
            if (zr.Contains(p)) { GpuSwitchHub.Pick(mode, c.Owner.FindForm()); return; }
        if (_menuZone.IsEmpty || !_menuZone.Contains(p) || GpuSwitchHub.Last?.Status is not { Var: { Known: true } v } s) return;
        // the single tile: the modes as a menu under the cursor, the present one marked
        var menu = ModesMenu(s.Modes, v.Current, mode => GpuSwitchHub.Pick(mode, c.Owner.FindForm()));
        menu.Closed += (_, _) => c.Owner.BeginInvoke(menu.Dispose);
        ThemedMenu.ShowNear(menu, c.Owner, new Rectangle(p.X, p.Y, 1, 1), rightEdge: false);
    }

    /// <summary>
    /// The menu of the single tile: one line per mode the laptop offers, each with the mode's own
    /// picture in the mode's colour (the same three pictures as on the tiles and in the list), the
    /// mode set now framed and not clickable.
    /// </summary>
    internal static ContextMenuStrip ModesMenu(IEnumerable<GpuMode> modes, GpuMode current, Action<GpuMode>? pick)
    {
        var menu = new ContextMenuStrip();
        var offered = modes.ToList();
        foreach (var mode in new[] { GpuMode.Discrete, GpuMode.Hybrid, GpuMode.Integrated }.Where(offered.Contains))
        {
            var item = new ToolStripMenuItem(GpuSwitchInfo.ModeName(mode)) { Enabled = mode != current };
            var shown = mode;
            ThemedMenu.Picture(item, (g, box) => GpuModeIcons.Draw(g, box, shown, GpuModeIcons.ColorOf(shown)), mode == current);
            item.Click += (_, _) => pick?.Invoke(shown);
            menu.Items.Add(item);
        }
        ThemedMenu.Apply(menu);
        return menu;
    }

    public override IReadOnlyList<DashOptionDef> OptionDefs(DashContext c) => new[]
    {
        new DashOptionDef(KView, DashOptKind.Choice, Lang.T("dash_opt_view"))
        {
            Default = "tiles",
            Items = new[] { ("tiles", Lang.T("dash_opt_view_gpu_tiles")), ("one", Lang.T("dash_opt_view_gpu_one")), ("list", Lang.T("dash_opt_view_gpu_list")) },
        },
        LabelDef(Theme.Text),
    };
}
