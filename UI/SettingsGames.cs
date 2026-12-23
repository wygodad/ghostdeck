using System.Drawing.Drawing2D;

namespace GhostDeck;

// =====================================================================
//  Settings -> Gaming -> Games (roadmap #1, #120)
//  The games with a crosshair or a scene of their own. The list is short on purpose: only what
//  the user put there. "Add a game" opens GamePickForm (where a game can come from), "Change"
//  opens GameEditForm (what comes on). The view is one painted surface, not a set of controls:
//  a change of one game repaints it, nothing is rebuilt.
// =====================================================================
public sealed partial class SettingsPage
{
    private GamesPanel? _gamesPanel;

    private void AddGame()
    {
        GameRule? game;
        using (var pick = new GamePickForm(D.Settings, D.SaveSettings))
        {
            if (pick.ShowOver(FindForm()) != DialogResult.OK) return;
            game = pick.Picked;
        }
        if (game != null) ChangeGame(game);   // one that is on the list already opens as it is
    }

    private void ChangeGame(GameRule rule)
    {
        using var dlg = new GameEditForm(D, rule);
        bool ok = dlg.ShowOver(FindForm()) == DialogResult.OK;
        if (ok && !D.Settings.GameRules.Contains(rule)) D.Settings.GameRules.Add(rule);
        if (ok || dlg.OthersChanged) GamesEdited(dlg.OthersChanged);
    }

    private void RemoveGame(GameRule rule)
    {
        D.Settings.GameRules.Remove(rule);
        GamesEdited(false);
    }

    // others: a scene or a preset came with it, so the tray menu and the crosshair cards follow too
    private void GamesEdited(bool others)
    {
        D.Settings.TidyGameRules();
        D.SaveSettings();
        if (others) D.SettingsChanged(); else D.GamesChanged?.Invoke();
        SyncGames();
        SyncCrosshairCards();
    }

    /// <summary>The list can change from outside this view: the after-game report, a deleted scene or preset, an import.</summary>
    private void SyncGames()
    {
        if (_gamesPanel == null) return;
        int was = _gamesPanel.Height;
        _gamesPanel.Sync();
        if (_gamesPanel.Height != was && _gamesPanel.Visible) Layout2();
        RefreshGamingTiles();
    }

    /// <summary>The painted list: heading, "Add a game", one row per game.</summary>
    private sealed class GamesPanel : Control
    {
        private static readonly Font HeadF = Dpi.Font("Segoe UI", 9.5f, FontStyle.Bold);
        private static readonly Font NoteF = Dpi.Font("Segoe UI", 9.75f);
        private static readonly Font NameF = Dpi.Font("Segoe UI", 11f, FontStyle.Bold);
        private static readonly Font BtnF = Dpi.Font("Segoe UI", 9.75f, FontStyle.Bold);
        private static readonly Font GlyphF = Dpi.Font("Segoe MDL2 Assets", 10.5f);
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private readonly SettingsPage _page;
        private readonly CrosshairThumbs _thumbs = new();
        private readonly List<(Rectangle R, Action Run)> _zones = new();
        private readonly System.Windows.Forms.Timer _armTimer = new() { Interval = 3500 };
        private readonly Action _iconReady;
        private string? _armed;      // the game whose "Remove" was pressed once
        private int _hot = -1;

        public GamesPanel(SettingsPage page)
        {
            _page = page;
            _iconReady = () => { if (!IsDisposed) Invalidate(); };
            _armTimer.Tick += (_, _) => { _armTimer.Stop(); _armed = null; Invalidate(); };
            DoubleBuffered = true; ResizeRedraw = true;
            BackColor = Theme.Surface;
        }

        private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);
        private List<GameRule> Rules => _page.D.Settings.GameRules;

        public void Relayout(int width)
        {
            if (Width != width) Width = width;
            int h = Arrange(null);
            if (Height != h) Height = h;
        }

        public void Sync() { Relayout(Width); Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _armTimer.Dispose(); _thumbs.Dispose(); }
            base.Dispose(disposing);
        }

        // ---------------- layout and painting are one walk: without a Graphics it only measures ----------------

        private int BtnH => Math.Max(S(32), BtnF.Height + S(12));
        private static int W(string t, Font f, TextFormatFlags flags = Line) => TextRenderer.MeasureText(t, f, Size.Empty, flags).Width;
        private int BtnW(string t) => W(t, BtnF) + S(26);
        private static int H(string t, Font f, int width) => TextRenderer.MeasureText(t, f, new Size(Math.Max(1, width), int.MaxValue), Wrap).Height;

        private int Arrange(Graphics? g)
        {
            if (g != null) _zones.Clear();
            int pad = S(18), inner = Width - pad * 2, y = S(16);

            // ---- heading, note and the button ----
            string add = Lang.T("gr_add"), note = Lang.T("gr_desc");
            int plus = S(18), addW = BtnW(add) + plus, addH = BtnH + S(4);
            int iconS = S(26), hx = pad + iconS + S(10), headW = W(Lang.Upper(Lang.T("gr_title")), HeadF);
            int textW = inner - addW - S(16);
            bool beside = textW >= S(220) && hx - pad + headW <= textW;      // a very narrow page puts the button under the text
            if (!beside) textW = inner;
            int noteH = H(note, NoteF, textW), textH = iconS + S(8) + noteH;
            int headH = beside ? Math.Max(textH, addH) : textH + S(12) + addH;
            var addR = beside ? new Rectangle(pad + inner - addW, y + (headH - addH) / 2, addW, addH) : new Rectangle(pad, y + textH + S(12), addW, addH);
            if (g != null)
            {
                var ir = new Rectangle(pad, y, iconS, iconS);
                using (var ap = new Pen(Theme.Accent, 1.7f))
                using (var ip = Theme.RoundRect(new RectangleF(ir.X + 0.5f, ir.Y + 0.5f, ir.Width - 1, ir.Height - 1), 6))
                    g.DrawPath(ap, ip);
                Ui.CenterGlyph(g, GamesGlyph, GlyphF, Theme.Accent, ir);
                TextRenderer.DrawText(g, Lang.Upper(Lang.T("gr_title")), HeadF, new Rectangle(hx, y, headW + S(4), iconS), Theme.Accent, Line | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, note, NoteF, new Rectangle(pad, y + iconS + S(8), textW, noteH), Theme.Muted, Wrap);
                bool hot = Zone(addR, _page.AddGame);
                using (var p = Theme.RoundRect(new RectangleF(addR.X, addR.Y, addR.Width, addR.Height), S(6)))
                using (var b = new SolidBrush(hot ? ControlPaint.Light(Theme.AccentFill, 0.25f) : Theme.AccentFill))
                    g.FillPath(b, p);
                using (var pp = new Pen(Color.White, Math.Max(1.5f, S(2) * 0.9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float cx = addR.X + S(13) + S(5), cy = addR.Y + addR.Height / 2f, r = S(5);
                    g.DrawLine(pp, cx - r, cy, cx + r, cy); g.DrawLine(pp, cx, cy - r, cx, cy + r);
                }
                TextRenderer.DrawText(g, add, BtnF, new Rectangle(addR.X + S(13) + plus, addR.Y, addR.Width - S(13) - plus, addR.Height), Color.White, Line | TextFormatFlags.VerticalCenter);
            }
            y += headH + S(14);

            if (Rules.Count == 0)
            {
                string empty = Lang.T("gr_empty");
                int eh = H(empty, NoteF, inner);
                if (g != null)
                {
                    using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, pad, y, pad + inner, y);
                    TextRenderer.DrawText(g, empty, NoteF, new Rectangle(pad, y + S(16), inner, eh), Theme.Muted, Wrap);
                }
                return y + S(16) + eh + S(20);
            }

            // ---- one row per game ----
            using var own = g == null ? CreateGraphics() : null;   // the chip measures with GDI+
            var m = g ?? own!;
            float k = Dpi.Of(this) / 96f;
            string change = Lang.T("gr_change"), remove = Lang.T("scene_delete"), sure = Lang.T("scene_del_arm");
            int icon = S(40), chipH = Math.Max(S(31), BtnF.Height + S(11)), gap = S(8), chW = BtnW(change), rmW = BtnW(remove);
            foreach (var rule in Rules)
            {
                var c = GameChoice.Of(rule, _page.D.Settings);
                bool armed = _armed == rule.Id;
                int tx = pad + icon + S(14), actions = chW + rmW + gap;
                string exe = rule.Process + ".exe";
                int nameW = W(rule.Name, NameF), exeW = W(exe, NoteF), want = Math.Max(nameW, exeW);
                int chipW = GameChipPaint.Width(m, c, chipH, k);
                int room = inner - (tx - pad) - actions - S(12);
                // the chip on the line of the name when both fit; a long name wraps before the chip gets cut
                bool one = chipW + S(14) + Math.Min(want, S(190)) <= room;
                int nameRoom = one ? room - chipW - S(14) : inner - (tx - pad);
                int nh = H(rule.Name, NameF, nameRoom), eh = H(exe, NoteF, nameRoom), th = nh + S(1) + eh;
                int top = y + S(12), body = Math.Max(Math.Max(icon, th), one ? Math.Max(chipH, BtnH) : 0);
                // a chip too wide to stand beside the buttons gets a line of its own above them
                bool alone = !one && chipW > inner - (tx - pad) - actions - S(12);
                int row2 = one ? 0 : S(10) + Math.Max(chipH, BtnH) + (alone ? chipH + S(8) : 0);
                int full = S(12) + body + row2 + S(12);
                if (g != null)
                {
                    using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, pad, y, pad + inner, y);
                    GameArt.PaintIcon(g, new Rectangle(pad, top + (body - icon) / 2, icon, icon), rule.Name, rule.Path, _iconReady);
                    int ty = top + (body - th) / 2;
                    TextRenderer.DrawText(g, rule.Name, NameF, new Rectangle(tx, ty, nameRoom, nh), Theme.Text, Wrap);
                    TextRenderer.DrawText(g, exe, NoteF, new Rectangle(tx, ty + nh + S(1), nameRoom, eh), Theme.Muted, Wrap);
                    int mid = one ? top + body / 2 : top + full - S(24) - Math.Max(chipH, BtnH) / 2;   // full counts the 12 px above and below the row
                    int chipMid = alone ? top + body + S(10) + chipH / 2 : mid;
                    var rm = new Rectangle(pad + inner - rmW, mid - BtnH / 2, rmW, BtnH);
                    var ch = new Rectangle(rm.X - gap - chW, rm.Y, chW, BtnH);
                    int chipRight = alone ? pad + inner : ch.X - S(12), chipLeft = one ? tx + nameRoom + S(14) : tx;
                    if (armed)
                    {
                        var ar = new Rectangle(chipLeft, chipMid - H(sure, NoteF, chipRight - chipLeft) / 2, chipRight - chipLeft, H(sure, NoteF, chipRight - chipLeft));
                        TextRenderer.DrawText(g, sure, NoteF, ar, Theme.Amber, Wrap | TextFormatFlags.Right);
                    }
                    else
                    {
                        int w = Math.Min(chipW, chipRight - chipLeft);
                        GameChipPaint.Paint(g, new Rectangle(one ? chipRight - w : chipLeft, chipMid - chipH / 2, w, chipH), c, _thumbs, k, Theme.Dark);
                    }
                    Button(g, ch, change, Zone(ch, () => _page.ChangeGame(rule)), false);
                    Button(g, rm, remove, Zone(rm, () => Remove(rule)), armed);
                }
                y += full;
            }
            return y + S(6);
        }

        private bool Zone(Rectangle r, Action run)
        {
            bool hot = _hot == _zones.Count;
            _zones.Add((r, run));
            return hot;
        }

        private void Button(Graphics g, Rectangle r, string text, bool hot, bool danger)
        {
            Color edge = danger ? Theme.Red : hot ? Theme.Accent : Theme.BorderStrong;
            using (var p = Theme.RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), S(6)))
            {
                using var b = new SolidBrush(hot ? Theme.AccentSoft : Theme.Surface);
                g.FillPath(b, p);
                using var pen = new Pen(edge, danger ? 1.6f : 1f);
                g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, text, BtnF, r, danger ? Theme.Red : Theme.Text, Line | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private void Remove(GameRule rule)
        {
            _armTimer.Stop();
            if (_armed != rule.Id) { _armed = rule.Id; _armTimer.Start(); Invalidate(); return; }
            _armed = null;
            _page.RemoveGame(rule);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);
            using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10))
            {
                using var b = new SolidBrush(Theme.Card);
                g.FillPath(b, path);
                using var pen = new Pen(Theme.Border);
                g.DrawPath(pen, path);
            }
            Arrange(g);
        }

        private int HitTest(Point p) { for (int i = 0; i < _zones.Count; i++) if (_zones[i].R.Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != _hot) { _hot = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hot != -1) { _hot = -1; Invalidate(); } }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && HitTest(e.Location) is >= 0 and var i) _zones[i].Run();
        }
    }
}
