namespace GhostDeck;

/// <summary>
/// Status → Disks, the figures of whole days: under a disk's bars the week against the one before
/// it and the disk's biggest day; the card with an average day hour by hour; who writes to each
/// disk; the single files written to most. Laid out and drawn by LayoutDisks (UI/StatusDisks.cs),
/// each part by one function for both the height and the drawing.
/// </summary>
public sealed partial class StatusPage
{
    // These figures change slowly: asked of the engine at most every ten seconds, and the same
    // answer serves both passes of a refresh. Deleting the history empties them all.
    private sealed class DiskSlow
    {
        public readonly long At = Environment.TickCount64;
        public (double[] Average, int Days) Hours;
        public IReadOnlyList<DiskWrites.FileStat> Files = Array.Empty<DiskWrites.FileStat>();
        public (IReadOnlySet<string> Programs, long Least) Yesterday;
        public readonly Dictionary<int, (long Programs, long Windows, long Unknown, long Total)> Who = new();
        public readonly Dictionary<int, (int Day, long Bytes)> Biggest = new();
        public readonly Dictionary<int, int> FirstDay = new();
        public readonly Dictionary<(int Disk, int End), (long Now, long Before)> Weeks = new();
        public readonly Dictionary<int, long[,]> Map = new();
    }
    private DiskSlow? _diskSlow;
    private DiskSlow DiskSlowNow()
    {
        if (_diskSlow is { } hit && Environment.TickCount64 - hit.At < 10_000) return hit;
        return _diskSlow = new DiskSlow
        {
            Hours = DiskWrites.HourOfDay(),
            Files = DiskWrites.TopFiles(DiskFiles),
            Yesterday = DiskWrites.YesterdayTop(DiskPrograms),
        };
    }

    private static T DiskKept<TKey, T>(Dictionary<TKey, T> kept, TKey key, Func<T> ask) where TKey : notnull =>
        kept.TryGetValue(key, out var v) ? v : kept[key] = ask();

    private const long DiskWhoFrom = 100_000_000;   // a disk with less than this in seven days gets no "who writes" card

    // How much lower a small text starts than a larger one beside it, so both stand on one line:
    // Segoe UI has 81 percent of a line's height above that line, at every size and weight.
    private static int DkBase(Font large, Font small) => (int)Math.Round((large.Height - small.Height) * 0.81);

    // ---------------- beside the rate of writing ----------------

    // The drive's temperature at the card's right edge, on the line of "writing now": a drive warms
    // up when it is written to, so the two are read together. Amber from 70 °C, like the drives on
    // the other views. Nothing for a drive that reports none; where the name of the figure would run
    // into the rate (a narrow card, a long language), the figure stands alone.
    private void DrawDiskTemp(Graphics g, int disk, int right, int free, int y)
    {
        int t = Perf.DiskTemp(disk);
        if (t <= 0) return;
        string figure = t + " °C", name = Lang.T("dw_temp");
        int fw = TextRenderer.MeasureText(figure, DkValF, Size.Empty, DkLeft).Width, nw = TextRenderer.MeasureText(name, DkCellF, Size.Empty, DkLeft).Width;
        if (right - fw < free) return;
        TextRenderer.DrawText(g, figure, DkValF, new Rectangle(right - fw, y - DkBase(DkValF, DkCellF), fw + S(2), DkLine(DkValF)), t >= 70 ? Theme.Amber : Theme.Text, DkLeft);
        if (right - fw - S(6) - nw >= free)
            TextRenderer.DrawText(g, name, DkCellF, new Rectangle(right - fw - S(6) - nw, y, nw + S(2), DkLine(DkCellF)), Theme.Muted, DkLeft);
    }

    // ---------------- under a disk's bars ----------------

    /// <summary>
    /// The week on a disk's bars against the seven days before it, in percent. Whole days only: while
    /// the bars show the current week, today is not over, so the seven days up to yesterday are
    /// compared. null = the disk's history does not reach back that far, or nothing was written then.
    /// </summary>
    private int? DiskWeekChange(int disk, int back)
    {
        var slow = DiskSlowNow();
        int end = Math.Max(1, back);   // the last day compared, in days before today
        int first = DiskKept(slow.FirstDay, disk, () => DiskWrites.FirstDay(disk));
        var need = Clock.Today.AddDays(-end - 13);
        if (first == 0 || first > need.Year * 10000 + need.Month * 100 + need.Day) return null;
        var (now, before) = DiskKept(slow.Weeks, (disk, end), () => (DiskWrites.Daily(disk, 7, end).Sum(), DiskWrites.Daily(disk, 7, end + 7).Sum()));
        return before <= 0 ? null : (int)Math.Round(Math.Clamp((now - before) * 100.0 / before, -100, 9999));
    }

    // A real minus sign, a plus in front of a rise, and no exact figure above ten times as much.
    internal static string DiskChangeText(int pct) => pct > 999 ? "> +999 %" : (pct > 0 ? "+" : pct < 0 ? "\u2212" : "") + Math.Abs(pct) + " %";

    private static string DiskDate(int day) => new DateTime(day / 10000, day / 100 % 100, day % 100).ToString("dd.MM.yyyy");

    private int DiskRecordWidth((int Day, long Bytes) big) =>
        TextRenderer.MeasureText(Lang.T("dw_record"), DkSubF, Size.Empty, DkLeft).Width + S(6)
        + TextRenderer.MeasureText(DiskSize(big.Bytes), DkValF, Size.Empty, DkLeft).Width + S(6)
        + TextRenderer.MeasureText(DiskDate(big.Day), DkSubF, Size.Empty, DkLeft).Width;

    // One line, or two where the widest texts would not fit beside each other (measured for all the
    // disks and for any week, so the cards keep their height whatever week is shown); 0 = no disk has a day yet.
    private int DiskFactLines(List<DiskWrites.DiskStat> disks, int w)
    {
        var slow = DiskSlowNow();
        int change = TextRenderer.MeasureText("> +999 %", DkValF, Size.Empty, DkLeft).Width + S(6) + TextRenderer.MeasureText(Lang.T("dw_vs_prev"), DkSubF, Size.Empty, DkLeft).Width;
        int lines = 0;
        foreach (var d in disks)
        {
            var big = DiskKept(slow.Biggest, d.Number, () => DiskWrites.BiggestDay(d.Number));
            if (big.Bytes > 0) lines = Math.Max(lines, change + S(20) + DiskRecordWidth(big) <= w ? 1 : 2);
        }
        return lines;
    }

    // How the week shown compares with the one before it (left), and the day the disk was written
    // to most since GhostDeck has counted (right, or on a second line).
    private void DrawDiskFacts(Graphics g, int x, int y, int w, int disk, int back, int lines)
    {
        int low = DkBase(DkValF, DkSubF);   // the small text stands on the figure's line
        int Small(string text, int at, int ty, Color c)
        {
            int tw = TextRenderer.MeasureText(text, DkSubF, Size.Empty, DkLeft).Width;
            TextRenderer.DrawText(g, text, DkSubF, new Rectangle(at, ty + low, tw + S(2), DkLine(DkSubF)), c, DkLeft);
            return at + tw + S(6);
        }
        int Figure(string text, int at, int ty, Color c)
        {
            int tw = TextRenderer.MeasureText(text, DkValF, Size.Empty, DkLeft).Width;
            TextRenderer.DrawText(g, text, DkValF, new Rectangle(at, ty, tw + S(2), DkLine(DkValF)), c, DkLeft);
            return at + tw + S(6);
        }
        int used = 0;
        if (DiskWeekChange(disk, back) is { } pct)
        {
            // less than the week before is green, more is amber: which way it went, not whether it is a lot
            int at = Figure(DiskChangeText(pct), x, y, pct < 0 ? Theme.Green : pct > 0 ? Theme.Amber : Theme.Text);
            used = Small(Lang.T("dw_vs_prev"), at, y, Theme.Muted) - x;
        }
        var big = DiskKept(DiskSlowNow().Biggest, disk, () => DiskWrites.BiggestDay(disk));
        if (big.Bytes <= 0) return;
        bool second = lines > 1 && used > 0;
        // beside the comparison it starts at the card's half, or where the comparison ends
        int rx = used == 0 || second ? x : x + Math.Min(Math.Max(w / 2, used + S(14)), w - DiskRecordWidth(big));
        int ry = second ? y + DkValF.Height + S(2) : y;
        rx = Small(Lang.T("dw_record"), rx, ry, Theme.Muted);
        rx = Figure(DiskSize(big.Bytes), rx, ry, Theme.Text);
        Small(DiskDate(big.Day), rx, ry, Theme.Muted);
    }

    // ---------------- "new" beside a program ----------------

    private int DiskMarkWidth(string text) => TextRenderer.MeasureText(text, DkSubF, Size.Empty, DkLeft).Width + S(8) * 2;

    private void DrawDiskMark(Graphics g, int x, int cy, string text)
    {
        int w = DiskMarkWidth(text), h = DkSubF.Height + S(2);
        var r = new Rectangle(x, cy - h / 2, w, h);
        using (var fill = new SolidBrush(Color.FromArgb(48, Theme.Green))) Theme.FillBar(g, fill, r, S(4), left: true, right: true);
        TextRenderer.DrawText(g, text, DkSubF, new Rectangle(r.X + S(8), r.Y + (h - DkSubF.Height) / 2, w - S(8), DkLine(DkSubF)), Theme.Green, DkLeft);
    }

    // ---------------- the average day ----------------

    // Twenty-four columns: how much is written in each hour of the day, all the connected disks
    // together. The highest one stands out and carries its figure. Returns where the next card starts.
    private int LayoutDiskHours(Graphics? g, int top, int avail, int pad, int gap)
    {
        var (avg, days) = DiskSlowNow().Hours;
        double max = avg.Length == 24 ? avg.Max() : 0;
        if (days < 2 || max <= 0) return top;   // one day is no average
        int x = Pad + pad, w = avail - pad * 2, y = top + pad;
        string title = Lang.T("dw_hours_title"), sub = string.Format(Lang.T("dw_hours_sub"), days);
        int titleH = DkH(title, DkTitleF, w), subH = DkH(sub, DkSubF, w), plotH = S(72);
        int cardH = pad + titleH + S(2) + subH + S(10) + DkSubF.Height + S(2) + plotH + S(4) + DkSubF.Height + pad;
        if (g == null) return top + cardH + gap;

        Ui.FillCard(g, new RectangleF(Pad, top, avail, cardH));
        TextRenderer.DrawText(g, title, DkTitleF, new Rectangle(x, y, w, titleH), Theme.Text, DkWrap);
        y += titleH + S(2);
        TextRenderer.DrawText(g, sub, DkSubF, new Rectangle(x, y, w, subH), Theme.Muted, DkWrap);
        y += subH + S(10) + DkSubF.Height + S(2);
        int bottom = y + plotH, peak = Array.IndexOf(avg, max), space = S(3);
        // the columns share the width to the pixel: the last one ends where the card's text does
        int Left(int h) => x + (int)Math.Round(h * (w + space) / 24.0);
        using (var soft = new SolidBrush(Color.FromArgb(110, Theme.Accent)))
        using (var strong = new SolidBrush(Theme.Accent))
        using (var none = new SolidBrush(Theme.Border))
            for (int h = 0; h < 24; h++)
            {
                int bw = Math.Max(1, Left(h + 1) - space - Left(h)), bh = avg[h] > 0 ? Math.Max(S(2), (int)Math.Round(avg[h] / max * plotH)) : S(1);
                Theme.FillBar(g, h == peak ? strong : avg[h] > 0 ? soft : none, new RectangleF(Left(h), bottom - bh, bw, bh), S(3));
            }
        // the highest hour's figure over its column, kept inside the card
        string figure = peak + ":00 - " + (peak + 1) % 24 + ":00  ·  " + DiskSize(max);
        int fw = TextRenderer.MeasureText(figure, DkSubF, Size.Empty, DkLeft).Width, mid = (Left(peak) + Left(peak + 1) - space) / 2;
        TextRenderer.DrawText(g, figure, DkSubF, new Rectangle(Math.Clamp(mid - fw / 2, x, Math.Max(x, x + w - fw)), y - DkSubF.Height - S(2), fw + S(2), DkLine(DkSubF)), Theme.Text, DkLeft);
        DrawDiskHourNames(g, Enumerable.Range(0, 25).Select(Left).ToArray(), space, bottom + S(4), x, w);
        return top + cardH + gap;
    }

    // ---------------- the week map ----------------

    // One square = one hour of one day. The steps are fixed amounts, not parts of the disk's own
    // highest hour, so the same colour means the same amount on every disk, in every week and on
    // every computer whose picture somebody sends. One hue, from pale to full.
    private static readonly long[] DiskMapFrom = { 1, 100_000_000, 1_000_000_000, 5_000_000_000, 20_000_000_000 };
    private static readonly string[] DiskMapNames = { "< 100 MB", "100 MB - 1 GB", "1 - 5 GB", "5 - 20 GB", "> 20 GB" };
    private static readonly int[] DiskMapStrength = { 46, 92, 142, 196, 255 };

    private static Color DiskMapColor(int step)
    {
        if (step < 0) return Theme.RowAlt;
        int a = DiskMapStrength[step];
        int Mix(int over, int under) => (over * a + under * (255 - a)) / 255;
        return Color.FromArgb(Mix(Theme.Accent.R, Theme.Card.R), Mix(Theme.Accent.G, Theme.Card.G), Mix(Theme.Accent.B, Theme.Card.B));
    }
    private static int DiskMapStep(long bytes) => Array.FindLastIndex(DiskMapFrom, from => bytes >= from);

    // Where a disk's map is on the canvas, for the pointer: Read = the line above the squares that
    // tells one square's figure; X and Y = where each hour and day begins, with one more for the end.
    private sealed record DiskMap(Rectangle Read, int[] X, int[] Y, int Space, long[,] Bytes)
    {
        public Rectangle Square(int day, int hour) => new(X[hour], Y[day], X[hour + 1] - Space - X[hour], Y[day + 1] - Space - Y[day]);
        public Rectangle Area => Rectangle.FromLTRB(Read.Left, Read.Top, X[24], Y[7]);
    }
    private readonly Dictionary<int, DiskMap> _diskMaps = new();
    private (int Disk, int Day, int Hour)? _diskMapAt;   // the square under the pointer

    private static string DiskMapName(int day) => Clock.Today.AddDays(day - 6).ToString("ddd", Lang.Culture);
    private static string DiskMapDate(int day) => Clock.Today.AddDays(day - 6).ToString("dd.MM", Lang.Culture);
    private static string DiskMapDay(int day) => DiskMapName(day) + " " + DiskMapDate(day);
    private static string DiskMapText(int day, int hour, long bytes) =>
        DiskMapDay(day) + ", " + hour + ":00 - " + (hour + 1) % 24 + ":00  ·  " + (bytes > 0 ? DiskSize(bytes) : Lang.T("dw_map_none"));

    // One card per disk, side by side like the disks' own cards: seven days down, twenty-four hours
    // across. The line above the squares names the highest hour, or the square under the pointer.
    // A disk with nothing counted in the seven days has none. Returns where the next card starts.
    private int LayoutDiskMap(Graphics? g, int top, List<DiskWrites.DiskStat> disks, int cols, int cardW, int pad, int gap)
    {
        if (g != null) _diskMaps.Clear();
        var slow = DiskSlowNow();
        var shown = disks.Select(d => (Disk: d, Map: DiskKept(slow.Map, d.Number, () => DiskWrites.WeekHours(d.Number)))).Where(s => s.Map.Cast<long>().Any(v => v > 0)).ToList();
        if (shown.Count == 0) return top;
        int w = cardW - pad * 2, space = S(2), rowH = Math.Max(S(21), DkSubF.Height + S(6));
        string sub = Lang.T("dw_map_sub");
        static string Title(DiskWrites.DiskStat d) => string.Format(Lang.T("dw_map_title"), d.Letters.Length > 0 ? d.Letters.Replace(":", "") : d.Number.ToString());
        var legend = new List<(Color? Dot, string Text)> { (DiskMapColor(-1), Lang.T("dw_map_none")) };
        for (int i = 0; i < DiskMapFrom.Length; i++) legend.Add((DiskMapColor(i), DiskMapNames[i]));
        int titleH = shown.Max(s => DkH(Title(s.Disk), DkTitleF, w)), subH = DkH(sub, DkSubF, w), legendH = DiskDots(null, 0, 0, w, legend);
        int cardH = pad + titleH + S(2) + subH + S(10) + DkSubF.Height + S(10) + 7 * (rowH + space) + S(4) + DkSubF.Height + S(10) + legendH + pad;
        // the days in two columns, the name and the date: names differ in length, dates stand under each other
        int Widest(Func<int, string> text) => Enumerable.Range(0, 7).Max(i => TextRenderer.MeasureText(text(i), DkSubF, Size.Empty, DkLeft).Width);
        int nameW = Widest(DiskMapName) + S(8), dateW = Widest(DiskMapDate), dayW = nameW + dateW + S(12);
        for (int i = 0; g != null && i < shown.Count; i++)
        {
            var (d, map) = shown[i];
            int cx = Pad + i % cols * (cardW + gap), cy = top + i / cols * (cardH + gap), x = cx + pad, y = cy + pad;
            Ui.FillCard(g, new RectangleF(cx, cy, cardW, cardH));
            TextRenderer.DrawText(g, Title(d), DkTitleF, new Rectangle(x, y, w, titleH), Theme.Text, DkWrap);
            y += titleH + S(2);
            TextRenderer.DrawText(g, sub, DkSubF, new Rectangle(x, y, w, subH), Theme.Muted, DkWrap);
            y += subH + S(10);
            var read = new Rectangle(x, y, w, DkLine(DkSubF));
            int bestDay = 0, bestHour = 0;
            for (int day = 0; day < 7; day++)
                for (int h = 0; h < 24; h++)
                    if (map[day, h] > map[bestDay, bestHour]) (bestDay, bestHour) = (day, h);
            TextRenderer.DrawText(g, string.Format(Lang.T("dw_map_most"), DiskMapText(bestDay, bestHour, map[bestDay, bestHour])), DkSubF, read, Theme.Text, DkLeft);
            y += DkSubF.Height + S(10);
            // the squares share the width to the pixel, so the last column ends where the card's text does
            int left = x + dayW, room = w - dayW + space;
            var at = new DiskMap(read, Enumerable.Range(0, 25).Select(h => left + (int)Math.Round(h * room / 24.0)).ToArray(), Enumerable.Range(0, 8).Select(n => y + n * (rowH + space)).ToArray(), space, map);
            _diskMaps[d.Number] = at;
            for (int day = 0; day < 7; day++)
            {
                var ink = day == 6 ? Theme.Text : Theme.Muted;
                int ty = at.Y[day] + (rowH - DkSubF.Height) / 2;
                TextRenderer.DrawText(g, DiskMapName(day), DkSubF, new Rectangle(x, ty, nameW, DkLine(DkSubF)), ink, DkLeft);
                TextRenderer.DrawText(g, DiskMapDate(day), DkSubF, new Rectangle(x + nameW, ty, dateW, DkLine(DkSubF)), ink, DkRight);
                for (int h = 0; h < 24; h++)
                {
                    if (map[day, h] < 0) continue;   // an hour of today that has not begun
                    using var fill = new SolidBrush(DiskMapColor(DiskMapStep(map[day, h])));
                    g.FillRectangle(fill, at.Square(day, h));
                }
            }
            y = at.Y[7] + S(4);
            DrawDiskHourNames(g, at.X, space, y, left, w - dayW);
            y += DkSubF.Height + S(10);
            DiskDots(g, x, y, w, legend);
        }
        return top + (shown.Count + cols - 1) / cols * (cardH + gap);
    }

    // The pointer over a map: which square, and a repaint of that map's part of the canvas when it changed.
    private void DiskMapMouse(Point? p)
    {
        (int Disk, int Day, int Hour)? at = null;
        if (p is { } pt && _statusSub == SubDisks)
            foreach (var (disk, m) in _diskMaps)
            {
                int day = Array.FindLastIndex(m.Y, v => pt.Y >= v), hour = Array.FindLastIndex(m.X, v => pt.X >= v);
                if (day is >= 0 and < 7 && hour is >= 0 and < 24 && m.Bytes[day, hour] >= 0) { at = (disk, day, hour); break; }
            }
        if (at == _diskMapAt) return;
        foreach (int disk in new[] { _diskMapAt?.Disk, at?.Disk }.OfType<int>().Distinct())
            if (_diskMaps.TryGetValue(disk, out var m)) _canvas.Invalidate(Rectangle.Inflate(m.Area, S(3), S(3)));
        _diskMapAt = at;
    }

    // Painted over the buffer, like the slide of the bars: the line above the squares with the
    // square under the pointer, and a frame around that square.
    private void DrawDiskMapCursor(Graphics g)
    {
        if (_statusSub != SubDisks || _diskMapAt is not { } at || !_diskMaps.TryGetValue(at.Disk, out var m) || m.Bytes[at.Day, at.Hour] < 0) return;
        using (var back = new SolidBrush(Theme.Card)) g.FillRectangle(back, m.Read);
        TextRenderer.DrawText(g, DiskMapText(at.Day, at.Hour, m.Bytes[at.Day, at.Hour]), DkSubF, m.Read, Theme.Accent, DkLeft);
        var r = m.Square(at.Day, at.Hour);
        using var ring = new Pen(Theme.Text, Math.Max(1, S(1)));
        g.DrawRectangle(ring, r.X - 1, r.Y - 1, r.Width + 1, r.Height + 1);
    }

    // Hours under twenty-four columns that begin at x[0..23]; one that would run into the one before it is left out.
    private void DrawDiskHourNames(Graphics g, int[] x, int space, int y, int left, int width)
    {
        int free = int.MinValue;
        foreach (int h in new[] { 0, 6, 12, 18, 23 })
        {
            string t = h + ":00";
            int tw = TextRenderer.MeasureText(t, DkSubF, Size.Empty, DkLeft).Width;
            int at = Math.Clamp((x[h] + x[h + 1] - space) / 2 - tw / 2, left, left + width - tw);
            if (at < free) continue;
            TextRenderer.DrawText(g, t, DkSubF, new Rectangle(at, y, tw + S(2), DkLine(DkSubF)), Theme.Faint, DkLeft);
            free = at + tw + S(10);
        }
    }

    // ---------------- who writes to a disk ----------------

    // One card per disk, side by side like the disks' own cards: how much of the last seven days was
    // written by programs, by Windows itself, and by programs that are not known. A disk with next
    // to nothing written has none. Returns where the next card starts.
    private int LayoutDiskWho(Graphics? g, int top, List<DiskWrites.DiskStat> disks, int cols, int cardW, int pad, int gap)
    {
        var slow = DiskSlowNow();
        var shown = disks.Select(d => (Disk: d, Who: DiskKept(slow.Who, d.Number, () => DiskWrites.Who(d.Number)))).Where(s => s.Who.Total >= DiskWhoFrom).ToList();
        if (shown.Count == 0) return top;
        int w = cardW - pad * 2, barH = S(16);
        string note = Lang.T("dw_who_note");
        static string Title(DiskWrites.DiskStat d) => string.Format(Lang.T("dw_who"), d.Letters.Length > 0 ? d.Letters.Replace(":", "") : d.Number.ToString());
        static List<(Color Fill, string Name, long Value)> Parts((long Programs, long Windows, long Unknown, long Total) p) =>
            new List<(Color, string, long)> { (Theme.Accent, "dw_who_prog", p.Programs), (Theme.Muted, "dw_who_win", p.Windows), (Theme.BorderStrong, "dw_prog_rest", p.Unknown) }
                .Where(i => i.Item3 > 0).ToList();
        static IEnumerable<(Color? Dot, string Text)> Items((long Programs, long Windows, long Unknown, long Total) p) =>
            Parts(p).Select(i => ((Color?)i.Fill, Lang.T(i.Name) + " " + SharePct(i.Value / (double)p.Total) + " (" + DiskSize(i.Value) + ")"));
        int titleH = shown.Max(s => DkH(Title(s.Disk), DkTitleF, w)), itemsH = shown.Max(s => DiskDots(null, 0, 0, w, Items(s.Who))), noteH = DkH(note, DkSubF, w);
        int cardH = pad + titleH + S(10) + barH + S(8) + itemsH + S(6) + noteH + pad;
        for (int i = 0; g != null && i < shown.Count; i++)
        {
            var (d, who) = shown[i];
            int cx = Pad + i % cols * (cardW + gap), cy = top + i / cols * (cardH + gap), x = cx + pad, y = cy + pad;
            Ui.FillCard(g, new RectangleF(cx, cy, cardW, cardH));
            TextRenderer.DrawText(g, Title(d), DkTitleF, new Rectangle(x, y, w, titleH), Theme.Text, DkWrap);
            y += titleH + S(10);
            var parts = Parts(who);
            int space = S(2), room = w - space * (parts.Count - 1), at = x;
            long done = 0;
            for (int k = 0; k < parts.Count; k++)
            {
                done += parts[k].Value;
                int end = x + space * k + (int)Math.Round(room * (done / (double)who.Total));
                using var fill = new SolidBrush(parts[k].Fill);
                Theme.FillBar(g, fill, new RectangleF(at, y, Math.Max(1, end - at), barH), S(4), top: false, left: k == 0, right: k == parts.Count - 1);
                at = end + space;
            }
            y += barH + S(8);
            DiskDots(g, x, y, w, Items(who));
            TextRenderer.DrawText(g, note, DkSubF, new Rectangle(x, y + itemsH + S(6), w, noteH), Theme.Faint, DkWrap);
        }
        return top + (shown.Count + cols - 1) / cols * (cardH + gap);
    }

    // ---------------- the single files ----------------

    // The files written to most in the last seven days, whatever range the list above shows. "···"
    // has the same lines as a file under an open folder. Returns where the next card starts.
    private int LayoutDiskFiles(Graphics? g, int top, int avail, int pad, int gap)
    {
        var files = DiskSlowNow().Files;
        if (files.Count == 0) return top;
        int x = Pad + pad, w = avail - pad * 2, y = top + pad;
        string title = Lang.T("dw_files_title");
        int titleH = DkH(title, DkTitleF, w), rowH = DkCellF.Height + S(14);
        int cardH = pad + titleH + S(8) + files.Count * rowH + pad;
        if (g == null) return top + cardH + gap;

        Ui.FillCard(g, new RectangleF(Pad, top, avail, cardH));
        TextRenderer.DrawText(g, title, DkTitleF, new Rectangle(x, y, w, titleH), Theme.Text, DkWrap);
        y += titleH + S(8);
        int dotsW = S(34), numW = TextRenderer.MeasureText("999,99 TB", DkRowF, Size.Empty, DkLeft).Width + S(16);
        int textW = w - dotsW - numW - S(12);
        using var rule = new Pen(Theme.Border);
        foreach (var f in files)
        {
            g.DrawLine(rule, x - S(6), y, x + w + S(6), y);
            int slash = f.Path.LastIndexOf('\\'), ty = y + (rowH - DkCellF.Height) / 2;
            string name = f.Path[(slash + 1)..], folder = slash > 0 ? f.Path[..slash] : "";
            string who = DiskWrites.HiveOfFile(f.Path).Length > 0 ? Lang.T("dw_reg_group") : f.Program.Length == 0 ? Lang.T("dw_noprog") : f.Program == "System" ? "Windows" : f.Program;
            int nameW = Math.Min(TextRenderer.MeasureText(name, DkCellF, Size.Empty, DkLeft).Width, textW * 6 / 10);
            TextRenderer.DrawText(g, name, DkCellF, new Rectangle(x, ty, nameW + S(2), DkLine(DkCellF)), Theme.Text,
                DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a file's name; the row's menu copies the whole path
            int wx = x + nameW + S(10);
            TextRenderer.DrawText(g, who + "  ·  " + folder, DkSubF, new Rectangle(wx, ty + DkBase(DkCellF, DkSubF), Math.Max(S(20), x + textW - wx), DkLine(DkSubF)), Theme.Muted,
                DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: the program and the file's folder, shortened in the middle; the row's menu copies the whole path
            TextRenderer.DrawText(g, DiskSize(f.Value), DkRowF, new Rectangle(x + w - dotsW - numW, ty, numW - S(10), DkLine(DkRowF)), Theme.Text, DkRight);
            var dots = new Rectangle(x + w - dotsW, y, dotsW, rowH);
            TextRenderer.DrawText(g, "···", DkRowF, dots, Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            _diskRowHits.Add((dots, f.Path, false));
            y += rowH;
        }
        return top + cardH + gap;
    }
}
