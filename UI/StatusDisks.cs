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
    private int _diskWeekBack;                                                  // the bars: how many weeks before the current one they show
    private readonly List<(Rectangle Hit, int Step)> _diskNavHits = new();     // Step: 1 = a week back, -1 = a week forward, 0 = to today
    private int _diskFirstDay;                                                 // the first day counted (yyyymmdd), asked at most every ten seconds
    private long _diskFirstDayAt = -100_000;
    private readonly List<(Rectangle Hit, string Key, string Label, long Bytes)> _diskStoreHits = new();
    private IReadOnlyList<(string Key, long Bytes)> _diskStored = Array.Empty<(string, long)>();
    private long _diskStoredAt = -100_000;

    // the six ranges, in the order of DiskWrites.RangeHour .. RangeAll
    private static readonly string[] DiskRangeKeys = { "dw_r_hour", "dw_today", "dw_week", "dw_r_month", "dw_r_year", "dw_r_all" };
    private static string[] DiskRangeLabels() => DiskRangeKeys.Select(Lang.T).ToArray();
    private readonly List<(Rectangle Dots, string Path)> _diskRowHits = new();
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
        _diskRange.SelectedChanged += i => { _diskRangeSel = i; _diskExport.Text = DiskExportText(); Relayout(); _canvas.Rebuild(); };
        _canvas.Controls.Add(_diskRange);
        Ui.StyleGhost(_diskExport);
        _diskExport.Text = DiskExportText();
        _diskExport.Click += (_, _) => ExportDisks();
        _canvas.Controls.Add(_diskExport);
    }

    private void DisksLabels()
    {
        _diskRange.SetItems(DiskRangeLabels(), _diskRangeSel);
        _diskExport.Text = DiskExportText();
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
            FileName = $"ghostdeck-disk-writes-{DateTime.Now:yyyyMMdd-HHmm}.csv",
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
        DiskWrites.Clear(key);
        _diskViews.Clear();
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

    private static int DkH(string text, Font f, int width) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(text, f, new Size(Math.Max(40, width), int.MaxValue), DkWrap).Height;

    /// <summary>Lays the view out and, with a Graphics, draws it. Returns the bottom edge.</summary>
    private int LayoutDisks(Graphics? g, int avail)
    {
        int pad = S(16), gap = S(14);
        int y = SecTop - 6;
        // in the order people know them by: C, D, ... then disks without a letter
        var disks = DiskWrites.Disks().OrderBy(d => d.Letters.Length == 0 ? "~" : d.Letters).ThenBy(d => d.Number).ToList();
        if (g != null) _diskNavHits.Clear();

        // ---- one card per disk ----
        int cols = disks.Count > 1 && avail >= S(720) ? 2 : 1;
        int cardW = (avail - gap * (cols - 1)) / cols;
        int sparkH = S(44);
        int kvH = DkSubF.Height + S(2) + DkValF.Height;
        int daysH = DkSubF.Height + S(2) + S(46) + S(3) + DkSubF.Height;   // seven days as bars: the figure above each bar, the bar, its date
        // under the wear bar: how much endurance is left and how long it lasts at the recent rate ("" = cannot be worked out)
        var life = disks.Select(DiskLifeText).ToList();
        int lifeH = life.Count == 0 ? 0 : life.Max(t => DkH(t, DkSubF, cardW - pad * 2));
        int cardH = pad + DkTitleF.Height + S(2) + DkSubF.Height + S(8) + DkBigF.Height + S(6) + DkSubF.Height + S(4) + sparkH + S(10) + kvH + S(12)
            + DkSubF.Height + S(4) + daysH + S(12) + DkSubF.Height + (lifeH > 0 ? S(8) + lifeH : 0) + pad;
        for (int i = 0; i < disks.Count; i++)
        {
            var d = disks[i];
            int x = Pad + (i % cols) * (cardW + gap), top = y + (i / cols) * (cardH + gap);
            if (g == null) continue;
            Ui.FillCard(g, new RectangleF(x, top, cardW, cardH));
            int cx = x + pad, cy = top + pad, cw = cardW - pad * 2;
            string title = string.Format(Lang.T("dw_disk"), d.Letters.Length > 0 ? d.Letters.Replace(":", "") : d.Number.ToString());
            TextRenderer.DrawText(g, title, DkTitleF, new Rectangle(cx, cy, cw, DkTitleF.Height), Theme.Text, DkLeft);
            cy += DkTitleF.Height + S(2);
            string model = d.Model + (d.SizeGb > 0 ? ", " + DiskSize(d.SizeGb * 1e9).Replace(",00", "").Replace(".00", "") : "");
            TextRenderer.DrawText(g, model, DkSubF, new Rectangle(cx, cy, cw, DkSubF.Height), Theme.Faint, DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a drive's model string, the card's width is all it gets
            cy += DkSubF.Height + S(8);
            // a rate keeps one decimal from 1 MB/s up, so 3,4 MB/s does not read as 3
            string now = (d.NowBytesPerSec >= 1e6 && d.NowBytesPerSec < 1e9 ? (d.NowBytesPerSec / 1e6).ToString("0.0") + " MB" : DiskSize(d.NowBytesPerSec)) + "/s";
            int nowW = TextRenderer.MeasureText(now, DkBigF, Size.Empty, DkLeft).Width;
            TextRenderer.DrawText(g, now, DkBigF, new Rectangle(cx, cy, cw, DkBigF.Height), Theme.Accent, DkLeft);
            TextRenderer.DrawText(g, Lang.T("dw_now"), DkCellF, new Rectangle(cx + nowW + S(8), cy + DkBigF.Height - DkCellF.Height - S(4), cw - nowW - S(8), DkCellF.Height), Theme.Muted, DkLeft);
            cy += DkBigF.Height + S(6);
            // what the line is: the last hour minute by minute, and how much its highest minute was
            string sparkTitle = Lang.T("dw_spark"), sparkPeak = d.Minutes.Max() > 0 ? string.Format(Lang.T("dw_spark_peak"), DiskSize(d.Minutes.Max())) : "";
            int peakW = sparkPeak.Length > 0 ? TextRenderer.MeasureText(sparkPeak, DkSubF, Size.Empty, DkLeft).Width : 0;
            bool peakFits = peakW > 0 && TextRenderer.MeasureText(sparkTitle, DkSubF, Size.Empty, DkLeft).Width + S(12) + peakW <= cw;
            TextRenderer.DrawText(g, sparkTitle, DkSubF, new Rectangle(cx, cy, cw - (peakFits ? peakW + S(12) : 0), DkSubF.Height), Theme.Faint, DkLeft);
            if (peakFits) TextRenderer.DrawText(g, sparkPeak, DkSubF, new Rectangle(cx + cw - peakW, cy, peakW, DkSubF.Height), Theme.Faint, DkLeft);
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
                TextRenderer.DrawText(g, kv[k].Item1, DkSubF, new Rectangle(cx + k * colW, cy, colW - S(6), DkSubF.Height), Theme.Faint, DkLeft);
                // today's figure carries the colour of its level (the line under the cards says what the colours mean)
                TextRenderer.DrawText(g, kv[k].Item2, DkValF, new Rectangle(cx + k * colW, cy + DkSubF.Height + S(2), colW - S(6), DkValF.Height), k == 1 ? DayColor(d.Today) : Theme.Text, DkLeft);
            }
            cy += kvH + S(12);
            DrawDiskWeekNav(g, cx, cy, cw);
            cy += DkSubF.Height + S(4);
            DrawDiskDays(g, new Rectangle(cx, cy, cw, daysH), DiskWrites.Daily(d.Number, 7, _diskWeekBack * 7), _diskWeekBack * 7);
            cy += daysH + S(12);
            if (d.WearPct >= 0)
            {
                string wear = string.Format(Lang.T("dw_wear"), d.WearPct);
                int ww = TextRenderer.MeasureText(wear, DkSubF, Size.Empty, DkLeft).Width;
                TextRenderer.DrawText(g, wear, DkSubF, new Rectangle(cx, cy, ww + S(4), DkSubF.Height), Theme.Muted, DkLeft);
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
        int RowHeight(DkRow r) => r.Kind == 0 ? diskH : r.Kind == 2 ? lineH : rowH;
        int tableTop = ly + S(6);
        int headRowH = DkSubF.Height + S(10);
        if (g != null) { _diskRowHits.Clear(); _diskFoldHits.Clear(); }
        if (rowsData.Count > 0) ly = tableTop + headRowH + rowsData.Sum(RowHeight);
        else if (D.Settings.DiskTrackFiles) ly = tableTop + DkCellF.Height + S(10);
        int listH = ly + pad - listTop;

        if (g != null)
        {
            Ui.FillCard(g, new RectangleF(Pad, listTop, avail, listH));
            TextRenderer.DrawText(g, Lang.T("dw_top"), DkTitleF, new Rectangle(lx, listTop + pad + (headH - DkTitleF.Height) / 2, lw - _diskRange.Width - S(12), DkTitleF.Height), Theme.Text, DkLeft);
            TextRenderer.DrawText(g, trackLabel, DkRowF, new Rectangle(tlx, _diskTrack.Top + (_diskTrack.Height - DkRowF.Height) / 2, lw - _diskTrack.Width - S(10), DkRowF.Height), Theme.Text, DkLeft);
            TextRenderer.DrawText(g, desc, DkSubF, new Rectangle(lx, descY, lw, descH), Theme.Muted, DkWrap);
            if (err.Length > 0) TextRenderer.DrawText(g, err, DkSubF, new Rectangle(lx, errY, lw, errH), Theme.Amber, DkWrap);

            if (rowsData.Count == 0 && D.Settings.DiskTrackFiles)
                TextRenderer.DrawText(g, Lang.T("st_hist_empty"), DkCellF, new Rectangle(lx, tableTop, lw, DkCellF.Height), Theme.Muted, DkLeft);
            if (rowsData.Count > 0)
            {
                int xNum = lx + nameW + S(12), xHour = xNum + numW, xBar = xHour + hourW + S(12), xDots = lx + lw - dotsW;
                TextRenderer.DrawText(g, Lang.T("dw_col_file"), DkSubF, new Rectangle(lx, tableTop, nameW, DkSubF.Height), Theme.Faint, DkLeft);
                TextRenderer.DrawText(g, vHead, DkSubF, new Rectangle(xNum, tableTop, numW - S(16), DkSubF.Height), Theme.Faint, DkRight);
                if (hourW > 0) TextRenderer.DrawText(g, Lang.T("dw_hour"), DkSubF, new Rectangle(xHour, tableTop, hourW - S(16), DkSubF.Height), Theme.Faint, DkRight);
                TextRenderer.DrawText(g, Lang.T("dw_col_share"), DkSubF, new Rectangle(xBar, tableTop, barW, DkSubF.Height), Theme.Faint, DkLeft);
                using var rule = new Pen(Theme.Border);
                using var band = new SolidBrush(Theme.RowAlt);
                int ry = tableTop + headRowH;
                foreach (var r in rowsData)
                {
                    int h = RowHeight(r);
                    if (r.Kind == 0)
                    {
                        // a disk's heading: its name and its own total, the figure the rows below add up to
                        int ty0 = ry + h - DkTitleF.Height - S(8);
                        TextRenderer.DrawText(g, r.Name, DkTitleF, new Rectangle(lx, ty0, nameW, DkTitleF.Height), Theme.Text, DkLeft);
                        int vy0 = ty0 + (DkTitleF.Height - DkRowF.Height) / 2;
                        TextRenderer.DrawText(g, DiskSize(r.Value), DkRowF, new Rectangle(xNum, vy0, numW - S(16), DkRowF.Height), r.Bar >= 0 ? DayColor(r.Bar) : Theme.Text, DkRight);
                        if (hourW > 0) TextRenderer.DrawText(g, DiskSize(r.Hour), DkRowF, new Rectangle(xHour, vy0, hourW - S(16), DkRowF.Height), Theme.Muted, DkRight);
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
                        int ty = ry + S(7);
                        TextRenderer.DrawText(g, r.Name, DkRowF, new Rectangle(nx, ty, nw, DkRowF.Height), Theme.Text,
                            DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a folder's name; the line under it carries the whole path and the row's menu copies it
                        TextRenderer.DrawText(g, r.Sub, DkSubF, new Rectangle(nx, ty + DkRowF.Height + S(2), nw, DkSubF.Height), Theme.Muted,
                            DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: programs and a folder path, shortened in the middle; the row's menu copies the whole path
                    }
                    else
                        TextRenderer.DrawText(g, r.Name, r.Kind == 3 ? DkRowF : DkCellF, new Rectangle(nx, ry + (h - DkCellF.Height) / 2, nw, DkCellF.Height), r.Dim ? Theme.Muted : Theme.Text,
                            DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: a file's path inside its folder, shortened in the middle; the row's menu copies the whole path
                    int vy = ry + (h - DkCellF.Height) / 2;
                    TextRenderer.DrawText(g, DiskSize(r.Value), DkCellF, new Rectangle(xNum, vy, numW - S(16), DkCellF.Height), r.Dim ? Theme.Muted : Theme.Text, DkRight);
                    if (hourW > 0 && r.Hour > 0) TextRenderer.DrawText(g, DiskSize(r.Hour), DkCellF, new Rectangle(xHour, vy, hourW - S(16), DkCellF.Height), Theme.Muted, DkRight);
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
                        _diskRowHits.Add((dots, r.Path));
                    }
                    ry += h;
                }
            }
            // a line for test builds only: what the engine is doing right now
            if (IsTestBuild() && D.Settings.DiskTrackFiles)
                TextRenderer.DrawText(g, DiskWrites.Diag, DkSubF, new Rectangle(Pad, listTop + listH + S(8), avail, DkSubF.Height), Theme.Faint, DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a diagnostic line of test builds
        }
        return LayoutDiskStore(g, listTop + listH + (IsTestBuild() ? S(8) + DkSubF.Height : 0) + gap, avail, pad);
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
        TextRenderer.DrawText(g, Lang.T("dw_store_title"), DkTitleF, new Rectangle(x, headY + (headH - DkTitleF.Height) / 2, w - eb.Width - S(12), DkTitleF.Height), Theme.Text, DkLeft);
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
                TextRenderer.DrawText(g, name, DkRowF, new Rectangle(x, ry + S(7), nameW, DkRowF.Height), Theme.Text, DkLeft);
                TextRenderer.DrawText(g, sub, DkSubF, new Rectangle(x, ry + S(7) + DkRowF.Height + S(2), nameW, DkSubF.Height), Theme.Muted, DkLeft);
            }
            else TextRenderer.DrawText(g, name, DkRowF, new Rectangle(x, ry + (rowH - DkRowF.Height) / 2, nameW, DkRowF.Height), Theme.Text, DkLeft);
            int vy = ry + (rowH - DkCellF.Height) / 2;
            TextRenderer.DrawText(g, DiskSize(bytes), total ? DkRowF : DkCellF, new Rectangle(xNum, vy, numW - S(16), DkCellF.Height), Theme.Text, DkRight);
            if (bytes <= 0) continue;   // nothing there to delete
            TextRenderer.DrawText(g, total ? delAll : del, DkCellF, new Rectangle(xAct, vy, actW, DkCellF.Height), Theme.Red, DkRight);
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

    private static void DrawDiskSpark(Graphics g, Rectangle r, long[] minutes)
    {
        using (var basePen = new Pen(Theme.Border)) g.DrawLine(basePen, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        long max = Math.Max(1, minutes.Max());
        if (minutes.All(v => v == 0))
        {
            // an empty chart says why it is empty
            TextRenderer.DrawText(g, Lang.T("dw_spark_none"), DkSubF, new Rectangle(r.Left, r.Top + (r.Height - DkSubF.Height) / 2, r.Width, DkSubF.Height), Theme.Faint,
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
            : string.Format(Lang.T("dw_life_until"), since, DiskSize(d.LifePerDay), DateTime.Today.AddDays(daysLeft).Year));
    }

    /// <summary>The colour of a day's writes to one disk: ordinary, a lot, very much (DiskWrites.DayTypicalBytes / DayHighBytes).</summary>
    private static Color DayColor(double bytesPerDay) =>
        bytesPerDay > DiskWrites.DayHighBytes ? Theme.Red : bytesPerDay > DiskWrites.DayTypicalBytes ? Theme.Amber : Theme.Green;

    // The line above the bars: what they show, and the way through the weeks. The bars show seven
    // days; the arrows move the window by seven days at a time (both disks together, so the same
    // week is compared), "Today" brings it back in one click. Further back than the first day
    // counted there is nothing, so the left arrow stops there.
    private void DrawDiskWeekNav(Graphics g, int x, int y, int w)
    {
        int back = _diskWeekBack * 7;
        var last = DateTime.Today.AddDays(-back);
        var first = last.AddDays(-6);
        long now = Environment.TickCount64;
        if (now - _diskFirstDayAt > 10_000) { _diskFirstDay = DiskWrites.FirstDay(); _diskFirstDayAt = now; }
        bool canBack = _diskFirstDay > 0 && _diskFirstDay < first.Year * 10000 + first.Month * 100 + first.Day;
        bool canForward = back > 0;

        int box = DkSubF.Height + S(10);   // a click target taller than the text line
        int hitY = y - S(5);
        int right = x + w;
        var next = new Rectangle(right - box, hitY, box, box);
        var prev = new Rectangle(next.Left - box, hitY, box, box);
        DrawWeekArrow(g, prev, left: true, canBack);
        DrawWeekArrow(g, next, left: false, canForward);
        if (canBack) _diskNavHits.Add((prev, 1));
        if (canForward) _diskNavHits.Add((next, -1));
        int textRight = prev.Left - S(6);
        if (canForward)
        {
            string today = Lang.T("dw_today");
            int tw = TextRenderer.MeasureText(today, DkSubF, Size.Empty, DkLeft).Width;
            var back0 = new Rectangle(textRight - tw - S(12), hitY, tw + S(12), box);
            TextRenderer.DrawText(g, today, DkSubF, new Rectangle(back0.Left + S(6), y, tw + S(2), DkSubF.Height), Theme.Accent, DkLeft);
            _diskNavHits.Add((back0, 0));
            textRight = back0.Left - S(6);
        }
        // the current week keeps its plain caption; an earlier one says which days it is (with the year when it is not this one)
        string fmt = first.Year != DateTime.Today.Year || last.Year != DateTime.Today.Year ? "dd.MM.yyyy" : "dd.MM";
        string caption = back == 0 ? Lang.T("dw_days") : string.Format(Lang.T("dw_days_range"), first.ToString(fmt), last.ToString(fmt));
        TextRenderer.DrawText(g, caption, DkSubF, new Rectangle(x, y, Math.Max(S(40), textRight - x), DkSubF.Height), back == 0 ? Theme.Faint : Theme.Muted, DkLeft);
    }

    private static void DrawWeekArrow(Graphics g, Rectangle r, bool left, bool enabled)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = r.Height * 0.36f, cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, d = left ? -1 : 1;
        using var b = new SolidBrush(enabled ? Theme.Muted : Theme.Border);
        g.FillPolygon(b, new[] { new PointF(cx - d * s * 0.45f, cy - s), new PointF(cx - d * s * 0.45f, cy + s), new PointF(cx + d * s * 0.6f, cy) });
        g.SmoothingMode = old;
    }

    // Seven days as bars, the newest last: each bar in the colour of its level, its figure above it
    // and its date under it; two dashed lines mark where "a lot" and "very much" begin. `back` =
    // how many days before today the window ends (0 = it ends today, and today stands out).
    private void DrawDiskDays(Graphics g, Rectangle r, long[] days, int back)
    {
        int n = days.Length;
        int top = r.Top + DkSubF.Height + S(2), bottom = r.Bottom - DkSubF.Height - S(3);
        double scale = Math.Max(days.Max(), DiskWrites.DayHighBytes) * 1.08;
        int Y(double v) => bottom - (int)Math.Round(v / scale * (bottom - top));
        string Gb(long bytes) => (bytes / 1_000_000_000).ToString() + " GB";
        int gutter = TextRenderer.MeasureText(Gb(DiskWrites.DayHighBytes), DkSubF, Size.Empty, DkLeft).Width + S(8);
        using (var dash = new Pen(Theme.Border) { DashStyle = DashStyle.Dash })
            foreach (long mark in new[] { DiskWrites.DayTypicalBytes, DiskWrites.DayHighBytes })
            {
                g.DrawLine(dash, r.Left + gutter, Y(mark), r.Right, Y(mark));
                TextRenderer.DrawText(g, Gb(mark), DkSubF, new Rectangle(r.Left, Y(mark) - DkSubF.Height / 2, gutter - S(8), DkSubF.Height), Theme.Faint, DkRight);
            }
        using (var basePen = new Pen(Theme.Border)) g.DrawLine(basePen, r.Left + gutter, bottom, r.Right, bottom);
        int slot = (r.Width - gutter) / n, bw = Math.Max(S(6), slot * 55 / 100);
        var today = DateTime.Today.AddDays(-back);   // the window's last day
        for (int i = 0; i < n; i++)
        {
            int sx = r.Left + gutter + i * slot;
            long v = days[i];
            bool last = i == n - 1 && back == 0;
            if (v > 0)
            {
                int by = Math.Min(Y(v), bottom - 2);
                using var fill = new SolidBrush(DayColor(v));
                g.FillRectangle(fill, sx + (slot - bw) / 2, by, bw, bottom - by);
                string val = DiskSize(v);
                if (TextRenderer.MeasureText(val, DkSubF, Size.Empty, DkLeft).Width <= slot)
                    TextRenderer.DrawText(g, val, DkSubF, new Rectangle(sx, by - DkSubF.Height - S(1), slot, DkSubF.Height), last ? Theme.Text : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
            string date = today.AddDays(i - (n - 1)).ToString("dd.MM");
            if (TextRenderer.MeasureText(date, DkSubF, Size.Empty, DkLeft).Width <= slot)
                TextRenderer.DrawText(g, date, DkSubF, new Rectangle(sx, bottom + S(3), slot, DkSubF.Height), last ? Theme.Text : Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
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
                TextRenderer.DrawText(g, it.Text, DkSubF, new Rectangle(tx, cy, tw + S(2), DkSubF.Height), Theme.Muted, DkLeft);
            }
            cx += w + S(18);
        }
        return cy + DkSubF.Height - y;
    }

    private void RenderDisks(Graphics g, int avail) => LayoutDisks(g, avail);

    private const int DiskRows = 8;       // folders a disk shows one by one; the others are the "Other folders" row
    private const int DiskFiles = 8;      // files listed under an open folder
    private const int DiskMore = 20;      // folders listed under an open "Other folders" row

    // Kind: 0 = a disk's heading, 1 = a folder (two lines), 2 = one line under an open row, 3 = a sum under a disk's folders.
    // Path = what the "···" menu acts on ("" = no menu); Fold = the key a click opens and closes ("" = nothing to open).
    private sealed record DkRow(int Kind, string Name, string Sub, long Value, long Hour, bool Dim, string Path, string Fold, bool Open, double Bar);

    private static string SharePct(double share) => share < 0.01 ? "<1 %" : (share * 100).ToString("0") + " %";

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

    private sealed class DiskCard : GhostCardForm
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
        foreach (var n in _diskNavHits)
            if (n.Hit.Contains(p))
            {
                _diskWeekBack = n.Step == 0 ? 0 : Math.Max(0, _diskWeekBack + n.Step);
                _canvas.Rebuild();   // the same height: only the bars and their caption change
                return;
            }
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
        foreach (var (dots, path) in _diskRowHits)
        {
            if (!dots.Contains(p)) continue;
            if (path.StartsWith('#')) { ShowDiskDetails(path); return; }
            var menu = new ContextMenuStrip();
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
            ThemedMenu.Apply(menu);
            menu.Closed += (_, _) => BeginInvoke(() => menu.Dispose());
            menu.Show(_canvas, new Point(dots.Left, dots.Bottom));
            return;
        }
    }

    private bool DisksHot(Point p) => _diskRowHits.Any(h => h.Dots.Contains(p)) || _diskFoldHits.Any(h => h.Row.Contains(p)) || _diskStoreHits.Any(h => h.Hit.Contains(p)) || _diskNavHits.Any(h => h.Hit.Contains(p));

    /// <summary>The list grew or shrank since the page was laid out (a folder appeared, a range has fewer rows).</summary>
    private bool DisksHeightChanged() => _canvas.Height != Math.Max(SectionHeight(_canvas.Width, SubDisks), ClientSize.Height);
}
