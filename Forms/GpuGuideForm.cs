using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// The safety guide of the graphics mode switch, read inside GhostDeck: the text of the file,
/// line for line, in one scrolled view. The same text goes into the recovery bundle and can be
/// opened as a file; this card only shows it. The lines keep the file's own breaks and indents
/// (steps, lists, the table of files), so the font is one of even width, sized so that the
/// longest line fits.
/// </summary>
public sealed class GpuGuideForm : ScrollCardForm
{
    private readonly CardScroll _scroll = new();
    private readonly string[] _lines;
    private readonly int _longest;
    private int _lineH = 1;

    public GpuGuideForm() : base("//GPU-SWITCH", Lang.T("gg_title"), Lang.T("gg_body"), Lang.T("set_close"), "")
    {
        // the file's own title and the rule under it are this card's heading; the text starts after them
        var lines = GpuRecoveryBundle.GuideText.Replace("\r\n", "\n").Split('\n').ToList();
        int rule = lines.FindIndex(l => l.Length > 3 && l.All(c => c == '='));
        if (rule >= 0) lines.RemoveRange(0, rule + 1);
        while (lines.Count > 0 && lines[0].Trim().Length == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        _lines = lines.ToArray();
        _longest = _lines.Length == 0 ? 1 : _lines.Max(l => l.Length);
    }

    protected override int CardWidth => 680;
    private protected override CardScroll ActiveScroll => _scroll;

    private static int Ce(float v) => (int)Math.Ceiling(v);

    // as tall as the screen lets it be, up to a comfortable page
    protected override int MeasureContent(Graphics g, float k, int width) => Math.Max(Ce(160 * k), Math.Min(Ce(460 * k), ContentRoom));

    // a section title of the file: capitals only, from the first column
    private static bool IsHeading(string line) =>
        line.Length > 3 && line[0] != ' ' && line.Any(char.IsLetter) && !line.Any(char.IsLower);

    // "A. The laptop switched off...": the situations of the troubleshooting list
    private static bool IsCase(string line) => line.Length > 3 && line[0] is >= 'A' and <= 'Z' && line[1] == '.' && line[2] == ' ';

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        int padX = Ce(14 * k), padY = Ce(10 * k);
        using (var frame = RoundPath(area, Ce(8 * k)))
        using (var fill = new SolidBrush(FieldBg))
            g.FillPath(fill, frame);

        // the size at which the longest line of the file fits beside the bar
        int room = area.Width - padX * 2 - CardScroll.BarRoom(k);
        float px = 13f * k;
        using (var probe = Dpi.Font("Consolas", px, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            float wide = g.MeasureString(new string('M', _longest), probe).Width;
            if (wide > room) px = Math.Max(8f, px * room / wide);
        }
        using var font = Dpi.Font("Consolas", px, FontStyle.Regular, GraphicsUnit.Pixel);
        using var bold = Dpi.Font("Consolas", px, FontStyle.Bold, GraphicsUnit.Pixel);
        _lineH = Ce(font.GetHeight(g) * 1.3f);

        var view = new Rectangle(area.X, area.Y + padY / 2, area.Width - Ce(4 * k), area.Height - padY);
        _scroll.Set(view, origin, _lines.Length * _lineH + padY, k);

        using var ink = new SolidBrush(Ink);
        using var white = new SolidBrush(White);
        using var cyan = new SolidBrush(Cyan);
        var state = g.Save();
        g.SetClip(view, CombineMode.Intersect);
        int first = Math.Max(0, _scroll.Offset / _lineH), last = Math.Min(_lines.Length - 1, (_scroll.Offset + view.Height) / _lineH);
        for (int i = first; i <= last; i++)
        {
            string line = _lines[i];
            if (line.Length == 0) continue;
            bool heading = IsHeading(line);
            g.DrawString(line, heading ? bold : font, heading ? cyan : IsCase(line) ? white : ink,
                view.X + padX, view.Y + padY / 2 - _scroll.Offset + i * _lineH);
        }
        g.Restore(state);
        _scroll.Paint(g);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        int by = keyData switch
        {
            Keys.Down => _lineH * 3,
            Keys.Up => -_lineH * 3,
            Keys.End => int.MaxValue / 2,
            Keys.Home => -(int.MaxValue / 2),
            _ => 0,
        };
        if (by == 0) return base.ProcessCmdKey(ref msg, keyData);
        if (_scroll.ScrollBy(by)) Rerender();
        return true;
    }
}
