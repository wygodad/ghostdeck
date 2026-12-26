using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>
/// The graphics mode as one wide bar under the profile tiles of the Scenarios tab: a heading,
/// three segments from "performance" to "battery life" (the dedicated card, hybrid, the
/// integrated card), each with its small picture, and the two words under the ends. The mode
/// the laptop is in is marked; a click on another asks first (GpuSwitchHub). Two looks: plain,
/// in the colours of the page, and over a colour run from red to blue. Corners are rounded like
/// the page's other cards. One drawn control; colours are read from <see cref="Theme"/> while
/// painting.
/// </summary>
internal sealed class GpuModeBar : Control
{
    private static readonly Font FHead = Dpi.Font("Segoe UI", 9.5f, FontStyle.Bold);
    private static readonly Font FNote = Dpi.Font("Segoe UI", 9f);
    private static readonly Font FSeg = Dpi.Font("Segoe UI Semibold", 10.5f);
    private const TextFormatFlags Plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private List<GpuMode> _modes = new();
    private GpuMode? _current, _waiting;
    private bool _can, _gradient;
    private int _hot = -1;
    private readonly List<Rectangle> _segs = new();

    /// <summary>A segment other than the present mode was clicked while switching is possible.</summary>
    public event Action<GpuMode>? Picked;

    /// <summary>The small pair of swatches at the right of the heading was clicked: the other look is wanted.</summary>
    public event Action? LookToggled;

    private Rectangle _lookZone;
    private bool _lookHot;
    private readonly ToolTip _tip = new();

    public GpuModeBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
    }

    /// <param name="modes">The modes the laptop offers; they are shown from the dedicated card to the integrated one.</param>
    public void Set(IReadOnlyList<GpuMode> modes, GpuMode? current, GpuMode? waiting, bool canSwitch, bool gradient)
    {
        _modes = new[] { GpuMode.Discrete, GpuMode.Hybrid, GpuMode.Integrated }.Where(modes.Contains).ToList();
        _current = current; _waiting = waiting; _can = canSwitch; _gradient = gradient;
        Invalidate();
    }

    private int S(float v) => (int)Math.Ceiling(v * Dpi.Of(this) / 96f);
    private int HeadH => Math.Max(Math.Max(FHead.Height, FNote.Height), S(18));

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
    private int SegH => Math.Max(S(46), FSeg.Height + S(22));

    /// <summary>The height the bar takes: the heading, the segments, the two words under them.</summary>
    public int PreferredHeight => HeadH + S(8) + SegH + S(6) + FNote.Height;

    private bool Clickable(int i) => _can && i >= 0 && i < _modes.Count && _modes[i] != _current;

    private int SegAt(Point p)
    {
        for (int i = 0; i < _segs.Count; i++) if (_segs[i].Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hot = SegAt(e.Location);
        if (!Clickable(hot)) hot = -1;
        bool look = _lookZone.Contains(e.Location);
        Cursor = hot >= 0 || look ? Cursors.Hand : Cursors.Default;
        if (look != _lookHot)
        {
            _lookHot = look;
            // the swatches say what they are only under the cursor: there is no room for words beside them
            if (look) _tip.Show(string.Format(Lang.T("gs_bar_gradient"), Lang.T("tab_scenarios")), this, _lookZone.Left, _lookZone.Bottom + S(6));
            else _tip.Hide(this);
            Invalidate();
        }
        if (hot != _hot) { _hot = hot; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_lookHot) { _lookHot = false; _tip.Hide(this); Invalidate(); }
        if (_hot != -1) { _hot = -1; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (_lookZone.Contains(e.Location)) { LookToggled?.Invoke(); return; }
        int i = SegAt(e.Location);
        if (Clickable(i)) Picked?.Invoke(_modes[i]);
    }

    private static LinearGradientBrush ColourRun(Rectangle r) => new(r, Color.Black, Color.Black, LinearGradientMode.Horizontal)
    {
        // performance (red) to battery life (blue), deep enough for white text on every part
        InterpolationColors = new ColorBlend
        {
            Colors = new[] { Color.FromArgb(0xB4, 0x2C, 0x48), Color.FromArgb(0x6A, 0x3C, 0xB8), Color.FromArgb(0x2C, 0x4C, 0xC8) },
            Positions = new[] { 0f, 0.5f, 1f },
        },
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        _segs.Clear();
        if (_modes.Count == 0) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // The heading. At its right end two small swatches, plain and colour run: the look in use
        // is framed, a click takes the other. The note stands left of them when it fits on the line.
        string head = Lang.Upper(GpuSwitchInfo.TitleMux), note = Lang.T("gs_bar_note");
        int headW = TextRenderer.MeasureText(head, FHead, Size.Empty, Plain).Width, noteW = TextRenderer.MeasureText(note, FNote, Size.Empty, Plain).Width;
        TextRenderer.DrawText(g, head, FHead, new Rectangle(S(2), 0, headW + S(4), HeadH), Theme.Accent, Plain | TextFormatFlags.VerticalCenter);
        int sw = S(22), sh = S(14), sgap = S(5);
        _lookZone = new Rectangle(Width - sw * 2 - sgap - S(2), (HeadH - sh) / 2 - S(2), sw * 2 + sgap + S(2), sh + S(4));
        for (int i = 0; i < 2; i++)
        {
            var sr = new Rectangle(_lookZone.X + i * (sw + sgap), (HeadH - sh) / 2, sw, sh);
            using var sp = Theme.RoundRect(sr, S(4));
            if (i == 1) { using var run = ColourRun(sr); g.FillPath(run, sp); }
            else { using var plain = new SolidBrush(Theme.Card); g.FillPath(plain, sp); }
            bool used = _gradient == (i == 1);
            using var edge = new Pen(used ? Theme.Accent : _lookHot ? Theme.Text : Theme.Faint, used ? 1.6f : 1f);
            g.DrawPath(edge, sp);
        }
        if (headW + noteW + S(36) <= _lookZone.Left)
            TextRenderer.DrawText(g, note, FNote, new Rectangle(_lookZone.Left - noteW - S(14), 0, noteW + S(2), HeadH), Theme.Muted, Plain | TextFormatFlags.VerticalCenter);

        var track = new Rectangle(0, HeadH + S(8), Width - 1, SegH);
        using (var path = Theme.RoundRect(track, S(8)))
        {
            if (_gradient)
            {
                using var run = ColourRun(track);
                g.FillPath(run, path);
            }
            else
            {
                using var fill = new SolidBrush(Theme.Card);
                g.FillPath(fill, path);
                using var edge = new Pen(Theme.Border);
                g.DrawPath(edge, path);
            }
        }

        int pad = S(4), n = _modes.Count, segW = (track.Width - pad * 2 - pad * (n - 1)) / n, icon = S(22), gap = S(8);
        // the full names where every one fits beside its picture, the one-word names otherwise
        bool full = _modes.All(m => TextRenderer.MeasureText(GpuSwitchInfo.ModeName(m), FSeg, Size.Empty, Plain).Width + icon + gap + S(16) <= segW);
        for (int i = 0; i < n; i++)
        {
            var mode = _modes[i];
            var r = new Rectangle(track.X + pad + i * (segW + pad), track.Y + pad, segW, track.Height - pad * 2);
            _segs.Add(r);
            bool now = mode == _current, next = !now && mode == _waiting, hot = i == _hot;
            using (var path = Theme.RoundRect(r, S(6)))
            {
                if (_gradient)
                {
                    if (now) { using var b = new SolidBrush(Color.FromArgb(0x0C, 0x0F, 0x16)); g.FillPath(b, path); }
                    else if (hot) { using var b = new SolidBrush(Color.FromArgb(46, 255, 255, 255)); g.FillPath(b, path); }
                    if (next) { using var pen = new Pen(Theme.Amber, 1.6f); g.DrawPath(pen, path); }
                }
                else
                {
                    if (now || hot) { using var b = new SolidBrush(Theme.AccentSoft); g.FillPath(b, path); }
                    if (now || next || hot) { using var pen = new Pen(next ? Theme.Amber : Theme.Accent, now || next ? 1.6f : 1f); g.DrawPath(pen, path); }
                }
            }
            string name = full ? GpuSwitchInfo.ModeName(mode) : GpuSwitchInfo.ShortName(mode);
            int nameW = TextRenderer.MeasureText(name, FSeg, Size.Empty, Plain).Width;
            int x = r.X + Math.Max(S(6), (r.Width - icon - gap - nameW) / 2);
            bool dim = !now && !Clickable(i);   // a mode that cannot be chosen now is read, not offered
            Color ink = _gradient ? Color.White : dim ? Theme.Muted : Theme.Text;
            Color pic = _gradient ? Color.White : dim ? Theme.Muted : GpuModeIcons.ColorOf(mode);
            GpuModeIcons.Draw(g, new RectangleF(x, r.Y + (r.Height - icon) / 2f, icon, icon), mode, pic);
            TextRenderer.DrawText(g, name, FSeg, new Rectangle(x + icon + gap, r.Y, Math.Max(1, r.Right - x - icon - gap), r.Height), ink,
                Plain | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        // the two ends of the scale
        int capY = track.Bottom + S(6);
        string perf = Lang.T("gs_cap_perf"), batt = Lang.T("gs_cap_batt");
        int battW = TextRenderer.MeasureText(batt, FNote, Size.Empty, Plain).Width;
        TextRenderer.DrawText(g, perf, FNote, new Rectangle(S(10), capY, Width / 2, FNote.Height), Theme.Muted, Plain);
        TextRenderer.DrawText(g, batt, FNote, new Rectangle(Width - battW - S(10), capY, battW + S(2), FNote.Height), Theme.Muted, Plain);
    }
}
