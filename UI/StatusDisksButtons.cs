using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// The small buttons painted on a disk's card (Status → Disks): the two arrows and "Today" above
/// the bars, and the camera in the card's corner. They are part of the card's drawing, so a
/// refresh puts them where the card is; the one under the pointer is painted once more, lit, over
/// the canvas buffer, so moving the pointer costs one small rectangle and not a render of the page.
/// </summary>
public sealed partial class StatusPage
{
    private enum DiskBtn { Older, Newer, Today, Share }
    private readonly List<(Rectangle Box, DiskBtn Kind, int Disk)> _diskBtns = new();   // the buttons that can be clicked
    private (DiskBtn Kind, int Disk)? _diskBtnHot;                                      // the one under the pointer

    /// <summary>Side of a square button: a click target taller than the line of text beside it.</summary>
    private int DiskBtnSize => DkSubF.Height + S(10);

    private int DiskTodayWidth => TextRenderer.MeasureText(Lang.T("dw_today"), DkSubF, Size.Empty, DkLeft).Width + S(10) * 2;

    // An arrow is an open one with round ends, like the arrows of the app's own lists. A direction
    // with nothing in it keeps its button, faint and without a fill, so the row does not jump.
    private void DrawDiskBtn(Graphics g, Rectangle box, DiskBtn kind, bool enabled, bool hot)
    {
        float k = Dpi.Of(this) / 96f;
        var (smooth, offset) = (g.SmoothingMode, g.PixelOffsetMode);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var ink = !enabled ? Theme.BorderStrong : hot || kind == DiskBtn.Today ? Theme.Accent : Theme.Muted;
        using (var path = Theme.RoundRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), 7 * k))
        {
            if (enabled)
                using (var fill = new SolidBrush(hot ? Theme.AccentSoft : Theme.RowAlt)) g.FillPath(fill, path);
            using var edge = new Pen(hot ? Theme.Accent : enabled ? Theme.BorderStrong : Theme.Border);
            g.DrawPath(edge, path);
        }
        float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;
        if (kind == DiskBtn.Today)
            TextRenderer.DrawText(g, Lang.T("dw_today"), DkSubF, new Rectangle(box.X + S(10), box.Y + (box.Height - DkSubF.Height) / 2, box.Width - S(10), DkLine(DkSubF)), ink, DkLeft);
        else if (kind == DiskBtn.Share)
            Ui.DrawCamera(g, new RectangleF(box.X, box.Y, box.Width, box.Height), ink, Math.Max(1.2f, 1.4f * k));
        else
        {
            float d = kind == DiskBtn.Older ? -1 : 1, h = box.Height * 0.17f;
            using var pen = new Pen(ink, Math.Max(1.6f, 2f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(cx - d * h * 0.5f, cy - h), new PointF(cx + d * h * 0.5f, cy), new PointF(cx - d * h * 0.5f, cy + h) });
        }
        (g.SmoothingMode, g.PixelOffsetMode) = (smooth, offset);
    }

    // Draws a button and, when it can be clicked, keeps its place.
    private void AddDiskBtn(Graphics g, Rectangle box, DiskBtn kind, int disk, bool enabled = true)
    {
        DrawDiskBtn(g, box, kind, enabled, hot: false);
        if (enabled) _diskBtns.Add((box, kind, disk));
    }

    private void DiskBtnMouse(Point? p)
    {
        (DiskBtn Kind, int Disk)? at = null;
        if (p is { } pt && _statusSub == SubDisks)
            foreach (var b in _diskBtns)
                if (b.Box.Contains(pt)) { at = (b.Kind, b.Disk); break; }
        if (at == _diskBtnHot) return;
        foreach (var b in _diskBtns)
            if ((b.Kind, b.Disk) == _diskBtnHot || (b.Kind, b.Disk) == at) _canvas.Invalidate(Rectangle.Inflate(b.Box, S(2), S(2)));
        _diskBtnHot = at;
    }

    private void DrawDiskBtnHot(Graphics g)
    {
        if (_statusSub != SubDisks || _diskBtnHot is not { } hot) return;
        foreach (var b in _diskBtns)
        {
            if ((b.Kind, b.Disk) != hot) continue;
            using (var back = new SolidBrush(Theme.Card)) g.FillRectangle(back, b.Box);
            DrawDiskBtn(g, b.Box, b.Kind, enabled: true, hot: true);
            return;
        }
    }

    /// <summary>A click on one of the buttons; false = there is none at that point.</summary>
    private bool DiskBtnClick(Point p)
    {
        foreach (var b in _diskBtns)
        {
            if (!b.Box.Contains(p)) continue;
            if (b.Kind == DiskBtn.Share) ShowDiskCardMenu(b.Disk, b.Box);
            else MoveDiskWeek(b.Disk, b.Kind == DiskBtn.Older ? 1 : b.Kind == DiskBtn.Newer ? -1 : 0);
            return true;
        }
        return false;
    }
}
