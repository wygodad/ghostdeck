using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

namespace GhostDeck;

/// <summary>What a menu line says, so its text takes the matching theme colour.</summary>
public enum MenuTone { Normal, Muted, Warn, Good }

/// <summary>
/// Right-click menus in the colours of the current theme. One call, <see cref="Apply"/>, on a
/// finished <see cref="ContextMenuStrip"/> covers the strip and every submenu: background, border,
/// highlight, separators, disabled lines, check marks and submenu arrows are all drawn here from
/// <see cref="Theme"/> at paint time, so a theme change needs no rebuild - the next time the menu
/// opens it is drawn in the new colours.
///
/// The menu stays one system strip (no window per line). The markers in the image column are
/// drawn, not bitmaps: <see cref="Dot"/> is the on/off marker of a switch, <see cref="Swatch"/>
/// the colour chip of a profile. Their size comes from the menu font, so they follow the scale.
/// </summary>
public static class ThemedMenu
{
    private sealed class Look
    {
        public bool? Dot;
        public Color? Swatch;
        public MenuTone Tone;
        public Action<Graphics, RectangleF>? Picture;
        public bool Current;
    }

    private static readonly ConditionalWeakTable<ToolStripItem, Look> Looks = new();
    private static readonly Font MenuFont = Dpi.Font("Segoe UI", 10f);
    // Keeps the image column's slot for a line whose marker is drawn; never shown, never disposed.
    private static readonly Bitmap Blank = new(1, 1);
    private static readonly Painter Shared = new();

    /// <summary>Themes the strip and all its submenus. Call once the items are in place.</summary>
    public static void Apply(ToolStripDropDown menu)
    {
        menu.Renderer = Shared;
        if (menu is ContextMenuStrip) menu.Font = MenuFont;
        int box = Math.Max(16, MenuFont.Height);
        if (menu.ImageScalingSize.Width != box) menu.ImageScalingSize = new Size(box, box);
        // A line you click is taller than its text: room above and below, taken from the menu font
        // so it follows the scale. Labels and separators keep their own height.
        int pad = Math.Max(3, MenuFont.Height / 4);
        foreach (ToolStripItem it in menu.Items)
        {
            if (it is ToolStripMenuItem && it.Padding.Top != pad) it.Padding = new Padding(it.Padding.Left, pad, it.Padding.Right, pad);
            if (it is ToolStripDropDownItem { HasDropDownItems: true } parent) Apply(parent.DropDown);
        }
    }

    /// <summary>
    /// Themes the menu and shows it at a spot of <paramref name="owner"/> (<paramref name="anchor"/>
    /// in the owner's client coordinates, for example the "···" of a row): under the spot, its
    /// right edge on the spot's right edge (or, with <paramref name="rightEdge"/> false, its left
    /// edge on the spot's left edge), and wholly on the screen the owner's window is on.
    /// A menu left to place itself at a spot near the window's right edge sticks out of that
    /// screen, and Windows Forms then moves it to the screen most of it lies on: with a second
    /// monitor to the right, the menu opened there. Here it is moved back inside instead; with no
    /// room under the spot it opens above it.
    /// </summary>
    public static void ShowNear(ContextMenuStrip menu, Control owner, Rectangle anchor, bool rightEdge = true)
    {
        Apply(menu);
        var spot = owner.RectangleToScreen(anchor);
        // The screen is the one the spot is on: a window lying across two screens has spots on
        // both, and the menu belongs where the click was.
        var work = Screen.FromPoint(new Point(spot.Left + spot.Width / 2, spot.Top + spot.Height / 2)).WorkingArea;
        Point Place(Size size)
        {
            int x = Math.Clamp(rightEdge ? spot.Right - size.Width : spot.Left, work.Left, Math.Max(work.Left, work.Right - size.Width));
            int under = spot.Bottom, over = spot.Top - size.Height;
            int y = under + size.Height <= work.Bottom ? under : over >= work.Top ? over : work.Bottom - size.Height;
            return new Point(x, Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size.Height)));
        }
        // The menu is closed and disposed here, whatever happens to the page it was opened from:
        // a page that goes away first closes it, and the disposal waits on the menu's own queue,
        // not on a page that may have no window any more.
        void OwnerGone(object? s, EventArgs e) { try { menu.Close(); } catch { } }
        owner.HandleDestroyed += OwnerGone;
        menu.Closed += (_, _) =>
        {
            owner.HandleDestroyed -= OwnerGone;
            try
            {
                if (menu.IsHandleCreated && !menu.IsDisposed) menu.BeginInvoke(menu.Dispose);
                else menu.Dispose();
            }
            catch { }
        };
        try { menu.Show(owner, owner.PointToClient(Place(menu.GetPreferredSize(Size.Empty)))); } catch { }
        if (!menu.Visible)
        {
            // The menu did not open (the opening was called off, or showing it failed): no "closed"
            // will come for it, so the page is let go of and the menu disposed here.
            owner.HandleDestroyed -= OwnerGone;
            try { if (!menu.IsDisposed) menu.Dispose(); } catch { }
            return;
        }
        // The size before the menu has a window is an estimate. With the real size known the place
        // is worked out once more, and the menu moved if that changes it (it can, at a display
        // scale other than the main screen's).
        var real = Place(menu.Size);
        if (menu.Location != real) menu.Location = real;
    }

    /// <summary>The on/off marker of a switch line: a filled accent dot, or a dim ring.</summary>
    public static void Dot(ToolStripMenuItem it, bool on)
    {
        Looks.GetOrCreateValue(it).Dot = on;
        it.Image ??= Blank;
        it.Invalidate();
    }

    /// <summary>The colour chip of a profile line; a checked line gets a ring around it.</summary>
    public static void Swatch(ToolStripMenuItem it, Color color)
    {
        Looks.GetOrCreateValue(it).Swatch = color;
        it.Image ??= Blank;
        it.Invalidate();
    }

    /// <summary>
    /// A line with a drawing of its own in the image column: <paramref name="paint"/> gets the
    /// square to draw in. With <paramref name="current"/> the line stands for the state that is
    /// set now: it is framed like a chosen tile and its text stays readable, though the line is
    /// switched off because there is nothing to pick on it.
    /// </summary>
    public static void Picture(ToolStripMenuItem it, Action<Graphics, RectangleF> paint, bool current = false)
    {
        var look = Looks.GetOrCreateValue(it);
        look.Picture = paint;
        look.Current = current;
        it.Image ??= Blank;
        it.Invalidate();
    }

    /// <summary>The meaning of a line's text: secondary, a warning, good news.</summary>
    public static void Tone(ToolStripItem it, MenuTone tone)
    {
        Looks.GetOrCreateValue(it).Tone = tone;
        it.Invalidate();
    }

    private static Color TextColor(ToolStripItem it)
    {
        if (Looks.TryGetValue(it, out var mark) && mark.Current) return Theme.Text;
        if (!it.Enabled) return Theme.Faint;
        return (Looks.TryGetValue(it, out var l) ? l.Tone : MenuTone.Normal) switch
        {
            MenuTone.Muted => Theme.Muted,
            MenuTone.Warn => Theme.Amber,
            MenuTone.Good => Theme.Green,
            _ => Theme.Text,
        };
    }

    private sealed class Painter : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Theme.Card);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var p = new Pen(Theme.BorderStrong);
            e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }   // same surface as the rest

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var it = e.Item;
            bool current = Looks.TryGetValue(it, out var look) && look.Current;
            if (!current && (!it.Enabled || !(it.Selected || it.Pressed))) return;
            var g = e.Graphics;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int inset = Math.Max(2, it.Height / 10);
            var r = new RectangleF(inset, current ? 1.5f : 0.5f, it.Width - 2 * inset - 1, it.Height - (current ? 3 : 1));
            using (var path = Theme.RoundRect(r, Math.Max(2f, it.Height / 6f)))
            using (var b = new SolidBrush(Theme.AccentSoft))
            {
                g.FillPath(b, path);
                // the line of the state set now: the same frame as a chosen tile
                if (current) { using var edge = new Pen(Theme.Accent, Math.Max(1.4f, it.Height / 22f)); g.DrawPath(edge, path); }
            }
            g.SmoothingMode = old;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var it = e.Item;
            int pad = Math.Max(6, it.Height);
            int y = it.Height / 2;
            using var p = new Pen(Theme.Border);
            e.Graphics.DrawLine(p, pad, y, it.Width - pad, y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Text)) return;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, TextColor(e.Item), e.TextFormat);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            // a small chevron sized from the line, so it follows the scale like the text does
            var r = e.ArrowRectangle;
            var it = e.Item;
            float h = Math.Max(6f, (it?.Height ?? r.Height) * 0.34f), w = h * 0.5f;
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            var g = e.Graphics;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(it is { Enabled: false } ? Theme.Faint : Theme.Muted, Math.Max(1.4f, h / 6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(cx - w / 2, cy - h / 2), new PointF(cx + w / 2, cy), new PointF(cx - w / 2, cy + h / 2) });
            g.SmoothingMode = old;
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // a line with a colour chip shows its tick as a ring around the chip (drawn with the chip)
            if (Looks.TryGetValue(e.Item, out var l) && (l.Swatch != null || l.Dot != null || l.Picture != null)) return;
            var r = e.ImageRectangle;
            float s = Math.Min(r.Width, r.Height) * 0.5f;
            float cx = r.Left + r.Width / 2f, cy = e.Item.Height / 2f;   // the middle of the line, where the text sits
            var g = e.Graphics;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(e.Item.Enabled ? Theme.Accent : Theme.Faint, Math.Max(1.6f, s / 4.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(cx - s / 2, cy), new PointF(cx - s / 8, cy + s * 0.38f), new PointF(cx + s / 2, cy - s * 0.36f) });
            g.SmoothingMode = old;
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (!Looks.TryGetValue(e.Item, out var l) || (l.Swatch == null && l.Dot == null && l.Picture == null))
            {
                base.OnRenderItemImage(e);
                return;
            }
            var r = e.ImageRectangle;
            float box = Math.Min(r.Width, r.Height);
            float cx = r.Left + r.Width / 2f, cy = e.Item.Height / 2f;   // the middle of the line, where the text sits
            var g = e.Graphics;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (l.Picture != null)
            {
                // The line's own drawing, centred on the text. Its left edge keeps clear of the
                // frame a "current" line gets: the image column's place comes from Windows Forms'
                // own paddings, which do not follow every scale the way the line's height does.
                // Moved right for that, it gives up half of the move in size, so it does not
                // close in on the text either.
                float s = box * 0.94f, left = cx - s / 2;
                float clear = Math.Max(2, e.Item.Height / 10) + Math.Max(4f, e.Item.Height / 7f);
                if (left < clear) { s -= (clear - left) / 2; left = clear; }
                l.Picture(g, new RectangleF(left, cy - s / 2, s, s));
            }
            else if (l.Swatch is Color chip)
            {
                float s = box * 0.62f;
                var cr = new RectangleF(cx - s / 2, cy - s / 2, s, s);
                Color fill = e.Item.Enabled ? chip : Color.FromArgb(90, chip);
                using (var path = Theme.RoundRect(cr, s * 0.28f))
                using (var b = new SolidBrush(fill))
                    g.FillPath(b, path);
                if (e.Item is ToolStripMenuItem { Checked: true })
                {
                    float gap = Math.Max(2f, box * 0.12f);
                    var rr = RectangleF.Inflate(cr, gap, gap);
                    using var path = Theme.RoundRect(rr, s * 0.28f + gap);
                    using var p = new Pen(Theme.Text, Math.Max(1.4f, box / 13f));
                    g.DrawPath(p, path);
                }
            }
            else
            {
                float d = box * 0.5f;
                var dr = new RectangleF(cx - d / 2, cy - d / 2, d, d);
                if (l.Dot == true && e.Item.Enabled) { using var b = new SolidBrush(Theme.Accent); g.FillEllipse(b, dr); }
                else if (l.Dot == true) { using var b = new SolidBrush(Theme.Faint); g.FillEllipse(b, dr); }
                else { using var p = new Pen(Theme.Faint, Math.Max(1.4f, box / 12f)); g.DrawEllipse(p, dr); }
            }
            g.SmoothingMode = old;
        }
    }
}
