using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// What the three disk-write widgets share: which disk a widget is about and what the engine
/// (Core/DiskWrites.cs) says about it. A widget reads only what the engine already holds in
/// memory; nothing here touches a drive or starts anything.
/// </summary>
internal static class DiskWidgetData
{
    public const string KDisk = "disk";

    /// <summary>The values of the "Disk" setting: the disk Windows is on, every disk together, or a drive letter.</summary>
    public static readonly string[] DiskChoices = new[] { "sys", "all" }.Concat(Enumerable.Range('A', 26).Select(ch => ((char)ch).ToString())).ToArray();

    private static readonly string SysLetter = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C").TrimEnd('\\', ':');

    private static bool Has(DiskWrites.DiskStat d, string letter) =>
        d.Letters.Split(new[] { ' ', ':', ',' }, StringSplitOptions.RemoveEmptyEntries).Any(l => l.Equals(letter, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The disks a setting stands for and how the widget names them: every disk for "all", else
    /// the one disk that carries the letter (the system's for "sys"). An empty list = that disk is
    /// not there now (a drive that was unplugged).
    /// </summary>
    public static (IReadOnlyList<DiskWrites.DiskStat> Disks, string Caption) Pick(string choice)
    {
        var all = DiskWrites.Disks();
        if (choice == "all") return (all, Lang.T("dash_disk_all"));
        string letter = choice == "sys" ? SysLetter : choice;
        return (all.Where(d => Has(d, letter)).Take(1).ToList(), string.Format(Lang.T("dw_disk"), letter));
    }

    /// <summary>
    /// The "Disk" setting's row: the system disk, all disks, then the letters there are now. A
    /// letter the widget is set to and that is not there now (an unplugged drive) stays in the row,
    /// named as not connected: without it the row would show the default as if that were the choice.
    /// </summary>
    public static DashOptionDef DiskDef(string current)
    {
        var items = new List<(string, string)> { ("sys", Lang.T("dash_disk_sys")), ("all", Lang.T("dash_disk_all")) };
        foreach (var d in DiskWrites.Disks().OrderBy(d => d.Letters))
            foreach (string l in d.Letters.Split(new[] { ' ', ':', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (l.Length == 1 && Array.IndexOf(DiskChoices, l) >= 0 && !items.Any(i => i.Item1 == l)) items.Add((l, string.Format(Lang.T("dw_disk"), l)));   // Windows gives drive letters in capitals, as the choices are
        if (current.Length == 1 && !items.Any(i => i.Item1 == current))
            items.Add((current, string.Format(Lang.T("dash_disk_absent"), string.Format(Lang.T("dw_disk"), current))));
        return new DashOptionDef(KDisk, DashOptKind.Choice, Lang.T("dash_opt_disk")) { Default = "sys", Items = items };
    }

    // The programs of a range, one answer for every widget that shows that range. Working it out
    // reads every file the engine holds, so it is done on a pool thread, at most every three
    // seconds per range (the engine samples every three), and never by the window thread, the first
    // time included: a widget asks, gets the last answer at once (an empty one the very first time)
    // and repaints when a newer one has arrived. Eight copies of the widget cost what one costs.
    private sealed class TopAnswer { public long At = -10_000; public IReadOnlyList<DiskWrites.ProgramStat> Rows = Array.Empty<DiskWrites.ProgramStat>(); public int Version; }
    private static readonly TopAnswer[] _top = { new(), new(), new(), new(), new(), new() };   // by range, DiskWrites.RangeHour .. RangeAll
    private static readonly int[] _topBusy = new int[6];
    public const int TopRows = 8;

    /// <summary>The programs that wrote most in a range (the last answer worked out) and that answer's number, which changes with every new answer.</summary>
    public static (IReadOnlyList<DiskWrites.ProgramStat> Rows, int Version) Top(int range)
    {
        range = Math.Clamp(range, 0, _top.Length - 1);
        var cur = Volatile.Read(ref _top[range]);
        // the first answer is worked out on a pool thread like every other: the widget opens empty for a moment and fills in
        if (Environment.TickCount64 - cur.At >= 3000 && Interlocked.CompareExchange(ref _topBusy[range], 1, 0) == 0)
            Task.Run(() =>
            {
                try
                {
                    var rows = DiskWrites.Programs(range, TopRows).Programs;
                    // one writer at a time (the gate), and the number follows the answer that is there now: two answers never carry the same number
                    Volatile.Write(ref _top[range], new TopAnswer { At = Environment.TickCount64, Rows = rows, Version = Volatile.Read(ref _top[range]).Version + 1 });
                }
                catch { }
                finally { Volatile.Write(ref _topBusy[range], 0); }
            });
        return (cur.Rows, cur.Version);
    }

    /// <summary>The preview tool and the tests only: asks for a range and waits, at most <paramref name="ms"/>, for its first answer, so one drawn frame shows the rows.</summary>
    internal static void TopWait(int range, int ms)
    {
        range = Math.Clamp(range, 0, _top.Length - 1);
        long until = Environment.TickCount64 + ms;
        Top(range);
        while (Volatile.Read(ref _top[range]).Version == 0 && Environment.TickCount64 < until) Thread.Sleep(10);
    }

    /// <summary>A size as a number and its unit apart ("118", "GB"), so a widget can set them in two sizes.</summary>
    public static (string Number, string Unit) Split(double bytes)
    {
        string s = StatusPage.DiskSize(bytes);
        int cut = s.LastIndexOf(' ');
        return cut < 0 ? (s, "") : (s[..cut], s[(cut + 1)..]);
    }

    /// <summary>The colour of a day's writes to one disk, as on Status → Disks: ordinary, a lot, very much.</summary>
    public static Color LevelColor(double bytesPerDay) =>
        bytesPerDay > DiskWrites.DayHighBytes ? Theme.Red : bytesPerDay > DiskWrites.DayTypicalBytes ? Theme.Amber : Theme.Green;

    public static void OpenDisks(DashContext c) => (c.Owner.FindForm() as MainForm)?.ShowStatusDisks();
}

/// <summary>
/// Disk writes today: how much was written to a disk since midnight, as one large number with
/// its unit, the widget's name above it and "Today · Disk C" under it. The counter behind it
/// always runs (it does not need file tracking).
///
/// Settings: which disk (the one Windows is on, all together, or a letter), the colour of the
/// number (by default the level of the day for one disk: up to 30 GB, 30 to 100 GB, above; plain
/// for all disks together, where a level per disk says nothing), the label and its colour.
/// A click opens Status → Disks.
/// </summary>
internal sealed class DiskTodayWidget : DashWidget
{
    private const string KColor = "color";
    private readonly string _disk;
    private string _painted = "";

    public DiskTodayWidget(DashWidgetDef def, DashOptions opt) : base(def, opt)
    {
        _disk = opt.Choice(DiskWidgetData.KDisk, "sys", DiskWidgetData.DiskChoices);
    }

    private const TextFormatFlags Centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding;

    // what is shown now: the number, its unit, the line under them, the number's own colour; Number "" = the picked disk is not there
    private (string Number, string Unit, string Sub, Color Own) Now()
    {
        var (disks, caption) = DiskWidgetData.Pick(_disk);
        if (disks.Count == 0) return ("", "", caption, Theme.Text);
        long today = disks.Sum(d => d.Today);
        var (num, unit) = DiskWidgetData.Split(today);
        // the level's colour is a figure for one disk; "all disks" keeps the plain colour also when one disk is all there is
        return (num, unit, Lang.T("dw_today") + " · " + caption, _disk != "all" ? DiskWidgetData.LevelColor(today) : Theme.Text);
    }

    private (Rectangle title, Rectangle value, Rectangle sub, Font valueF, Font unitF) Layout(Rectangle r, DashContext c)
    {
        var inner = Inner(r, c);
        var tf = c.Font(10f); var sf = c.Font(9f);
        int titleH = Math.Min(tf.Height * 2, TextRenderer.MeasureText(Caption, tf, new Size(inner.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height);
        var vf = c.PxFont(Math.Min(inner.Height * 0.30f, inner.Width * 0.24f), FontStyle.Bold);
        var uf = c.PxFont(Math.Min(inner.Height * 0.15f, inner.Width * 0.12f));
        int subH = sf.Height * 2;
        int gap = c.S(6);
        int total = titleH + gap + vf.Height + gap + subH;
        int top = inner.Top + Math.Max(0, (inner.Height - total) / 2);
        return (new Rectangle(inner.Left, top, inner.Width, titleH),
                new Rectangle(inner.Left, top + titleH + gap, inner.Width, vf.Height),
                new Rectangle(inner.Left, top + titleH + gap + vf.Height + gap, inner.Width, subH), vf, uf);
    }

    public override void PaintStatic(Graphics g, Rectangle r, DashContext c)
    {
        Frame(g, r);
        var (title, _, _, _, _) = Layout(r, c);
        TextRenderer.DrawText(g, Caption, c.Font(10f), title, Tint("labelc", Theme.Muted), Centre | TextFormatFlags.WordBreak);
    }

    public override void PaintLive(Graphics g, Rectangle r, DashContext c)
    {
        var (_, value, sub, vf, uf) = Layout(r, c);
        var now = Now();
        _painted = now.Number + now.Unit + now.Sub + now.Own.ToArgb();
        if (now.Number.Length == 0) { DashPaint.Note(g, Rectangle.Union(value, sub), c, Lang.T("dash_sel_none")); return; }
        // the number and its unit stand on one line, the unit smaller, the pair centred
        int nw = TextRenderer.MeasureText(now.Number, vf, Size.Empty, TextFormatFlags.NoPadding).Width;
        int uw = TextRenderer.MeasureText(now.Unit, uf, Size.Empty, TextFormatFlags.NoPadding).Width;
        int gap = c.S(4), x = value.Left + Math.Max(0, (value.Width - nw - gap - uw) / 2);
        TextRenderer.DrawText(g, now.Number, vf, new Rectangle(x, value.Top, nw + c.S(2), vf.Height), Tint(KColor, now.Own), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        // the unit sits on the number's baseline: both fonts are Segoe UI, so the bottoms of the two lines differ by the difference of their descents
        int uy = value.Top + (int)Math.Round(vf.Height * 0.80f - uf.Height * 0.80f);
        TextRenderer.DrawText(g, now.Unit, uf, new Rectangle(x + nw + gap, uy, uw + c.S(2), uf.Height), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, now.Sub, c.Font(9f), sub, Theme.Muted, Centre | TextFormatFlags.WordBreak);
    }

    public override bool LiveChanged(DashContext c)
    {
        var now = Now();
        return now.Number + now.Unit + now.Sub + now.Own.ToArgb() != _painted;
    }

    public override void Click(Point p, Rectangle r, DashContext c) => DiskWidgetData.OpenDisks(c);

    public override IReadOnlyList<DashOptionDef> OptionDefs(DashContext c) => new[]
    {
        DiskWidgetData.DiskDef(_disk),
        new DashOptionDef(KColor, DashOptKind.Color, Lang.T("dash_opt_value_color")) { Default = "auto", Auto = _ => Theme.Green },
        LabelDef(Theme.Muted),
    };
}

/// <summary>
/// Disk writes hour by hour: one bar per clock hour, the newest (the hour that is running) on
/// the right, with the figure of the last sixty minutes beside the title. The hours come from
/// the per-disk counter, which always runs and keeps seven days of hours. Under the bars the
/// first hour in view and "now"; left of them the height of the tallest bar. The cursor over a
/// bar names its hour and its figure.
///
/// Settings: which disk, how many hours in view (6, 12, 24 or 48), the colour of the bars, the
/// label and its colour. A click opens Status → Disks.
/// </summary>
internal sealed class DiskHoursWidget : DashWidget
{
    private const string KColor = "color", KRange = "range";
    private static readonly string[] Ranges = { "6", "12", "24", "48" };
    private readonly string _disk;
    private readonly int _hours;
    private string _painted = "";
    // what the last paint drew, for the reading at the cursor
    private Rectangle _plot, _plotOf;
    private long[] _drawn = Array.Empty<long>();
    private DateTime _drawnEnd;
    private long _dataAt = -10_000;
    private long[] _data = Array.Empty<long>();
    private long _hour;
    private bool _there;

    public DiskHoursWidget(DashWidgetDef def, DashOptions opt) : base(def, opt)
    {
        _disk = opt.Choice(DiskWidgetData.KDisk, "sys", DiskWidgetData.DiskChoices);
        _hours = int.Parse(opt.Choice(KRange, "12", Ranges), System.Globalization.CultureInfo.InvariantCulture);
    }

    // The bars and the last hour's figure, read from the engine at most every three seconds (it
    // samples every three) and at once when the clock hour changes. Both come from one look at the
    // same drives: the ones the setting stands for and that are connected now. The hour the look
    // was taken in is kept with the bars, so the labels under them are of the same hour.
    private void Read()
    {
        long now = Environment.TickCount64;
        if (now - _dataAt < 3000 && _data.Length == _hours && _dataEnd.Hour == DateTime.Now.Hour) return;
        _dataAt = now;
        var (disks, _) = DiskWidgetData.Pick(_disk);
        _there = disks.Count > 0;
        if (!_there) { _data = new long[_hours]; _hour = 0; _dataEnd = DateTime.Now; return; }
        (_data, _hour, _dataEnd) = DiskWrites.HourlyOf(_hours, disks.Select(d => d.Number).ToList());
    }
    private DateTime _dataEnd = DateTime.MinValue;

    // What the picture is made of: every bar's height in thousandths of the tallest, the two figures
    // as they are written, and the hour the bars end at. A bar that grows from nothing to something
    // changes it, however few megabytes that is.
    private string Signature()
    {
        long max = Math.Max(1, _data.Length > 0 ? _data.Max() : 1);
        return string.Join(",", _data.Select(v => v <= 0 ? 0 : 1 + v * 1000 / max)) + "|" + StatusPage.DiskSize(max) + "|" + StatusPage.DiskSize(_hour) + "|" + _dataEnd.Hour + "|" + _there;
    }

    private const TextFormatFlags Plain = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    public override void PaintStatic(Graphics g, Rectangle r, DashContext c)
    {
        Frame(g, r);
        var inner = Inner(r, c);
        var f = c.Font(11f, FontStyle.Bold);
        TextRenderer.DrawText(g, ScenesWidget.Fit(Caption, f, Math.Max(c.S(40), inner.Width - c.S(22)), 1), f, new Rectangle(inner.Left, inner.Top, inner.Width - c.S(22), f.Height),
            Tint("labelc", Theme.Text), TextFormatFlags.Left | TextFormatFlags.Top | Plain);
    }

    public override void PaintLive(Graphics g, Rectangle r, DashContext c)
    {
        _plot = Rectangle.Empty;
        Read();
        _painted = Signature();
        var inner = Inner(r, c);
        var titleF = c.Font(11f, FontStyle.Bold);
        var valF = c.Font(9.5f, FontStyle.Bold);
        var axisF = c.Font(8.5f);
        var bar = Tint(KColor, Theme.Accent);
        int top = inner.Top + titleF.Height + c.S(4);
        if (!_there) { DashPaint.Note(g, Rectangle.FromLTRB(inner.Left, top, inner.Right, inner.Bottom), c, Lang.T("dash_sel_none")); return; }

        // The last sixty minutes in the bars' colour ("9,4 GB") and what it is. A tile two rows high
        // has a line for it under the title and, over the plot, the tallest bar's figure. A tile one
        // row high gives those two lines to the bars: the figure moves beside the title when it fits
        // before the corner of the tile's menu button, else to the middle of the line under the bars.
        string val = StatusPage.DiskSize(_hour), what = Lang.T("dw_hour");
        int vw = TextRenderer.MeasureText(val, valF, Size.Empty, Plain).Width;
        long max = Math.Max(1, _data.Max());
        int axisH = axisF.Height + c.S(2);
        bool low = inner.Height < titleF.Height + valF.Height + axisF.Height * 2 + c.S(70);
        bool valueUnder = false;
        Rectangle plot;
        if (low)
        {
            int room = Math.Max(c.S(40), inner.Width - c.S(22));
            int titleW = TextRenderer.MeasureText(ScenesWidget.Fit(Caption, titleF, room, 1), titleF, Size.Empty, Plain).Width;
            if (titleW + c.S(10) + vw <= room)
                TextRenderer.DrawText(g, val, valF, new Rectangle(inner.Left + titleW + c.S(10), inner.Top + titleF.Height - valF.Height - c.S(1), vw + c.S(2), valF.Height), bar, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
            else valueUnder = true;
            plot = Rectangle.FromLTRB(inner.Left, top + c.S(4), inner.Right, inner.Bottom - axisH);
        }
        else
        {
            TextRenderer.DrawText(g, val, valF, new Rectangle(inner.Left, top, vw + c.S(2), valF.Height), bar, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
            int whatW = TextRenderer.MeasureText(what, axisF, Size.Empty, Plain).Width;
            if (vw + c.S(8) + whatW <= inner.Width)
                TextRenderer.DrawText(g, what, axisF, new Rectangle(inner.Left + vw + c.S(8), top + valF.Height - axisF.Height, whatW + c.S(2), axisF.Height), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
            top += valF.Height + c.S(6);
            plot = Rectangle.FromLTRB(inner.Left, top + axisF.Height + c.S(2), inner.Right, inner.Bottom - axisH);
            if (_data.Max() > 0 && plot.Height >= c.S(10))
                TextRenderer.DrawText(g, StatusPage.DiskSize(max), axisF, new Rectangle(plot.Left, top, plot.Width, axisF.Height), Theme.Faint, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
        }
        if (plot.Height < c.S(10) || plot.Width < c.S(40)) return;
        using (var dash = new Pen(Theme.Border) { DashStyle = DashStyle.Dash }) g.DrawLine(dash, plot.Left, plot.Top, plot.Right, plot.Top);
        using (var basePen = new Pen(Theme.Border)) g.DrawLine(basePen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        int n = _data.Length;
        float slot = plot.Width / (float)n, bw = Math.Max(c.Sf(2), slot * 0.68f);
        using (var fill = new SolidBrush(bar))
            for (int i = 0; i < n; i++)
            {
                if (_data[i] <= 0) continue;
                float h = Math.Max(c.Sf(2), (float)(_data[i] / (double)max) * (plot.Height - 1));
                // whole pixels: every column of the same width, its straight sides sharp
                float left = (float)Math.Round(plot.Left + i * slot + (slot - bw) / 2), t = (float)Math.Round(plot.Bottom - h);
                Theme.FillBar(g, fill, new RectangleF(left, t, Math.Max(1, (float)Math.Round(bw)), plot.Bottom - t), c.Sf(3));
            }
        // under the bars: the first hour in view on the left, "now" on the right (the hour the bars were read in)
        var end = _dataEnd;
        string first = end.AddHours(-(n - 1)).ToString("HH") + ":00", last = Lang.T("st_hist_now");
        TextRenderer.DrawText(g, first, axisF, new Rectangle(plot.Left, plot.Bottom + c.S(2), plot.Width / 2, axisF.Height), Theme.Faint, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
        TextRenderer.DrawText(g, last, axisF, new Rectangle(plot.Left + plot.Width / 2, plot.Bottom + c.S(2), plot.Width - plot.Width / 2, axisF.Height), Theme.Faint, TextFormatFlags.Right | TextFormatFlags.Top | Plain);
        if (valueUnder)
            TextRenderer.DrawText(g, val, axisF, new Rectangle(plot.Left, plot.Bottom + c.S(2), plot.Width, axisF.Height), bar, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | Plain);
        _plot = plot; _plotOf = r; _drawn = _data; _drawnEnd = end;
    }

    public override bool LiveChanged(DashContext c) { Read(); return Signature() != _painted; }
    public override void Click(Point p, Rectangle r, DashContext c) => DiskWidgetData.OpenDisks(c);

    public override bool FollowsPointer => true;

    // The bar under the cursor: a frame around its slot and, over the plot, its hour and its figure.
    public override void PaintPointer(Graphics g, Rectangle r, Point p, DashContext c)
    {
        if (_plot.IsEmpty || _plotOf != r || _drawn.Length == 0 || !Rectangle.Inflate(_plot, 0, c.S(6)).Contains(p)) return;
        int n = _drawn.Length;
        float slot = _plot.Width / (float)n;
        int i = Math.Clamp((int)((p.X - _plot.Left) / slot), 0, n - 1);
        var from = _drawnEnd.AddHours(-(n - 1 - i));
        string text = from.ToString("HH") + ":00 - " + from.AddHours(1).ToString("HH") + ":00  ·  " + StatusPage.DiskSize(_drawn[i]);
        var f = c.Font(9f, FontStyle.Bold);
        int tw = TextRenderer.MeasureText(text, f, Size.Empty, Plain).Width, pad = c.S(6);
        using (var mark = new Pen(Theme.Text)) g.DrawRectangle(mark, _plot.Left + i * slot, _plot.Top, Math.Max(1f, slot - 1), _plot.Height);
        int bx = Math.Clamp((int)(_plot.Left + i * slot + slot / 2 - tw / 2f) - pad, _plot.Left, Math.Max(_plot.Left, _plot.Right - tw - pad * 2));
        var box = new Rectangle(bx, _plot.Top - f.Height - c.S(6), tw + pad * 2, f.Height + c.S(4));
        using (var back = new SolidBrush(Theme.Card)) g.FillRectangle(back, box);
        using (var edge = new Pen(Theme.BorderStrong)) g.DrawRectangle(edge, box);
        TextRenderer.DrawText(g, text, f, new Rectangle(box.Left + pad, box.Top + c.S(2), tw + c.S(2), f.Height), Theme.Text, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
    }

    public override IReadOnlyList<DashOptionDef> OptionDefs(DashContext c) => new[]
    {
        DiskWidgetData.DiskDef(_disk),
        new DashOptionDef(KRange, DashOptKind.Choice, Lang.T("dash_opt_range")) { Default = "12", Items = Ranges.Select(h => (h, h + " h")).ToArray() },
        new DashOptionDef(KColor, DashOptKind.Color, Lang.T("dash_opt_bar_color")) { Default = "auto", Auto = _ => Theme.Accent },
        LabelDef(Theme.Text),
    };
}

/// <summary>
/// Writes the most: the programs that wrote most to the disks in a range, all disks together,
/// as rows of a name, a figure and a bar (the bar is the row's part of the largest row). As
/// many rows as the tile has room for. Programs are known only while files are tracked
/// (Status → Disks), so with tracking off the tile says what it needs instead.
///
/// Settings: the range (the last hour, today, seven days), the colour of the bars, the label
/// and its colour. A click opens Status → Disks.
/// </summary>
internal sealed class DiskTopWidget : DashWidget
{
    private const string KColor = "color", KRange = "range";
    private static readonly string[] Ranges = { "hour", "today", "week" };
    private readonly int _range;
    private readonly string _rangeKey;
    private string _painted = "";
    private IReadOnlyList<DiskWrites.ProgramStat> _rows = Array.Empty<DiskWrites.ProgramStat>();
    private bool _tracking;

    public DiskTopWidget(DashWidgetDef def, DashOptions opt) : base(def, opt)
    {
        string pick = opt.Choice(KRange, "today", Ranges);
        _range = pick == "hour" ? DiskWrites.RangeHour : pick == "week" ? DiskWrites.RangeWeek : DiskWrites.RangeToday;
        _rangeKey = pick == "hour" ? "dw_hour" : pick == "week" ? "dw_week" : "dw_today";
    }

    // The rows come from the answer all copies of the widget share (DiskWidgetData.Top), worked
    // out away from the window thread. With the switch on and the session refused (TrackingError),
    // the rows are what was counted before: they are shown, under a line that says tracking is not
    // running, so old figures are not read as today's news.
    private void Read(DashContext c)
    {
        _tracking = c.D.Settings.DiskTrackFiles;
        _stopped = _tracking && DiskWrites.TrackingError.Length > 0;
        if (!_tracking) { _rows = Array.Empty<DiskWrites.ProgramStat>(); _version = -1; return; }
        (_rows, _version) = DiskWidgetData.Top(_range);
    }
    private bool _stopped;
    private int _version = -1;

    // the answer's number says whether there is anything new to draw: the bars' lengths come from the raw figures, which a formatted text would round away
    private string Signature() => _tracking + "|" + _stopped + "|" + _version;

    private const TextFormatFlags Plain = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    public override void PaintStatic(Graphics g, Rectangle r, DashContext c)
    {
        Frame(g, r);
        var inner = Inner(r, c);
        var f = c.Font(11f, FontStyle.Bold);
        // the range stands right of the title when both fit before the corner of the tile's menu button
        string range = Lang.T(_rangeKey);
        var rf = c.Font(9f);
        int room = Math.Max(c.S(40), inner.Width - c.S(22));
        int rw = TextRenderer.MeasureText(range, rf, Size.Empty, Plain).Width;
        string title = ScenesWidget.Fit(Caption, f, room, 1);
        int tw = TextRenderer.MeasureText(title, f, Size.Empty, Plain).Width;
        TextRenderer.DrawText(g, title, f, new Rectangle(inner.Left, inner.Top, room, f.Height), Tint("labelc", Theme.Text), TextFormatFlags.Left | TextFormatFlags.Top | Plain);
        if (tw + c.S(10) + rw <= room)
            TextRenderer.DrawText(g, range, rf, new Rectangle(inner.Left + tw + c.S(10), inner.Top + f.Height - rf.Height - c.S(1), rw + c.S(2), rf.Height), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | Plain);
    }

    public override void PaintLive(Graphics g, Rectangle r, DashContext c)
    {
        Read(c);
        _painted = Signature();
        var inner = Inner(r, c);
        int top = inner.Top + c.Font(11f, FontStyle.Bold).Height + c.S(8);
        var area = Rectangle.FromLTRB(inner.Left, top, inner.Right, inner.Bottom);
        if (!_tracking)
        {
            DashPaint.Note(g, area, c, string.Format(Lang.T("dash_disk_need_track"), Lang.T("menu_status"), Lang.T("st_sub_disks"), Lang.T("dw_track")));
            return;
        }
        if (_stopped)
        {
            // tracking was refused: one amber line says so; what follows under it was counted before
            var sf = c.Font(9f);
            string why = Lang.T("dash_disk_stopped");
            int h = TextRenderer.MeasureText(why, sf, new Size(area.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            h = Math.Min(h, Math.Max(sf.Height, area.Height / 2));
            TextRenderer.DrawText(g, why, sf, new Rectangle(area.Left, top, area.Width, h), Theme.Amber, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            top += h + c.S(4);
            area = Rectangle.FromLTRB(inner.Left, top, inner.Right, inner.Bottom);
            if (_rows.Count == 0 || area.Height < c.S(20)) return;
        }
        if (_rows.Count == 0) { DashPaint.Note(g, area, c, Lang.T("st_hist_empty")); return; }
        var nameF = c.Font(10f, FontStyle.Bold);
        var valF = c.Font(10f);
        var bar = Tint(KColor, Theme.Accent);
        int lineH = nameF.Height + c.S(2), barH = Math.Max(3, c.S(5)), barGap = c.S(3);
        long max = Math.Max(1, _rows[0].Value);
        // as many rows as fit with a small gap between them; the gap then takes what is left, up to its usual size
        int block = lineH + barGap + barH, room = inner.Bottom - top, minGap = c.S(5);
        int fit = Math.Clamp((room + minGap) / (block + minGap), 1, _rows.Count);
        int rowGap = fit > 1 ? Math.Min(c.S(10), (room - fit * block) / (fit - 1)) : 0;
        int y = top;
        foreach (var p in _rows.Take(fit))
        {
            string val = StatusPage.DiskSize(p.Value), name = p.Program == "System" ? "Windows" : p.Program;
            int valW = TextRenderer.MeasureText(val, valF, Size.Empty, Plain).Width + c.S(4);
            TextRenderer.DrawText(g, name, nameF, new Rectangle(inner.Left, y, Math.Max(c.S(20), inner.Width - valW - c.S(8)), lineH), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | Plain | TextFormatFlags.EndEllipsis);   // dpi-ok: a program's name in a tile of fixed width; the full name is on Status → Disks, one click away
            TextRenderer.DrawText(g, val, valF, new Rectangle(inner.Right - valW, y, valW, lineH), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | Plain);
            DashPaint.Bar(g, new RectangleF(inner.Left, y + lineH + barGap, inner.Width, barH), (float)(p.Value / (double)max), bar);
            y += block + rowGap;
        }
    }

    public override bool LiveChanged(DashContext c) { Read(c); return Signature() != _painted; }
    public override void Click(Point p, Rectangle r, DashContext c) => DiskWidgetData.OpenDisks(c);

    public override IReadOnlyList<DashOptionDef> OptionDefs(DashContext c) => new[]
    {
        new DashOptionDef(KRange, DashOptKind.Choice, Lang.T("dash_opt_range")) { Default = "today", Items = new[] { ("hour", Lang.T("dw_hour")), ("today", Lang.T("dw_today")), ("week", Lang.T("dw_week")) } },
        new DashOptionDef(KColor, DashOptKind.Color, Lang.T("dash_opt_bar_color")) { Default = "auto", Auto = _ => Theme.Accent },
        LabelDef(Theme.Text),
    };
}
