namespace GhostDeck;

/// <summary>How a line of a <see cref="GpuLinesCard"/> is marked.</summary>
public enum GpuLineTone { Plain, Good, Warn }

/// <summary>
/// A card that says a few separate things, one under another, each with a dot in its colour
/// (plain, good, to mind), and may end with one "do not show again" box. The cards of the
/// graphics mode switch are of this kind: what a switch will do, and what became of it.
/// </summary>
public class GpuLinesCard : GhostCardForm
{
    private const int ZoneCheck = 0;
    private readonly List<(string Text, GpuLineTone Tone)> _lines = new();
    private Rectangle _checkZone;
    private Font? _lineFont;
    private float _lineFontK;

    // The lines are the card's message, so they are set as large as a card's body text, not as
    // the smaller labels of an editor card (owner, 2026-12-26: the text was too small).
    private Font LineFont(float k)
    {
        if (_lineFont == null || _lineFontK != k)
        {
            _lineFont?.Dispose();
            _lineFont = Dpi.Font("Segoe UI Semibold", 15f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            _lineFontK = k;
        }
        return _lineFont;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _lineFont?.Dispose();
        base.Dispose(disposing);
    }

    public GpuLinesCard(string heading, string ackLabel, string laterLabel)
        : base("//GPU-SWITCH", heading, "", ackLabel, laterLabel, () => { }) { }

    protected void Line(string text, GpuLineTone tone = GpuLineTone.Plain) => _lines.Add((text, tone));
    protected void ClearLines() => _lines.Clear();

    /// <summary>The label of the box under the lines; null = no box.</summary>
    protected string? CheckLabel { get; set; }
    public bool Checked { get; private set; }

    protected override int CardWidth => 600;
    protected override float ButtonFontPx => 14f;

    private static int Ce(float v) => (int)Math.Ceiling(v);

    protected override int MeasureContent(Graphics g, float k, int width)
    {
        var font = LineFont(k);
        int textW = width - Ce(20 * k), h = 0;
        foreach (var (text, _) in _lines) h += Ce(g.MeasureString(text, font, textW).Height) + Ce(9 * k);
        if (CheckLabel != null) h += Ce(8 * k) + Ce(Math.Max(18 * k, font.GetHeight(g)));
        return Math.Max(0, h - (CheckLabel == null ? Ce(9 * k) : 0));
    }

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        var font = LineFont(k);
        int y = area.Y, textX = area.X + Ce(20 * k), textW = area.Width - Ce(20 * k);
        float lineH = font.GetHeight(g), dot = 7 * k;
        foreach (var (text, tone) in _lines)
        {
            Color c = tone switch { GpuLineTone.Good => Color.FromArgb(0x61, 0xE7, 0xA4), GpuLineTone.Warn => Amber, _ => Ink };
            using var b = new SolidBrush(c);
            using var db = new SolidBrush(tone == GpuLineTone.Plain ? Muted : c);
            g.FillEllipse(db, area.X + 3 * k, y + (lineH - dot) / 2f + 1 * k, dot, dot);
            int h = Ce(g.MeasureString(text, font, textW).Height);
            g.DrawString(text, font, b, new RectangleF(textX, y, textW, h + 2 * k));
            y += h + Ce(9 * k);
        }
        _checkZone = Rectangle.Empty;
        if (CheckLabel != null)
        {
            y += Ce(8 * k);
            int box = Ce(16 * k), rowH = Ce(Math.Max(18 * k, lineH));
            var br = new Rectangle(area.X, y + (rowH - box) / 2, box, box);
            using (var path = RoundPath(br, Ce(3 * k)))
            {
                using var fill = new SolidBrush(Checked ? Fill : FieldBg);
                g.FillPath(fill, path);
                using var edge = new Pen(Checked ? Fill : HotZone == ZoneCheck ? White : Muted, 1f);
                g.DrawPath(edge, path);
            }
            if (Checked)
            {
                using var tick = new Pen(Color.White, Math.Max(1.6f, 1.8f * k)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
                g.DrawLines(tick, new[] { new PointF(br.X + box * 0.24f, br.Y + box * 0.52f), new PointF(br.X + box * 0.43f, br.Y + box * 0.70f), new PointF(br.X + box * 0.76f, br.Y + box * 0.32f) });
            }
            using var lb = new SolidBrush(HotZone == ZoneCheck || Checked ? White : Muted);
            using var mid = new StringFormat { LineAlignment = StringAlignment.Center };
            float labelW = g.MeasureString(CheckLabel, font).Width;
            g.DrawString(CheckLabel, font, lb, new RectangleF(br.Right + 8 * k, y, area.Right - br.Right - 8 * k, rowH), mid);
            _checkZone = new Rectangle(area.X + origin.X, y + origin.Y, Math.Min(area.Width, Ce(box + 8 * k + labelW)), rowH);
        }
    }

    protected override int ContentHit(Point p) => !_checkZone.IsEmpty && _checkZone.Contains(p) ? ZoneCheck : -1;

    protected override void ContentClick(int zone)
    {
        if (zone != ZoneCheck) return;
        Checked = !Checked;
        Rerender();
    }
}

/// <summary>
/// The question before a switch: what the laptop will do, which displays may stay dark in the
/// mode asked for, whether the power adapter is in, and the recovery key where the system drive
/// is encrypted. The amber button starts the switch; without the adapter it does nothing and
/// the line about it says why.
/// </summary>
public sealed class GpuSwitchConfirmForm : GpuLinesCard
{
    private readonly GpuMode _target;
    private readonly Func<bool> _onAc;
    private readonly bool _encrypted;
    private readonly Action _go;

    public GpuSwitchConfirmForm(GpuMode target, Func<bool> onAc, bool driveMayBeEncrypted, Action go)
        : base(string.Format(Lang.T("gw_title"), GpuSwitchInfo.ModeName(target)), Lang.T("gw_go"), Lang.T("gen_cancel"))
    {
        _target = target;
        _onAc = onAc;
        _encrypted = driveMayBeEncrypted;
        _go = go;
        BuildLines();
    }

    protected override Color AckColor => Amber;

    private void BuildLines()
    {
        ClearLines();
        Line(Lang.T("gw_l_shutdown"));
        Line(Lang.T("gw_l_twice"));
        if (_target == GpuMode.Discrete) Line(Lang.T("gw_l_discrete"));
        else if (_target == GpuMode.Integrated) Line(Lang.T("gw_l_integrated"));
        if (_onAc()) Line(Lang.T("gw_l_ac_ok"), GpuLineTone.Good); else Line(Lang.T("gw_l_ac_no"), GpuLineTone.Warn);
        if (_encrypted) Line(Lang.T("gw_l_key"), GpuLineTone.Warn);
    }

    protected override bool Acknowledge()
    {
        if (!_onAc())
        {
            BuildLines();     // the adapter line turns amber and stays: the card does not close
            Rerender();
            return false;
        }
        _go();
        return true;
    }
}

/// <summary>
/// What the program found about the last switch when it started. "It worked" carries the report
/// button and the "do not show again" box; the other findings say plainly what happened and
/// where to look.
/// </summary>
public sealed class GpuSwitchResultForm : GpuLinesCard
{
    private readonly bool _worked;
    private readonly bool _canReport;
    private readonly Action _report;
    private readonly Action<bool> _closed;

    /// <param name="closed">Called once when the card closes, with the state of "do not show again".</param>
    /// <param name="progress">How far this laptop's own full test has got, with the switch just made counted in.</param>
    /// <param name="lastOne">This switch was the one that completed the full test. A switch made after the test is complete is not.</param>
    public GpuSwitchResultForm(GpuStartReport report, bool boardConfirmed, Action sendReport, Action<bool> closed, GpuProgress? progress = null, bool lastOne = false)
        : base(Lang.T(report.Kind switch
        {
            GpuStartKind.Applied => "ga_title_ok",
            GpuStartKind.Waiting => "ga_title_wait",
            _ => "ga_title_no",
        }), Lang.T(report.Kind == GpuStartKind.Applied ? "set_close" : "gen_ok"), "")
    {
        _worked = report.Kind == GpuStartKind.Applied;
        _report = sendReport;
        _closed = closed;
        string to = report.To is { } t ? GpuSwitchInfo.ModeName(t) : "?", now = report.Now is { } n ? GpuSwitchInfo.ModeName(n) : "?";
        // where to look and what to press, in the words the Settings page itself uses
        string where = string.Format(Lang.T("ga_where"), Lang.T("menu_settings"), Lang.T("set_sub_lab"), Lang.T("gs_stay_btn"));
        switch (report.Kind)
        {
            case GpuStartKind.Applied:
                Line(string.Format(Lang.T("ga_ok"), to), GpuLineTone.Good);
                // the full test, one step further: what is done, and what the rest of the way opens
                bool complete = progress is { Complete: true };
                string scenarios = Lang.T("tab_scenarios"), dashboard = Lang.T("tab_dashboard");
                if (progress is { Total: > 0 } p)
                {
                    Line(string.Format(Lang.T("ga_progress"), p.Done, p.Total));
                    // "that was the last direction" is said once, by the switch that was it; one
                    // made after the test is complete only shows the count
                    if (!boardConfirmed && lastOne)
                        Line(string.Format(Lang.T("ga_complete"), scenarios, dashboard), GpuLineTone.Good);
                    else if (!boardConfirmed && !complete)
                        Line(string.Format(Lang.T("ga_progress_left"), scenarios, dashboard));
                }
                // the report is for a laptop that has been through every direction: asked for on the
                // card of the last one, and offered there (later it is on the Settings card)
                if (!boardConfirmed && lastOne) Line(string.Format(Lang.T("gs_prog_send"), Lang.T("tab_models")));
                else if (!boardConfirmed && progress == null) Line(Lang.T("ga_first"));
                _canReport = lastOne;
                CheckLabel = Lang.T("ga_dont");
                break;
            case GpuStartKind.Waiting:
                // the same as was said when the switch stopped: a request that is only possibly
                // with the laptop is not shown as one that is saved and waits
                Line(GpuSwitchInfo.StopText(report.Stop, report.To) ?? string.Format(Lang.T("ga_waiting"), to), GpuLineTone.Warn);
                Line(where);
                break;
            case GpuStartKind.NotApplied:
                Line(string.Format(Lang.T("ga_not_applied"), now, to), GpuLineTone.Warn);
                Line(where);
                break;
            case GpuStartKind.InterruptedPending:
                Line(Lang.T("ga_interrupted"), GpuLineTone.Warn);
                Line(where);
                break;
            default:
                Line(Lang.T("ga_mismatch"), GpuLineTone.Warn);
                Line(where);
                break;
        }
    }

    protected override string AuxLabel => _worked && _canReport ? Lang.T("gs_report_btn") : "";
    protected override Color AuxColor => Cyan;
    protected override void AuxClick() => _report();

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        _closed(Checked);
    }
}
