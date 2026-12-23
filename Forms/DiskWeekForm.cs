using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace GhostDeck;

/// <summary>
/// The weekly summary of the disks (roadmap #Z13): one panel per disk with the week's total, its
/// change against the week before and the seven days as bars, then the three programs that wrote
/// most. A calendar week, Monday to Sunday, shown once after it ended when the user turned it on
/// in Settings → Automation; it arrives on its own, so it takes no focus.
/// </summary>
internal sealed class DiskWeekForm : GhostCardForm
{
    private readonly IReadOnlyList<DiskWrites.WeekDisk> _disks;
    private readonly IReadOnlyList<(string Program, long Bytes)> _programs;
    private readonly DateTime _monday;
    private readonly bool _tracked;

    // a day's level in the colours of the bars in Status → Disks (Theme's dark set: a card is dark in both themes)
    private static readonly Color Ordinary = Color.FromArgb(0x61, 0xE7, 0xA4), VeryMuch = Color.FromArgb(0xFF, 0x2F, 0x7D);
    private static Color Level(long day) => day > DiskWrites.DayHighBytes ? VeryMuch : day > DiskWrites.DayTypicalBytes ? Amber : Ordinary;

    /// <param name="tracked">Files are tracked, so programs can be named; without it the card says what is missing.</param>
    /// <param name="onStop">The second button: no such card any more. null = the card was asked for (Settings, Status → Disks), and the button only closes it.</param>
    public DiskWeekForm(DateTime monday, IReadOnlyList<DiskWrites.WeekDisk> disks, IReadOnlyList<(string Program, long Bytes)> programs, bool tracked, Action onDetails, Action? onStop)
        : base("//DISKS", Lang.T("dwk_title"), string.Format(Lang.T("dwk_body"), monday.ToString("dd.MM"), monday.AddDays(6).ToString("dd.MM.yyyy")),
               Lang.T("da_btn_details"), onStop != null ? Lang.T("dwk_stop") : Lang.T("set_close"), onDetails)
    {
        _monday = monday;
        _disks = disks;
        _programs = programs;
        _tracked = tracked;
        Quiet = onStop != null;
        LaterAction = onStop;
    }

    protected override int CardWidth => 620;

    protected override bool HasPicture => true;
    protected override void SavePicture()
    {
        using var bmp = ComposePicture();
        StatusPage.SaveDiskPicture(bmp, $"ghostdeck-disks-week-{_monday:yyyyMMdd}.png", this, "");
    }

    protected override int MeasureContent(Graphics g, float k, int width) => Flow(g, k, width, null);

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Flow(g, k, area.Width, area.Location);
        g.TextRenderingHint = hint;
    }

    /// <summary>Lays the content out top to bottom; paints when <paramref name="at"/> is given. Returns the height.</summary>
    private int Flow(Graphics g, float k, int width, Point? at)
    {
        int Ce(float v) => (int)Math.Ceiling(v);
        using var headF = Dpi.Font("Segoe UI", 14f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sumF = Dpi.Font("Segoe UI", 21f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textF = Dpi.Font("Segoe UI", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var smallF = Dpi.Font("Segoe UI", 11.5f * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.Word };
        using var oneLine = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        bool paint = at != null;
        int x = at?.X ?? 0, y0 = at?.Y ?? 0, y = y0;
        float W(string s, Font f) => g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Width;
        void Text(string s, Font f, Color c, float tx, float ty)
        {
            using var b = new SolidBrush(c);
            g.DrawString(s, f, b, tx, ty, StringFormat.GenericTypographic);
        }

        // ---- one panel per disk ----
        int pad = Ce(16 * k), gap = Ce(10 * k), headH = Ce(headF.GetHeight(g)), sumH = Ce(sumF.GetHeight(g)), smallH = Ce(smallF.GetHeight(g));
        // the bars take the right part, and never more than half: a long line about the change stays whole
        int barsW = Math.Min(Ce(250 * k), width / 2 - pad), leftW = width - pad * 3 - barsW;
        foreach (var d in _disks)
        {
            string change = d.Before <= 0 ? Lang.T("dwk_no_before")
                : StatusPage.DiskChangeText((int)Math.Round(Math.Clamp((d.Bytes - d.Before) * 100.0 / d.Before, -100, 1000))) + " " + Lang.T("dw_vs_prev");
            int changeH = Ce(g.MeasureString(change, textF, leftW, fmt).Height);
            int left = headH + Ce(3 * k) + sumH + Ce(3 * k) + changeH, right = Ce(64 * k) + Ce(4 * k) + smallH;
            int h = Math.Max(left, right) + pad * 2;
            if (paint)
            {
                using (var path = RoundPath(new Rectangle(x, y, width, h), Ce(10 * k)))
                using (var bg = new SolidBrush(FieldBg))
                    g.FillPath(bg, path);
                float ty = y + (h - left) / 2f;
                Text(string.Format(Lang.T("dw_disk"), d.Letters.Length > 0 ? d.Letters.Replace(":", "") : d.Number.ToString()), headF, Muted, x + pad, ty);
                ty += headH + 3 * k;
                Text(StatusPage.DiskSize(d.Bytes), sumF, White, x + pad, ty);
                ty += sumH + 3 * k;
                using (var b = new SolidBrush(Ink)) g.DrawString(change, textF, b, new RectangleF(x + pad, ty, leftW, changeH + 3 * k), fmt);
                Bars(d.Days, new RectangleF(x + width - pad - barsW, y + (h - right) / 2f, barsW, right));
            }
            y += h + gap;
        }

        // ---- the programs ----
        y += Ce(8 * k);
        string progHead = Lang.T("dwk_prog");
        if (paint) Text(progHead, headF, Muted, x, y);
        y += headH + Ce(8 * k);
        if (_programs.Count == 0)
        {
            string none = _tracked ? Lang.T("dwk_none_prog") : string.Format(Lang.T("dwk_noprog"), Lang.T("menu_status"), Lang.T("st_sub_disks"));
            int noneH = Ce(g.MeasureString(none, textF, width, fmt).Height);
            if (paint) using (var b = new SolidBrush(Ink)) g.DrawString(none, textF, b, new RectangleF(x, y, width, noneH + 3 * k), fmt);
            y += noneH;
        }
        else
        {
            int rowH = Ce(textF.GetHeight(g) + 9 * k);
            float numW = _programs.Max(p => W(StatusPage.DiskSize(p.Bytes), textF)) + 2 * k, nameW = Math.Min(_programs.Max(p => W(StatusPage.ProgramName(p.Program), textF)) + 2 * k, width * 0.42f);
            float barX = nameW + 14 * k, barRoom = width - barX - numW - 14 * k, barH = 8 * k;
            long most = _programs.Max(p => p.Bytes);
            foreach (var p in _programs)
            {
                if (paint)
                {
                    float lineY = y + (rowH - textF.GetHeight(g)) / 2f;
                    using (var b = new SolidBrush(White)) g.DrawString(StatusPage.ProgramName(p.Program), textF, b, new RectangleF(x, lineY, nameW, rowH), oneLine);
                    using (var path = RoundPath(new Rectangle(Ce(x + barX), Ce(y + (rowH - barH) / 2f), Math.Max(Ce(barH), (int)(barRoom * p.Bytes / most)), Ce(barH)), Ce(barH / 2f)))
                    using (var fill = new SolidBrush(Cyan))   // like the share bars of the list in Status → Disks
                        g.FillPath(fill, path);
                    string size = StatusPage.DiskSize(p.Bytes);
                    Text(size, textF, White, x + width - W(size, textF), lineY);
                }
                y += rowH;
            }
        }
        return y - y0;

        // Monday to Sunday: the bar in the colour of its level, the day's short name under it
        void Bars(long[] days, RectangleF r)
        {
            float slot = r.Width / days.Length, bw = slot * 0.6f, bottom = r.Bottom - smallH - 4 * k, room = bottom - r.Top;
            double scale = Math.Max(1, days.Max());
            using var baseline = new Pen(Color.FromArgb(40, 243, 247, 255), 1f);
            g.DrawLine(baseline, r.Left, bottom, r.Right, bottom);
            for (int i = 0; i < days.Length; i++)
            {
                float bx = r.Left + i * slot + (slot - bw) / 2f, bh = days[i] <= 0 ? 0 : Math.Max(2 * k, (float)(days[i] / scale) * room);
                if (bh > 0)
                    using (var fill = new SolidBrush(Level(days[i])))
                        Theme.FillBar(g, fill, new RectangleF(bx, bottom - bh, bw, bh), 3 * k);
                string name = _monday.AddDays(i).ToString("ddd", Lang.Culture);
                Text(name, smallF, Muted, r.Left + i * slot + (slot - W(name, smallF)) / 2f, bottom + 4 * k);
            }
        }
    }
}
