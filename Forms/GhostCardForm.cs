using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace GhostDeck;

/// <summary>
/// The GhostDeck decision card: a user-facing message with two text buttons, in the same
/// visual language as the game-session card (SessionReportForm) - dark card with the
/// cyan→violet rail, GhostDeck wordmark and a scan tag, rendered per-pixel with
/// UpdateLayeredWindow. It is a decision, so it takes focus, sits in the centre of the
/// screen, Enter = accent action, Esc / ✕ = later. Draggable by the body.
/// Carriers: the firmware guard (#212) and the Apex first-enable explainer; any future
/// user-facing question uses this rather than MessageBox/TaskDialog (RENDERING.md 11).
///
/// A card that has to EDIT something (the profile mapping of the Windows power card) derives
/// from this class: a layered window cannot host child controls, so the subclass paints its
/// own content block between the body text and the buttons and hit-tests it
/// (<see cref="MeasureContent"/>, <see cref="PaintContent"/>, <see cref="ContentHit"/>,
/// <see cref="ContentClick"/>). What cannot be painted - a text field, a long list - rides
/// in small owned windows placed over the card (<see cref="CardTextHost"/>,
/// <see cref="CardPopupList"/>). The base class owns the text hosts (<see cref="AddTextField"/>:
/// placement, focus, Enter / Esc / Tab) and the shared painters of an editor card (switch,
/// segments, select field, text-field frame), so every editor looks the same.
/// A plain message card overrides nothing.
/// </summary>
public class GhostCardForm : Form
{
    private readonly string _scanTag;
    private readonly string _heading;
    private readonly string _body;
    private readonly string _ackLabel;
    private readonly string _laterLabel;
    private readonly Action _onAck;

    /// <summary>
    /// Shown without taking the focus: for cards that arrive on their own (a temperature alert,
    /// an update, a notice), which may land in the middle of a game. The card still sits on
    /// top; a click on it focuses it as usual.
    /// </summary>
    public bool Quiet { get; init; }
    protected override bool ShowWithoutActivation => Quiet;

    private int _hotBtn = -1;                       // 0 = accent action, 1 = later, 2 = ✕, 3 = aux (left), 4 = camera (header)
    private int _hotZone = -1;                      // content zone under the cursor (subclass-defined), -1 = none
    private readonly Rectangle[] _btn = new Rectangle[5];
    private Rectangle _cardRect;
    private bool _drag;
    private bool _dragMoved;
    private Point _dragOff;

    // The card palette. Cards are dark in both app themes, so these are fixed colours, not Theme.*
    private static readonly Color Bg = Color.FromArgb(247, 0x10, 0x15, 0x1F);
    private protected static readonly Color White = Color.FromArgb(0xF3, 0xF7, 0xFF);
    private protected static readonly Color Muted = Color.FromArgb(0x98, 0xA0, 0xAE);
    private protected static readonly Color Ink = Color.FromArgb(0xC9, 0xD4, 0xE8);
    private protected static readonly Color Cyan = Color.FromArgb(0x3D, 0xE3, 0xFF);
    private static readonly Color Violet = Color.FromArgb(0x8D, 0x63, 0xFF);
    /// <summary>= Theme.AccentFill: the fill of a selected / switched-on control, with white text.</summary>
    private protected static readonly Color Fill = Color.FromArgb(0x3C, 0x7D, 0xFF);
    /// <summary>Opaque field background, so a hosted text box can match it exactly.</summary>
    private protected static readonly Color FieldBg = Color.FromArgb(0x1A, 0x20, 0x2C);
    private protected static readonly Color Amber = Color.FromArgb(0xFF, 0xC1, 0x5D);
    private protected static readonly Color SoftRed = Color.FromArgb(0xF0, 0x6A, 0x7A);

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED;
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

    public GhostCardForm(string scanTag, string heading, string body,
                         string ackLabel, string laterLabel, Action onAck)
    {
        _scanTag = scanTag;
        _heading = heading;
        _body = body;
        _ackLabel = ackLabel;
        _laterLabel = laterLabel;
        _onAck = onAck;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Icon = TrayIconFactory.AppIcon();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
        // a card opened for a window (a modal editor) sits over that window; a plain message
        // sits in the middle of the primary screen
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        var host = wa;
        if (HostWindow is { IsDisposed: false, Visible: true } o && o.WindowState != FormWindowState.Minimized)
        {
            host = o.Bounds;
            wa = Screen.FromControl(o).WorkingArea;
        }
        int x = host.Left + (host.Width - Width) / 2, y = host.Top + (host.Height - Height) / 2;
        Location = new Point(Math.Max(wa.Left, Math.Min(x, wa.Right - Width)), Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height)));
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    // ---------------- hosted text fields ----------------
    private readonly List<(CardTextHost Host, Func<Rectangle> Area)> _fields = new();
    private CardTextHost? _focused;
    private Font? _fieldFont;
    private bool _fieldsUp, _fieldsShown;
    private float _k = 1f;

    /// <summary>The scale (dpi / 96) of the last repaint.</summary>
    protected float UiScale => _k;

    /// <summary>Override to add the text fields of the card (<see cref="AddTextField"/>); runs once, when the card shows.</summary>
    protected virtual void CreateTextFields() { }
    /// <summary>Select the whole text of the first field when the card opens (a one-field prompt).</summary>
    protected virtual bool SelectAllOnOpen => false;
    /// <summary>
    /// Put the caret into the first field when the card opens: right for a card whose point is
    /// that field (a name), wrong for one where the fields are a few among other settings.
    /// </summary>
    protected virtual bool FocusFirstFieldOnOpen => true;
    /// <summary>
    /// A field whose area is empty is hidden instead of staying where it was: for a card with
    /// several views of which only some have the field.
    /// </summary>
    protected virtual bool HideEmptyFields => false;

    /// <summary>
    /// Adds a real text box riding over the card. <paramref name="area"/> returns the text area
    /// of the field the card paints, in window coordinates (the rectangle
    /// <see cref="PaintField"/> hands back, moved by the content origin). Enter runs the accent
    /// action, Esc closes, Tab moves to the next field.
    /// </summary>
    private protected CardTextHost AddTextField(string text, HorizontalAlignment align, Func<Rectangle> area)
    {
        var h = new CardTextHost(FieldBg, White, align);
        h.Box.Text = text;
        h.Activated += (_, _) => SetFocused(h);
        h.Deactivate += (_, _) => { if (ReferenceEquals(_focused, h)) SetFocused(null); };
        h.CommandKey += key =>
        {
            if (key == Keys.Enter) Ack();
            else if (key == Keys.Escape) Close();
            else if (_fields.Count > 1) FocusField(_fields[(_fields.FindIndex(f => ReferenceEquals(f.Host, h)) + 1) % _fields.Count].Host);
        };
        _fields.Add((h, area));
        return h;
    }

    private protected bool IsFocused(CardTextHost? h) => h != null && ReferenceEquals(_focused, h);

    private void SetFocused(CardTextHost? h)
    {
        if (ReferenceEquals(_focused, h) || IsDisposed) return;
        _focused = h;
        Render();
    }

    private protected void FocusField(CardTextHost? h, bool selectAll = false)
    {
        if (h == null || h.IsDisposed || !h.Visible) return;
        h.Activate();
        h.Box.Focus();
        if (selectAll) h.Box.SelectAll(); else h.Box.SelectionStart = h.Box.TextLength;
    }

    private void PlaceFields()
    {
        if (_fields.Count == 0) return;
        float px = 14f * _k;
        if (_fieldFont == null || Math.Abs(_fieldFont.Size - px) > 0.01f)
        {
            _fieldFont?.Dispose();
            _fieldFont = Dpi.Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        foreach (var (host, area) in _fields)
        {
            var r = area();
            if (host.IsDisposed) continue;
            if (HideEmptyFields && host.Visible == r.IsEmpty && _fieldsShown)
            {
                bool caret = r.IsEmpty && ReferenceEquals(_focused, host);
                if (caret) _focused = null;
                host.Visible = !r.IsEmpty;
                if (caret) { Activate(); Focus(); }   // the keyboard was in the field that has just gone: the card itself takes it over
            }
            if (r.IsEmpty) continue;
            host.Place(new Rectangle(Left + r.X, Top + r.Y, r.Width, r.Height), _fieldFont);
        }
    }

    // The boxes come up in the same call that shows the card (not a message-loop turn later),
    // so a field is never seen empty.
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible || _fieldsUp) return;
        _fieldsUp = true;
        CreateTextFields();
        if (_fields.Count == 0) return;
        PlaceFields();
        foreach (var f in _fields)
            if (HideEmptyFields && f.Area().IsEmpty) f.Host.Owner = this;   // comes up with the view that has it
            else f.Host.Show(this);
        _fieldsShown = true;
        if (FocusFirstFieldOnOpen) FocusField(_fields[0].Host, SelectAllOnOpen);
    }

    // A modal loop activates the card itself after it becomes visible, so the caret is put
    // into the first field once more when the card is fully up - typing works at once.
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_fields.Count > 0 && FocusFirstFieldOnOpen) FocusField(_fields[0].Host, SelectAllOnOpen);
    }

    // A card that opens without the caret in a field (FocusFirstFieldOnOpen = false) still takes
    // Tab: it goes to the first field, and from there the fields pass it on among themselves.
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if ((keyData & ~Keys.Shift) == Keys.Tab && _fields.Count > 0 && _focused == null)
        {
            FocusField(_fields[0].Host);
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        PlaceFields();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        foreach (var f in _fields) f.Host.Dispose();
        _fieldFont?.Dispose();
        _labelF?.Dispose(); _cellF?.Dispose(); _capF?.Dispose();
        _labelF = _cellF = _capF = null;
    }

    // ---------------- shared painters of an editor card ----------------
    private float _fontK;
    private Font? _labelF, _cellF, _capF;
    private static readonly StringFormat CenterFmt = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
    private static readonly StringFormat LeftFmt = new(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

    private void EnsureFonts()
    {
        if (_labelF != null && Math.Abs(_fontK - _k) < 0.001f) return;
        _labelF?.Dispose(); _cellF?.Dispose(); _capF?.Dispose();
        _labelF = Dpi.Font("Segoe UI Semibold", 13.5f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _cellF = Dpi.Font("Segoe UI", 12.5f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _capF = Dpi.Font("Segoe UI", 10.5f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fontK = _k;
    }

    /// <summary>Row label and select-field value.</summary>
    private protected Font LabelFont { get { EnsureFonts(); return _labelF!; } }
    /// <summary>Caption of a picker cell.</summary>
    private protected Font CellFont { get { EnsureFonts(); return _cellF!; } }
    /// <summary>Small upper-case caption above a field.</summary>
    private protected Font CaptionFont { get { EnsureFonts(); return _capF!; } }
    private protected static StringFormat CenterText => CenterFmt;
    private protected static StringFormat LeftText => LeftFmt;

    private int Px(float v) => (int)Math.Ceiling(v * _k);

    /// <summary>The rounded frame of a picker. <paramref name="on"/> = its row is switched on.</summary>
    private protected void PaintTrack(Graphics g, Rectangle track, bool on, bool hot = false, bool kbFocus = false)
    {
        using var tp = RoundPath(track, Px(9));
        using var tb = new SolidBrush(Color.FromArgb(on ? 12 : 7, 255, 255, 255));
        g.FillPath(tb, tp);
        using var te = new Pen(kbFocus ? Color.FromArgb(170, Cyan) : Color.FromArgb(hot ? 90 : on ? 34 : 22, 243, 247, 255), 1f);
        g.DrawPath(te, tp);
    }

    /// <summary>One cell of a segmented picker (also a stand-alone chip).</summary>
    private protected void PaintCell(Graphics g, Rectangle rc, string text, bool selected, bool on, bool hot)
    {
        if (selected || hot)
        {
            using var cp = RoundPath(rc, Px(7));
            using var cb = new SolidBrush(selected && on ? Fill : Color.FromArgb(selected ? 30 : 22, 255, 255, 255));
            g.FillPath(cb, cp);
        }
        using var tb = new SolidBrush(on ? (selected || hot ? White : Muted) : (selected ? Muted : Color.FromArgb(150, Muted)));
        g.DrawString(text, CellFont, tb, rc, CenterFmt);
    }

    /// <summary>A select field: the current value, an optional icon and a chevron. A click opens a <see cref="CardPopupList"/>.</summary>
    private protected void PaintSelect(Graphics g, Rectangle track, string text, bool on, bool hot = false, bool kbFocus = false,
                                       Action<Graphics, RectangleF, bool>? icon = null)
    {
        PaintTrack(g, track, on, hot, kbFocus);
        int x = track.X + Px(12), chev = Px(8), right = track.Right - Px(12) - chev;
        if (icon != null)
        {
            int ic = Px(18);
            icon(g, new RectangleF(x, track.Y + (track.Height - ic) / 2f, ic, ic), false);
            x += ic + Px(9);
        }
        using (var tb = new SolidBrush(on ? White : Muted))
            g.DrawString(text, LabelFont, tb, new RectangleF(x, track.Y, right - Px(6) - x, track.Height), LeftFmt);
        using var cp = new Pen(on ? Ink : Color.FromArgb(150, Muted), 1.4f * _k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float cy = track.Y + track.Height / 2f;
        g.DrawLines(cp, new[] { new PointF(right, cy - chev * 0.25f), new PointF(right + chev / 2f, cy + chev * 0.25f), new PointF(right + chev, cy - chev * 0.25f) });
    }

    /// <summary>The on/off switch of a row.</summary>
    private protected void PaintSwitch(Graphics g, Rectangle r, bool on)
    {
        using (var tp = RoundPath(r, r.Height / 2))
        using (var tb = new SolidBrush(on ? Fill : Color.FromArgb(0x2E, 0x36, 0x46)))
            g.FillPath(tb, tp);
        float d = r.Height - 6 * _k, x = on ? r.Right - d - 3 * _k : r.X + 3 * _k;
        using var kb = new SolidBrush(on ? Color.White : Color.FromArgb(0xAE, 0xB8, 0xC9));
        g.FillEllipse(kb, x, r.Y + (r.Height - d) / 2f, d, d);
    }

    /// <summary>
    /// The frame of a text field. Returns the text area inside it (move it by the content origin
    /// to get the window rectangle <see cref="AddTextField"/> asks for).
    /// </summary>
    private protected Rectangle PaintField(Graphics g, Rectangle r, bool focused, bool invalid = false, int padX = 12)
    {
        using var fp = RoundPath(r, Px(8));
        using (var fb = new SolidBrush(FieldBg)) g.FillPath(fb, fp);
        using var ep = new Pen(invalid ? SoftRed : focused ? Color.FromArgb(190, Cyan) : Color.FromArgb(40, 243, 247, 255), 1f);
        g.DrawPath(ep, fp);
        return Rectangle.Inflate(r, -Px(padX), -Px(4));
    }

    /// <summary>Small upper-case caption above a field.</summary>
    private protected void PaintCaption(Graphics g, string text, int x, int y)
    {
        using var b = new SolidBrush(Muted);
        g.DrawString(Lang.Upper(text), CaptionFont, b, x, y);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        else if (e.KeyCode == Keys.Enter) { Ack(); e.Handled = true; }
    }

    private void Ack()
    {
        bool close;
        try { close = Acknowledge(); } catch { close = true; }
        if (close) Close();
    }

    /// <summary>The second button. The ✕ and Escape only close; a card whose second button is an answer of its own (1.46: "Stop sharing") overrides <see cref="OnLater"/>.</summary>
    private void Later()
    {
        try { OnLater(); } catch { }
        Close();
    }

    protected virtual void OnLater() => LaterAction?.Invoke();

    /// <summary>
    /// What the second button does before the card closes, for a plain message card whose
    /// second button is an action of its own (the temperature alert: "Switch to Silent").
    /// Unset = the button only closes the card.
    /// </summary>
    public Action? LaterAction { get; init; }

    /// <summary>
    /// The window this card belongs to; the card centres over it. Set it before the card is
    /// shown - ShowDialog(owner) does not make the owner known by the time the handle exists.
    /// </summary>
    protected Form? HostWindow { get; set; }

    /// <summary>Runs the card as a modal editor centred over <paramref name="owner"/>.</summary>
    public DialogResult ShowOver(Form? owner)
    {
        HostWindow = owner;
        return ShowDialog(owner);
    }

    // ---------------- content hooks (editor cards) ----------------
    /// <summary>Button text size in logical pixels; a card with larger body text raises it to match.</summary>
    protected virtual float ButtonFontPx => 13f;
    /// <summary>Size in logical pixels of a picture left of the heading and the body text (<see cref="PaintHeadingIcon"/>); 0 = none.</summary>
    protected virtual int HeadingIconSize => 0;
    protected virtual void PaintHeadingIcon(Graphics g, Rectangle r) { }
    /// <summary>Card width in logical pixels.</summary>
    protected virtual int CardWidth => 500;
    /// <summary>Extra logical pixels of air on both sides of everything inside the card (a roomier reading card); 0 = the usual margins.</summary>
    protected virtual int SideInset => 0;
    /// <summary>Height in device pixels of the content block under the body text; 0 = none.</summary>
    protected virtual int MeasureContent(Graphics g, float k, int width) => 0;
    /// <summary>
    /// Device pixels the content block may take before the card outgrows the working area of its
    /// screen. A card has no scroll bar, so one with a tall content block packs it tighter when
    /// it would not fit. Known while <see cref="MeasureContent"/> runs.
    /// </summary>
    protected int ContentRoom { get; private set; } = int.MaxValue;
    /// <summary>The preview tool: a working-area height (device pixels) to plan for instead of the screen's; 0 = the screen's.</summary>
    internal static int WorkAreaHeightForTest { get; set; }

    private int WorkAreaHeight()
    {
        if (WorkAreaHeightForTest > 0) return WorkAreaHeightForTest;
        try
        {
            bool overHost = HostWindow is { IsDisposed: false, Visible: true } && HostWindow.WindowState != FormWindowState.Minimized;
            return (overHost ? Screen.FromControl(HostWindow!) : Screen.FromControl(this)).WorkingArea.Height;
        }
        catch { return int.MaxValue; }
    }
    /// <summary>
    /// Paints the content block into <paramref name="area"/>. Add <paramref name="origin"/> to a
    /// painted rectangle to get the window coordinates <see cref="ContentHit"/> is asked about.
    /// </summary>
    protected virtual void PaintContent(Graphics g, float k, Rectangle area, Point origin) { }
    /// <summary>Clickable content zone at a window point, -1 = none.</summary>
    protected virtual int ContentHit(Point p) => -1;
    protected virtual void ContentClick(int zone) { }
    /// <summary>The accent action. Return false to keep the card open (e.g. a required field is empty).</summary>
    protected virtual bool Acknowledge() { _onAck(); return true; }
    /// <summary>Runs the accent action as if its button was pressed (for hosted text fields: Enter).</summary>
    protected void TriggerAck() => Ack();
    /// <summary>The colour of the accent button; a card whose action asks for care makes it amber.</summary>
    protected virtual Color AckColor => Cyan;
    /// <summary>An optional third button on the LEFT of the button row (e.g. Delete); empty = none.</summary>
    protected virtual string AuxLabel => "";
    protected virtual Color AuxColor => SoftRed;
    protected virtual void AuxClick() { }
    /// <summary>True = a camera beside the ✕ that saves the card as a picture (<see cref="SavePicture"/>).</summary>
    protected virtual bool HasPicture => false;
    /// <summary>The camera was pressed: the card saves what <see cref="ComposePicture"/> gives.</summary>
    protected virtual void SavePicture() { }
    /// <summary>Called after every repaint - the place to re-align owned overlay windows.</summary>
    protected virtual void OnRendered() { }
    /// <summary>The content zone under the cursor, for hover painting.</summary>
    protected int HotZone => _hotZone;
    protected void Rerender() => Render();

    // ---------------- mouse ----------------
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hotBtn == -1 && _hotZone == -1) return;
        _hotBtn = _hotZone = -1;
        Render();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && _hotBtn == -1 && _hotZone == -1 && _cardRect.Contains(e.Location))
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
                Location = new Point(Location.X + dx, Location.Y + dy);
            }
            return;
        }
        int hot = -1;
        for (int i = 0; i < _btn.Length; i++) if (_btn[i].Contains(e.Location)) hot = i;
        int zone = hot >= 0 ? -1 : ContentHit(e.Location);
        Cursor = hot >= 0 || zone >= 0 ? Cursors.Hand : _cardRect.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
        if (hot != _hotBtn || zone != _hotZone) { _hotBtn = hot; _hotZone = zone; Render(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        bool wasDrag = _drag && _dragMoved;
        _drag = false;
        if (wasDrag) return;
        // The zone by the point of this click, not the number remembered from the last mouse move:
        // a card that re-lays itself out after a click (the next page of a list) gives the same
        // number to another zone, and a second click without a move would act on that one.
        int zone = _hotBtn >= 0 ? -1 : ContentHit(e.Location);
        if (zone >= 0)
        {
            ContentClick(zone);
            if (!IsDisposed && IsHandleCreated)
            {
                int now = ContentHit(e.Location);
                if (now != _hotZone) { _hotZone = now; Render(); }
            }
            return;
        }
        switch (_hotBtn)
        {
            case 0: Ack(); return;
            case 1: Later(); return;
            case 2: Close(); return;
            case 3: AuxClick(); return;
            case 4: SavePicture(); return;
        }
    }

    /// <summary>The card as a picture to send: its header, texts and content on a solid ground, without anything to click. The caller disposes it.</summary>
    internal Bitmap ComposePicture()
    {
        try { return DrawCard(picture: true); }
        finally { Render(); }   // the card on the screen gets its own measures back
    }

    // ---------------- render ----------------
    private void Render()
    {
        if (!IsHandleCreated) return;
        using var bmp = Compose();
        if (Width != bmp.Width || Height != bmp.Height)
        {
            Size = new Size(bmp.Width, bmp.Height);
            KeepOnScreen();
        }
        Push(bmp);
        PlaceFields();
        OnRendered();
    }

    /// <summary>
    /// A card that changed its size (a status line appeared, a list turned a page) after it was
    /// dragged near an edge is moved back inside the working area of its screen, so its buttons
    /// stay in reach. A card that stands on no screen at all is left where it is: the preview
    /// tool keeps its cards far off screen on purpose, and nothing may bring them onto it.
    /// </summary>
    private void KeepOnScreen()
    {
        if (!Visible) return;
        var wa = Screen.FromControl(this).WorkingArea;
        if (!wa.IntersectsWith(Bounds)) return;
        var at = PlaceWithin(Bounds, wa);
        if (at != Location) Location = at;
    }

    /// <summary>Where a window of these bounds stands so that it is inside the area; its top-left corner wins when it is larger than the area.</summary>
    internal static Point PlaceWithin(Rectangle bounds, Rectangle area) =>
        new(Math.Max(area.Left, Math.Min(bounds.Left, area.Right - bounds.Width)), Math.Max(area.Top, Math.Min(bounds.Top, area.Bottom - bounds.Height)));

    // The last resort for a card taller than the working area of its screen (a very low screen at
    // a large scale, a long language, a status line on top): a card has no scroll bar, so it is
    // drawn smaller, down to a little over half, until it fits. Every card tries its full size
    // first, each time it is composed.
    private float _fit = 1f;
    private int _fitPass;

    private Bitmap Compose() => DrawCard(picture: false);

    private Bitmap DrawCard(bool picture)
    {
        if (_fitPass == 0) _fit = 1f;
        float dpi; dpi = Dpi.Of(this);
        float k = dpi / 96f * _fit;
        _k = k;
        int Ce(float v) => (int)Math.Ceiling(v);

        int pad = picture ? 0 : Ce(14 * k);          // transparent margin (shadow lives here)
        int W = Ce(CardWidth * k);
        int railW = Ce(5 * k);
        int r = Ce(12 * k);
        int cx = railW + Ce((15 + SideInset) * k);
        int cw = W - cx - Ce((18 + SideInset) * k);
        int iconS = Ce(HeadingIconSize * k), iconW = iconS == 0 ? 0 : iconS + Ce(12 * k);   // the texts beside it start this much further right

        using var wordF = Dpi.Font("Segoe UI", 11.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var scanF = Dpi.Font("Consolas", 10.5f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var titleF = Dpi.Font("Segoe UI", 17f * k, FontStyle.Bold, GraphicsUnit.Pixel);
        // 15 px Semibold, not 13.5 px Regular: the card is a per-pixel layered window, so its text
        // gets grey-scale anti-aliasing only (no ClearType on a transparent bitmap), and the thin
        // strokes of a Regular face read as shimmering at 125-150 % (owner, 2026-10-29). The heavier
        // face stays crisp; the card grows with the text as before (RENDERING 11).
        using var bodyF = Dpi.Font("Segoe UI Semibold", 15f * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var btnF = Dpi.Font("Segoe UI", ButtonFontPx * k, FontStyle.Bold, GraphicsUnit.Pixel);

        // measure the body first - the card grows with the text (and with the language)
        int yHdr = Ce(14 * k), hHdr = Ce(24 * k);
        int hBtnPad = Ce((ButtonFontPx - 13f) * k);   // a larger button font gets a taller button
        int yTitle = yHdr + hHdr + Ce(8 * k);
        int hTitle, hBody, hContent, hBtn = Ce(34 * k) + hBtnPad;
        using (var probeBmp = new Bitmap(1, 1))
        using (var probe = Graphics.FromImage(probeBmp))
        {
            probe.TextRenderingHint = TextRenderingHint.AntiAlias;
            // the heading wraps like the body: an announcement title of a hundred characters ran
            // past the card's right edge when it was drawn as one line (issue #348)
            hTitle = Ce(probe.MeasureString(_heading, titleF, cw - iconW + Ce(2 * k)).Height);
            hBody = Math.Max(_body.Length == 0 ? 0 : Ce(probe.MeasureString(_body, bodyF, cw - iconW).Height), iconS - hTitle - Ce(8 * k));
            // everything of the card but the content block, with the gap above it and the shadow margins
            long rest = yTitle + hTitle + Ce(8 * k) + hBody + Ce(14 * k) + Ce(14 * k) + hBtn + Ce(14 * k) + pad * 2;
            ContentRoom = (int)Math.Clamp(WorkAreaHeight() - rest, 0, int.MaxValue);
            hContent = MeasureContent(probe, k, cw);
        }
        int yBody = yTitle + hTitle + Ce(8 * k);
        int yContent = yBody + hBody + (hContent > 0 ? Ce(14 * k) : 0);
        int yBtns = yContent + hContent + Ce(14 * k);
        int H = picture ? yBtns + Ce(4 * k) : yBtns + hBtn + Ce(14 * k);

        long room = WorkAreaHeight();
        if (!picture && H + pad * 2 > room && room > 0 && _fit > 0.56f && _fitPass < 3)
        {
            _fit = Math.Max(0.55f, _fit * room / (H + pad * 2) * 0.98f);
            _fitPass++;
            try { return Compose(); }
            finally { _fitPass--; }
        }

        var bmp = new Bitmap(W + pad * 2, H + pad * 2, PixelFormat.Format32bppArgb);
        bmp.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.Clear(Color.Transparent);
        g.TranslateTransform(pad, pad);

        // card outline: square left corners, rounded right ones (the session-card shape, no tail)
        using var path = new GraphicsPath();
        path.StartFigure();
        path.AddLine(0, 0, W - r, 0);
        path.AddArc(W - 2 * r, 0, 2 * r, 2 * r, 270, 90);
        path.AddLine(W, r, W, H - r);
        path.AddArc(W - 2 * r, H - 2 * r, 2 * r, 2 * r, 0, 90);
        path.AddLine(W - r, H, 0, H);
        path.CloseFigure();

        // soft shadow: a few expanded low-alpha strokes (GDI+ has no blur)
        for (int i = picture ? 0 : 4; i >= 1; i--)
        {
            using var sp = new Pen(Color.FromArgb(7 * i, 0, 0, 0), i * 2.6f * k) { LineJoin = LineJoin.Round };
            using var m = new Matrix(); m.Translate(0, 1.5f * k);
            using var sh = (GraphicsPath)path.Clone();
            sh.Transform(m);
            g.DrawPath(sp, sh);
        }

        using (var bb = new SolidBrush(picture ? Color.FromArgb(255, Bg) : Bg)) g.FillPath(bb, path);
        using (var bp = new Pen(Color.FromArgb(26, 243, 247, 255), Math.Max(1f, 1f * k)))
            g.DrawPath(bp, path);

        // rail: cyan→violet, flush with the square left edge
        using (var lg = new LinearGradientBrush(new RectangleF(0, 0, railW, H), Cyan, Violet, LinearGradientMode.Vertical))
            g.FillRectangle(lg, new RectangleF(0, 0, railW, H));

        // ---- header: ghost + wordmark, amber scan tag (a warning, not a session) ----
        int gs = Ce(21 * k);
        TrayIconFactory.DrawGhost(g, cx, yHdr + (hHdr - gs) / 2f, gs, Cyan, Color.FromArgb(0x0A, 0x0D, 0x14));
        using var whiteB = new SolidBrush(White);
        using var cyanB = new SolidBrush(Cyan);
        float wx = cx + gs + 6 * k, wy = yHdr + (hHdr - wordF.GetHeight(g)) / 2f;
        g.DrawString("Ghost", wordF, whiteB, wx, wy);
        float ghostW = g.MeasureString("Ghost", wordF, PointF.Empty, StringFormat.GenericTypographic).Width;
        g.DrawString("Deck", wordF, cyanB, wx + ghostW + 1 * k, wy);
        int xs = Ce(20 * k), cam = HasPicture ? Ce(26 * k) : 0;   // the ✕ and the camera, reserved right of the scan tag
        using (var scanB = new SolidBrush(Color.FromArgb(200, Amber)))
        {
            var sz = g.MeasureString(_scanTag, scanF);
            g.DrawString(_scanTag, scanF, scanB, picture ? cx + cw - sz.Width : cx + cw - sz.Width - xs - 8 * k - (cam > 0 ? cam + 6 * k : 0), yHdr + (hHdr - sz.Height) / 2f);
        }

        // ---- heading + body ----
        g.DrawString(_heading, titleF, whiteB, new RectangleF(cx + iconW - 2 * k, yTitle, cw - iconW + 2 * k, hTitle + 2 * k));
        using (var ib = new SolidBrush(Ink))
            g.DrawString(_body, bodyF, ib, new RectangleF(cx + iconW, yBody, cw - iconW, hBody + 4 * k));
        if (iconS > 0) PaintHeadingIcon(g, new Rectangle(cx, yTitle + Ce(1 * k), iconS, iconS));

        if (hContent > 0) PaintContent(g, k, new Rectangle(cx, yContent, cw, hContent), new Point(pad, pad));

        if (picture) return bmp;

        // ---- buttons: [accent action]  [later], right-aligned ----
        // An empty later label means an acknowledge-only card (results, errors): the second
        // button is skipped entirely rather than drawn as an empty pill.
        string ackTxt = _ackLabel, laterTxt = _laterLabel;
        int padX = Ce(14 * k), bgap = Ce(8 * k);
        int wAck = Ce(g.MeasureString(ackTxt, btnF).Width) + padX * 2;
        int wLater = laterTxt.Length == 0 ? 0 : Ce(g.MeasureString(laterTxt, btnF).Width) + padX * 2;
        int xLater = cx + cw - wLater, xAck = (wLater == 0 ? cx + cw : xLater - bgap) - wAck;
        void Button(int i, int bx, int bw, string text, Color? tint)
        {
            var rc = new Rectangle(bx, yBtns, bw, hBtn);
            _btn[i] = new Rectangle(rc.X + pad, rc.Y + pad, rc.Width, rc.Height);   // window coords
            bool hot = _hotBtn == i;
            using var fb = new SolidBrush(Color.FromArgb(hot ? 34 : 13, 255, 255, 255));
            using var rp = RoundPath(rc, Ce(8 * k));
            g.FillPath(fb, rp);
            Color edge = tint is { } t ? Color.FromArgb(hot ? 255 : 130, t) : Color.FromArgb(hot ? 90 : 36, 243, 247, 255);
            using var op = new Pen(edge, 1f);
            g.DrawPath(op, rp);
            using var tb = new SolidBrush(tint ?? (hot ? White : Ink));
            var sz = g.MeasureString(text, btnF);
            g.DrawString(text, btnF, tb, rc.X + (rc.Width - sz.Width) / 2f, rc.Y + (rc.Height - sz.Height) / 2f);
        }
        Button(0, xAck, wAck, ackTxt, AckColor);
        if (wLater > 0) Button(1, xLater, wLater, laterTxt, null);
        else _btn[1] = Rectangle.Empty;
        string auxTxt = AuxLabel;
        if (auxTxt.Length > 0) Button(3, cx, Ce(g.MeasureString(auxTxt, btnF).Width) + padX * 2, auxTxt, AuxColor);
        else _btn[3] = Rectangle.Empty;

        // small ✕ top-right (= Later)
        var xr = new Rectangle(W - xs - Ce(10 * k), yHdr + (hHdr - xs) / 2, xs, xs);
        _btn[2] = new Rectangle(xr.X + pad, xr.Y + pad, xr.Width, xr.Height);
        using (var xp = new Pen(_hotBtn == 2 ? White : Muted, Math.Max(1.2f, 1.5f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(xp, xr.X + xr.Width * .28f, xr.Y + xr.Height * .28f, xr.X + xr.Width * .72f, xr.Y + xr.Height * .72f);
            g.DrawLine(xp, xr.X + xr.Width * .72f, xr.Y + xr.Height * .28f, xr.X + xr.Width * .28f, xr.Y + xr.Height * .72f);
        }

        // the camera left of it, in a button's frame: a line drawing alone reads as an ornament of the header
        _btn[4] = Rectangle.Empty;
        if (cam > 0)
        {
            bool hot = _hotBtn == 4;
            var cr = new Rectangle(xr.X - Ce(6 * k) - cam, yHdr + (hHdr - cam) / 2, cam, cam);
            _btn[4] = new Rectangle(cr.X + pad, cr.Y + pad, cr.Width, cr.Height);
            using (var rp = RoundPath(cr, Ce(7 * k)))
            using (var fb = new SolidBrush(Color.FromArgb(hot ? 34 : 13, 255, 255, 255)))
            using (var op = new Pen(Color.FromArgb(hot ? 255 : 130, Cyan), 1f))
            {
                g.FillPath(fb, rp);
                g.DrawPath(op, rp);
            }
            Ui.DrawCamera(g, cr, hot ? White : Cyan, Math.Max(1.2f, 1.4f * k));
        }

        _cardRect = new Rectangle(pad, pad, W, H);
        return bmp;
    }

    private protected static GraphicsPath RoundPath(RectangleF r, int radius)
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

    /// <summary>Windows took the card's picture: it is on the screen, not only an open window without one.</summary>
    internal bool Drawn { get; private set; }

    private void Push(Bitmap bmp)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hbmp);
        try
        {
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var dst = new POINT(Left, Top);
            var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            Drawn = UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref bf, 2);
        }
        finally { SelectObject(mem, old); DeleteObject(hbmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }
}
