using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GhostDeck;

/// <summary>
/// Borderless game-session summary popup (replaces the plain tray balloon). Design picked by the
/// user from the W-series mockups: W4 speech-bubble base (thin border + tail pointing at the tray)
/// crossed with W2's vertical cyan→violet rail on a flat left edge — square left corners, softly
/// rounded right ones, GhostDeck wordmark and a "//SESSION-END" scan tag. Rendered per-pixel with
/// UpdateLayeredWindow (same technique as OverlayForm), so the irregular shape has true alpha and
/// no window chrome. Never steals focus. Actions: save the card as PNG, export the session data
/// (JSON/CSV), close; clicking the body opens Status → Gaming. Auto-hides after ~20 s (paused
/// while hovered, thin countdown bar along the bottom).
/// </summary>
public sealed class SessionReportForm : Form
{
    private readonly GameSession _s;
    private readonly Action _openGaming;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 200 };
    private readonly int _autoCloseMs;              // from Settings; 0 = stays until closed
    private int _remainingMs;
    private bool _hover;
    private bool _pinned;                           // any interaction pins the popup: only ✕ closes it
    private int _hotBtn = -1;                       // 0 = open Gaming, 1 = png, 2 = export, 3 = close
    private readonly Rectangle[] _btn = new Rectangle[5];
    private Rectangle _cardRect;                    // opaque card area (grab anywhere to drag)
    private bool _drag;
    private bool _dragMoved;
    private Point _dragOff;

    private static readonly Color Bg = Color.FromArgb(247, 0x10, 0x15, 0x1F);
    private static readonly Color White = Color.FromArgb(0xF3, 0xF7, 0xFF);
    private static readonly Color Muted = Color.FromArgb(0x98, 0xA0, 0xAE);
    private static readonly Color Cyan = Color.FromArgb(0x3D, 0xE3, 0xFF);
    private static readonly Color Violet = Color.FromArgb(0x8D, 0x63, 0xFF);
    private static readonly Color Amber = Color.FromArgb(0xFF, 0xC1, 0x5D);
    private static readonly Color Red = Color.FromArgb(0xFF, 0x2F, 0x7D);
    private static readonly Color Blue = Color.FromArgb(0x3C, 0x7D, 0xFF);

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc, ref POINT dst, ref SIZE size, IntPtr srcDc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);

    /// <param name="settings">With it the card offers a crosshair for this game (roadmap #120); null = without that button.</param>
    /// <param name="changed">A crosshair was picked: the caller saves the settings and passes the list on.</param>
    public SessionReportForm(GameSession s, Action openGaming, int autoCloseSeconds, AppSettings? settings = null, Action? changed = null)
    {
        _s = s;
        _settings = settings;
        _changed = changed;
        ReadChoice();
        if (_settings != null) ReadName();
        _openGaming = openGaming;
        _autoCloseMs = Math.Max(0, autoCloseSeconds) * 1000;
        _remainingMs = _autoCloseMs;
        _pinned = _autoCloseMs == 0;                // "until closed" mode
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        _timer.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            int gone = (int)Math.Min(1000, now - _tickAt);   // the real time: a timer is late as often as not
            _tickAt = now;
            if (!_pinned)
            {
                if (!_hover) _remainingMs -= gone;
                if (_remainingMs <= 0) { Close(); return; }
            }
            bool said = _saved != null && now >= _savedUntil;
            if (said) _saved = null;
            bool moves = Moving;
            int want = moves ? 60 : 200;
            if (_timer.Interval != want) _timer.Interval = want;
            // a card that stands still with nothing counting down has nothing new to show
            if (!_pinned || moves || said || _moved) Render();
            _moved = moves;
        };
    }

    // Any deliberate interaction pins the popup - from then on only the ✕ closes it.
    private void Pin() { if (!_pinned) { _pinned = true; Render(); } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
        Place();
        _shownAt = _tickAt = Environment.TickCount64;
        _timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { _timer.Stop(); base.OnFormClosed(e); }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    // bottom-right of the working area, tail pointing down-right toward the tray
    private void Place()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 8);
    }

    // ---------------- mouse ----------------
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Render(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; if (_hotBtn != -1) { _hotBtn = -1; } Render(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_mini && _panel.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Left && _grid.Scroll.OnBar(e.Location)) { _grid.Scroll.Grab(e.Location); Render(); }
            return;   // the list of crosshairs is not a handle to move the card by
        }
        if (e.Button == MouseButtons.Left && _hotBtn == -1 && _cardRect.Contains(e.Location))
        {
            _drag = true;
            _dragMoved = false;
            _dragOff = e.Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag)
        {
            int dx = e.X - _dragOff.X, dy = e.Y - _dragOff.Y;
            if (_dragMoved || Math.Abs(dx) > 4 || Math.Abs(dy) > 4)
            {
                _dragMoved = true;
                Pin();   // a moved popup stays until closed
                Location = new Point(Location.X + dx, Location.Y + dy);
            }
            return;
        }
        if (_grid.Scroll.Dragging) { if (_grid.Scroll.Drag(e.Location)) Render(); return; }
        int hot = -1, tile = _mini ? _grid.HitTest(e.Location) : -1;
        if (_mini && _panel.Contains(e.Location))
        {
            Cursor = tile >= 0 ? Cursors.Hand : Cursors.Default;
            if (tile != _hotTile || _hotBtn != -1) { _hotTile = tile; _hotBtn = -1; Render(); }
            return;
        }
        for (int i = 0; i < _btn.Length; i++) if (_btn[i].Contains(e.Location)) hot = i;
        if (_hotTile != -1) { _hotTile = -1; Render(); }
        Cursor = hot >= 0 ? Cursors.Hand : _cardRect.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
        if (hot != _hotBtn) { _hotBtn = hot; Render(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        bool wasDrag = _drag && _dragMoved;
        _drag = false;
        if (wasDrag) return;   // a move is not a click
        if (_grid.Scroll.Dragging) { _grid.Scroll.Release(); Render(); return; }
        if (_mini && _panel.Contains(e.Location)) { if (_grid.HitTest(e.Location) is >= 0 and var t) PickCrosshair(t); return; }
        switch (_hotBtn)
        {
            case 0: Pin(); _openGaming(); return;   // deep-link keeps the popup open
            case 1: SavePng(); return;
            case 2: ExportData(); return;
            case 3: Close(); return;
            case 4: ToggleCrosshairs(); return;
        }
        // clicking the body does nothing - the body is the drag handle
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_mini && _grid.Scroll.Wheel(e.Delta)) { _hotTile = _grid.HitTest(e.Location); Render(); }
    }

    // ---------------- a crosshair for this game (roadmap #120) ----------------
    private readonly AppSettings? _settings;
    private readonly Action? _changed;
    private readonly CrosshairGrid _grid = new(4);
    private readonly CrosshairThumbs _thumbs = new();
    private List<CrosshairChoices.Item> _looks = new();
    private GameRule? _rule;                 // this game on the games list
    private CrosshairStyle? _look;           // what the button shows: the game's crosshair, or its scene's
    private bool _unset;                     // nothing says which crosshair: the button asks for one
    private bool _mini;                      // the list of crosshairs is open
    private Rectangle _panel;                // and where, in window coordinates
    private int _hotTile = -1;
    private string? _saved;                  // the name in the "Saved" bubble
    private long _savedUntil, _shownAt, _tickAt;
    private bool _moved;
    private const int MoveMs = 30_000;       // the button stops asking by itself: a card left open costs nothing

    // this game on the list; when a slow disk says later that a game has moved, the card asks again
    private GameRule? OnList() => GameMatcher.Find(_settings!.GameRules, _s.Process, _s.Exe, p => GameFiles.There(p, _again ??= Again));
    private Action? _again;
    private void Again() { if (!IsDisposed) { ReadChoice(); Render(); } }

    private void ReadChoice()
    {
        if (_settings == null) return;
        _rule = OnList();
        _look = _rule == null ? null : GameChoice.Of(_rule, _settings).Cross;
        // a scene that switches the crosshair off is an answer too
        bool off = _rule?.SceneId is { } id && _settings.Scenes.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && x.Crosshair == false);
        _unset = _look == null && !off;
    }

    private bool Moving => _unset && !_mini && _saved == null && SystemInformation.UIEffectsEnabled && Environment.TickCount64 - _shownAt < MoveMs;

    private void ToggleCrosshairs()
    {
        Pin();
        _saved = null;
        _hotTile = -1;
        _mini = !_mini;
        if (_mini)
        {
            _looks = CrosshairChoices.Of(_settings!);   // read now: a preset can have been added while the card was up
            _grid.Tiles = _looks.Select(l => new CrosshairGrid.Tile(l.Name, l.Look)).ToList();
            _grid.Scroll.Reset();
            _panelShown = false;
        }
        Render();
    }

    private string GameName => _rule?.Name ?? _gameName ?? GameLibrary.Pretty(_s.Process);
    private volatile string? _gameName;

    // The name can come out of the game's file, and that can be on a disk that takes its time.
    private void ReadName()
    {
        var ui = GameLibrary.WindowThread();
        Task.Run(() =>
        {
            _gameName = GameLibrary.NameOf(_s.Exe, _s.Process);
            ui?.Post(_ => { if (!IsDisposed && _mini) Render(); }, null);
        });
    }

    // The crosshair takes the place of whatever the game had, a scene included: one or the other.
    private void PickCrosshair(int i)
    {
        if (_settings == null || i < 0 || i >= _looks.Count) return;
        // the card can stand for minutes with the app's window open behind it: the list of games and the
        // presets are asked now, not as they were when the card came up
        if (!_looks[i].ReadyMade && _settings.FindCrosshairPreset(_looks[i].Name) == null) { _mini = false; ToggleCrosshairs(); return; }
        _rule = OnList();
        if (_rule == null) _settings.GameRules.Add(_rule = new GameRule { Name = GameName, Process = _s.Process, Path = _s.Exe });
        _rule.CrosshairPreset = CrosshairChoices.Take(_settings, _looks[i]);
        _rule.SceneId = null;
        _settings.TidyGameRules();
        _saved = _rule.CrosshairPreset;
        _savedUntil = Environment.TickCount64 + 5000;
        _mini = false;
        ReadChoice();
        try { _changed?.Invoke(); } catch { }
        if (!IsDisposed) Render();
    }

    private bool _panelShown;

    /// <summary>Everything that changes while the card stands: the countdown, the crosshair button with its bubble, the open list.</summary>
    private void PaintLive(Graphics g)
    {
        float k = _k;
        int Ce(float v) => (int)Math.Ceiling(v);
        if (!_pinned && _autoCloseMs > 0)
        {
            // countdown bar along the TOP edge (at the bottom it used to cross the tail);
            // hidden once the popup is pinned (interaction or "until closed" mode)
            float frac = Math.Clamp(_remainingMs / (float)_autoCloseMs, 0f, 1f);
            using var cb = new SolidBrush(Color.FromArgb(110, Cyan));
            g.FillRectangle(cb, _bar.X, _bar.Y, _bar.Width * frac, _bar.Height);
        }
        if (_settings == null) return;

        // ---- the button: the crosshair of this game, or an amber one that asks for it ----
        var rc = _crossBtn;
        bool hot = _hotBtn == 4;
        double wave = Moving ? (1 - Math.Cos((Environment.TickCount64 - _shownAt) / 1500.0 * Math.PI)) / 2 : 0.5;   // 0..1..0 in three seconds
        using (var rp = RoundPath(rc, Ce(8 * k)))
        {
            if (_unset)
            {
                // rings of light, brighter towards the button; the breath of the glow is their strength
                for (int i = 7; i >= 1; i--)
                {
                    using var gp = new Pen(Color.FromArgb((int)((5 + 17 * wave) * (1.35 - i * 0.12)), Amber), i * 3.2f * k) { LineJoin = LineJoin.Round };
                    g.DrawPath(gp, rp);
                }
                using var ab = new SolidBrush(Color.FromArgb(255, 0x4A, 0x3A, 0x24));
                g.FillPath(ab, rp);
            }
            else { using var fb = new SolidBrush(Color.FromArgb(hot ? 34 : 13, 255, 255, 255)); g.FillPath(fb, rp); }
            using var ep = new Pen(_unset ? Amber : Color.FromArgb(hot || _mini ? 90 : 36, 243, 247, 255), _unset ? Math.Max(1.2f, 1.6f * k) : 1f);
            g.DrawPath(ep, rp);
        }
        if (_look != null) _thumbs.Draw(g, _look, RectangleF.Inflate(rc, -4 * k, -4 * k), k);
        else
        {
            using var ip = new Pen(_unset ? Amber : hot ? White : Color.FromArgb(0xC9, 0xD4, 0xE8), Math.Max(1.2f, 1.5f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float mx = rc.X + rc.Width / 2f, my = rc.Y + rc.Height / 2f, r = rc.Width * 0.20f, a = rc.Width * 0.13f, b = rc.Width * 0.30f;
            g.DrawEllipse(ip, mx - r, my - r, r * 2, r * 2);
            g.DrawLine(ip, mx, my - b, mx, my - a); g.DrawLine(ip, mx, my + a, mx, my + b);
            g.DrawLine(ip, mx - b, my, mx - a, my); g.DrawLine(ip, mx + a, my, mx + b, my);
        }

        if (_mini) { PaintCrosshairs(g, k); return; }
        _panel = Rectangle.Empty;

        // ---- the bubble above it ----
        if (_saved == null && !_unset) return;
        string text = _saved is { } name ? string.Format(Lang.T("gr_saved"), name) : Lang.T("gr_pick_crosshair");
        Color back = _saved != null ? Color.FromArgb(0x61, 0xE7, 0xA4) : Amber;
        using var bf = Dpi.Font("Segoe UI", 13f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        int bw = Math.Min(Ce(g.MeasureString(text, bf).Width + 18 * k), _content.Width), bh = Ce(bf.GetHeight(g) + 10 * k), tip = Ce(7 * k);
        float mid = rc.X + rc.Width / 2f, rise = _saved == null ? (float)(4 * k * wave) : 0;
        float bx = Math.Clamp(mid - bw / 2f, _content.X, _content.Right - bw), by = rc.Y - Ce(4 * k) - tip - bh - rise;
        using (var bp = RoundPath(new RectangleF(bx, by, bw, bh), Ce(7 * k)))
        using (var bb = new SolidBrush(back))
        {
            g.FillPath(bb, bp);
            g.FillPolygon(bb, new[] { new PointF(mid - tip, by + bh - 0.5f), new PointF(mid + tip, by + bh - 0.5f), new PointF(mid, by + bh + tip) });
        }
        using var tb = new SolidBrush(Color.FromArgb(0x17, 0x10, 0x05));
        g.DrawString(text, bf, tb, new RectangleF(bx, by, bw, bh), fmt);
    }

    // The list opens upwards from the buttons, over the figures of the card.
    private void PaintCrosshairs(Graphics g, float k)
    {
        int Ce(float v) => (int)Math.Ceiling(v);
        int pad = Ce(12 * k), w = Math.Min(_content.Width, Ce(344 * k)), inner = w - pad * 2;
        string title = string.Format(Lang.T("gr_ch_in_game"), GameName);
        using var tf = Dpi.Font("Segoe UI", 13f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        int titleH = Ce(g.MeasureString(title, tf, inner).Height), head = pad + titleH + Ce(8 * k);
        int total = _grid.Measure(g, inner, k);
        int bottom = _crossBtn.Y - Ce(8 * k), room = bottom - _content.Y - head - pad;
        int gh = Math.Min(Math.Min(total, _grid.RowsHeight(2.4f)), Math.Max(_grid.RowsHeight(1f), room));
        var r = new Rectangle(_content.Right - w, bottom - head - gh - pad, w, head + gh + pad);
        _panel = new Rectangle(r.X + _pad, r.Y + _pad, r.Width, r.Height);
        using (var p = RoundPath(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Ce(10 * k)))
        {
            for (int i = 3; i >= 1; i--) { using var sp = new Pen(Color.FromArgb(22, 0, 0, 0), i * 3f * k) { LineJoin = LineJoin.Round }; g.DrawPath(sp, p); }
            using var b = new SolidBrush(Color.FromArgb(0x10, 0x16, 0x22));
            g.FillPath(b, p);
            using var pen = new Pen(Color.FromArgb(200, Cyan), Math.Max(1f, 1.2f * k));
            g.DrawPath(pen, p);
        }
        using (var wb = new SolidBrush(White)) g.DrawString(title, tf, wb, new RectangleF(r.X + pad, r.Y + pad, inner, titleH + k));
        var view = new Rectangle(r.X + pad, r.Y + head, inner, gh);
        int sel = _rule?.CrosshairPreset is { } n ? _looks.FindIndex(l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) : -1;
        if (!_panelShown) { _grid.Scroll.Set(view, new Point(_pad, _pad), total, k); _grid.Show(sel); _panelShown = true; }
        _grid.Paint(g, view, new Point(_pad, _pad), total, sel, _hotTile, k);
    }

    // ---------------- actions ----------------
    private void SavePng()
    {
        Pin();
        _timer.Stop();
        try
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "PNG (*.png)|*.png",
                FileName = $"ghostdeck-session-{San(_s.Process)}-{_s.End:yyyyMMdd-HHmm}.png",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                using var bmp = Compose(screenshot: true);
                bmp.Save(dlg.FileName, ImageFormat.Png);
            }
        }
        catch { }
        _timer.Start();
    }

    private void ExportData()
    {
        Pin();
        _timer.Stop();
        try { GameSessions.ExportWithDialog(_s, this); }
        catch { }
        _timer.Start();
    }

    private static string San(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    // ---------------- render ----------------
    private void Render()
    {
        if (!IsHandleCreated) return;
        using var bmp = Compose(screenshot: false);
        if (Width != bmp.Width || Height != bmp.Height) Size = new Size(bmp.Width, bmp.Height);
        Push(bmp);
    }

    // The card without its moving parts is drawn once per state and kept: a frame of the button's
    // glow is a copy of it plus that button, not the whole card with its charts again.
    private Bitmap? _card;
    private (int Hot, int Dpi) _cardKey;
    private float _k = 1f;
    private int _pad;
    private Rectangle _crossBtn, _content;
    private RectangleF _bar;

    private Bitmap Compose(bool screenshot)
    {
        if (screenshot) return ComposeCard(true);
        var key = (_hotBtn, Dpi.Of(this));
        if (_card == null || _cardKey != key) { _card?.Dispose(); _card = ComposeCard(false); _cardKey = key; }
        var bmp = new Bitmap(_card.Width, _card.Height, PixelFormat.Format32bppArgb);
        bmp.SetResolution(_card.HorizontalResolution, _card.VerticalResolution);
        using var g = Graphics.FromImage(bmp);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_card, new Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.TranslateTransform(_pad, _pad);
        PaintLive(g);
        return bmp;
    }

    /// <summary>Compose the card. Screenshot mode drops the buttons, countdown and tail —
    /// the saved PNG is just the clean card.</summary>
    private Bitmap ComposeCard(bool screenshot)
    {
        float dpi; dpi = Dpi.Of(this);
        float k = dpi / 96f;
        int Ce(float v) => (int)Math.Ceiling(v);

        int pad = Ce(14 * k);                        // transparent margin (shadow lives here)
        int W = Ce(430 * k);
        int railW = Ce(5 * k);
        int r = Ce(12 * k);                          // right-corner radius (left stays square)
        int cx = railW + Ce(15 * k);                 // content left
        int cw = W - cx - Ce(18 * k);                // content width

        // vertical layout
        int yHdr = Ce(14 * k), hHdr = Ce(24 * k);
        int yGame = yHdr + hHdr + Ce(6 * k), hGame = Ce(24 * k);
        int yBox = yGame + hGame + Ce(10 * k), hBox = Ce(46 * k);
        int ySpark = yBox + hBox + Ce(10 * k), hSpark = Ce(44 * k);
        // frame pacing (#6): one stats line + the frametime histogram strip with its axis line;
        // sessions saved before it have no data and the block takes no room at all
        using var paceLblF = Dpi.Font("Consolas", 10.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var paceValF = Dpi.Font("Segoe UI", 12.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var axisF = Dpi.Font("Consolas", 9f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        bool pace = _s.HasPacing;
        int yPace = ySpark + hSpark, hPaceLine = 0, hBars = 0, hAxis = 0;
        if (pace)
        {
            using var mb = new Bitmap(1, 1);
            mb.SetResolution(dpi, dpi);
            using var mg = Graphics.FromImage(mb);
            yPace += Ce(10 * k);
            hPaceLine = Ce(Math.Max(paceLblF.GetHeight(mg), paceValF.GetHeight(mg)));
            hBars = Ce(36 * k);
            hAxis = Ce(axisF.GetHeight(mg)) + Ce(2 * k);
        }
        int yBars = yPace + hPaceLine + (pace ? Ce(6 * k) : 0);
        // what was written to the disks during the game: one line in the style of the pacing line;
        // a session saved before it was counted has none and the line takes no room
        bool disk = _s.DiskBytes >= 0;
        int yDisk = yBars + hBars + hAxis, hDisk = 0;
        if (disk)
        {
            using var mb = new Bitmap(1, 1);
            mb.SetResolution(dpi, dpi);
            using var mg = Graphics.FromImage(mb);
            yDisk += Ce(10 * k);
            hDisk = Ce(Math.Max(paceLblF.GetHeight(mg), paceValF.GetHeight(mg)));
        }
        int yFoot = yDisk + hDisk + Ce(10 * k), hFoot = Ce(30 * k);
        int H = yFoot + hFoot + Ce(12 * k);
        int tailW = Ce(24 * k), tailH = Ce(15 * k), tailX = W - Ce(56 * k);

        var bmp = new Bitmap(W + pad * 2, H + tailH + pad * 2, PixelFormat.Format32bppArgb);
        bmp.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.Clear(Color.Transparent);
        g.TranslateTransform(pad, pad);

        // card outline: square left corners, rounded right ones, W4 tail on the bottom edge
        using var path = new GraphicsPath();
        path.StartFigure();
        path.AddLine(0, 0, W - r, 0);
        path.AddArc(W - 2 * r, 0, 2 * r, 2 * r, 270, 90);
        path.AddLine(W, r, W, H - r);
        path.AddArc(W - 2 * r, H - 2 * r, 2 * r, 2 * r, 0, 90);
        if (!screenshot)
        {
            path.AddLine(W - r, H, tailX + tailW, H);
            path.AddLine(tailX + tailW, H, tailX + tailW, H + tailH);   // tail: vertical right side,
            path.AddLine(tailX + tailW, H + tailH, tailX, H);           // tip aims at the tray corner
        }
        path.AddLine(tailX, H, 0, H);
        path.CloseFigure();

        // soft shadow: a few expanded low-alpha strokes (GDI+ has no blur)
        if (!screenshot)
            for (int i = 4; i >= 1; i--)
            {
                using var sp = new Pen(Color.FromArgb(7 * i, 0, 0, 0), i * 2.6f * k) { LineJoin = LineJoin.Round };
                var m = new Matrix(); m.Translate(0, 1.5f * k);
                using var sh = (GraphicsPath)path.Clone();
                sh.Transform(m);
                g.DrawPath(sp, sh);
            }

        using (var bb = new SolidBrush(Bg)) g.FillPath(bb, path);

        // thin border everywhere but the left edge (the rail covers that side)
        using (var bp = new Pen(Color.FromArgb(26, 243, 247, 255), Math.Max(1f, 1f * k)))
            g.DrawPath(bp, path);

        // W2 rail: cyan→violet, flush with the square left edge
        var railRect = new RectangleF(0, 0, railW, H);
        using (var lg = new LinearGradientBrush(railRect, Cyan, Violet, LinearGradientMode.Vertical))
            g.FillRectangle(lg, railRect);

        // ---- header: ghost + wordmark, scan tag on the right ----
        int gs = Ce(21 * k);
        TrayIconFactory.DrawGhost(g, cx, yHdr + (hHdr - gs) / 2f, gs, Cyan, Color.FromArgb(0x0A, 0x0D, 0x14));
        using var wordF = Dpi.Font("Segoe UI", 11.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var whiteB = new SolidBrush(White);
        using var cyanB = new SolidBrush(Cyan);
        using var mutedB = new SolidBrush(Muted);
        float wx = cx + gs + 6 * k, wy = yHdr + (hHdr - wordF.GetHeight(g)) / 2f;
        g.DrawString("Ghost", wordF, whiteB, wx, wy);
        float ghostW = g.MeasureString("Ghost", wordF, PointF.Empty, StringFormat.GenericTypographic).Width;
        g.DrawString("Deck", wordF, cyanB, wx + ghostW + 1 * k, wy);
        using (var scanF = Dpi.Font("Consolas", 10.5f * k, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var scanB = new SolidBrush(Color.FromArgb(170, Cyan)))
        {
            var sz = g.MeasureString("//SESSION-END", scanF);
            g.DrawString("//SESSION-END", scanF, scanB, cx + cw - sz.Width, yHdr + (hHdr - sz.Height) / 2f);
        }

        // ---- game name + duration (the time sits right under //SESSION-END, close to it) ----
        using var gameF = Dpi.Font("Segoe UI", 14.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var monoF = Dpi.Font("Consolas", 12f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString(_s.Process, gameF, whiteB, cx - 2 * k, yGame);
        string when = $"{FmtDur(_s.End - _s.Start)} · {_s.End:HH:mm}";
        var whenSz = g.MeasureString(when, monoF);
        g.DrawString(when, monoF, mutedB, cx + cw - whenSz.Width, yHdr + hHdr + 1 * k);

        // ---- stat boxes ----
        using var lblF = Dpi.Font("Consolas", 10.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var valF = Dpi.Font("Segoe UI", 14f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var unitF = Dpi.Font("Segoe UI", 9.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        int gap = Ce(8 * k), bw = (cw - gap * 3) / 4;
        void Box(int i, string label, string value, Color valCol, string unit = "")
        {
            var rc = new RectangleF(cx + i * (bw + gap), yBox, bw, hBox);
            using var fb = new SolidBrush(Color.FromArgb(12, 255, 255, 255));
            using var rp = RoundPath(rc, Ce(7 * k));
            g.FillPath(fb, rp);
            using var ob = new Pen(Color.FromArgb(18, 243, 247, 255), 1f);
            g.DrawPath(ob, rp);
            using var lb = new SolidBrush(Muted);
            g.DrawString(label, lblF, lb, rc.X + 8 * k, rc.Y + 5 * k);
            using var vb = new SolidBrush(valCol);
            float vy = rc.Y + hBox - valF.GetHeight(g) - 4 * k;
            g.DrawString(value, valF, vb, rc.X + 7 * k, vy);
            if (unit.Length > 0)
            {
                // small grey unit right after the value (e.g. "3.0k RPM")
                float vw = g.MeasureString(value, valF, PointF.Empty, StringFormat.GenericTypographic).Width;
                g.DrawString(unit, unitF, lb, rc.X + 7 * k + vw + 5 * k, vy + (valF.GetHeight(g) - unitF.GetHeight(g)) - 2 * k);
            }
        }
        Box(0, "AVG FPS", _s.AvgFps.ToString(), Cyan);
        Box(1, "1% LOW", _s.P1LowFps > 0 ? _s.P1LowFps.ToString() : "-", White);
        Box(2, "CPU MAX", _s.MaxCpuTemp > 0 ? $"{_s.MaxCpuTemp}°" : "-", _s.MaxCpuTemp > 0 ? Amber : Muted);
        Box(3, "FAN AVG", _s.AvgCpuRpm > 0 ? FmtRpm(Math.Max(_s.AvgCpuRpm, _s.AvgGpuRpm)) : "-", White,
            _s.AvgCpuRpm > 0 ? "RPM" : "");

        // ---- frametime sparkline ----
        var spRect = new RectangleF(cx, ySpark, cw, hSpark);
        using (var sb2 = new SolidBrush(Color.FromArgb(64, 0, 0, 0)))
        using (var sp2 = RoundPath(spRect, Ce(6 * k)))
            g.FillPath(sb2, sp2);
        DrawSpark(g, spRect, k);

        // ---- frame pacing: median / 95th percentile frametime / 0.1% low + histogram ----
        if (pace)
        {
            // three label + value pairs, one per third of the content width, fixed English like the boxes
            var pairs = new (string label, string value, string unit)[]
            {
                ("MEDIAN", _s.MedianMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "ms"),
                ("95% ≤", _s.P95Ms > 0 ? _s.P95Ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "-", _s.P95Ms > 0 ? "ms" : ""),
                ("0.1% LOW", _s.P01LowFps > 0 ? _s.P01LowFps.ToString() : "-", ""),
            };
            float third = cw / 3f;
            for (int i = 0; i < pairs.Length; i++) Pair(cx + i * third, yPace, hPaceLine, pairs[i].label, pairs[i].value, pairs[i].unit);
            DrawPacingHist(g, new RectangleF(cx, yBars, cw, hBars), yBars + hBars + Ce(2 * k), axisF, k);
        }

        // ---- the disks: how much was written during the game, and the average rate ----
        if (disk)
        {
            var (written, unit) = Amount(_s.DiskBytes);
            float at = Pair(cx, yDisk, hDisk, "DISK WRITTEN", written, unit) + 22 * k;
            var (rate, rateUnit) = Amount(_s.DiskBytesPerSec);
            Pair(at, yDisk, hDisk, "AVG", rate, rateUnit + "/s");
        }

        // one label with its value and unit on a line of its own height; returns where it ends
        float Pair(float px0, int top, int height, string label, string value, string unit)
        {
            float lw = g.MeasureString(label, paceLblF, PointF.Empty, StringFormat.GenericTypographic).Width;
            float lh = paceLblF.GetHeight(g), vh = paceValF.GetHeight(g);
            g.DrawString(label, paceLblF, mutedB, px0, top + (height - lh) / 2f + 1 * k);
            float vx = px0 + lw + 7 * k;
            g.DrawString(value, paceValF, whiteB, vx, top + (height - vh) / 2f);
            float end = vx + g.MeasureString(value, paceValF, PointF.Empty, StringFormat.GenericTypographic).Width;
            if (unit.Length == 0) return end;
            float uh = unitF.GetHeight(g);
            g.DrawString(unit, unitF, mutedB, end + 4 * k, top + (height - uh) / 2f + 1 * k);
            return end + 4 * k + g.MeasureString(unit, unitF, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        // decimal units like everywhere in the app; a dot for the decimals like the card's other figures
        static (string Value, string Unit) Amount(double bytes)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return bytes >= 1e12 ? ((bytes / 1e12).ToString("0.00", inv), "TB")
                : bytes >= 1e9 ? ((bytes / 1e9).ToString(bytes >= 1e11 ? "0" : "0.0", inv), "GB")
                : ((bytes / 1e6).ToString(bytes >= 1e7 ? "0" : "0.0", inv), "MB");
        }

        // ---- footer: profile + counters, action buttons on the right ----
        float fy = yFoot + (hFoot - 12 * k) / 2f;
        using (var db = new SolidBrush(Blue)) g.FillEllipse(db, cx, fy + 1 * k, 9 * k, 9 * k);
        // The line ends before the buttons: a long one gets smaller letters, and if that is not enough
        // it goes without the count of frames (the Gaming tab has it).
        string footShort = (_s.Profile.Length > 0 ? _s.Profile + "  ·  " : "") + $"{Lang.T("gm_stut")}: {_s.StutterCount:N0}";
        string footFull = footShort + $"  ·  {Lang.T("gm_frames")}: {_s.Frames:N0}";
        int buttons = _settings == null ? 4 : 5;
        float footRoom = cw - 14 * k - (screenshot ? 0 : Ce(29 * k) * buttons + Ce(7 * k) * (buttons - 1) + 10 * k);
        foreach (var (foot, size) in new[] { (footFull, 11.5f), (footFull, 10.5f), (footFull, 9.8f), (footShort, 11.5f), (footShort, 10f) })
        {
            using var footF = Dpi.Font("Segoe UI", size * k, FontStyle.Bold, GraphicsUnit.Pixel);
            if (g.MeasureString(foot, footF).Width > footRoom && !(foot == footShort && size == 10f)) continue;
            g.DrawString(foot, footF, mutedB, cx + 14 * k, yFoot + (hFoot - footF.GetHeight(g)) / 2f);
            break;
        }

        if (!screenshot)
        {
            // [a crosshair for this game] [open Gaming tab] [save PNG] [export data] [close]; the first one is drawn by PaintLive
            int bs = Ce(29 * k), bgap = Ce(7 * k);
            int bx = cx + cw - bs * 4 - bgap * 3, by = yFoot + (hFoot - bs) / 2;
            for (int i = 0; i < 4; i++)
            {
                var rc = new Rectangle(bx + i * (bs + bgap), by, bs, bs);
                _btn[i] = new Rectangle(rc.X + pad, rc.Y + pad, rc.Width, rc.Height);   // window coords
                bool hot = _hotBtn == i;
                using var fb = new SolidBrush(Color.FromArgb(hot ? 34 : 13, 255, 255, 255));
                using var rp = RoundPath(rc, Ce(8 * k));
                g.FillPath(fb, rp);
                Color edge = i == 1 ? Color.FromArgb(hot ? 255 : 130, Cyan) : Color.FromArgb(hot ? 90 : 36, 243, 247, 255);
                using var op = new Pen(edge, 1f);
                g.DrawPath(op, rp);
                Color ink = i == 1 ? Cyan : hot ? White : Color.FromArgb(0xC9, 0xD4, 0xE8);
                DrawBtnIcon(g, i, rc, ink, k);
            }

            _crossBtn = new Rectangle(bx - bs - bgap, by, bs, bs);
            _btn[4] = _settings == null ? Rectangle.Empty : new Rectangle(_crossBtn.X + pad, _crossBtn.Y + pad, bs, bs);
            _content = new Rectangle(cx, yHdr, cw, yFoot - yHdr);
            _bar = new RectangleF(railW, 1f * k, W - railW - r, 2.5f * k);
            _k = k; _pad = pad;
        }

        _cardRect = new Rectangle(pad, pad, W, H);
        return bmp;
    }

    private void DrawSpark(Graphics g, RectangleF rc, float k)
    {
        var d = _s.Spark;
        if (d == null || d.Length < 4) return;
        var peak = _s.SparkPeak;
        float mx = 0; foreach (var v in d) mx = Math.Max(mx, v);
        if (peak != null) foreach (var v in peak) mx = Math.Max(mx, v);
        mx = Math.Max(10f, mx * 1.15f);
        float px = 6 * k, py = 5 * k;
        float X(int i) => rc.X + px + (rc.Width - px * 2) * i / (d.Length - 1);
        float Y(float v) => rc.Bottom - py - (rc.Height - py * 2) * Math.Clamp(v, 0, mx) / mx;

        var pts = new PointF[d.Length];
        for (int i = 0; i < d.Length; i++) pts[i] = new PointF(X(i), Y(d[i]));
        using (var area = new GraphicsPath())
        {
            area.AddLines(pts);
            area.AddLine(pts[^1].X, rc.Bottom - py, pts[0].X, rc.Bottom - py);
            area.CloseFigure();
            using var lg = new LinearGradientBrush(rc, Color.FromArgb(60, Cyan), Color.FromArgb(4, Cyan), LinearGradientMode.Vertical);
            g.FillPath(lg, area);
        }
        using (var pen = new Pen(Cyan, Math.Max(1f, 1.3f * k)) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, pts);

        if (peak != null && peak.Length == d.Length)
        {
            // stutter dots where the bucket peak clearly leaves the average line
            float median = Median(d);
            float at = Math.Max(25f, 2f * median);
            using var rb = new SolidBrush(Red);
            for (int i = 0; i < peak.Length; i++)
                if (peak[i] > at)
                    g.FillEllipse(rb, X(i) - 2.2f * k, Y(peak[i]) - 2.2f * k, 4.4f * k, 4.4f * k);
        }
    }

    // Frametime histogram strip: one bar per 1 ms bin (0..49 ms, the last bar = 50 ms and
    // slower). Bar height is logarithmic in the count, so a few dozen long frames stay visible
    // next to the hundred-thousand-frame bars around the median. Bins at or past the
    // stutter threshold (max(25 ms, 2x median), the same rule as the stutter counter) are red.
    private void DrawPacingHist(Graphics g, RectangleF rc, float axisY, Font axisF, float k)
    {
        var h = _s.FrameHist!;
        using (var bg = new SolidBrush(Color.FromArgb(64, 0, 0, 0)))
        using (var bp = RoundPath(rc, (int)Math.Ceiling(6 * k)))
            g.FillPath(bg, bp);
        float px = 6 * k, py = 4 * k;
        float slot = (rc.Width - px * 2) / h.Length;
        float barW = Math.Max(1f, slot - Math.Max(1f, 1.2f * k));
        int mx = 1; foreach (int c in h) mx = Math.Max(mx, c);
        int at = _s.StutterFromMs;
        float hMax = rc.Height - py * 2;
        using var cyanB = new SolidBrush(Color.FromArgb(220, Cyan));
        using var redB = new SolidBrush(Red);
        for (int i = 0; i < h.Length; i++)
        {
            if (h[i] <= 0) continue;
            float bh = Math.Max(1.5f * k, hMax * (float)(Math.Log(1 + h[i]) / Math.Log(1 + mx)));
            g.FillRectangle(i >= at ? redB : cyanB, rc.X + px + i * slot, rc.Bottom - py - bh, barW, bh);
        }

        // axis: 0 at the first bar, 25 under its bin, "50+ ms" closing the strip
        using var ab = new SolidBrush(Muted);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string mid = (h.Length / 2).ToString(inv), end = (h.Length - 1).ToString(inv) + "+ ms";
        float midW = g.MeasureString(mid, axisF).Width, endW = g.MeasureString(end, axisF).Width;
        g.DrawString("0", axisF, ab, rc.X + px - 2 * k, axisY);
        g.DrawString(mid, axisF, ab, rc.X + px + (h.Length / 2) * slot - midW / 2f, axisY);
        g.DrawString(end, axisF, ab, rc.Right - px - endW + 2 * k, axisY);
    }

    private static float Median(float[] a)
    {
        var c = (float[])a.Clone();
        Array.Sort(c);
        return c[c.Length / 2];
    }

    private static void DrawBtnIcon(Graphics g, int kind, Rectangle rc, Color ink, float k)
    {
        using var pen = new Pen(ink, Math.Max(1.2f, 1.5f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = rc.X, y = rc.Y, w = rc.Width, h = rc.Height;
        switch (kind)
        {
            case 0:   // mini chart → open Status → Gaming
                g.DrawLine(pen, x + w * .24f, y + h * .24f, x + w * .24f, y + h * .74f);
                g.DrawLine(pen, x + w * .24f, y + h * .74f, x + w * .78f, y + h * .74f);
                g.DrawLine(pen, x + w * .32f, y + h * .58f, x + w * .46f, y + h * .42f);
                g.DrawLine(pen, x + w * .46f, y + h * .42f, x + w * .58f, y + h * .52f);
                g.DrawLine(pen, x + w * .58f, y + h * .52f, x + w * .74f, y + h * .30f);
                break;
            case 1:   // camera → save PNG
                Ui.DrawCamera(g, rc, ink, pen.Width);
                break;
            case 2:   // arrow down → export data
                g.DrawLine(pen, x + w * .5f, y + h * .22f, x + w * .5f, y + h * .60f);
                g.DrawLine(pen, x + w * .34f, y + h * .46f, x + w * .5f, y + h * .60f);
                g.DrawLine(pen, x + w * .66f, y + h * .46f, x + w * .5f, y + h * .60f);
                g.DrawLine(pen, x + w * .26f, y + h * .74f, x + w * .74f, y + h * .74f);
                break;
            case 3:   // close
                g.DrawLine(pen, x + w * .32f, y + h * .32f, x + w * .68f, y + h * .68f);
                g.DrawLine(pen, x + w * .68f, y + h * .32f, x + w * .32f, y + h * .68f);
                break;
        }
    }

    private static GraphicsPath RoundPath(RectangleF r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(2, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static string FmtRpm(int rpm) => rpm >= 1000 ? $"{rpm / 1000f:0.0}k" : rpm.ToString();

    private static string FmtDur(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min"
        : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min"
        : $"{t.Seconds} s";

    private void Push(Bitmap bmp)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hbmp);
        try
        {
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var dst = new POINT(Left, Top);
            var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref bf, 2);
        }
        finally { SelectObject(mem, old); DeleteObject(hbmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _card?.Dispose(); _grid.Dispose(); _thumbs.Dispose(); }
        base.Dispose(disposing);
    }
}
