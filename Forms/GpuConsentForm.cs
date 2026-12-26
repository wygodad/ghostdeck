namespace GhostDeck;

/// <summary>
/// The card that turns the graphics mode switch on. One click is not enough here: the owner
/// reads the safety guide (inside GhostDeck or as a file), has the recovery bundle made, turns
/// on every acknowledgement and types the phrase. Only then does the amber button do anything.
/// Nothing on this card writes to the laptop; it only records the consent.
/// </summary>
public sealed class GpuConsentForm : ScrollCardForm
{
    public sealed record Bundle(string? Dir, string? Hash, DateTime Utc, string? Error);

    private const int ZoneGuideHere = 0, ZoneGuideFile = 1, ZoneBundle = 2, ZoneField = 3, ZoneAck = 10;

    private enum Kind { Block, Title, Done, Button, Note, Ack, Plain, Chip, Field, Error }

    // One piece of the content, placed from the content's top-left corner.
    private readonly record struct Item(Kind Kind, Rectangle Area, int Zone = -1, string Text = "", bool Flag = false);

    private readonly Func<bool> _openGuide;
    private readonly Func<IWin32Window, Bundle> _createBundle;
    private readonly Action<Bundle> _onEnabled;
    private readonly string[] _ackKeys;
    private readonly bool[] _acks;
    private readonly List<(int Zone, Rectangle Area)> _zones = new();

    private bool _guideOpened;
    private Bundle? _bundle;
    private string? _error;
    private CardTextHost? _host;
    private Rectangle _textRect;

    public GpuConsentForm(bool boardConfirmed, bool driveMayBeEncrypted,
                          Func<bool> openGuide, Func<IWin32Window, Bundle> createBundle, Action<Bundle> onEnabled)
        : base("//GPU-SWITCH", Lang.T("gc_title"), Lang.T("gc_body"), Lang.T("gc_enable"), Lang.T("gen_cancel"))
    {
        _openGuide = openGuide;
        _createBundle = createBundle;
        _onEnabled = onEnabled;
        var keys = new List<string> { "gc_ack_copied", "gc_ack_risk", "gc_ack_noundo", "gc_ack_power" };
        if (driveMayBeEncrypted) keys.Add("gc_ack_key");
        if (!boardConfirmed) keys.Add("gc_ack_first");   // a Linux live USB is advice in the guide, not a condition (owner, 2026-12-26)
        _ackKeys = keys.ToArray();
        _acks = new bool[_ackKeys.Length];
    }

    protected override int CardWidth => 620;
    protected override bool FocusFirstFieldOnOpen => false;
    protected override Color AckColor => Amber;   // turning this on asks for care
    private protected override CardScroll? ActiveScroll => null;

    protected override void CreateTextFields()
    {
        _host = AddTextField("", HorizontalAlignment.Left, () => _textRect);
        _host.Box.TextChanged += (_, _) => { if (_error != null) { _error = null; Rerender(); } };
    }

    protected override bool Acknowledge()
    {
        if (!_guideOpened || _bundle?.Dir == null || _acks.Any(a => !a) || !GpuConsent.PhraseOk(_host?.Box.Text))
        {
            _error = Lang.T("gc_missing");
            Rerender();
            return false;
        }
        _onEnabled(_bundle);
        return true;
    }

    private static int Ce(float v) => (int)Math.Ceiling(v);

    private static Font PhraseFont(float k) => Dpi.Font("Consolas", 14f * k, FontStyle.Bold, GraphicsUnit.Pixel);

    private string? BundleNote() =>
        _bundle?.Error is { } e ? string.Format(Lang.T("gc_bundle_failed"), e)
        : _bundle?.Dir is { } d ? d
        : null;

    // One plan for measuring and painting: every piece with its place, top to bottom.
    private List<Item> Plan(Graphics g, float k, int width, out int height)
    {
        var items = new List<Item>();
        int y = 0, gap = Ce(8 * k), padX = Ce(12 * k), padY = Ce(10 * k), btnH = ButtonH;
        string doneText = "\u2713  " + Lang.T("gc_done");
        int doneW = Ce(g.MeasureString(doneText, LabelFont).Width);

        // a step: its name with "done" at the right, its buttons under it, a note under those
        void Step(string title, bool done, (int Zone, string Text)[] buttons, string? note, bool noteIsError)
        {
            int innerW = width - padX * 2, top = y, cy = y + padY;
            int titleW = innerW - (done ? doneW + gap : 0);
            int titleH = Ce(g.MeasureString(title, LabelFont, titleW).Height);
            int block = items.Count;
            items.Add(default);   // the frame behind the step, known once its height is
            items.Add(new Item(Kind.Title, new Rectangle(padX, cy, titleW, titleH), Text: title));
            if (done) items.Add(new Item(Kind.Done, new Rectangle(padX, cy, innerW, titleH), Text: doneText));
            cy += titleH + gap;
            int bx = padX;
            foreach (var (zone, text) in buttons)
            {
                int bw = ButtonW(g, text);
                if (bx > padX && bx + bw > padX + innerW) { bx = padX; cy += btnH + Ce(6 * k); }   // a long language: the next button goes under
                items.Add(new Item(Kind.Button, new Rectangle(bx, cy, bw, btnH), zone, text, done));
                bx += bw + gap;
            }
            cy += btnH;
            if (note != null)
            {
                cy += Ce(6 * k);
                int nh = Ce(g.MeasureString(note, CaptionFont, innerW).Height);
                items.Add(new Item(Kind.Note, new Rectangle(padX, cy, innerW, nh), Text: note, Flag: noteIsError));
                cy += nh;
            }
            cy += padY;
            items[block] = new Item(Kind.Block, new Rectangle(0, top, width, cy - top), Flag: done);
            y = cy;
        }

        Step("1.  " + Lang.T("gc_step_guide"), _guideOpened,
            new[] { (ZoneGuideHere, Lang.T("gc_read_here")), (ZoneGuideFile, Lang.T("gc_open")) }, null, false);
        y += gap;
        Step("2.  " + Lang.T("gc_step_bundle"), _bundle?.Dir != null,
            new[] { (ZoneBundle, Lang.T("gc_create")) }, BundleNote(), _bundle?.Error != null);
        y += Ce(14 * k);

        int swW = Ce(44 * k), textW = width - swW - Ce(12 * k);
        for (int i = 0; i < _ackKeys.Length; i++)
        {
            int h = Ce(Math.Max(24 * k, g.MeasureString(Lang.T(_ackKeys[i]), LabelFont, textW).Height));
            items.Add(new Item(Kind.Ack, new Rectangle(0, y, width, h), ZoneAck + i));
            y += h + gap;
        }
        y += Ce(6 * k);

        // "Type ENABLE GPU SWITCH to continue": the phrase itself stands out as an amber chip, so it
        // is plain which words are to be typed; a piece that does not fit goes onto the next line
        string fmt = Lang.T("gc_type");
        int at = fmt.IndexOf("{0}", StringComparison.Ordinal);
        string pre = at < 0 ? fmt : fmt[..at].Trim(), post = at < 0 ? "" : fmt[(at + 3)..].Trim();
        using (var chipF = PhraseFont(k))
        {
            int lineH = Ce(Math.Max(LabelFont.GetHeight(g), chipF.GetHeight(g)) + 8 * k), x = 0;
            void Piece(Kind kind, string text, int w)
            {
                if (text.Length == 0) return;
                // a comma or a full stop right after the phrase stays with it, without a gap
                if (kind == Kind.Plain && x > 0 && !char.IsLetterOrDigit(text[0])) x -= Ce(5 * k);
                if (x > 0 && x + w > width) { x = 0; y += lineH + Ce(4 * k); }
                items.Add(new Item(kind, new Rectangle(x, y, w, lineH), Text: text));
                x += w + Ce(7 * k);
            }
            Piece(Kind.Plain, pre, Ce(g.MeasureString(pre, LabelFont).Width));
            Piece(Kind.Chip, GpuConsent.Phrase, Ce(g.MeasureString(GpuConsent.Phrase, chipF).Width + 14 * k));
            Piece(Kind.Plain, post, Ce(g.MeasureString(post, LabelFont).Width));
            y += lineH + gap;
        }

        items.Add(new Item(Kind.Field, new Rectangle(0, y, width, Ce(36 * k)), ZoneField));
        y += Ce(36 * k);
        if (_error != null)
        {
            y += gap;
            int eh = Ce(g.MeasureString(_error, LabelFont, width).Height);
            items.Add(new Item(Kind.Error, new Rectangle(0, y, width, eh), Text: _error));
            y += eh;
        }
        height = y + Ce(2 * k);
        return items;
    }

    protected override int MeasureContent(Graphics g, float k, int width)
    {
        Plan(g, k, width, out int height);
        return height;
    }

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        _zones.Clear();
        using var white = new SolidBrush(White);
        using var ink = new SolidBrush(Ink);
        using var muted = new SolidBrush(Muted);
        using var cyan = new SolidBrush(Cyan);
        using var amber = new SolidBrush(Amber);
        using var red = new SolidBrush(SoftRed);
        using var mid = new StringFormat { LineAlignment = StringAlignment.Center };
        using var right = new StringFormat { Alignment = StringAlignment.Far };
        using var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        foreach (var it in Plan(g, k, area.Width, out _))
        {
            var r = new Rectangle(area.X + it.Area.X, area.Y + it.Area.Y, it.Area.Width, it.Area.Height);
            switch (it.Kind)
            {
                case Kind.Block:
                {
                    using var path = RoundPath(r, Ce(8 * k));
                    using var fill = new SolidBrush(FieldBg);
                    g.FillPath(fill, path);
                    using var edge = new Pen(it.Flag ? Color.FromArgb(120, Cyan) : Color.FromArgb(40, 243, 247, 255), 1f);
                    g.DrawPath(edge, path);
                    break;
                }
                case Kind.Title: g.DrawString(it.Text, LabelFont, white, r); break;
                case Kind.Done: g.DrawString(it.Text, LabelFont, cyan, r, right); break;
                case Kind.Button:
                    // the button of a step that is still to do carries the accent
                    PaintButton(g, r, it.Text, HotZone == it.Zone, tint: it.Flag ? null : Cyan);
                    _zones.Add((it.Zone, Offset(r, origin)));
                    break;
                case Kind.Note: g.DrawString(it.Text, CaptionFont, it.Flag ? red : muted, r); break;
                case Kind.Ack:
                {
                    int i = it.Zone - ZoneAck;
                    int swW = Ce(44 * k), swH = Ce(24 * k), textX = r.X + swW + Ce(12 * k);
                    PaintSwitch(g, new Rectangle(r.X, r.Y + (r.Height - swH) / 2, swW, swH), _acks[i]);
                    g.DrawString(Lang.T(_ackKeys[i]), LabelFont, HotZone == it.Zone || _acks[i] ? white : ink,
                        new RectangleF(textX, r.Y, r.Right - textX, r.Height), mid);
                    _zones.Add((it.Zone, Offset(r, origin)));
                    break;
                }
                case Kind.Plain: g.DrawString(it.Text, LabelFont, ink, new RectangleF(r.X, r.Y, r.Width + Ce(4 * k), r.Height), mid); break;
                case Kind.Chip:
                {
                    using var path = RoundPath(r, Ce(6 * k));
                    using var fill = new SolidBrush(Color.FromArgb(34, Amber));
                    g.FillPath(fill, path);
                    using var edge = new Pen(Color.FromArgb(170, Amber), 1f);
                    g.DrawPath(edge, path);
                    using var chipF = PhraseFont(k);
                    g.DrawString(it.Text, chipF, amber, r, centre);
                    break;
                }
                case Kind.Field:
                {
                    var text = PaintField(g, r, IsFocused(_host), _error != null && !GpuConsent.PhraseOk(_host?.Box.Text));
                    _textRect = Offset(text, origin);
                    _zones.Add((it.Zone, Offset(r, origin)));
                    break;
                }
                case Kind.Error: g.DrawString(it.Text, LabelFont, red, r); break;
            }
        }
    }

    private static Rectangle Offset(Rectangle r, Point origin) => new(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height);

    protected override int ContentHit(Point p)
    {
        foreach (var (zone, area) in _zones)
            if (area.Contains(p)) return zone;
        return -1;
    }

    protected override void ContentClick(int zone)
    {
        if (zone == ZoneGuideHere)
        {
            using (var guide = new GpuGuideForm()) guide.ShowOver(this);
            _guideOpened = true;
        }
        else if (zone == ZoneGuideFile) _guideOpened |= _openGuide();
        else if (zone == ZoneBundle)
        {
            var made = _createBundle(this);
            if (made.Dir != null || made.Error != null) _bundle = made;   // a cancelled folder choice changes nothing
        }
        else if (zone == ZoneField) { FocusField(_host); return; }
        else if (zone >= ZoneAck && zone - ZoneAck < _acks.Length) _acks[zone - ZoneAck] = !_acks[zone - ZoneAck];
        _error = null;
        Rerender();
    }
}
