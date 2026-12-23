using System.Drawing.Drawing2D;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDeck;

/// <summary>
/// Status → Disks as something to send, a picture (PNG) or a text for a report or a forum: the
/// whole view with the programs (the button under the cards), or one disk's card (the camera in its
/// corner). The picture is drawn by the page's own LayoutDisks; the user's name is taken out of
/// folder paths in both.
/// </summary>
public sealed partial class StatusPage
{
    private int _diskShotTop = -1;    // 0 or more: LayoutDisks draws the picture, its content starting there
    private int _diskShotOnly = -1;   // the disk whose card alone is in the picture; -1 = the whole view

    private void ShowDiskShareMenu() => ThemedMenu.ShowNear(DiskShareMenu(-1), _diskShare, _diskShare.ClientRectangle);

    // the menu of one card names its disk first: the button is a picture without a word
    private void ShowDiskCardMenu(int disk, Rectangle at)
    {
        if (DisksInOrder(disk).FirstOrDefault() is not { } d) return;
        var menu = DiskShareMenu(disk);
        var caption = new ToolStripLabel(DiskTitle(d)) { Font = Dpi.Font("Segoe UI", 9) };
        ThemedMenu.Tone(caption, MenuTone.Muted);
        menu.Items.Insert(0, caption);
        ThemedMenu.ShowNear(menu, _canvas, at);
    }

    // ThemedMenu.ShowNear disposes it
    private ContextMenuStrip DiskShareMenu(int only)
    {
        var menu = new ContextMenuStrip();
        var png = new ToolStripMenuItem(Lang.T("dw_share_png"));
        png.Click += (_, _) => SaveDisksPng(only);
        var text = new ToolStripMenuItem(Lang.T("dw_share_text"));
        text.Click += (_, _) => CopyDisksText(only);
        menu.Items.Add(png);
        menu.Items.Add(text);
        return menu;
    }

    private void SaveDisksPng(int only)
    {
        var one = only < 0 ? null : DisksInOrder(only).FirstOrDefault();
        if (only >= 0 && one == null) return;   // unplugged while the menu was open: its card is gone too
        string name = one == null ? "disks" : "disk-" + (one.Letters.Length > 0 ? string.Concat(one.Letters.Where(char.IsLetter)).ToLowerInvariant() : one.Number.ToString());
        using var bmp = ComposeDisksPng(only);
        SaveDiskPicture(bmp, $"ghostdeck-{name}-{Clock.Now:yyyyMMdd-HHmm}.png", FindForm(), only < 0 ? Lang.T("dw_share_note") : "");
    }

    /// <summary>Asks where to save a picture, saves it and says so, or says why it could not be saved.</summary>
    /// <param name="note">Added under the file's path when it was saved; "" = the path alone.</param>
    internal static void SaveDiskPicture(Bitmap bmp, string fileName, Form? owner, string note)
    {
        using var dlg = new SaveFileDialog { Filter = "PNG (*.png)|*.png", FileName = fileName };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;
        try { bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png); }
        catch (Exception ex)
        {
            using var failed = new DiskCard(Lang.T("err"), string.Format(Lang.T("bk_err"), ex.Message));
            failed.ShowOver(owner);
            return;
        }
        using var done = new DiskCard(Lang.T("dw_share_saved"), dlg.FileName + (note.Length > 0 ? "\n\n" + note : ""));
        done.ShowOver(owner);
    }

    private void CopyDisksText(int only)
    {
        var one = only < 0 ? null : DisksInOrder(only).FirstOrDefault();
        if (only >= 0 && one == null) return;
        try { Clipboard.SetText(DisksText(only)); }
        catch (Exception ex)
        {
            // another program holds the clipboard: say so, or a paste would bring what was there before
            using var failed = new DiskCard(Lang.T("dw_share_failed"), ex.Message);
            failed.ShowOver(FindForm());
            return;
        }
        using var done = new DiskCard(Lang.T("dw_share_copied"), one == null ? Lang.T("dw_share_note") : DiskTitle(one) + ": " + one.Model);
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

    /// <summary>The picture <see cref="SaveDisksPng"/> saves: the whole view, or one disk's card as wide as it is on the page. The caller disposes it.</summary>
    internal Bitmap ComposeDisksPng(int only)
    {
        int width = only >= 0 && _diskBarRects.TryGetValue(only, out var own) ? Math.Max(own.Width + S(16) * 2, S(420)) + Pad * 2 : Math.Max(_canvas.Width, S(720));
        int avail = width - Pad * 2;
        string caption = DisksCaption();
        int capH = DkH(caption, DkSubF, avail);
        // The page's buttons, bars and maps belong to what is on the screen, not to this drawing.
        var btns = _diskBtns.ToList();
        var bars = _diskBarRects.ToList();
        var maps = _diskMaps.ToList();
        try
        {
            _diskShotOnly = only;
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
            _diskShotTop = _diskShotOnly = -1;
            _diskBtns.Clear(); _diskBtns.AddRange(btns);
            _diskBarRects.Clear(); foreach (var (k, v) in bars) _diskBarRects[k] = v;
            _diskMaps.Clear(); foreach (var (k, v) in maps) _diskMaps[k] = v;
        }
    }

    // The programs of the range picked above the list, in the picture only: the same figures as the
    // list on the page, each program with the folders it writes to under its name.
    private int LayoutDiskShotPrograms(Graphics? g, int top, int avail, int pad, int gap)
    {
        var (programs, unknown, total) = DiskProgramsOf(_diskRangeSel);
        if (programs.Count == 0 && unknown <= 0) return top;   // as on the page: no program known yet is one row, not nothing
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
    internal string DisksText(int only)
    {
        var sb = new StringBuilder(DisksCaption()).AppendLine();
        foreach (var d in DisksInOrder(only))
        {
            sb.AppendLine().Append(DiskTitle(d)).Append(": ").Append(d.Model);
            if (d.SizeGb > 0) sb.Append(", ").Append(DiskSize(d.SizeGb * 1e9));
            sb.AppendLine();
            void Line(string name, string value) => sb.Append("- ").Append(name).Append(": ").AppendLine(value);
            Line(Lang.T("dw_now"), DiskRateText(d.NowBytesPerSec));
            int t = Perf.DiskTemp(d.Number);
            if (t > 0) Line(Lang.T("dw_temp"), t + " °C");
            Line(Lang.T("dw_hour"), DiskSize(d.Hour));
            Line(Lang.T("dw_today"), DiskSize(d.Today));
            int back = WeekBackOf(d.Number) * 7;   // the week the card shows, like the picture
            Line(DiskDaysCaption(back), string.Join("; ", DiskWrites.Daily(d.Number, 7, back).Select((v, i) => DiskMapDay(i - back) + ": " + DiskSize(v))));
            if (DiskWeekChange(d.Number, back) is { } pct) sb.Append("- ").Append(DiskChangeText(pct)).Append(' ').AppendLine(Lang.T("dw_vs_prev"));
            if (DiskWrites.BiggestDay(d.Number) is { Bytes: > 0 } big) sb.Append("- ").Append(Lang.T("dw_record")).Append(' ').Append(DiskSize(big.Bytes)).Append(", ").AppendLine(DiskDate(big.Day));   // the name has its colon
            if (d.LifetimeTb >= 0) Line(Lang.T("dw_life"), d.LifetimeTb.ToString("0.0") + " TB");
            if (d.WearPct >= 0) sb.Append("- ").AppendLine(string.Format(Lang.T("dw_wear"), d.WearPct));
            if (DiskLifeText(d) is { Length: > 0 } life) sb.Append("- ").AppendLine(life);
        }
        if (only >= 0 || !D.Settings.DiskTrackFiles) return sb.ToString();
        var (programs, unknown, _) = DiskProgramsOf(_diskRangeSel);
        if (programs.Count == 0 && unknown <= 0) return sb.ToString();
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
    /// account's name wherever else it stands as a word ("OneDrive - Company Name"), also in the
    /// short form Windows gives it ("DAWIDW~1").
    /// </summary>
    internal static string HideUser(string path) =>
        HideNames(path, Environment.UserName, Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    internal static string HideNames(string path, params string[] names)
    {
        const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        path = Regex.Replace(path, @"(?<=\\Users\\)[^\\]+", "…", Any);
        foreach (string name in names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // The short name Windows makes of a long one: its first six characters without spaces and
            // dots, "~" and a number, then up to three characters after the name's last dot
            // ("DAWIDW~1", "KOWALS~2", "JAN~1.KOW"). Before the whole name, which could be a part of it.
            int dot = name.LastIndexOf('.');
            string stem = new((dot > 0 ? name[..dot] : name).Where(c => c is not (' ' or '.')).Take(6).ToArray());
            if (stem.Length > 0) path = Regex.Replace(path, @"(?<![\p{L}\p{N}])" + Regex.Escape(stem) + @"~\d+(\.[^\\. ]{1,3}(?=\\|$))?", "…", Any);
            // A name of one letter would be hidden inside half of all names (and "C" is a drive), so it
            // counts only as a whole folder name or as the end of one ("OneDrive - A").
            path = name.Length == 1
                ? Regex.Replace(path, @"(?<=\\([^\\]* - )?)" + Regex.Escape(name) + @"(?=\\|$)", "…", Any)
                : Regex.Replace(path, @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])", "…", Any);
        }
        return path;
    }
}
