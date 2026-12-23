using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// Status → Disks: what is being written to the disks. One card per physical disk (now, last
/// hour, today, since new, the drive's own wear figure) from counters that always run, and the
/// list of files written to most, with the program behind each, once the user turns file
/// tracking on (Core/DiskWrites.cs). Drawn on the Status canvas like the other views; the two
/// controls (the tracking switch, the range picker) are children of the canvas.
/// </summary>
public sealed partial class StatusPage
{
    private const int SubDisks = 5;
    private readonly ToggleSwitch _diskTrack = new() { Visible = false };
    private readonly SegControl _diskRange = new(DiskRangeLabels(), 1) { Size = new Size(300, 30), Visible = false };   // dpi-ok: SegControl's MinimumSize grows it to its labels
    private int _diskRangeSel = 1;
    private readonly Button _diskExport = new() { Visible = false };
    private readonly Button _diskShare = new() { Visible = false };
    private readonly Button _diskWeekCard = new() { Visible = false };   // last week's summary card, now
    // The bars: how many weeks before the current one each disk shows (a disk not in the map shows
    // the current week). With "all disks together" on, an arrow on one disk moves them all to
    // that disk's new week; with it off, only that disk moves.
    private readonly Dictionary<int, int> _diskWeekBack = new();
    private readonly ToggleSwitch _diskWeekLink = new() { Visible = false };
    // A change of week slides: the bars of the week left behind move out, the new ones move in,
    // over DiskAnimMs. The page's buffer already holds the new week; while the slide runs, the
    // canvas paints the moving bars over the buffer (DrawDiskAnim), so a frame costs one small
    // rectangle and not a render of the page. Off when Windows has its interface animations off.
    private sealed class WeekAnim
    {
        public long Start; public long[] From = Array.Empty<long>(), To = Array.Empty<long>();
        public int FromBack, ToBack, Dir;   // Dir: 1 = towards older weeks (the bars move right), -1 = towards newer ones
    }
    private readonly Dictionary<int, WeekAnim> _diskAnim = new();
    private readonly Dictionary<int, Rectangle> _diskBarRects = new();   // disk -> where its bars are on the canvas
    private System.Windows.Forms.Timer? _diskAnimTimer;
    private const int DiskAnimMs = 280;
    /// <summary>The preview tool: a slide held at this point (0..1) instead of running with the clock; below 0 = the clock.</summary>
    internal static float DiskAnimAtForTest { get; set; } = -1f;
    private int _diskFirstDay;                                                 // the first day counted (yyyymmdd), asked at most every ten seconds
    private long _diskFirstDayAt = -100_000;
    private readonly List<(Rectangle Hit, string Key, string Label, long Bytes)> _diskStoreHits = new();
    private IReadOnlyList<(string Key, long Bytes)> _diskStored = Array.Empty<(string, long)>();
    private long _diskStoredAt = -100_000;

    // the six ranges, in the order of DiskWrites.RangeHour .. RangeAll
    private static readonly string[] DiskRangeKeys = { "dw_r_hour", "dw_today", "dw_week", "dw_r_month", "dw_r_year", "dw_r_all" };
    private static string[] DiskRangeLabels() => DiskRangeKeys.Select(Lang.T).ToArray();
    private readonly List<(Rectangle Dots, string Path, bool Folder)> _diskRowHits = new();   // Path "@name" = a program's row; Folder = the row is a folder (not a file)
    private readonly List<(Rectangle Row, string Key)> _diskFoldHits = new();
    private readonly HashSet<string> _diskOpen = new();   // the rows the user opened: "disk|folder", "disk|#more"

    private static readonly Font DkTitleF = Dpi.Font("Segoe UI", 11.5f, FontStyle.Bold);
    private static readonly Font DkSubF = Dpi.Font("Segoe UI", 9f);
    private static readonly Font DkBigF = Dpi.Font("Segoe UI", 22f, FontStyle.Bold);
    private static readonly Font DkValF = Dpi.Font("Segoe UI", 12f, FontStyle.Bold);
    private static readonly Font DkRowF = Dpi.Font("Segoe UI", 10.5f, FontStyle.Bold);
    private static readonly Font DkCellF = Dpi.Font("Segoe UI", 10.5f);
    private const TextFormatFlags DkLeft = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    private const TextFormatFlags DkRight = TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    private const TextFormatFlags DkWrap = DkLeft | TextFormatFlags.WordBreak;

    private void InitDisks()
    {
        _diskTrack.Checked = D.Settings.DiskTrackFiles;
        _diskTrack.Toggled += on =>
        {
            D.Settings.DiskTrackFiles = on;
            D.SaveSettings();
            DiskWrites.SetTracking(on);
            Relayout();
            _canvas.Rebuild();
        };
        _canvas.Controls.Add(_diskTrack);
        _diskWeekLink.Checked = D.Settings.DiskWeeksTogether;
        _diskWeekLink.Toggled += on =>
        {
            // The picture does not jump at the flip: together starts from the week the first disk
            // shows, apart starts with every disk on the week they shared.
            var shown = _diskBarRects.Keys.OrderBy(n => n).ToList();
            if (on) _diskWeekShared = shown.Count > 0 && _diskWeekBack.TryGetValue(shown[0], out int w) ? w : 0;
            else foreach (int n in shown) { if (_diskWeekShared == 0) _diskWeekBack.Remove(n); else _diskWeekBack[n] = _diskWeekShared; }
            D.Settings.DiskWeeksTogether = on;
            D.SaveSettings();
            _diskAnim.Clear();
            _canvas.Rebuild();
        };
        _canvas.Controls.Add(_diskWeekLink);
        _diskRange.SelectedChanged += i => { _diskRangeSel = i; _diskExport.Text = DiskExportText(); Relayout(); _canvas.Rebuild(); };
        _canvas.Controls.Add(_diskRange);
        Ui.StyleGhost(_diskExport);
        _diskExport.Text = DiskExportText();
        _diskExport.Click += (_, _) => ExportDisks();
        _canvas.Controls.Add(_diskExport);
        Ui.StyleGhost(_diskShare);
        _diskShare.Text = Lang.T("dw_share");
        _diskShare.Click += (_, _) => ShowDiskShareMenu();
        _canvas.Controls.Add(_diskShare);
        Ui.StyleGhost(_diskWeekCard);
        _diskWeekCard.Text = Lang.T("dw_week_card");
        _diskWeekCard.Click += (_, _) => D.ShowDiskWeek?.Invoke();
        _canvas.Controls.Add(_diskWeekCard);
    }

    // the view's own controls show with the Disks sub-tab; the switch for the weeks only when there is more than one disk (LayoutDisks)
    private void ShowDiskControls(bool on)
    {
        _diskTrack.Visible = _diskRange.Visible = _diskExport.Visible = on;
        if (!on) _diskWeekLink.Visible = _diskShare.Visible = _diskWeekCard.Visible = false;   // these show when there is a disk to use them on (LayoutDisks)
    }

    // Together: one position for every disk, so a disk plugged in later shows the same week at once.
    // Apart: each disk its own, kept under its number for as long as that number is the same drive.
    private int WeekBackOf(int disk) => D.Settings.DiskWeeksTogether ? _diskWeekShared : _diskWeekBack.TryGetValue(disk, out int w) ? w : 0;
    private int _diskWeekShared;
    private readonly Dictionary<int, string> _diskWeekDrive = new();                       // disk number -> the drive its position (and slide) belongs to
    private readonly Dictionary<int, (long At, int Day)> _diskFirstDays = new();           // disk -> its own first day counted, asked at most every ten seconds

    // the first day there is anything to show for this disk's arrows: its own when the disks move apart, the earliest of all when they move together
    private int DiskFirstDay(int disk)
    {
        long now = Environment.TickCount64;
        if (D.Settings.DiskWeeksTogether)
        {
            if (now - _diskFirstDayAt > 10_000) { _diskFirstDay = DiskWrites.FirstDay(); _diskFirstDayAt = now; }
            return _diskFirstDay;
        }
        if (!_diskFirstDays.TryGetValue(disk, out var hit) || now - hit.At > 10_000) _diskFirstDays[disk] = hit = (now, DiskWrites.FirstDay(disk));
        return hit.Day;
    }

    private void DisksLabels()
    {
        _diskRange.SetItems(DiskRangeLabels(), _diskRangeSel);
        _diskExport.Text = DiskExportText();
        _diskShare.Text = Lang.T("dw_share");
        _diskWeekCard.Text = Lang.T("dw_week_card");
    }

    // the button names the range it writes: the one picked above the list
    private string DiskExportText() => string.Format(Lang.T("dw_export"), Lang.T(DiskRangeKeys[Math.Clamp(_diskRangeSel, 0, DiskRangeKeys.Length - 1)]));

    // One disk's view for a range, worked out once and used by both passes of a refresh (the height,
    // then the drawing): asked of the engine again only after 300 ms or when the view was changed by hand.
    private readonly Dictionary<(int Disk, int Range), (long At, (IReadOnlyList<DiskWrites.GroupStat> Groups, long Small, long Total) View)> _diskViews = new();
    private (IReadOnlyList<DiskWrites.GroupStat> Groups, long Small, long Total) DiskViewOf(int disk, int range)
    {
        long now = Environment.TickCount64;
        if (_diskViews.TryGetValue((disk, range), out var hit) && now - hit.At < 300) return hit.View;
        var view = DiskWrites.View(disk, range, DiskFiles);
        _diskViews[(disk, range)] = (now, view);
        return view;
    }

    // the programs of a range, kept the same 300 ms as a disk's view (the two passes of a refresh read it twice)
    private (int Range, long At, (IReadOnlyList<DiskWrites.ProgramStat> Programs, long Unknown, long Total) List) _diskProgs = (-1, 0, (Array.Empty<DiskWrites.ProgramStat>(), 0, 0));
    private (IReadOnlyList<DiskWrites.ProgramStat> Programs, long Unknown, long Total) DiskProgramsOf(int range)
    {
        long now = Environment.TickCount64;
        if (_diskProgs.Range == range && now - _diskProgs.At < 300) return _diskProgs.List;
        var list = DiskWrites.Programs(range, DiskPrograms);
        _diskProgs = (range, now, list);
        return list;
    }

    // what the history takes on the disk; asked of the file system at most every ten seconds
    private IReadOnlyList<(string Key, long Bytes)> DiskStored(bool fresh = false)
    {
        long now = Environment.TickCount64;
        if (fresh || now - _diskStoredAt > 10_000) { _diskStored = DiskWrites.Stored(); _diskStoredAt = now; }
        return _diskStored;
    }

    private void ExportDisks()
    {
        int range = _diskRangeSel;
        using var dlg = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"ghostdeck-disk-writes-{Clock.Now:yyyyMMdd-HHmm}.csv",
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            int rows = DiskWrites.Export(range, dlg.FileName);
            using var done = new DiskCard(Lang.T("dw_export_done"), string.Format(Lang.T("dw_export_done_body"), rows, dlg.FileName));
            done.ShowOver(FindForm());
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), string.Format(Lang.T("bk_err"), ex.Message), "GhostDeck", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // "Delete" on a row of the stored data: a decision card first, like every other question of the app
    private void ClearDisks(string key, string label, long bytes)
    {
        bool go = false;
        using (var ask = new GhostCardForm("//DISKS", Lang.T("dw_del_q"), string.Format(Lang.T("dw_del_body"), label, DiskSize(bytes)),
                   Lang.T(key == "all" ? "dw_del_all" : "dw_del"), Lang.T("gen_cancel"), () => go = true))
            ask.ShowOver(FindForm());
        if (!go) return;
        var failed = DiskWrites.Clear(key);
        _diskViews.Clear();
        _diskProgs = (-1, 0, _diskProgs.List);
        _diskSlow = null;
        // a file that could not be deleted (open in another program) is still there: say so instead of showing a deletion that did not happen
        if (failed.Count > 0)
        {
            using var note = new DiskCard(Lang.T("dw_del_failed"), string.Join("\n", failed));
            note.ShowOver(FindForm());
        }
        DiskStored(fresh: true);
        Relayout();
        _canvas.Rebuild();
    }

    /// <summary>Bytes as people read them: decimal units, the way drive makers and Windows' own counters count.</summary>
    internal static string DiskSize(double bytes) =>
        bytes >= 1e12 ? (bytes / 1e12).ToString("0.00") + " TB"
        : bytes >= 1e11 ? (bytes / 1e9).ToString("0") + " GB"
        : bytes >= 1e9 ? (bytes / 1e9).ToString("0.0") + " GB"
        : bytes >= 1e6 ? (bytes / 1e6).ToString("0") + " MB"
        : (bytes / 1e3).ToString("0") + " kB";

    /// <summary>A rate of writing with its unit; one decimal from 1 MB/s up, so 3,4 MB/s does not read as 3.</summary>
    internal static string DiskRateText(double bytesPerSec) =>
        (bytesPerSec >= 1e6 && bytesPerSec < 1e9 ? (bytesPerSec / 1e6).ToString("0.0") + " MB" : DiskSize(bytesPerSec)) + "/s";

    // The height of the rectangle one line is drawn in. At some scales (125, 140, 150, 175 %) the
    // letters reach one or two pixels below the font's own Height, and a rectangle of exactly that
    // height cuts the tails of g, p and y. The text starts at the top, so the room is below it only.
    private int DkLine(Font f) => f.Height + S(3);

    private static int DkH(string text, Font f, int width) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(text, f, new Size(Math.Max(40, width), int.MaxValue), DkWrap).Height;

    /// <summary>
    /// Lays the view out and, with a Graphics, draws it. Returns the bottom edge. While
    /// _diskShotTop is set the drawing is a picture and not the page (ComposeDisksPng): it starts
    /// there, has nothing to click, and ends with the programs instead of the list; with
    /// _diskShotOnly it is one disk's card and the line about the colours.
    /// </summary>
    private int LayoutDisks(Graphics? g, int avail)
    {
        int pad = S(16), gap = S(14);
        bool shot = _diskShotTop >= 0;
        int y = shot ? _diskShotTop : SecTop - 6;
        // in the order people know them by: C, D, ... then disks without a letter
        var disks = DisksInOrder(shot ? _diskShotOnly : -1);
        if (g != null) { _diskBtns.Clear(); _diskBarRects.Clear(); }

        // ---- one card per disk ----
        int cols = disks.Count > 1 && avail >= S(720) ? 2 : 1;
        int cardW = (avail - gap * (cols - 1)) / cols;
        int sparkH = S(44);
        int kvH = DkSubF.Height + S(2) + DkValF.Height;
        int daysH = DkSubF.Height + S(2) + S(46) + S(3) + DkSubF.Height;   // seven days as bars: the figure above each bar, the bar, its date
        // under the wear bar: how much endurance is left and how long it lasts at the recent rate ("" = cannot be worked out)
        var life = disks.Select(DiskLifeText).ToList();
        int lifeH = life.Count == 0 ? 0 : life.Max(t => DkH(t, DkSubF, cardW - pad * 2));
        // under the bars: the week against the one before it, and the disk's biggest day
        int factLines = DiskFactLines(disks, cardW - pad * 2), factsH = factLines == 0 ? 0 : factLines * DkValF.Height + (factLines - 1) * S(2) + S(12);
        int cardH = pad + DkTitleF.Height + S(2) + DkSubF.Height + S(8) + DkBigF.Height + S(6) + DkSubF.Height + S(4) + sparkH + S(10) + kvH + S(12)
            + DkSubF.Height + S(8) + daysH + S(12) + factsH + DkSubF.Height + (lifeH > 0 ? S(8) + lifeH : 0) + pad;
        for (int i = 0; i < disks.Count; i++)
        {
            var d = disks[i];
            int x = Pad + (i % cols) * (cardW + gap), top = y + (i / cols) * (cardH + gap);
            if (g == null) continue;
            Ui.FillCard(g, new RectangleF(x, top, cardW, cardH));
            int cx = x + pad, cy = top + pad, cw = cardW - pad * 2;
            // the camera in the corner: this card alone, as a picture or as text
            int headW = shot ? cw : cw - DiskBtnSize - S(10);
            if (!shot) AddDiskBtn(g, new Rectangle(cx + cw - DiskBtnSize, cy, DiskBtnSize, DiskBtnSize), DiskBtn.Share, d.Number);
            TextRenderer.DrawText(g, DiskTitle(d), DkTitleF, new Rectangle(cx, cy, headW, DkLine(DkTitleF)), Theme.Text, DkLeft);
            cy += DkTitleF.Height + S(2);
            string model = d.Model + (d.SizeGb > 0 ? ", " + DiskSize(d.SizeGb * 1e9).Replace(",00", "").Replace(".00", "") : "");
            TextRenderer.DrawText(g, model, DkSubF, new Rectangle(cx, cy, headW, DkLine(DkSubF)), Theme.Faint, DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a drive's model string, the card's width is all it gets
            cy += DkSubF.Height + S(8);
            string now = DiskRateText(d.NowBytesPerSec);
            int nowW = TextRenderer.MeasureText(now, DkBigF, Size.Empty, DkLeft).Width, nowEnd = cx + nowW + S(8) + TextRenderer.MeasureText(Lang.T("dw_now"), DkCellF, Size.Empty, DkLeft).Width;
            TextRenderer.DrawText(g, now, DkBigF, new Rectangle(cx, cy, cw, DkLine(DkBigF)), Theme.Accent, DkLeft);
            int nowY = cy + DkBigF.Height - DkCellF.Height - S(4);
            TextRenderer.DrawText(g, Lang.T("dw_now"), DkCellF, new Rectangle(cx + nowW + S(8), nowY, cw - nowW - S(8), DkLine(DkCellF)), Theme.Muted, DkLeft);
            DrawDiskTemp(g, d.Number, cx + cw, nowEnd + S(14), nowY);
            cy += DkBigF.Height + S(6);
            // what the line is: the last hour minute by minute, and how much its highest minute was
            string sparkTitle = Lang.T("dw_spark"), sparkPeak = d.Minutes.Max() > 0 ? string.Format(Lang.T("dw_spark_peak"), DiskSize(d.Minutes.Max())) : "";
            int peakW = sparkPeak.Length > 0 ? TextRenderer.MeasureText(sparkPeak, DkSubF, Size.Empty, DkLeft).Width : 0;
            bool peakFits = peakW > 0 && TextRenderer.MeasureText(sparkTitle, DkSubF, Size.Empty, DkLeft).Width + S(12) + peakW <= cw;
            TextRenderer.DrawText(g, sparkTitle, DkSubF, new Rectangle(cx, cy, cw - (peakFits ? peakW + S(12) : 0), DkLine(DkSubF)), Theme.Faint, DkLeft);
            if (peakFits) TextRenderer.DrawText(g, sparkPeak, DkSubF, new Rectangle(cx + cw - peakW, cy, peakW, DkLine(DkSubF)), Theme.Faint, DkLeft);
            cy += DkSubF.Height + S(4);
            DrawDiskSpark(g, new Rectangle(cx, cy, cw, sparkH), d.Minutes);
            cy += sparkH + S(10);
            int colW = cw / 3;
            var kv = new[]
            {
                (Lang.T("dw_hour"), DiskSize(d.Hour)),
                (Lang.T("dw_today"), DiskSize(d.Today)),
                (Lang.T("dw_life"), d.LifetimeTb >= 0 ? d.LifetimeTb.ToString("0.0") + " TB" : "-"),
            };
            for (int k = 0; k < kv.Length; k++)
            {
                TextRenderer.DrawText(g, kv[k].Item1, DkSubF, new Rectangle(cx + k * colW, cy, colW - S(6), DkLine(DkSubF)), Theme.Faint, DkLeft);
                // today's figure carries the colour of its level (the line under the cards says what the colours mean)
                TextRenderer.DrawText(g, kv[k].Item2, DkValF, new Rectangle(cx + k * colW, cy + DkSubF.Height + S(2), colW - S(6), DkLine(DkValF)), k == 1 ? DayColor(d.Today) : Theme.Text, DkLeft);
            }
            cy += kvH + S(12);
            // a position and a slide belong to a drive: another drive under the same number starts on the current week
            string drive = d.Model + "|" + d.SizeGb.ToString("F0");
            if (!_diskWeekDrive.TryGetValue(d.Number, out var was) || was != drive)
            {
                if (was != null) { _diskWeekBack.Remove(d.Number); _diskAnim.Remove(d.Number); _diskFirstDays.Remove(d.Number); }
                _diskWeekDrive[d.Number] = drive;
            }
            int back = WeekBackOf(d.Number) * 7;
            DrawDiskWeekNav(g, cx, cy, cw, d.Number);
            cy += DkSubF.Height + S(8);
            var bars = new Rectangle(cx, cy, cw, daysH);
            _diskBarRects[d.Number] = bars;
            DrawDiskDays(g, bars, DiskWrites.Daily(d.Number, 7, back), back);
            cy += daysH + S(12);
            if (factsH > 0) DrawDiskFacts(g, cx, cy, cw, d.Number, back, factLines);
            cy += factsH;
            if (d.WearPct >= 0)
            {
                string wear = string.Format(Lang.T("dw_wear"), d.WearPct);
                int ww = TextRenderer.MeasureText(wear, DkSubF, Size.Empty, DkLeft).Width;
                TextRenderer.DrawText(g, wear, DkSubF, new Rectangle(cx, cy, ww + S(4), DkLine(DkSubF)), Theme.Muted, DkLeft);
                int bx = cx + ww + S(12), bw = cw - ww - S(12), bh = Math.Max(4, S(6)), by = cy + (DkSubF.Height - bh) / 2;
                if (bw > S(30))
                {
                    using var track = new SolidBrush(Theme.RowAlt);
                    g.FillRectangle(track, bx, by, bw, bh);
                    using var fill = new SolidBrush(d.WearPct >= 95 ? Theme.Red : d.WearPct >= 80 ? Theme.Amber : Theme.Green);
                    g.FillRectangle(fill, bx, by, Math.Max(2, bw * Math.Min(100, d.WearPct) / 100), bh);
                }
            }
            if (life[i].Length > 0)
                TextRenderer.DrawText(g, life[i], DkSubF, new Rectangle(cx, cy + DkSubF.Height + S(8), cw, DkH(life[i], DkSubF, cw)), Theme.Muted, DkWrap);
        }
        int rows = (disks.Count + cols - 1) / cols;
        y += rows * (cardH + gap);
        if (disks.Count == 0) y += S(10);
        else y += DiskLegend(g, Pad + pad, y, avail - pad * 2) + gap;
        // Under them, one row: with more than one disk the switch that says whether an arrow moves every
        // disk's week or only that disk's, and at the right two buttons: last week's summary card, and a
        // picture or a text of the view. Where the switch's sentence would be squeezed, the buttons take
        // a line of their own, and where they do not fit beside each other, a line each.
        if (shot && _diskShotOnly >= 0) return y;
        if (!shot)
        {
            bool link = disks.Count > 1, week = D.ShowDiskWeek != null;
            int shareW = TextRenderer.MeasureText(_diskShare.Text, _diskShare.Font).Width + S(28), shareH = DkCellF.Height + S(12);
            int weekW = week ? TextRenderer.MeasureText(_diskWeekCard.Text, _diskWeekCard.Font).Width + S(28) : 0;
            int bothW = weekW + (week ? S(10) : 0) + shareW;
            bool stack = week && bothW > avail - pad * 2;        // the buttons under each other
            int side = avail - pad * 2 - _diskWeekLink.Width - S(10);
            bool own = link && side - bothW - S(16) < S(220);    // the buttons under the switch
            string linkText = Lang.T("dw_weeks_all");
            int linkTextW = own ? side : side - bothW - S(16);
            int linkTextH = link ? DkH(linkText, DkCellF, linkTextW) : 0;
            int linkRowH = link ? Math.Max(_diskWeekLink.Height, linkTextH) : 0;
            int btnsH = stack ? shareH * 2 + S(8) : shareH;
            if (!own && disks.Count > 0) linkRowH = Math.Max(linkRowH, btnsH);
            if (g != null)
            {
                if (link)
                {
                    var lb = new Rectangle(Pad + pad, y + (linkRowH - _diskWeekLink.Height) / 2, _diskWeekLink.Width, _diskWeekLink.Height);
                    if (_diskWeekLink.Bounds != lb) _diskWeekLink.Bounds = lb;
                    if (_diskWeekLink.Checked != D.Settings.DiskWeeksTogether) _diskWeekLink.Checked = D.Settings.DiskWeeksTogether;
                    TextRenderer.DrawText(g, linkText, DkCellF, new Rectangle(lb.Right + S(10), y + (linkRowH - linkTextH) / 2, linkTextW, linkTextH), Theme.Text, DkWrap);
                }
                if (_diskWeekLink.Visible != link) _diskWeekLink.Visible = link;
                int btnTop = own ? y + linkRowH + S(8) : y + (linkRowH - btnsH) / 2, btnRight = Pad + avail - pad;
                var sb = new Rectangle(btnRight - shareW, stack ? btnTop + shareH + S(8) : btnTop, shareW, shareH);
                if (_diskShare.Bounds != sb) _diskShare.Bounds = sb;
                if (_diskShare.Visible != disks.Count > 0) _diskShare.Visible = disks.Count > 0;
                var wb = new Rectangle((stack ? btnRight : sb.Left - S(10)) - weekW, btnTop, weekW, shareH);
                if (week && _diskWeekCard.Bounds != wb) _diskWeekCard.Bounds = wb;
                if (_diskWeekCard.Visible != (week && disks.Count > 0)) _diskWeekCard.Visible = week && disks.Count > 0;
            }
            if (disks.Count > 0) y += linkRowH + (own ? S(8) + btnsH : 0) + gap;
        }

        // ---- an average day, the week map, and who writes to each disk (UI/StatusDisksCards.cs) ----
        y = LayoutDiskHours(g, y, avail, pad, gap);
        y = LayoutDiskMap(g, y, disks, cols, cardW, pad, gap);
        if (D.Settings.DiskTrackFiles) y = LayoutDiskWho(g, y, disks, cols, cardW, pad, gap);
        if (shot) return D.Settings.DiskTrackFiles ? LayoutDiskShotPrograms(g, y, avail, pad, gap) : y;

        // ---- the list ----
        int listTop = y;
        int lx = Pad + pad, lw = avail - pad * 2;
        int ly = listTop + pad;
        int headH = Math.Max(DkTitleF.Height, _diskRange.Height);
        if (g != null)
        {
            // the range picker sits right in the card's header; the switch under the title
            var rb = new Rectangle(Pad + avail - pad - _diskRange.Width, ly + (headH - _diskRange.Height) / 2, _diskRange.Width, _diskRange.Height);
            if (_diskRange.Bounds != rb) _diskRange.Bounds = rb;
        }
        ly += headH + S(12);
        string trackLabel = Lang.T("dw_track");
        int switchRowH = Math.Max(_diskTrack.Height, DkRowF.Height);
        if (g != null)
        {
            var tb = new Rectangle(lx, ly + (switchRowH - _diskTrack.Height) / 2, _diskTrack.Width, _diskTrack.Height);
            if (_diskTrack.Bounds != tb) _diskTrack.Bounds = tb;
            if (_diskTrack.Checked != D.Settings.DiskTrackFiles) _diskTrack.Checked = D.Settings.DiskTrackFiles;
        }
        int tlx = lx + _diskTrack.Width + S(10);
        ly += switchRowH + S(6);
        string desc = Lang.T("dw_track_desc");
        int descH = DkH(desc, DkSubF, lw);
        int descY = ly;
        ly += descH + S(4);
        string err = D.Settings.DiskTrackFiles && DiskWrites.TrackingError.Length > 0 ? string.Format(Lang.T("dw_err"), DiskWrites.TrackingError) : "";
        // The history file was there at the start and this run could not read it (in use, or of a
        // newer GhostDeck): it is left as it is, nothing is written, and the same amber line says so.
        string hold = DiskWrites.HistoryHold;
        if (hold.Length > 0) err = (err.Length > 0 ? err + "\n" : "") + Lang.T(hold == "version" ? "dw_hold_version" : "dw_hold_busy");
        int errH = DkH(err, DkSubF, lw), errY = ly;
        if (err.Length > 0) ly += errH + S(4);

        // Rows, disk by disk: the disk's own total, the folders written to most (a click opens a
        // folder's files), then what is left: the other folders as one row, the files kept under
        // no folder, and what no file accounts for. A disk's rows add up to its total.
        var rowsData = new List<DkRow>();
        if (D.Settings.DiskTrackFiles)
        {
            int range = _diskRangeSel;
            Func<DiskWrites.FileStat, long> by = f => f.Value;
            // First the programs, all disks together: the ten that wrote most in the range, each with the
            // folders it wrote to most, then what was written by programs that are not known. A program's
            // bar is its share of everything the disks' own counters say was written in the range.
            var (progs, progUnknown, progTotal) = DiskProgramsOf(range);
            // The part is there as soon as anything was written by a program, known or not: with no
            // program known yet the one row says how much is still unassigned. The line under the
            // heading says what the figures are made of. A bar is the row's part of what the disks'
            // own counters say, and stops at full: file events can run a little ahead of the counter.
            if (progs.Count > 0 || progUnknown > 0)
            {
                // "New" = not among yesterday's ten, though it has written enough to have been among them. Only
                // for the last hour and today: a longer range has yesterday in it.
                var yesterday = DiskSlowNow().Yesterday;
                bool compare = range is DiskWrites.RangeHour or DiskWrites.RangeToday && yesterday.Programs.Count > 0;
                bool IsNew(DiskWrites.ProgramStat p) => compare && !yesterday.Programs.Contains(p.Program) && p.Value >= yesterday.Least;
                string note = Lang.T("dw_progs_note") + (progs.Any(IsNew) ? "\n" + string.Format(Lang.T("dw_new_note"), Lang.T("dw_new")) : "");
                rowsData.Add(new DkRow(5, Lang.T("dw_progs"), note, 0, 0, false, "", "", false, 0));
                rowsData.Add(new DkRow(4, Lang.T("dw_col_prog"), "", 0, 0, false, "", "", false, 0));
                double whole = Math.Max(1, progTotal);
                foreach (var p in progs)
                {
                    string where = string.Join("  ·  ", p.Where.Select(w => w.Folder == "#reg" ? Lang.T("dw_reg_group") : w.Folder));
                    rowsData.Add(new DkRow(1, p.Program == "System" ? "Windows" : p.Program, where, p.Value, p.Hour, false, "@" + p.Program, "", false, Math.Min(1.0, p.Value / whole), IsNew(p)));
                }
                if (progUnknown > 0) rowsData.Add(new DkRow(3, Lang.T("dw_prog_rest"), "", progUnknown, 0, true, "", "", false, Math.Min(1.0, progUnknown / whole)));
            }
            int progRows = rowsData.Count;
            foreach (var d in disks)
            {
                // folders and the disk's own figure come from one look at the data, so the two sides of the balance fit
                var (groups, small, total) = DiskViewOf(d.Number, range);
                if (total <= 0 && groups.Count == 0) continue;
                string dk = d.Number + "|";
                // the heading's total takes the colour of its level: today's as it is, seven and thirty days as the average of the
                // days that have data; the last hour, a year and everything have no colour (a level is about one day)
                double perDay = range == DiskWrites.RangeToday ? total
                    : range is DiskWrites.RangeWeek or DiskWrites.RangeMonth ? total / (double)Math.Max(1, DiskWrites.Daily(d.Number, range == DiskWrites.RangeWeek ? 7 : 30).Count(v => v > 0))
                    : -1;
                rowsData.Add(new DkRow(0, DiskTitle(d), "", total, d.Hour, false, "", "", false, perDay));
                // the "Share" bar is a row's part of the disk's own total (of the largest folder only if the folders outgrow it)
                long max = Math.Max(1, Math.Max(total, groups.Count > 0 ? groups[0].Value : 1));
                int show = groups.Count <= DiskRows + 2 ? groups.Count : DiskRows;
                for (int i = 0; i < show; i++) AddDiskGroup(rowsData, groups[i], dk, max, by, range >= DiskWrites.RangeYear);
                long named = groups.Sum(x => x.Value);
                if (groups.Count > show)
                {
                    string key = dk + "#more";
                    bool open = _diskOpen.Contains(key);
                    long moreV = groups.Skip(show).Sum(x => x.Value);
                    rowsData.Add(new DkRow(3, string.Format(Lang.T("dw_more_groups"), groups.Count - show), "", moreV, groups.Skip(show).Sum(x => x.Hour), true, "", key, open, moreV / (double)max));
                    if (open)
                    {
                        long listed = 0;
                        foreach (var gr in groups.Skip(show).Take(DiskMore))
                        {
                            rowsData.Add(new DkRow(2, gr.Kind == 1 ? Lang.T("dw_sysrow") : gr.Kind == 2 ? Lang.T("dw_reg_group") : gr.Folder, "", gr.Value, gr.Hour, false, gr.Kind == 0 ? gr.Folder : "", "", false, 0));
                            listed += gr.Value;
                        }
                        // what the open row does not list is folders too, and is named so
                        if (moreV > listed) rowsData.Add(new DkRow(2, string.Format(Lang.T("dw_more_groups"), groups.Count - show - DiskMore), "", moreV - listed, 0, true, "", "", false, 0));
                    }
                }
                // The balance. What the disk's own counter has beyond the files is shown whatever the
                // coverage, also when no file is named at all. The other way round, files counted
                // above the counter, is shown as what it is once it is more than timing (the two
                // sides are read three seconds apart at most): above 16 MB and one percent.
                long rest = total - named - small;
                if (small > 0) rowsData.Add(new DkRow(3, Lang.T("dw_small"), "", small, 0, true, "", "", false, small / (double)max));
                if (rest > 0) rowsData.Add(new DkRow(3, Lang.T("dw_rest"), "", rest, 0, true, "", "", false, rest / (double)max));
                else if (-rest > Math.Max(16_000_000, total / 100)) rowsData.Add(new DkRow(3, Lang.T("dw_over"), "", -rest, 0, true, "", "", false, Math.Min(1.0, -rest / (double)max)));
            }
            // the folders have their own line of column names; under the programs it stands off from them (Dim = with air above)
            if (rowsData.Count > progRows) rowsData.Insert(progRows, new DkRow(4, Lang.T("dw_col_file"), "", 0, 0, progRows > 0, "", "", false, 0));
        }

        string vHead = Lang.T(_diskRangeSel == 0 ? "dw_hour" : DiskRangeKeys[Math.Clamp(_diskRangeSel, 0, DiskRangeKeys.Length - 1)]);
        int numW = Math.Max(TextRenderer.MeasureText("999,99 TB", DkCellF, Size.Empty, DkLeft).Width, TextRenderer.MeasureText(vHead, DkSubF, Size.Empty, DkLeft).Width) + S(16);
        int hourW = _diskRangeSel == 0 ? 0 : Math.Max(TextRenderer.MeasureText("999,99 TB", DkCellF, Size.Empty, DkLeft).Width, TextRenderer.MeasureText(Lang.T("dw_hour"), DkSubF, Size.Empty, DkLeft).Width) + S(16);
        int dotsW = S(34);
        int barW = Math.Max(S(90), lw * 18 / 100);
        int nameW = Math.Max(S(160), lw - numW - hourW - barW - dotsW - S(24));
        int rowH = DkRowF.Height + S(2) + DkSubF.Height + S(14);   // a folder: its name and, under it, who writes and where
        int lineH = DkCellF.Height + S(12);                        // a file under an open folder
        int diskH = DkTitleF.Height + S(22);                       // a disk's heading, with air above it
        int foldW = S(18), childIn = S(16);
        // the sums under a disk's folders are as tall as a folder, though they have one line: rows of one height read as one list
        int headRowH = DkSubF.Height + S(10);                      // a line of column names
        int partH = DkRowF.Height + S(14);                         // the heading of the programs' part
        // a part's heading may carry a line of small print under it (Sub), wrapped to the list's width
        int RowHeight(DkRow r) => r.Kind == 0 ? diskH : r.Kind == 2 ? lineH : r.Kind == 4 ? headRowH + (r.Dim ? S(20) : 0)
            : r.Kind == 5 ? partH + (r.Sub.Length > 0 ? DkH(r.Sub, DkSubF, lw) + S(4) : 0) : rowH;
        int tableTop = ly + S(6);
        if (g != null) { _diskRowHits.Clear(); _diskFoldHits.Clear(); }
        if (rowsData.Count > 0) ly = tableTop + rowsData.Sum(RowHeight);
        else if (D.Settings.DiskTrackFiles) ly = tableTop + DkCellF.Height + S(10);
        int listH = ly + pad - listTop;

        if (g != null)
        {
            Ui.FillCard(g, new RectangleF(Pad, listTop, avail, listH));
            TextRenderer.DrawText(g, Lang.T("dw_top"), DkTitleF, new Rectangle(lx, listTop + pad + (headH - DkTitleF.Height) / 2, lw - _diskRange.Width - S(12), DkLine(DkTitleF)), Theme.Text, DkLeft);
            TextRenderer.DrawText(g, trackLabel, DkRowF, new Rectangle(tlx, _diskTrack.Top + (_diskTrack.Height - DkRowF.Height) / 2, lw - _diskTrack.Width - S(10), DkLine(DkRowF)), Theme.Text, DkLeft);
            TextRenderer.DrawText(g, desc, DkSubF, new Rectangle(lx, descY, lw, descH), Theme.Muted, DkWrap);
            if (err.Length > 0) TextRenderer.DrawText(g, err, DkSubF, new Rectangle(lx, errY, lw, errH), Theme.Amber, DkWrap);

            if (rowsData.Count == 0 && D.Settings.DiskTrackFiles)
                TextRenderer.DrawText(g, Lang.T("st_hist_empty"), DkCellF, new Rectangle(lx, tableTop, lw, DkLine(DkCellF)), Theme.Muted, DkLeft);
            if (rowsData.Count > 0)
            {
                int xNum = lx + nameW + S(12), xHour = xNum + numW, xBar = xHour + hourW + S(12), xDots = lx + lw - dotsW;
                using var rule = new Pen(Theme.Border);
                using var band = new SolidBrush(Theme.RowAlt);
                int ry = tableTop;
                foreach (var r in rowsData)
                {
                    int h = RowHeight(r);
                    if (r.Kind == 5)
                    {
                        // the heading of a part of the list, with its small print under it
                        TextRenderer.DrawText(g, r.Name, DkRowF, new Rectangle(lx, ry + (partH - DkRowF.Height) / 2, lw, DkLine(DkRowF)), Theme.Text, DkLeft);
                        if (r.Sub.Length > 0) TextRenderer.DrawText(g, r.Sub, DkSubF, new Rectangle(lx, ry + partH, lw, h - partH), Theme.Muted, DkWrap);
                        ry += h;
                        continue;
                    }
                    if (r.Kind == 4)
                    {
                        // the column names of the rows that follow: what the first column holds, the range, the last hour, the share
                        int hy = ry + h - headRowH;
                        TextRenderer.DrawText(g, r.Name, DkSubF, new Rectangle(lx, hy, nameW, DkLine(DkSubF)), Theme.Faint, DkLeft);
                        TextRenderer.DrawText(g, vHead, DkSubF, new Rectangle(xNum, hy, numW - S(16), DkLine(DkSubF)), Theme.Faint, DkRight);
                        if (hourW > 0) TextRenderer.DrawText(g, Lang.T("dw_hour"), DkSubF, new Rectangle(xHour, hy, hourW - S(16), DkLine(DkSubF)), Theme.Faint, DkRight);
                        TextRenderer.DrawText(g, Lang.T("dw_col_share"), DkSubF, new Rectangle(xBar, hy, barW, DkLine(DkSubF)), Theme.Faint, DkLeft);
                        ry += h;
                        continue;
                    }
                    if (r.Kind == 0)
                    {
                        // a disk's heading: its name and its own total, the figure the rows below add up to
                        int ty0 = ry + h - DkTitleF.Height - S(8);
                        TextRenderer.DrawText(g, r.Name, DkTitleF, new Rectangle(lx, ty0, nameW, DkLine(DkTitleF)), Theme.Text, DkLeft);
                        int vy0 = ty0 + (DkTitleF.Height - DkRowF.Height) / 2;
                        TextRenderer.DrawText(g, DiskSize(r.Value), DkRowF, new Rectangle(xNum, vy0, numW - S(16), DkLine(DkRowF)), r.Bar >= 0 ? DayColor(r.Bar) : Theme.Text, DkRight);
                        if (hourW > 0) TextRenderer.DrawText(g, DiskSize(r.Hour), DkRowF, new Rectangle(xHour, vy0, hourW - S(16), DkLine(DkRowF)), Theme.Muted, DkRight);
                        ry += h;
                        continue;
                    }
                    if (r.Kind == 2) g.FillRectangle(band, lx - S(6), ry, lw + S(12), h);
                    g.DrawLine(rule, lx - S(6), ry, lx + lw + S(6), ry);
                    int nx = lx + foldW + (r.Kind == 2 ? childIn : 0), nw = nameW - (nx - lx);
                    if (r.Fold.Length > 0)
                    {
                        DrawFold(g, lx + S(2), ry + h / 2, S(8), r.Open, Theme.Faint);
                        _diskFoldHits.Add((new Rectangle(lx - S(6), ry, xDots - lx + S(6), h), r.Fold));
                    }
                    if (r.Kind == 1)
                    {
                        int ty = ry + S(7), markW = r.New ? DiskMarkWidth(Lang.T("dw_new")) + S(8) : 0;
                        TextRenderer.DrawText(g, r.Name, DkRowF, new Rectangle(nx, ty, nw - markW, DkLine(DkRowF)), Theme.Text,
                            DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a folder's name; the line under it carries the whole path and the row's menu copies it
                        if (r.New)
                            DrawDiskMark(g, nx + Math.Min(nw - markW, TextRenderer.MeasureText(r.Name, DkRowF, Size.Empty, DkLeft).Width) + S(8), ty + DkRowF.Height / 2, Lang.T("dw_new"));
                        TextRenderer.DrawText(g, r.Sub, DkSubF, new Rectangle(nx, ty + DkRowF.Height + S(2), nw, DkLine(DkSubF)), Theme.Muted,
                            DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: programs and a folder path, shortened in the middle; the row's menu copies the whole path
                    }
                    else
                        TextRenderer.DrawText(g, r.Name, r.Kind == 3 ? DkRowF : DkCellF, new Rectangle(nx, ry + (h - DkCellF.Height) / 2, nw, DkLine(DkCellF)), r.Dim ? Theme.Muted : Theme.Text,
                            DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: a file's path inside its folder, shortened in the middle; the row's menu copies the whole path
                    int vy = ry + (h - DkCellF.Height) / 2;
                    TextRenderer.DrawText(g, DiskSize(r.Value), DkCellF, new Rectangle(xNum, vy, numW - S(16), DkLine(DkCellF)), r.Dim ? Theme.Muted : Theme.Text, DkRight);
                    if (hourW > 0 && r.Hour > 0) TextRenderer.DrawText(g, DiskSize(r.Hour), DkCellF, new Rectangle(xHour, vy, hourW - S(16), DkLine(DkCellF)), Theme.Muted, DkRight);
                    if (r.Kind != 2)
                    {
                        // the bar is the row's share of the disk's total
                        int bh = Math.Max(4, S(6));
                        using var bar = new SolidBrush(r.Dim ? Theme.Faint : Theme.Accent);
                        g.FillRectangle(bar, xBar, ry + (h - bh) / 2, Math.Max(2, (int)(Math.Min(1.0, r.Bar) * (barW - S(8)))), bh);
                    }
                    if (r.Path.Length > 1)
                    {
                        var dots = new Rectangle(xDots, ry, dotsW, h);
                        TextRenderer.DrawText(g, "···", DkRowF, dots, Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        _diskRowHits.Add((dots, r.Path, r.Kind == 1));
                    }
                    ry += h;
                }
            }
            // a line for test builds only: what the engine is doing right now
            if (IsTestBuild() && D.Settings.DiskTrackFiles)
                TextRenderer.DrawText(g, DiskWrites.Diag, DkSubF, new Rectangle(Pad, listTop + listH + S(8), avail, DkLine(DkSubF)), Theme.Faint, DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a diagnostic line of test builds
        }
        int under = listTop + listH + (IsTestBuild() ? S(8) + DkSubF.Height : 0) + gap;
        if (D.Settings.DiskTrackFiles) under = LayoutDiskFiles(g, under, avail, pad, gap);
        return LayoutDiskStore(g, under, avail, pad);
    }

    // The card under the list: what the history takes on the disk, part by part (the last thirty
    // days in detail, then each month of the archive), "Delete" on every part, and the export of
    // the range picked above the list. Returns the bottom edge.
    private int LayoutDiskStore(Graphics? g, int top, int avail, int pad)
    {
        int x = Pad + pad, w = avail - pad * 2, y = top + pad;
        var stored = DiskStored();
        int headH = Math.Max(DkTitleF.Height, DkCellF.Height + S(12));
        int headY = y;
        y += headH + S(10);
        string desc = string.Format(Lang.T("dw_store_desc"), AppSettings.Dir);
        int descH = DkH(desc, DkSubF, w), descY = y;
        y += descH + S(8);
        int rowH = DkRowF.Height + S(2) + DkSubF.Height + S(14);
        string del = Lang.T("dw_del"), delAll = Lang.T("dw_del_all");
        int actW = Math.Max(TextRenderer.MeasureText(del, DkCellF, Size.Empty, DkLeft).Width, TextRenderer.MeasureText(delAll, DkCellF, Size.Empty, DkLeft).Width) + S(8);
        int numW = TextRenderer.MeasureText("999,99 TB", DkCellF, Size.Empty, DkLeft).Width + S(16);
        int rowsTop = y;
        y += (stored.Count + 1) * rowH;
        int cardH = y + pad - top;
        if (g == null) return top + cardH;

        Ui.FillCard(g, new RectangleF(Pad, top, avail, cardH));
        // the button is measured against the buffer's DC, like the history's export button, and sits at the card's right
        var sz = TextRenderer.MeasureText(g, _diskExport.Text, _diskExport.Font);
        var eb = new Rectangle(x + w - sz.Width - S(28), headY, sz.Width + S(28), headH);
        if (_diskExport.Bounds != eb) _diskExport.Bounds = eb;
        TextRenderer.DrawText(g, Lang.T("dw_store_title"), DkTitleF, new Rectangle(x, headY + (headH - DkTitleF.Height) / 2, w - eb.Width - S(12), DkLine(DkTitleF)), Theme.Text, DkLeft);
        TextRenderer.DrawText(g, desc, DkSubF, new Rectangle(x, descY, w, descH), Theme.Muted, DkWrap);

        _diskStoreHits.Clear();
        using var rule = new Pen(Theme.Border);
        int xAct = x + w - actW, xNum = xAct - S(12) - numW, nameW = xNum - x - S(12);
        long sum = stored.Sum(s => s.Bytes);
        for (int i = 0; i <= stored.Count; i++)
        {
            bool total = i == stored.Count;
            string key = total ? "all" : stored[i].Key;
            long bytes = total ? sum : stored[i].Bytes;
            string name = total ? Lang.T("dw_store_total") : key == "current" ? Lang.T("dw_store_cur") : string.Format(Lang.T("dw_store_arch"), key);
            string sub = total ? "" : Lang.T(key == "current" ? "dw_store_cur_sub" : "dw_store_arch_sub");
            int ry = rowsTop + i * rowH;
            g.DrawLine(rule, x - S(6), ry, x + w + S(6), ry);
            if (sub.Length > 0)
            {
                TextRenderer.DrawText(g, name, DkRowF, new Rectangle(x, ry + S(7), nameW, DkLine(DkRowF)), Theme.Text, DkLeft);
                TextRenderer.DrawText(g, sub, DkSubF, new Rectangle(x, ry + S(7) + DkRowF.Height + S(2), nameW, DkLine(DkSubF)), Theme.Muted, DkLeft);
            }
            else TextRenderer.DrawText(g, name, DkRowF, new Rectangle(x, ry + (rowH - DkRowF.Height) / 2, nameW, DkLine(DkRowF)), Theme.Text, DkLeft);
            int vy = ry + (rowH - DkCellF.Height) / 2;
            TextRenderer.DrawText(g, DiskSize(bytes), total ? DkRowF : DkCellF, new Rectangle(xNum, vy, numW - S(16), DkLine(DkCellF)), Theme.Text, DkRight);
            if (bytes <= 0) continue;   // nothing there to delete
            TextRenderer.DrawText(g, total ? delAll : del, DkCellF, new Rectangle(xAct, vy, actW, DkLine(DkCellF)), Theme.Red, DkRight);
            // what the question card names: the part's own name, or the card's title for "everything"
            _diskStoreHits.Add((new Rectangle(xAct, ry, actW, rowH), key, total ? Lang.T("dw_store_title") : name, bytes));
        }
        return top + cardH;
    }

    private bool IsTestBuild()
    {
        var parts = D.AppVersion().Split('.', '+', '-');
        return parts.Length >= 3 && int.TryParse(parts[2], out int patch) && patch >= 90;
    }

    private void DrawDiskSpark(Graphics g, Rectangle r, long[] minutes)
    {
        using (var basePen = new Pen(Theme.Border)) g.DrawLine(basePen, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        long max = Math.Max(1, minutes.Max());
        if (minutes.All(v => v == 0))
        {
            // an empty chart says why it is empty
            TextRenderer.DrawText(g, Lang.T("dw_spark_none"), DkSubF, new Rectangle(r.Left, r.Top + (r.Height - DkSubF.Height) / 2, r.Width, DkLine(DkSubF)), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return;
        }
        var pts = new PointF[minutes.Length];
        for (int i = 0; i < minutes.Length; i++)
            pts[i] = new PointF(r.Left + i * (r.Width - 1f) / (minutes.Length - 1), r.Bottom - 2 - (float)(minutes[i] / (double)max) * (r.Height - 4));
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Theme.Accent, 2f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
        g.SmoothingMode = old;
    }

    /// <summary>
    /// How far the drive's wear figure is from 100 %, from the drive's own two figures: it has used
    /// WearPct percent after LifetimeTb written, so the rest is LifetimeTb * (100 - wear) / wear.
    /// "" below 3 percent of wear: one whole percent is then too coarse a step to divide by.
    /// The rate is the drive's own too (DiskStat.LifePerDay): what its "written since new" grew by
    /// since GhostDeck first read it, over the days between. The drive counts every write, also
    /// while GhostDeck is not running, so the rate does not depend on how much of a day GhostDeck
    /// saw; it is given once three days lie between the two readings. The sentence speaks of the
    /// figure reaching 100 %, which is the maker's rated endurance, not the day the drive stops.
    /// </summary>
    private static string DiskLifeText(DiskWrites.DiskStat d)
    {
        if (d.WearPct < 3 || d.WearPct >= 100 || d.LifetimeTb <= 0) return "";
        double leftTb = d.LifetimeTb * (100 - d.WearPct) / d.WearPct;
        double shown = leftTb >= 100 ? Math.Round(leftTb / 10) * 10 : Math.Round(leftTb);
        string text = string.Format(Lang.T("dw_life_left"), shown.ToString("0"));
        if (d.LifePerDay <= 0) return text;
        double daysLeft = leftTb * 1e12 / d.LifePerDay;   // from the figure as it is, not as it is shown rounded
        string since = d.LifeSince.ToShortDateString();
        return text + " " + (daysLeft > 36500
            ? string.Format(Lang.T("dw_life_100"), since, DiskSize(d.LifePerDay))
            : string.Format(Lang.T("dw_life_until"), since, DiskSize(d.LifePerDay), Clock.Today.AddDays(daysLeft).Year));
    }

    /// <summary>The colour of a day's writes to one disk: ordinary, a lot, very much (DiskWrites.DayTypicalBytes / DayHighBytes).</summary>
    private static Color DayColor(double bytesPerDay) =>
        bytesPerDay > DiskWrites.DayHighBytes ? Theme.Red : bytesPerDay > DiskWrites.DayTypicalBytes ? Theme.Amber : Theme.Green;

    // The line above the bars: what they show, and the way through the weeks. The bars show seven
    // days; the arrows move the window by seven days at a time (every disk together or this disk
    // alone, as the switch under the cards says), "Today" brings it back in one click. Further
    // back than the first day counted there is nothing, so the left arrow stops there.
    private void DrawDiskWeekNav(Graphics g, int x, int y, int w, int disk)
    {
        int back = WeekBackOf(disk) * 7;
        var last = Clock.Today.AddDays(-back);
        var first = last.AddDays(-6);
        int firstDay = DiskFirstDay(disk);
        bool canBack = firstDay > 0 && firstDay < first.Year * 10000 + first.Month * 100 + first.Day;
        bool canForward = back > 0;

        int box = DiskBtnSize, hitY = y - S(5);   // the buttons stand around the text line's middle
        int right = x + w;
        var next = new Rectangle(right - box, hitY, box, box);
        var prev = new Rectangle(next.Left - S(4) - box, hitY, box, box);
        bool shot = _diskShotTop >= 0;     // a picture has the days' caption and nothing to click
        int textRight = shot ? right : prev.Left - S(8);
        if (!shot)
        {
            AddDiskBtn(g, prev, DiskBtn.Older, disk, canBack);
            AddDiskBtn(g, next, DiskBtn.Newer, disk, canForward);
        }
        if (canForward && !shot)
        {
            var today = new Rectangle(prev.Left - S(4) - DiskTodayWidth, hitY, DiskTodayWidth, box);
            AddDiskBtn(g, today, DiskBtn.Today, disk);
            textRight = today.Left - S(8);
        }
        string caption = DiskDaysCaption(back);
        int room = Math.Max(S(40), textRight - x);
        // where the buttons leave too little (a narrow window, a week with its year) the days alone stand there, whole
        if (back > 0 && TextRenderer.MeasureText(g, caption, DkSubF, Size.Empty, DkLeft).Width > room) caption = string.Join(" - ", DiskDaysRange(back));
        TextRenderer.DrawText(g, caption, DkSubF, new Rectangle(x, y, room, DkLine(DkSubF)), back == 0 ? Theme.Faint : Theme.Muted, DkLeft);
    }

    // The current week keeps its plain caption; an earlier one says which days it is.
    private static string DiskDaysCaption(int back) =>
        back == 0 ? Lang.T("dw_days") : string.Format(Lang.T("dw_days_range"), DiskDaysRange(back));

    // The first and the last of the seven days; with the year when it is not this one, once when both days are in it.
    private static string[] DiskDaysRange(int back)
    {
        var last = Clock.Today.AddDays(-back);
        var first = last.AddDays(-6);
        bool year = first.Year != Clock.Today.Year || last.Year != Clock.Today.Year;
        return new[] { first.ToString(year && first.Year != last.Year ? "dd.MM.yyyy" : "dd.MM"), last.ToString(year ? "dd.MM.yyyy" : "dd.MM") };
    }

    // Seven days as bars, the newest last: each bar in the colour of its level, its figure above it
    // and its date under it; two dashed lines mark where "a lot" and "very much" begin. `back` =
    // how many days before today the window ends (0 = it ends today, and today stands out).
    private void DrawDiskDays(Graphics g, Rectangle r, long[] days, int back)
    {
        double scale = DaysScale(days);
        DrawDaysAxis(g, r, scale);
        DrawDaysBars(g, r, days, back, scale, 0, clip: false);
    }

    // the value the top of the bars' area stands for: the largest day, and never less than where "very much" begins
    private static double DaysScale(long[] days) => Math.Max(days.Length > 0 ? days.Max() : 0, DiskWrites.DayHighBytes) * 1.08;

    private static string DaysGb(long bytes) => (bytes / 1_000_000_000).ToString() + " GB";

    // the two marks' figures stand left of the bars; this is the width they take
    private int DaysGutter() => TextRenderer.MeasureText(DaysGb(DiskWrites.DayHighBytes), DkSubF, Size.Empty, DkLeft).Width + S(8);

    private (int Top, int Bottom) DaysArea(Rectangle r) => (r.Top + DkSubF.Height + S(2), r.Bottom - DkSubF.Height - S(3));

    // The two dashed marks with their figures and the base line, for a given scale.
    private void DrawDaysAxis(Graphics g, Rectangle r, double scale)
    {
        var (top, bottom) = DaysArea(r);
        int Y(double v) => bottom - (int)Math.Round(v / scale * (bottom - top));
        int gutter = DaysGutter();
        using (var dash = new Pen(Theme.Border) { DashStyle = DashStyle.Dash })
            foreach (long mark in new[] { DiskWrites.DayTypicalBytes, DiskWrites.DayHighBytes })
            {
                g.DrawLine(dash, r.Left + gutter, Y(mark), r.Right, Y(mark));
                TextRenderer.DrawText(g, DaysGb(mark), DkSubF, new Rectangle(r.Left, Y(mark) - DkSubF.Height / 2, gutter - S(8), DkLine(DkSubF)), Theme.Faint, DkRight);
            }
        using (var basePen = new Pen(Theme.Border)) g.DrawLine(basePen, r.Left + gutter, bottom, r.Right, bottom);
    }

    // The seven bars with their figures and dates, moved `shift` pixels sideways (the slide between
    // two weeks draws two sets). With `clip` the text keeps to the Graphics' clip region, which
    // TextRenderer ignores unless told to (docs/RENDERING.md 5.1).
    private void DrawDaysBars(Graphics g, Rectangle r, long[] days, int back, double scale, int shift, bool clip)
    {
        int n = days.Length;
        if (n == 0) return;
        var (top, bottom) = DaysArea(r);
        int Y(double v) => bottom - (int)Math.Round(v / scale * (bottom - top));
        int gutter = DaysGutter();
        int slot = (r.Width - gutter) / n, bw = Math.Max(S(6), slot * 55 / 100);
        var centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | (clip ? TextFormatFlags.PreserveGraphicsClipping : 0);
        var today = Clock.Today.AddDays(-back);   // the window's last day
        for (int i = 0; i < n; i++)
        {
            int sx = r.Left + gutter + i * slot + shift;
            long v = days[i];
            bool last = i == n - 1 && back == 0;
            if (v > 0)
            {
                int by = Math.Min(Y(v), bottom - 2);
                using var fill = new SolidBrush(DayColor(v));
                Theme.FillBar(g, fill, new RectangleF(sx + (slot - bw) / 2, by, bw, bottom - by), S(4));
                string val = DiskSize(v);
                if (TextRenderer.MeasureText(val, DkSubF, Size.Empty, DkLeft).Width <= slot)
                    TextRenderer.DrawText(g, val, DkSubF, new Rectangle(sx, by - DkSubF.Height - S(1), slot, DkLine(DkSubF)), last ? Theme.Text : Theme.Muted, centre);
            }
            string date = today.AddDays(i - (n - 1)).ToString("dd.MM");
            if (TextRenderer.MeasureText(date, DkSubF, Size.Empty, DkLeft).Width <= slot)
                TextRenderer.DrawText(g, date, DkSubF, new Rectangle(sx, bottom + S(3), slot, DkLine(DkSubF)), last ? Theme.Text : Theme.Faint, centre);
        }
    }

    private static float DiskEase(float t) => 1f - (1f - t) * (1f - t) * (1f - t);

    // An arrow or "Today" on one disk: that disk (or, with the switch on, every disk) goes to the
    // new week. The buffer is rendered with the new week at once; the slide is painted over it.
    private void MoveDiskWeek(int disk, int step)
    {
        bool together = D.Settings.DiskWeeksTogether;
        int to = step == 0 ? 0 : Math.Max(0, WeekBackOf(disk) + step);
        var targets = together ? _diskBarRects.Keys.Append(disk).Distinct().ToList() : new List<int> { disk };
        bool slide = SystemInformation.UIEffectsEnabled && Visible;
        long now = Environment.TickCount64;
        foreach (int n in targets)
        {
            int from = WeekBackOf(n);
            if (from == to) continue;
            if (slide && _diskBarRects.ContainsKey(n))
                _diskAnim[n] = new WeekAnim
                {
                    Start = now, Dir = to > from ? 1 : -1, FromBack = from * 7, ToBack = to * 7,
                    From = DiskWrites.Daily(n, 7, from * 7), To = DiskWrites.Daily(n, 7, to * 7),
                };
            if (together) continue;
            if (to == 0) _diskWeekBack.Remove(n); else _diskWeekBack[n] = to;
        }
        if (together) _diskWeekShared = to;
        _canvas.Rebuild();   // the same height: only the bars and their caption change
        if (_diskAnim.Count == 0) return;
        _diskAnimTimer ??= NewDiskAnimTimer();
        _diskAnimTimer.Start();
    }

    private System.Windows.Forms.Timer NewDiskAnimTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = 15 };
        t.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            foreach (var kv in _diskAnim.ToList())
            {
                if (_diskBarRects.TryGetValue(kv.Key, out var r)) _canvas.Invalidate(r);
                if (DiskAnimAtForTest >= 0) continue;
                if (now - kv.Value.Start >= DiskAnimMs || _statusSub != SubDisks || !Visible) _diskAnim.Remove(kv.Key);   // the last paint shows the buffer: the new week, still
            }
            if (_diskAnim.Count == 0) t.Stop();
        };
        return t;
    }

    /// <summary>
    /// The canvas, after it has put the buffer on screen: the bars of the disks whose week is
    /// changing, painted over the buffer's. The old week's bars and the new week's move together
    /// by the width of the bars' area, and the scale goes from the one week's to the other's, so
    /// the two dashed marks glide instead of jumping.
    /// </summary>
    private void DrawDiskAnim(Graphics g)
    {
        if (_diskAnim.Count == 0 || _statusSub != SubDisks) return;
        long now = Environment.TickCount64;
        foreach (var (disk, a) in _diskAnim)
        {
            if (!_diskBarRects.TryGetValue(disk, out var r) || !g.ClipBounds.IntersectsWith(r)) continue;
            float e = DiskEase(Math.Clamp(DiskAnimAtForTest >= 0 ? DiskAnimAtForTest : (now - a.Start) / (float)DiskAnimMs, 0f, 1f));
            using (var back = new SolidBrush(Theme.Card)) g.FillRectangle(back, r);
            double scale = DaysScale(a.From) + (DaysScale(a.To) - DaysScale(a.From)) * e;
            DrawDaysAxis(g, r, scale);
            int gutter = DaysGutter(), width = r.Width - gutter;
            var state = g.Save();
            g.SetClip(new Rectangle(r.Left + gutter, r.Top, width, r.Height), CombineMode.Intersect);
            DrawDaysBars(g, r, a.From, a.FromBack, scale, (int)Math.Round(a.Dir * e * width), clip: true);
            DrawDaysBars(g, r, a.To, a.ToBack, scale, (int)Math.Round(-a.Dir * (1 - e) * width), clip: true);
            g.Restore(state);
        }
    }

    // One line under the cards: what the three colours of a day's figure mean. Wraps item by item on a narrow page. Returns its height.
    private int DiskLegend(Graphics? g, int x, int y, int width)
    {
        string a = (DiskWrites.DayTypicalBytes / 1_000_000_000).ToString(), b = (DiskWrites.DayHighBytes / 1_000_000_000).ToString();
        var items = new (Color? Dot, string Text)[]
        {
            (null, Lang.T("dw_lvl")),
            (Theme.Green, string.Format(Lang.T("dw_lvl_ok"), a)),
            (Theme.Amber, string.Format(Lang.T("dw_lvl_mid"), a, b)),
            (Theme.Red, string.Format(Lang.T("dw_lvl_high"), b)),
        };
        return DiskDots(g, x, y, width, items);
    }

    // Texts in a row, each with a square of its colour in front of it (null = none); wraps item by item. Returns its height.
    private int DiskDots(Graphics? g, int x, int y, int width, IEnumerable<(Color? Dot, string Text)> items)
    {
        int lineH = DkSubF.Height + S(4), dot = S(9), cx = x, cy = y;
        foreach (var it in items)
        {
            int tw = TextRenderer.MeasureText(it.Text, DkSubF, Size.Empty, DkLeft).Width;
            int w = (it.Dot != null ? dot + S(6) : 0) + tw;
            if (cx > x && cx + w > x + width) { cx = x; cy += lineH; }
            if (g != null)
            {
                int tx = cx;
                if (it.Dot is { } c)
                {
                    using var fill = new SolidBrush(c);
                    g.FillRectangle(fill, cx, cy + (DkSubF.Height - dot) / 2, dot, dot);
                    tx += dot + S(6);
                }
                TextRenderer.DrawText(g, it.Text, DkSubF, new Rectangle(tx, cy, tw + S(2), DkLine(DkSubF)), Theme.Muted, DkLeft);
            }
            cx += w + S(18);
        }
        return cy + DkSubF.Height - y;
    }

    private void RenderDisks(Graphics g, int avail) => LayoutDisks(g, avail);

    private const int DiskRows = 8;       // folders a disk shows one by one; the others are the "Other folders" row
    private const int DiskFiles = 8;      // files listed under an open folder
    private const int DiskMore = 20;      // folders listed under an open "Other folders" row
    private const int DiskPrograms = 10;  // programs in the list of programs

    // Kind: 0 = a disk's heading, 1 = a folder or a program (two lines), 2 = one line under an open row, 3 = a sum,
    // 4 = a line of column names (Dim = with air above it), 5 = the heading of a part of the list.
    // Path = what the "···" menu acts on ("" = no menu, "@name" = a program); Fold = the key a click opens and closes ("" = nothing to open).
    // New = a program that was not among yesterday's ten: the mark stands beside its name.
    private sealed record DkRow(int Kind, string Name, string Sub, long Value, long Hour, bool Dim, string Path, string Fold, bool Open, double Bar, bool New = false);

    private static string SharePct(double share) => share < 0.01 ? "<1 %" : (share * 100).ToString("0") + " %";

    // The disks in the order people know them by: C, D, ... then those without a letter; only = one disk's number, -1 = all.
    private static List<DiskWrites.DiskStat> DisksInOrder(int only = -1) =>
        DiskWrites.Disks().Where(d => only < 0 || d.Number == only).OrderBy(d => d.Letters.Length == 0).ThenBy(d => d.Letters, StringComparer.Ordinal).ThenBy(d => d.Number).ToList();

    private static string DiskTitle(DiskWrites.DiskStat d) =>
        string.Format(Lang.T("dw_disk"), d.Letters.Length > 0 ? d.Letters.Replace(":", "") : d.Number.ToString());

    // a folder by its last two parts: "Roaming\Opera Software" and "Local\Opera Software" stay apart
    private static string GroupName(string folder)
    {
        var parts = folder.TrimEnd('\\').Split('\\');
        return parts.Length >= 3 ? parts[^2] + "\\" + parts[^1] : folder;
    }

    // Who wrote to a folder: one name when one program wrote it all; else the largest three, each
    // with its share of all the folder's bytes, and the share no program is known for. A program
    // seen on a small part of the bytes is shown with that small share, not as the folder's author.
    private static string Writers(DiskWrites.GroupStat gr)
    {
        if (gr.Programs.Count == 0) return Lang.T("dw_noprog");
        static string P(string p) => p == "System" ? "Windows" : p;
        if (gr.Programs.Count == 1 && gr.Programs[0].Share >= 0.995) return P(gr.Programs[0].Program);
        string s = string.Join(", ", gr.Programs.Select(p => P(p.Program) + " " + SharePct(p.Share)));
        return gr.NoProgram >= 0.01 ? s + ", " + string.Format(Lang.T("dw_prog_unknown"), SharePct(gr.NoProgram)) : s;
    }

    // archived: the range reaches into the archive, which keeps folders and programs but no single files
    private void AddDiskGroup(List<DkRow> rows, DiskWrites.GroupStat gr, string dk, long max, Func<DiskWrites.FileStat, long> by, bool archived)
    {
        string key = dk + gr.Key;
        bool open = _diskOpen.Contains(key);
        string count = string.Format(Lang.T("dw_files_n"), gr.Files);
        string name, sub, path;
        if (gr.Kind == 1)
        {
            // the file system's own files: named by what they are, the card behind "···" says what each is for
            static string SysName(string p) => p.Contains(@"\System Volume Information\", StringComparison.OrdinalIgnoreCase) ? "System Volume Information" : p[(p.LastIndexOf('\\') + 1)..];
            name = Lang.T("dw_sysrow");
            sub = "Windows  ·  " + string.Join(", ", gr.Top.Where(f => f.Path.Length > 1).Select(f => SysName(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
            path = "#sys";
        }
        else if (gr.Kind == 2)
        {
            // registry files are written by Windows for whoever changes the registry: name those programs instead
            name = Lang.T("dw_reg_group");
            // The group is every hive file together; the programs are known per hive, from short samples.
            // So the line names the hive it speaks of: the one whose file was written to most.
            path = gr.Top.Count > 0 ? gr.Top[0].Path : "";
            string hive = DiskWrites.HiveOfFile(path);
            var who = DiskWrites.RegistryWriters(hive, 3);
            sub = (who.Count == 0 ? Lang.T("dw_reg_sub0") : DiskWrites.HiveDisplay(hive).TrimEnd('-', '*') + "  ·  " + string.Format(Lang.T("dw_written_by"), string.Join(", ", who.Select(w => w.Program + " " + SharePct(w.Share))))) + "  ·  " + count;
        }
        else
        {
            name = GroupName(gr.Folder);
            // A folder with no file known by name: in the last thirty days that is a folder kept only as its sum
            // of small files (say so instead of "files: 0"); further back the archive has the programs and no files.
            string who = gr.Files > 0 ? Writers(gr) + "  ·  " + count
                : archived ? (gr.Programs.Count > 0 ? Writers(gr) : "")
                : Lang.T("dw_small");
            sub = (who.Length > 0 ? who + "  ·  " : "") + gr.Folder;
            path = gr.Folder;
        }
        rows.Add(new DkRow(1, name, sub, gr.Value, gr.Hour, false, path, key, open, gr.Value / (double)max));
        if (!open) return;
        long shown = 0, shownHour = 0;
        foreach (var f in gr.Top)
        {
            string fn = gr.Kind == 0 ? f.Path[Math.Min(f.Path.Length, gr.Folder.Length)..].TrimStart('\\') : f.Path;
            if (gr.Kind == 0 && gr.Programs.Count > 1 && f.Program.Length > 0) fn += "  ·  " + (f.Program == "System" ? "Windows" : f.Program);
            rows.Add(new DkRow(2, fn, "", by(f), f.Hour, false, f.Path, "", false, 0));
            shown += by(f); shownHour += f.Hour;
        }
        if (gr.Value > shown) rows.Add(new DkRow(2, Lang.T("dw_more_files"), "", gr.Value - shown, Math.Max(0, gr.Hour - shownHour), true, "", "", false, 0));
    }

    // the little triangle in front of a row that opens: pointing right when closed, down when open
    private static void DrawFold(Graphics g, int x, int cy, int s, bool open, Color c)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(c);
        g.FillPolygon(b, open
            ? new[] { new PointF(x, cy - s * 0.3f), new PointF(x + s, cy - s * 0.3f), new PointF(x + s / 2f, cy + s * 0.45f) }
            : new[] { new PointF(x + s * 0.2f, cy - s / 2f), new PointF(x + s * 0.2f, cy + s / 2f), new PointF(x + s * 0.95f, cy) });
        g.SmoothingMode = old;
    }

    internal sealed class DiskCard : GhostCardForm
    {
        public DiskCard(string heading, string body) : base("//DISKS", heading, body, Lang.T("set_close"), "", () => { }) { }
        protected override int CardWidth => 640;
    }

    /// <summary>
    /// The card behind a row's "···": "#sys" = what the file system's own files are, a registry
    /// file's path = the programs that write to that part of the registry.
    /// </summary>
    internal static GhostCardForm DiskDetails(string what)
    {
        if (what == "#sys") return new DiskCard(Lang.T("dw_sysrow"), Lang.T("dw_sys_note"));
        var sb = new System.Text.StringBuilder();
        var who = DiskWrites.RegistryWriters(DiskWrites.HiveOfFile(what), 6);
        sb.Append(what).Append("\n\n");
        if (who.Count == 0) sb.Append(Lang.T("dw_reg_wait"));
        else
        {
            foreach (var w in who) sb.Append(SharePct(w.Share)).Append("   ").Append(w.Program).Append('\n').Append(w.TopKey).Append("\n\n");
            sb.Append(Lang.T("dw_reg_note"));
        }
        return new DiskCard(Lang.T("dw_reg_who"), sb.ToString());
    }

    /// <summary>The sentence of a disk write alert: who wrote how much, in which time, to which disk.</summary>
    internal static string DiskAlertText(DiskWrites.WriteAlert a)
    {
        string disk = a.Letters.Length > 0 ? a.Letters.Replace(":", "") : a.Disk.ToString();
        if (a.DiskLimit > 0) return string.Format(Lang.T("da_text_disk"), DiskSize(a.Bytes), disk, a.DiskLimit / 1_000_000_000 + " GB");
        string who = a.Folder ? a.Subject : a.Subject == "System" ? "Windows" : a.Subject;
        return string.Format(Lang.T(a.Folder ? (a.Day ? "da_text_fday" : "da_text_fhour") : (a.Day ? "da_text_day" : "da_text_hour")), who, DiskSize(a.Bytes), disk);
    }

    // wider than a plain message card: its body carries a file path and its second button a whole sentence
    private sealed class DiskAlertForm : GhostCardForm
    {
        public DiskAlertForm(string body, string skip, Action onDetails) : base("//DISK-WRITE", Lang.T("da_title"), Whole(body), Lang.T("da_btn_details"), skip, onDetails) { }
        // an amount and its unit stay on one line (a space the text does not break at)
        private static string Whole(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"(?<=\d) (?=[kMGT]B\b)", "\u00A0");
        protected override int CardWidth => 600;
    }

    /// <summary>
    /// The card of a disk write alert: the sentence, under it the file written to most (for a
    /// program), "Show details" (the list on Status → Disks) and the button that puts the program
    /// or the folder on the list the alert leaves alone. A whole disk has no such list: its card
    /// names the programs that wrote most and its second button opens the alert's settings. The
    /// corner cross only closes it.
    /// </summary>
    /// <param name="skip">What the second button does: puts the subject on the list, or opens the settings (a whole disk).</param>
    /// <param name="when">The time of the alert, with its date when that day is over, for a card shown later than the alert itself (it waited behind another card): the sentence speaks of "the last hour" or "today" as it was then. "" = shown at once.</param>
    internal static GhostCardForm DiskAlertCard(DiskWrites.WriteAlert a, Action details, Action skip, string when = "")
    {
        string text = (when.Length > 0 ? when + "  ·  " : "") + DiskAlertText(a);
        if (a.DiskLimit > 0)
        {
            string top = string.Join(", ", a.Top.Select(t => (t.Program == "System" ? "Windows" : t.Program) + " " + DiskSize(t.Bytes)));
            return new DiskAlertForm(top.Length > 0 ? text + "\n\n" + string.Format(Lang.T("da_disk_top"), top) : text, Lang.T("da_menu_settings"), details) { Quiet = true, LaterAction = skip };
        }
        string body = a.Path.Length > 1 && !a.Folder ? text + "\n\n" + a.Path : text;
        return new DiskAlertForm(body, Lang.T(a.Folder ? "da_skip_folder" : "da_skip_prog"), details) { Quiet = true, LaterAction = skip };
    }

    private void ShowDiskDetails(string what)
    {
        var card = DiskDetails(what);
        card.Show();
        card.Activate();
    }

    /// <summary>
    /// The "···" of a row: where the folder or file is and its whole path (for the file system's
    /// row, what its files are). A click anywhere else on a row with a triangle opens or closes it.
    /// </summary>
    private void DisksClick(Point p)
    {
        if (DiskBtnClick(p)) return;
        foreach (var s in _diskStoreHits)
            if (s.Hit.Contains(p)) { ClearDisks(s.Key, s.Label, s.Bytes); return; }
        if (!_diskRowHits.Any(h => h.Dots.Contains(p)))
        {
            foreach (var (row, key) in _diskFoldHits)
            {
                if (!row.Contains(p)) continue;
                if (!_diskOpen.Remove(key)) _diskOpen.Add(key);
                Relayout();
                _canvas.Rebuild();
                return;
            }
            return;
        }
        foreach (var (dots, path, folder) in _diskRowHits)
        {
            if (!dots.Contains(p)) continue;
            if (path.StartsWith('#')) { ShowDiskDetails(path); return; }
            var menu = new ContextMenuStrip();   // ThemedMenu.ShowNear closes and disposes it, also when this page goes away first
            if (path.StartsWith('@'))
            {
                // a program's row: what the disk write alert does about this program
                AddDiskAlertLines(menu, path[1..], folder: false);
                ThemedMenu.ShowNear(menu, _canvas, dots);
                return;
            }
            if (DiskWrites.HiveOfFile(path).Length > 0)
            {
                var who = new ToolStripMenuItem(Lang.T("dw_reg_who"));
                who.Click += (_, _) => ShowDiskDetails(path);
                menu.Items.Add(who);
            }
            var open = new ToolStripMenuItem(Lang.T("dw_open"));
            open.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); } catch { }
            };
            var copy = new ToolStripMenuItem(Lang.T("dw_copy"));
            copy.Click += (_, _) => { try { Clipboard.SetText(path); } catch { } };
            menu.Items.Add(open);
            menu.Items.Add(copy);
            if (folder && DiskWrites.HiveOfFile(path).Length == 0)
            {
                menu.Items.Add(new ToolStripSeparator());
                AddDiskAlertLines(menu, path, folder: true);
            }
            ThemedMenu.ShowNear(menu, _canvas, dots);
            return;
        }
    }

    // The part of a row's menu that is about the disk write alert, under a caption that names it:
    // the line that puts this program or folder on the list the alert leaves alone (or takes it
    // off again), and the way to the alert's own settings, which also says when the alert is off.
    // The alert is one switch for all programs; a row's menu only makes an exception.
    private void AddDiskAlertLines(ContextMenuStrip menu, string subject, bool folder)
    {
        var caption = new ToolStripLabel(Lang.T("da_enable")) { Font = Dpi.Font("Segoe UI", 9) };
        ThemedMenu.Tone(caption, MenuTone.Muted);
        menu.Items.Add(caption);
        // Which entry of the list covers this row: its own, or (a folder) one for a folder above it.
        // "Watch again" takes off exactly the row's own entry. An entry for a folder above covers
        // other folders too, so the line names that folder: taking it off is a decision about all of them.
        static string Clean(string s) => s.Trim().Trim('"').TrimEnd('\\');
        string? own = D.Settings.DiskAlertSkip.FirstOrDefault(s => folder
            ? Clean(s).Equals(subject, StringComparison.OrdinalIgnoreCase)
            : DiskWrites.AlertSkipped(new[] { s }, subject, false));
        string? above = own == null && folder ? D.Settings.DiskAlertSkip.FirstOrDefault(s => DiskWrites.AlertSkipped(new[] { s }, subject, true)) : null;
        string text = own != null ? Lang.T(folder ? "da_menu_watch_folder" : "da_menu_watch_prog")
            : above != null ? string.Format(Lang.T("da_menu_parent"), Clean(above))
            : Lang.T(folder ? "da_menu_skip_folder" : "da_menu_skip_prog");
        var skip = new ToolStripMenuItem(text.Replace("&", "&&"));   // a path may hold "&": the menu would read it as a shortcut mark
        skip.Click += (_, _) =>
        {
            string? gone = own ?? above;
            if (gone != null) D.Settings.DiskAlertSkip.RemoveAll(s => s == gone);
            else D.Settings.DiskAlertSkip.Add(subject);
            DiskAlertListChanged();
        };
        menu.Items.Add(skip);
        if (D.OpenDiskAlertSettings is { } openSettings)
        {
            var settings = new ToolStripMenuItem(Lang.T(D.Settings.DiskAlertEnabled ? "da_menu_settings" : "da_menu_off"));
            settings.Click += (_, _) => openSettings();
            menu.Items.Add(settings);
        }
    }

    // the list of exceptions changed here: saved, and handed to the engine (the tray keeps the two in step; the heavy "settings changed" pass is not needed for it)
    private void DiskAlertListChanged()
    {
        D.SaveSettings();
        if (D.DiskAlertChanged is { } changed) changed(); else D.SettingsChanged();
    }

    private bool DisksHot(Point p) => _diskRowHits.Any(h => h.Dots.Contains(p)) || _diskFoldHits.Any(h => h.Row.Contains(p)) || _diskStoreHits.Any(h => h.Hit.Contains(p)) || _diskBtns.Any(b => b.Box.Contains(p));

    /// <summary>The list grew or shrank since the page was laid out (a folder appeared, a range has fewer rows).</summary>
    private bool DisksHeightChanged() => _canvas.Height != Math.Max(SectionHeight(_canvas.Width, SubDisks), ClientSize.Height);
}
