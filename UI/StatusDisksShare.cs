using System.Drawing.Drawing2D;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDeck;

/// <summary>
/// Status → Disks as something to send: one button, a picture (PNG) or a text of the disks' cards
/// and the programs, for a report or a forum. The picture is drawn by the page's own LayoutDisks;
/// the user's name is taken out of folder paths in both.
/// </summary>
public sealed partial class StatusPage
{
    private int _diskShotTop = -1;   // 0 or more: LayoutDisks draws the picture, its content starting there

    private void ShowDiskShareMenu()
    {
        var menu = new ContextMenuStrip();   // ThemedMenu.ShowNear disposes it
        var png = new ToolStripMenuItem(Lang.T("dw_share_png"));
        png.Click += (_, _) => SaveDisksPng();
        var text = new ToolStripMenuItem(Lang.T("dw_share_text"));
        text.Click += (_, _) => CopyDisksText();
        menu.Items.Add(png);
        menu.Items.Add(text);
        ThemedMenu.ShowNear(menu, _diskShare, _diskShare.ClientRectangle);
    }

    private void SaveDisksPng()
    {
        using var bmp = ComposeDisksPng();
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG (*.png)|*.png",
            FileName = $"ghostdeck-disks-{Clock.Now:yyyyMMdd-HHmm}.png",
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try { bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png); }
        catch (Exception ex)
        {
            using var failed = new DiskCard(Lang.T("err"), string.Format(Lang.T("bk_err"), ex.Message));
            failed.ShowOver(FindForm());
            return;
        }
        using var done = new DiskCard(Lang.T("dw_share_saved"), dlg.FileName + "\n\n" + Lang.T("dw_share_note"));
        done.ShowOver(FindForm());
    }

    private void CopyDisksText()
    {
        try { Clipboard.SetText(DisksText()); }
        catch (Exception ex)
        {
            // another program holds the clipboard: say so, or a paste would bring what was there before
            using var failed = new DiskCard(Lang.T("dw_share_failed"), ex.Message);
            failed.ShowOver(FindForm());
            return;
        }
        using var done = new DiskCard(Lang.T("dw_share_copied"), Lang.T("dw_share_note"));
        done.ShowOver(FindForm());
    }

    // The line that lets the picture and the text stand on their own: app version, laptop, firmware, time.
    private string DisksCaption()
    {
        string model = "";
        try { model = _dev?.Name ?? ""; } catch { }
        return string.Join("  ·  ", new[] { "GhostDeck " + D.AppVersion(), model, D.Firmware(), Clock.Now.ToString("g", Lang.Culture) }.Where(t => !string.IsNullOrWhiteSpace(t)));
    }

    private string DiskRangeName() => Lang.T(_diskRangeSel == 0 ? "dw_hour" : DiskRangeKeys[Math.Clamp(_diskRangeSel, 0, DiskRangeKeys.Length - 1)]);

    /// <summary>The picture <see cref="SaveDisksPng"/> saves; the caller disposes it.</summary>
    internal Bitmap ComposeDisksPng()
    {
        int width = Math.Max(_canvas.Width, S(720)), avail = width - Pad * 2;
        string caption = DisksCaption();
        int capH = DkH(caption, DkSubF, avail);
        // The page's click areas, bars and maps belong to what is on the screen, not to this drawing.
        var nav = _diskNavHits.ToList();
        var bars = _diskBarRects.ToList();
        var maps = _diskMaps.ToList();
        try
        {
            _diskShotTop = Pad / 2 + capH + Pad / 2;
            int height = LayoutDisks(null, avail) - S(14) + Pad / 2;   // the last card's gap is the picture's margin
            // Drawn on a memory surface of the screen's kind and copied from there, like the page itself.
            // Text (GDI) put straight on a Bitmap has its edges mixed with black, a dark rim in the light theme.
            using var context = new BufferedGraphicsContext { MaximumBuffer = new Size(width + 1, height + 1) };
            using var screen = Graphics.FromHwnd(IntPtr.Zero);
            using var surface = context.Allocate(screen, new Rectangle(0, 0, width, height));
            var g = surface.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);
            TextRenderer.DrawText(g, caption, DkSubF, new Rectangle(Pad, Pad / 2, avail, capH), Theme.Muted, DkWrap);
            LayoutDisks(g, avail);
            var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var target = Graphics.FromImage(bmp)) surface.Render(target);
            return bmp;
        }
        finally
        {
            _diskShotTop = -1;
            _diskNavHits.Clear(); _diskNavHits.AddRange(nav);
            _diskBarRects.Clear(); foreach (var (k, v) in bars) _diskBarRects[k] = v;
            _diskMaps.Clear(); foreach (var (k, v) in maps) _diskMaps[k] = v;
        }
    }

    // The programs of the range picked above the list, in the picture only: the same figures as the
    // list on the page, each program with the folders it writes to under its name.
    private int LayoutDiskShotPrograms(Graphics? g, int top, int avail, int pad, int gap)
    {
        var (programs, unknown, total) = DiskProgramsOf(_diskRangeSel);
        if (programs.Count == 0) return top;
        int x = Pad + pad, w = avail - pad * 2, y = top + pad;
        string title = Lang.T("dw_progs") + "  ·  " + DiskRangeName();
        var rows = programs.Select(p => (Name: ProgramName(p.Program), Where: DiskWhereText(p), p.Value, Dim: false)).ToList();
        if (unknown > 0) rows.Add((Lang.T("dw_prog_rest"), "", unknown, true));
        int titleH = DkH(title, DkTitleF, w), rowH = DkRowF.Height + S(2) + DkSubF.Height + S(12);
        int cardH = pad + titleH + S(8) + rows.Count * rowH + pad;
        if (g == null) return top + cardH + gap;
        Ui.FillCard(g, new RectangleF(Pad, top, avail, cardH));
        TextRenderer.DrawText(g, title, DkTitleF, new Rectangle(x, y, w, titleH), Theme.Text, DkWrap);
        y += titleH + S(8);
        int barW = Math.Max(S(90), w * 18 / 100), numW = TextRenderer.MeasureText("999,99 TB", DkRowF, Size.Empty, DkLeft).Width + S(16);
        int xBar = x + w - barW, xNum = xBar - S(16) - numW, nameW = xNum - x - S(12), barH = Math.Max(4, S(6));
        double whole = Math.Max(1, total);
        using var rule = new Pen(Theme.Border);
        foreach (var r in rows)
        {
            g.DrawLine(rule, x - S(6), y, x + w + S(6), y);
            int ty = y + (r.Where.Length > 0 ? S(6) : (rowH - DkRowF.Height) / 2);
            TextRenderer.DrawText(g, r.Name, DkRowF, new Rectangle(x, ty, nameW, DkLine(DkRowF)), r.Dim ? Theme.Muted : Theme.Text, DkLeft | TextFormatFlags.EndEllipsis);   // dpi-ok: a program's name, the row's width is all it gets
            if (r.Where.Length > 0)
                TextRenderer.DrawText(g, r.Where, DkSubF, new Rectangle(x, ty + DkRowF.Height + S(2), nameW, DkLine(DkSubF)), Theme.Muted, DkLeft | TextFormatFlags.PathEllipsis);   // dpi-ok: folder paths, shortened in the middle; the text version has them whole
            TextRenderer.DrawText(g, DiskSize(r.Value), DkRowF, new Rectangle(xNum, y + (rowH - DkRowF.Height) / 2, numW, DkLine(DkRowF)), r.Dim ? Theme.Muted : Theme.Text, DkRight);
            using var bar = new SolidBrush(r.Dim ? Theme.Faint : Theme.Accent);
            g.FillRectangle(bar, xBar, y + (rowH - barH) / 2, Math.Max(2, (int)(Math.Min(1.0, r.Value / whole) * barW)), barH);
            y += rowH;
        }
        return top + cardH + gap;
    }

    /// <summary>The same figures as plain lines, for a place that takes no picture. "- " makes a list on GitHub and reads as one anywhere else.</summary>
    internal string DisksText()
    {
        var sb = new StringBuilder(DisksCaption()).AppendLine();
        foreach (var d in DiskWrites.Disks().OrderBy(d => d.Letters.Length == 0 ? "~" : d.Letters).ThenBy(d => d.Number))
        {
            sb.AppendLine().Append(string.Format(Lang.T("dw_disk"), d.Letters.Length > 0 ? d.Letters.Replace(":", "") : d.Number.ToString())).Append(": ").Append(d.Model);
            if (d.SizeGb > 0) sb.Append(", ").Append(DiskSize(d.SizeGb * 1e9));
            sb.AppendLine();
            void Line(string name, string value) => sb.Append("- ").Append(name).Append(": ").AppendLine(value);
            Line(Lang.T("dw_now"), DiskRateText(d.NowBytesPerSec));
            int t = Perf.DiskTemp(d.Number);
            if (t > 0) Line(Lang.T("dw_temp"), t + " °C");
            Line(Lang.T("dw_hour"), DiskSize(d.Hour));
            Line(Lang.T("dw_today"), DiskSize(d.Today));
            var days = DiskWrites.Daily(d.Number, 7, 0);
            Line(Lang.T("dw_days"), string.Join("; ", days.Select((v, i) => DiskMapDay(i) + ": " + DiskSize(v))));
            if (d.LifetimeTb >= 0) Line(Lang.T("dw_life"), d.LifetimeTb.ToString("0.0") + " TB");
            if (d.WearPct >= 0) sb.Append("- ").AppendLine(string.Format(Lang.T("dw_wear"), d.WearPct));
        }
        if (!D.Settings.DiskTrackFiles) return sb.ToString();
        var (programs, unknown, _) = DiskProgramsOf(_diskRangeSel);
        if (programs.Count == 0) return sb.ToString();
        sb.AppendLine().Append(Lang.T("dw_progs")).Append(" (").Append(DiskRangeName()).AppendLine("):");
        foreach (var p in programs)
        {
            string where = DiskWhereText(p);
            sb.Append("- ").Append(ProgramName(p.Program)).Append(": ").Append(DiskSize(p.Value));
            if (where.Length > 0) sb.Append("  ·  ").Append(where);
            sb.AppendLine();
        }
        if (unknown > 0) sb.Append("- ").Append(Lang.T("dw_prog_rest")).Append(": ").AppendLine(DiskSize(unknown));
        return sb.ToString();
    }

    internal static string ProgramName(string program) => program == "System" ? "Windows" : program;

    private static string DiskWhereText(DiskWrites.ProgramStat p) =>
        string.Join("  ·  ", p.Where.Select(w => w.Folder == "#reg" ? Lang.T("dw_reg_group") : HideUser(w.Folder)));

    /// <summary>
    /// A path without the person's name in it: the folder under Users becomes "…", and so does the
    /// account's name wherever else it stands as a word ("OneDrive - Company Name").
    /// </summary>
    internal static string HideUser(string path)
    {
        path = Regex.Replace(path, @"(?<=\\Users\\)[^\\]+", "…", RegexOptions.IgnoreCase);
        foreach (string name in new[] { Environment.UserName, Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) })
            if (name.Length >= 2)
                path = Regex.Replace(path, @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])", "…", RegexOptions.IgnoreCase);
        return path;
    }
}
