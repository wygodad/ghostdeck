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
    private readonly SegControl _diskRange = new(new[] { Lang.T("dw_r_hour"), Lang.T("dw_today"), Lang.T("dw_week") }, 1) { Size = new Size(300, 30), Visible = false };   // dpi-ok: SegControl's MinimumSize grows it to its labels
    private int _diskRangeSel = 1;
    private readonly List<(Rectangle Dots, string Path)> _diskRowHits = new();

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
        _diskRange.SelectedChanged += i => { _diskRangeSel = i; _canvas.Rebuild(); };
        _canvas.Controls.Add(_diskRange);
    }

    private void DisksLabels() => _diskRange.SetItems(new[] { Lang.T("dw_r_hour"), Lang.T("dw_today"), Lang.T("dw_week") }, _diskRangeSel);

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

        // ---- one card per disk ----
        int cols = disks.Count > 1 && avail >= S(720) ? 2 : 1;
        int cardW = (avail - gap * (cols - 1)) / cols;
        int sparkH = S(44);
        int kvH = DkSubF.Height + S(2) + DkValF.Height;
        int cardH = pad + DkTitleF.Height + S(2) + DkSubF.Height + S(8) + DkBigF.Height + S(6) + sparkH + S(10) + kvH + S(12) + DkSubF.Height + pad;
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
                TextRenderer.DrawText(g, kv[k].Item2, DkValF, new Rectangle(cx + k * colW, cy + DkSubF.Height + S(2), colW - S(6), DkValF.Height), Theme.Text, DkLeft);
            }
            cy += kvH + S(12);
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
        }
        int rows = (disks.Count + cols - 1) / cols;
        y += rows * (cardH + gap);
        if (disks.Count == 0) y += S(10);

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

        // rows: the files written to most, then what the file system itself adds, then the rest
        var rowsData = new List<(string Name, string Sub, long Value, long Hour, bool Dim, string Path)>();
        if (D.Settings.DiskTrackFiles)
        {
            var top = DiskWrites.Top(_diskRangeSel, 400);
            Func<DiskWrites.FileStat, long> by = _diskRangeSel == 0 ? f => f.Hour : _diskRangeSel == 1 ? f => f.Today : f => f.Week;
            long shown = 0;
            foreach (var f in top.Where(f => !f.System).Take(DiskRows))
            {
                int slash = f.Path.LastIndexOf('\\');
                string name = slash >= 0 ? f.Path[(slash + 1)..] : f.Path, folder = slash > 0 ? f.Path[..slash] : "";
                string hive = DiskWrites.HiveOfFile(f.Path);
                string sub;
                if (hive.Length > 0)
                {
                    // a registry file is written by Windows for whoever changes the registry: name those programs instead
                    var who = DiskWrites.RegistryWriters(hive, 3);
                    sub = who.Count == 0 ? Lang.T("dw_reg_sub0") : string.Format(Lang.T("dw_reg_sub"), string.Join(", ", who.Select(w => w.Program + " " + SharePct(w.Share))));
                }
                else
                {
                    string prog = f.Program.Length == 0 ? Lang.T("dw_noprog") : f.Program == "System" ? "Windows" : f.Program;
                    sub = prog + (folder.Length > 0 ? "  ·  " + folder : "");
                }
                rowsData.Add((name, sub, by(f), f.Hour, false, f.Path));
                shown += by(f);
            }
            // under the list, three sums that together with it make the disks' own total:
            // the file system's files, the named files that did not fit the list, and what no file accounts for
            var t = DiskWrites.Totals(_diskRangeSel);
            long sysHour = _diskRangeSel == 0 ? 0 : DiskWrites.Totals(0).System;
            long total = disks.Sum(d => _diskRangeSel == 0 ? d.Hour : _diskRangeSel == 1 ? d.Today : d.Week);
            long small = Math.Max(0, t.Files - shown) + t.Small;
            long rest = Math.Max(0, total - t.Files - t.System - t.Small);
            if (t.System > 0) rowsData.Add((Lang.T("dw_sysrow"), "", t.System, sysHour, true, "#sys"));
            if (small > 0) rowsData.Add((Lang.T("dw_small"), "", small, 0, true, "#small"));
            if (rest > 0 && (shown > 0 || t.System > 0)) rowsData.Add((Lang.T("dw_rest"), "", rest, 0, true, ""));
        }

        string vHead = Lang.T(_diskRangeSel == 0 ? "dw_hour" : _diskRangeSel == 1 ? "dw_today" : "dw_week");
        int numW = Math.Max(TextRenderer.MeasureText("999,99 TB", DkCellF, Size.Empty, DkLeft).Width, TextRenderer.MeasureText(vHead, DkSubF, Size.Empty, DkLeft).Width) + S(16);
        int hourW = _diskRangeSel == 0 ? 0 : Math.Max(TextRenderer.MeasureText("999,99 TB", DkCellF, Size.Empty, DkLeft).Width, TextRenderer.MeasureText(Lang.T("dw_hour"), DkSubF, Size.Empty, DkLeft).Width) + S(16);
        int dotsW = S(34);
        int barW = Math.Max(S(90), lw * 18 / 100);
        int nameW = Math.Max(S(160), lw - numW - hourW - barW - dotsW - S(24));
        int rowH = DkRowF.Height + S(2) + DkSubF.Height + S(14);
        int tableTop = ly + S(6);
        int headRowH = DkSubF.Height + S(10);
        if (g != null) _diskRowHits.Clear();
        if (rowsData.Count > 0) ly = tableTop + headRowH + rowsData.Count * rowH;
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
                long max = Math.Max(1, rowsData.Where(r => !r.Dim).Select(r => r.Value).DefaultIfEmpty(1).Max());
                for (int i = 0; i < rowsData.Count; i++)
                {
                    var r = rowsData[i];
                    int ry = tableTop + headRowH + i * rowH;
                    if (i % 2 == 1) { using var zebra = new SolidBrush(Theme.RowAlt); g.FillRectangle(zebra, lx - S(6), ry, lw + S(12), rowH); }
                    g.DrawLine(rule, lx - S(6), ry, lx + lw + S(6), ry);
                    int ty = ry + S(7);
                    bool oneLine = r.Sub.Length == 0;
                    TextRenderer.DrawText(g, r.Name, DkRowF, new Rectangle(lx, oneLine ? ry + (rowH - DkRowF.Height) / 2 : ty, nameW, DkRowF.Height), r.Dim ? Theme.Muted : Theme.Text,
                        DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a file name; the row's menu copies the whole path
                    if (!oneLine) TextRenderer.DrawText(g, r.Sub, DkSubF, new Rectangle(lx, ty + DkRowF.Height + S(2), nameW, DkSubF.Height), Theme.Muted,
                        DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: a folder path, shortened in the middle; the row's menu copies the whole path
                    int vy = ry + (rowH - DkCellF.Height) / 2;
                    TextRenderer.DrawText(g, DiskSize(r.Value), DkCellF, new Rectangle(xNum, vy, numW - S(16), DkCellF.Height), r.Dim ? Theme.Muted : Theme.Text, DkRight);
                    if (hourW > 0 && r.Hour > 0) TextRenderer.DrawText(g, DiskSize(r.Hour), DkCellF, new Rectangle(xHour, vy, hourW - S(16), DkCellF.Height), Theme.Muted, DkRight);
                    int bh = Math.Max(4, S(6));
                    using (var bar = new SolidBrush(r.Dim ? Theme.Faint : Theme.Accent))
                        g.FillRectangle(bar, xBar, ry + (rowH - bh) / 2, Math.Max(2, (int)(Math.Min(1.0, r.Value / (double)max) * (barW - S(8)))), bh);
                    if (r.Path.Length > 0)
                    {
                        var dots = new Rectangle(xDots, ry, dotsW, rowH);
                        TextRenderer.DrawText(g, "···", DkRowF, dots, Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        _diskRowHits.Add((dots, r.Path));
                    }
                }
            }
            // a line for test builds only: what the engine is doing right now
            if (IsTestBuild() && D.Settings.DiskTrackFiles)
                TextRenderer.DrawText(g, DiskWrites.Diag, DkSubF, new Rectangle(Pad, listTop + listH + S(8), avail, DkSubF.Height), Theme.Faint, DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a diagnostic line of test builds
        }
        return listTop + listH + (IsTestBuild() ? S(8) + DkSubF.Height : 0);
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
        if (minutes.All(v => v == 0)) return;
        var pts = new PointF[minutes.Length];
        for (int i = 0; i < minutes.Length; i++)
            pts[i] = new PointF(r.Left + i * (r.Width - 1f) / (minutes.Length - 1), r.Bottom - 2 - (float)(minutes[i] / (double)max) * (r.Height - 4));
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Theme.Accent, 2f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
        g.SmoothingMode = old;
    }

    private void RenderDisks(Graphics g, int avail) => LayoutDisks(g, avail);

    private const int DiskRows = 12;      // files shown one by one; the others are the "Smaller files" row

    private static string SharePct(double share) => share < 0.01 ? "<1 %" : (share * 100).ToString("0") + " %";

    // the last four parts of a path: enough to tell whose file it is
    private static string TailOfPath(string path)
    {
        int at = path.Length;
        for (int i = 0; i < 4 && at > 0; i++) at = path.LastIndexOf('\\', at - 1);
        return at <= 0 ? path : path[(at + 1)..];
    }

    private sealed class DiskCard : GhostCardForm
    {
        public DiskCard(string heading, string body) : base("//DISKS", heading, body, Lang.T("set_close"), "", () => { }) { }
        protected override int CardWidth => 640;
    }

    /// <summary>
    /// The card behind a row's "···": "#sys" = the file system's own files, "#small" = the named
    /// files below the list, a registry file's path = the programs that write to that part of the registry.
    /// </summary>
    internal static GhostCardForm DiskDetails(string what, int range)
    {
        var top = DiskWrites.Top(range, 400);
        Func<DiskWrites.FileStat, long> by = range == 0 ? f => f.Hour : range == 1 ? f => f.Today : f => f.Week;
        var sb = new System.Text.StringBuilder();
        if (what == "#sys")
        {
            foreach (var f in top.Where(f => f.System).Take(10)) sb.Append(DiskSize(by(f))).Append("   ").Append(f.Path).Append('\n');
            sb.Append('\n').Append(Lang.T("dw_sys_note"));
            return new DiskCard(Lang.T("dw_sysrow"), sb.ToString());
        }
        if (what == "#small")
        {
            const int listed = 12;
            var t = DiskWrites.Totals(range);
            var files = top.Where(f => !f.System).ToList();
            foreach (var f in files.Skip(DiskRows).Take(listed))
                sb.Append(DiskSize(by(f))).Append("   ").Append(TailOfPath(f.Path)).Append(f.Program.Length > 0 ? "  ·  " + (f.Program == "System" ? "Windows" : f.Program) : "").Append('\n');
            long moreBytes = Math.Max(0, t.Files + t.Small - files.Take(DiskRows + listed).Sum(by));
            if (moreBytes > 0) sb.Append('\n').Append(string.Format(Lang.T("dw_small_more"), DiskSize(moreBytes)));
            return new DiskCard(Lang.T("dw_small"), sb.ToString().TrimEnd());
        }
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
        var card = DiskDetails(what, _diskRangeSel);
        card.Show();
        card.Activate();
    }

    /// <summary>The "···" of a row: where the file is and its whole path; for the sums under the list, what they are made of.</summary>
    private void DisksClick(Point p)
    {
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

    private bool DisksHot(Point p) => _diskRowHits.Any(h => h.Dots.Contains(p));
}
