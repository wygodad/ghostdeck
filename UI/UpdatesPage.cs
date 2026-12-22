using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostDeck;

// =====================================================================
//  Updates
// =====================================================================
public sealed class UpdatesPage : ThemedPage
{
    private readonly Button _check = new();
    private readonly Button _install = new();
    private readonly Label _status = new();
    private readonly Label _lastChecked = new();
    private readonly ThinBar _bar = new();     // download progress, next to the status text
    private readonly FlowLayoutPanel _history = new();
    // A failed release fetch must not be terminal (it used to stick until app restart): _loaded
    // stays false, the tab retries on every entry, the error row gets a "Try again" button and
    // this timer re-checks on its own while the tab stays open.
    private readonly System.Windows.Forms.Timer _retry = new() { Interval = 30_000 };
    private bool _loaded;
    private bool _loading;
    private Updater.Result? _avail;   // newer release found by the last check

    /// <summary>Rounded progress bar (0..1), styled like the report wizard's capture bar.</summary>
    private sealed class ThinBar : Control
    {
        private float _value;
        public float Value { get => _value; set { _value = Math.Clamp(value, 0, 1); Invalidate(); } }
        public ThinBar() { DoubleBuffered = true; Size = new Size(320, 12); Visible = false; }   // dpi-ok: a progress strip without text
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Surface);
            var track = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var p = Theme.RoundRect(track, Height / 2f))
            {
                using var b = new SolidBrush(Theme.Card); g.FillPath(b, p);
                using var pen = new Pen(Theme.Border); g.DrawPath(pen, p);
            }
            if (_value > 0)
            {
                float w = Math.Max(Height, (Width - 1) * _value);
                var fr = new RectangleF(0, 0, w, Height - 1);
                using var p = Theme.RoundRect(fr, Height / 2f);
                using var b = new LinearGradientBrush(new RectangleF(0, 0, Width, Height),
                    ControlPaint.Light(Theme.Accent, 0.2f), Theme.Accent, 0f);
                g.FillPath(b, p);
            }
        }
    }

    public UpdatesPage(MainDeps d) : base(d)
    {
        // No outer scrolling: the release list has its own scroll panel and everything else is
        // fixed-height. With base AutoScroll on, a vertical bar appearing shrank ClientSize.Width
        // AFTER LayoutBits ran, the right-anchored children stuck out ~17 px and a horizontal
        // scrollbar popped up even though everything visually fit.
        AutoScroll = false;

        Ui.StylePrimary(_check);
        _check.Width = 150;
        _check.Click += async (_, _) => await CheckNow();

        Ui.StylePrimary(_install);
        _install.Width = 220;
        _install.Visible = false;
        _install.Click += async (_, _) => await InstallNow();
        Controls.Add(_install);
        Controls.Add(_bar);

        _status.AutoSize = true;
        _status.Font = Dpi.Font("Segoe UI", 10.5f);
        _lastChecked.Font = Dpi.Font("Segoe UI", 9.5f);
        _lastChecked.AutoSize = true;

        _history.FlowDirection = FlowDirection.TopDown;
        _history.WrapContents = false;
        _history.AutoScroll = true;
        _history.ClientSizeChanged += (_, _) => SetRowWidths();

        _retry.Tick += async (_, _) => { if (Visible && !_loaded) await LoadHistory(); };

        Controls.Add(_check);
        Controls.Add(_status);
        Controls.Add(_lastChecked);
        Controls.Add(_history);
        Resize += (_, _) => LayoutBits();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _retry.Dispose();
        base.Dispose(disposing);
    }

    public override async void OnEnter()
    {
        ApplyThemeText();   // texts first: the button widths follow them
        LayoutBits();
        // The previous in-app update stopped and the swap script kept this version: say which
        // step failed, once, until a check or an install writes a newer status over it.
        if (Updater.LastFailure != 0 && !_failureShown)
        {
            _failureShown = true;
            _status.ForeColor = Theme.Red;
            _status.Text = string.Format(Lang.T(Updater.FailureNeededHands(Updater.LastFailure) ? "upd_failed_manual" : "upd_failed_restored"), Updater.LastFailure);
            LayoutBits();
        }
        if (!_loaded) await LoadHistory();
    }

    private bool _failureShown;

    // Language can switch from the tray menu while this tab is visible - refresh the texts live.
    public override void LiveRefresh() { ApplyThemeText(); Invalidate(); }

    private string? _focusTag;   // release to auto-expand once the list is (or gets) loaded

    /// <summary>Deep link (Settings Start "What's new" / update chip): expand the given release's notes.</summary>
    public void FocusRelease(string? tag)
    {
        _focusTag = tag;
        TryFocusRelease();
    }

    private void TryFocusRelease()
    {
        if (_focusTag == null) return;
        foreach (Control c in _history.Controls)
            if (c is ReleaseRow rr && rr.MatchesTag(_focusTag))
            {
                rr.Expand();
                _history.ScrollControlIntoView(rr);
                _focusTag = null;
                return;
            }
    }

    public override void ApplyTheme()
    {
        base.ApplyTheme();
        Ui.StylePrimary(_check);
        Ui.StylePrimary(_install);
        ApplyThemeText();
    }

    // Texts live here (not in the ctor) so a language switched from the tray menu shows up on
    // the next entry / theme pass instead of sticking to the build-time language.
    private void ApplyThemeText()
    {
        _check.Text = Lang.T("upd_check_now");
        if (_avail is { } a) _install.Text = string.Format(Lang.T("upd_install"), a.Tag);
        _lastChecked.ForeColor = Theme.Muted;
        if (_status.ForeColor != Theme.Green && _status.ForeColor != Theme.Accent)
            _status.ForeColor = Theme.Text;
        _status.BackColor = _lastChecked.BackColor = Theme.Surface;
        var d = D.Settings.LastUpdateCheckUtc;
        _lastChecked.Text = string.Format(Lang.T("upd_last_checked"),
            d == DateTime.MinValue ? Lang.T("upd_never") : d.ToLocalTime().ToString("g"));
        _lastChecked.Location = new Point(ClientSize.Width - 28 - _lastChecked.PreferredWidth, _check.Bottom + 12);
        foreach (Control c in _history.Controls) if (c is ReleaseRow rr) rr.Restyle();
    }

    // y positions derived from real font metrics (DPI-safe)
    private int InstalledY => 24 + Dpi.Font("Segoe UI", 18f, FontStyle.Bold).Height + 16;
    private int VersionY => InstalledY + Dpi.Font("Segoe UI", 10f).Height + 4;
    private int HistoryLabelY => VersionY + Dpi.Font("Segoe UI", 16f, FontStyle.Bold).Height + 26;
    private int HistoryTop => HistoryLabelY + Dpi.Font("Segoe UI", 10f, FontStyle.Bold).Height + 12;

    // How far the release history (its heading and the list) moves down to clear a tall status.
    // Zero for the one-line statuses; a refusal is a sentence and can take three or four lines.
    private int _historyShift;

    private void LayoutBits()
    {
        int w = ClientSize.Width - 56;
        // the buttons grow with the display scale and with their text (the 200 % "Check now"
        // and a long translation of "Install vX" used to end mid-word in a 150 / 220 px box)
        float k = Dpi.K(this);
        _check.Width = Math.Max((int)(150 * k), TextRenderer.MeasureText(_check.Text, _check.Font).Width + (int)(32 * k));
        _install.Width = Math.Max((int)(220 * k), TextRenderer.MeasureText(_install.Text, _install.Font).Width + (int)(32 * k));
        // The left column: the title, "Installed version" and "vX.Y.Z", painted in OnPaint. The
        // button row sits beside it at the title's height when it fits; on a page too narrow for
        // both (a large scale in a small window) it moves under the version line instead, and
        // everything below follows.
        int versionBottom = VersionY + Dpi.Font("Segoe UI", 16f, FontStyle.Bold).Height;
        int leftRight = 28 + Math.Max(TextRenderer.MeasureText(Lang.T("tab_updates"), Dpi.Font("Segoe UI", 18f, FontStyle.Bold)).Width, Math.Max(
            TextRenderer.MeasureText(Lang.T("upd_installed"), Dpi.Font("Segoe UI", 10f)).Width,
            TextRenderer.MeasureText("v" + D.AppVersion(), Dpi.Font("Segoe UI", 16f, FontStyle.Bold)).Width));
        // Two buttons side by side when the page has the room; one under the other when even a
        // page without the left column could not hold both (a 250 % scale in a small window).
        bool stack = _install.Visible && _check.Width + _install.Width + 10 > w;
        int buttonsW = stack ? Math.Max(_check.Width, _install.Width) : _check.Width + (_install.Visible ? _install.Width + 10 : 0);
        // in download mode the row holds the label + bar block instead of the buttons; the block
        // is as wide as its widest text ("… 100%", "Checking the signature…") or the bar
        // (+12 px of scale: a label is a few pixels wider than TextRenderer says, and a fallback
        // font for CJK text wider still; the current text's own width is the last word below)
        int blockW = Math.Min(w, Math.Max(_bar.Width, Math.Max(
            TextRenderer.MeasureText(string.Format(Lang.T("upd_downloading"), 100), _status.Font).Width,
            TextRenderer.MeasureText(Lang.T("upd_verifying"), _status.Font).Width) + (int)(12 * k)));
        int rowY = ClientSize.Width - 28 - (_bar.Visible ? blockW : buttonsW) >= leftRight + 16 ? 66 : versionBottom + 12;
        _install.Location = new Point(ClientSize.Width - 28 - _install.Width, rowY);
        _check.Location = stack
            ? new Point(ClientSize.Width - 28 - _check.Width, _install.Bottom + 8)
            : new Point(ClientSize.Width - 28 - _check.Width, rowY);
        if (!stack) _install.Location = new Point(_check.Left - _install.Width - 10, rowY);
        _lastChecked.Location = new Point(ClientSize.Width - 28 - _lastChecked.PreferredWidth, _check.Bottom + 12);
        int statusBottom = 0;
        if (_bar.Visible)
        {
            // download mode: buttons hidden, "Downloading… X%" label stacked ABOVE the bar (like
            // the report wizard's capture bar). Both start at the same x, chosen once from the
            // WIDEST the label can get ("… 100%") and the bar, so the block sits inside the page
            // in every language and nothing moves while the percentage counts up (a label
            // right-aligned by its current width shifted with every digit and the block jittered).
            // "Last checked" moves under the bar instead of sharing its line.
            _status.MaximumSize = new Size(Math.Max(120, w), 0);
            int bx = Math.Max(28, ClientSize.Width - 28 - Math.Max(blockW, _status.PreferredWidth));
            _status.Location = new Point(bx, rowY);
            _bar.Location = new Point(bx, _status.Bottom + 8);
            _lastChecked.Location = new Point(ClientSize.Width - 28 - _lastChecked.PreferredWidth, _bar.Bottom + 10);
            statusBottom = _bar.Bottom;
        }
        else
        {
            // idle: status ("new version…" / "up to date", or a refusal) sits to the LEFT of the
            // buttons. A refusal is a sentence, not a phrase: it wraps inside the room between
            // the left column and the buttons instead of running off the left edge, and a
            // wrapped status hangs from the button row rather than centring on it. When that
            // room is too narrow for a readable column (a narrow window, a large scale), the
            // status goes UNDER the button row instead, across the whole page.
            int rowLeft = _install.Visible ? _install.Left : _check.Left;
            int beside = rowLeft - 14 - (leftRight + 24);
            if (rowY == 66 && beside >= (int)(260 * k))
            {
                _status.MaximumSize = new Size(beside, 0);
                int h = _status.PreferredHeight;
                _status.Location = new Point(rowLeft - _status.PreferredWidth - 14, h <= _check.Height ? rowY + (_check.Height - h) / 2 : rowY);
            }
            else
            {
                _status.MaximumSize = new Size(Math.Max(120, w), 0);
                _status.Location = new Point(28, Math.Max(_lastChecked.Bottom + 10, versionBottom + 12));
            }
            statusBottom = string.IsNullOrEmpty(_status.Text) ? 0 : _status.Bottom;
        }
        // whatever the top block takes beyond the heading's usual place pushes the history down
        int shift = Math.Max(0, Math.Max(statusBottom, _lastChecked.Bottom) + 16 - HistoryLabelY);
        if (shift != _historyShift) { _historyShift = shift; Invalidate(); }
        int top = HistoryTop + _historyShift;
        _history.SetBounds(28, top, w, Math.Max(120, ClientSize.Height - top - 24));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        TextRenderer.DrawText(g, Lang.T("tab_updates"), Dpi.Font("Segoe UI", 18f, FontStyle.Bold), new Point(28, 24), Theme.Text);
        TextRenderer.DrawText(g, Lang.T("upd_installed"), Dpi.Font("Segoe UI", 10f), new Point(28, InstalledY), Theme.Muted);
        TextRenderer.DrawText(g, "v" + D.AppVersion(), Dpi.Font("Segoe UI", 16f, FontStyle.Bold), new Point(28, VersionY), Theme.Text);
        TextRenderer.DrawText(g, Lang.T("upd_history"), Dpi.Font("Segoe UI", 10f, FontStyle.Bold), new Point(28, HistoryLabelY + _historyShift), Theme.Muted);
    }

    private async Task CheckNow()
    {
        _check.Enabled = false;
        _status.ForeColor = Theme.Accent;
        _status.Text = Lang.T("upd_checking");
        LayoutBits();
        Version cur = Version.TryParse(D.AppVersion(), out var v) ? v : new Version(0, 0, 0);
        var check = await Updater.CheckAsync(cur);
        if (check.Failed)
        {
            // nothing is known, so nothing changes: no "you have the latest version", no new
            // "last checked" time, and a release found by an earlier check stays offered
            ApplyThemeText();
            _status.ForeColor = Theme.Red;
            _status.Text = Lang.T("upd_offline");
            LayoutBits();
            _check.Enabled = true;
            return;
        }
        var res = check.Newer;
        D.Settings.LastUpdateCheckUtc = DateTime.UtcNow;
        D.SaveSettings();
        ApplyThemeText();
        if (res is { } r)
        {
            // in-app install instead of bouncing the user to the browser (discussion #9)
            _avail = r;
            _status.ForeColor = Theme.Accent;
            _status.Text = string.Format(Lang.T("upd_available"), r.Version);
            _install.Text = string.Format(Lang.T("upd_install"), r.Tag);
            _install.Visible = true;
            LayoutBits();
        }
        else
        {
            _avail = null;
            _install.Visible = false;
            _status.ForeColor = Theme.Green;
            _status.Text = "✓  " + Lang.T("upd_latest_ok");
            LayoutBits();
        }
        _check.Enabled = true;
        D.CheckNoticesNow();     // manual check also refreshes announcements (banner + card)
        await LoadHistory();
    }

    /// <summary>
    /// The "Install" of the update card (1.38): the tray's daily check found <paramref name="r"/>,
    /// the page takes it as its own find and starts the same download the Install button does,
    /// with the progress bar - so the card is one click to the end, not a detour through "Check".
    /// </summary>
    public void InstallRelease(Updater.Result r)
    {
        _avail = r;
        _status.ForeColor = Theme.Accent;
        _status.Text = string.Format(Lang.T("upd_available"), r.Version);
        _install.Text = string.Format(Lang.T("upd_install"), r.Tag);
        _install.Visible = true;
        LayoutBits();
        _ = InstallNow();
    }

    private bool _installing;   // one download at a time: the card's Install and the button share this

    private async Task InstallNow()
    {
        if (_avail is not { } r || _installing) return;
        _installing = true;
        try { await InstallCore(r); }
        finally { _installing = false; }
    }

    private async Task InstallCore(Updater.Result r)
    {
        // The .NET installer asked for a Windows restart and Windows has not restarted since: the
        // update waits for it, even when the new runtime's folders are already on the disk.
        if (r.NeedsNet > 0)
        {
            string mark = D.Settings.NetRestartPending;
            if (DotNetRuntime.RestartStillPending(mark, r.NeedsNet)) { ShowRestartNeeded(r); return; }
            if (mark.Length > 0) { D.Settings.NetRestartPending = ""; D.SaveSettings(); }
        }
        // The release needs a newer .NET than this computer has: the update does not go ahead on
        // its own. The .NET card asks first (TECHNICAL 19.10) - install .NET with the update,
        // download it yourself, or cancel. Only "install" goes on, and only once .NET is there.
        if (Updater.MissingNet(r))
        {
            NetRuntimeCard.Choice pick;
            using (var card = new NetRuntimeCard(r.Tag, r.NeedsNet))
            {
                card.ShowOver(FindForm());
                pick = card.Picked;
            }
            AppLifecycle.Note($"update {r.Tag} needs .NET {r.NeedsNet}, not installed; the user chose {pick}");
            if (pick == NetRuntimeCard.Choice.Cancel) { ShowAvailable(r, null); return; }
            if (pick == NetRuntimeCard.Choice.Self)
            {
                ModelsPage.OpenUrl(DotNetRuntime.DownloadPage(r.NeedsNet));
                ShowAvailable(r, string.Format(Lang.T("net_self_hint"), r.NeedsNet));
                return;
            }
            if (!await InstallNet(r)) return;
        }

        // download mode: hide the buttons, show the stacked label + progress bar
        _install.Visible = _check.Visible = false;
        _status.ForeColor = Theme.Accent;
        _bar.Visible = true;
        _bar.Value = 0;
        _status.Text = string.Format(Lang.T("upd_downloading"), 0);
        LayoutBits();
        // A fast link finishes the file in a fraction of a second and reports every percent of
        // it; painting each one made the block flicker. The bar follows at most ~12 times a
        // second and always lands on 100 %. The signature and version check that follows takes
        // its own moment and gets its own line, so the page never looks stuck between the
        // download and the restart.
        long lastPaint = 0;
        var progress = new Progress<int>(p =>
        {
            long now = Environment.TickCount64;
            if (p < 100 && now - lastPaint < 80) return;
            lastPaint = now;
            _bar.Value = p / 100f;
            _status.Text = string.Format(Lang.T("upd_downloading"), p);
            LayoutBits();
        });
        var stage = new Progress<string>(s =>
        {
            if (s != "verify") return;
            _bar.Value = 1f;
            _status.Text = Lang.T("upd_verifying");
            LayoutBits();
        });
        var dl = await Updater.DownloadAsync(r, progress, null, stage);
        if (dl.Why is Updater.Failure.Signature or Updater.Failure.Version)
        {
            // The file is not what the release claims (not the release identity's signature, or
            // not the announced, newer version). It has been deleted; say so and stop, without
            // sending the user to a page that would hand them the same file.
            _bar.Visible = false;
            _install.Visible = _check.Visible = true;
            _status.ForeColor = Theme.Red;
            _status.Text = dl.Why == Updater.Failure.Signature
                ? Lang.T("upd_sig_rejected")
                : string.Format(Lang.T("upd_version_mismatch"), dl.FileVersion?.ToString() ?? "?", r.Version.ToString(3));
            LayoutBits();
            return;
        }
        if (dl.Path == null || !Updater.StartSelfUpdate(dl.Path))
        {
            // no exe asset / download or launch failed - fall back to the release page
            Updater.DiscardStaged();
            _bar.Visible = false;
            _install.Visible = _check.Visible = true;
            _status.ForeColor = Theme.Red;
            _status.Text = Lang.T("upd_dl_failed");
            LayoutBits();
            try { Process.Start(new ProcessStartInfo(r.Url) { UseShellExecute = true }); } catch { }
            return;
        }
        _status.Text = Lang.T("upd_restarting");
        LayoutBits();
        Application.Exit();   // the hidden updater script waits for this process, swaps the exe and relaunches
    }

    /// <summary>The page as after a check that found <paramref name="r"/>: Install and Check, no bar; an optional line in place of "available".</summary>
    private void ShowAvailable(Updater.Result r, string? line)
    {
        _bar.Visible = false;
        _install.Text = string.Format(Lang.T("upd_install"), r.Tag);
        _install.Visible = _check.Visible = true;
        _status.ForeColor = Theme.Accent;
        _status.Text = line ?? string.Format(Lang.T("upd_available"), r.Version);
        LayoutBits();
    }

    /// <summary>
    /// "Install with .NET" of the .NET card: Microsoft's installer, downloaded, checked and run
    /// (<see cref="DotNetRuntime.InstallAsync"/>), with the page's bar and status line. True when
    /// .NET is now there and the update may go on; false when it stopped - the page is back to
    /// "available", a card says what happened and offers Microsoft's page, the running version
    /// is untouched.
    /// </summary>
    /// <summary>The page back at "update available", the status line and the card asking for a Windows restart first.</summary>
    private void ShowRestartNeeded(Updater.Result r)
    {
        int major = r.NeedsNet;
        ShowAvailable(r, null);
        _status.ForeColor = Theme.Amber;
        _status.Text = string.Format(Lang.T("net_restart_title"), major);
        LayoutBits();
        using var restart = new GhostCardForm("//UPDATE", string.Format(Lang.T("net_restart_title"), major),
            string.Format(Lang.T("net_restart_body"), major), Lang.T("gen_ok"), "", () => { });
        restart.ShowOver(FindForm());
    }

    private async Task<bool> InstallNet(Updater.Result r)
    {
        int major = r.NeedsNet;
        _install.Visible = _check.Visible = false;
        _status.ForeColor = Theme.Accent;
        _bar.Visible = true;
        _bar.Value = 0;
        _status.Text = string.Format(Lang.T("upd_net_downloading"), major, 0);
        LayoutBits();
        long lastPaint = 0;
        var progress = new Progress<int>(p =>
        {
            long now = Environment.TickCount64;
            if (p < 100 && now - lastPaint < 80) return;
            lastPaint = now;
            _bar.Value = p / 100f;
            _status.Text = string.Format(Lang.T("upd_net_downloading"), major, p);
            LayoutBits();
        });
        var stage = new Progress<string>(s =>
        {
            _bar.Value = 1f;
            _status.Text = s == "install" ? string.Format(Lang.T("upd_net_installing"), major) : Lang.T("upd_verifying");
            LayoutBits();
        });
        var outcome = await DotNetRuntime.InstallAsync(major, progress, stage);
        if (outcome.Ok) return true;

        if (outcome.FailedAt == DotNetRuntime.Step.Restart)
        {
            // .NET is installed but needs a Windows restart: the update waits for it (remembered
            // until Windows has restarted), the running version stays, and after the restart
            // "Check now" and "Install" go through with .NET already there
            D.Settings.NetRestartPending = DotNetRuntime.RestartMark(major);
            D.SaveSettings();
            ShowRestartNeeded(r);
            return false;
        }

        ShowAvailable(r, null);
        _status.ForeColor = Theme.Red;
        _status.Text = string.Format(Lang.T("net_fail_title"), major);
        LayoutBits();
        using var card = new GhostCardForm("//UPDATE", string.Format(Lang.T("net_fail_title"), major),
            string.Format(Lang.T("net_fail_body"), major), string.Format(Lang.T("net_self"), major), Lang.T("set_close"),
            () => ModelsPage.OpenUrl(DotNetRuntime.DownloadPage(major)));
        card.ShowOver(FindForm());
        return false;
    }

    private async Task LoadHistory()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var list = await Updater.RecentAsync(20);
            _history.Controls.Clear();
            if (list.Count == 0)
            {
                // failed (offline, rate-limited): keep _loaded false so the next tab entry
                // retries, offer a manual retry and let the timer re-check on its own
                _loaded = false;
                var err = new Label
                {
                    Text = Lang.T("upd_offline"), AutoSize = true,
                    ForeColor = Theme.Muted, BackColor = Theme.Surface,
                    Margin = new Padding(2, 8, 0, 0),
                };
                var again = new Button { Text = Lang.T("upd_retry"), AutoSize = true, Padding = new Padding(12, 4, 12, 4), Margin = new Padding(2, 10, 0, 0) };
                Ui.StyleGhost(again);
                again.Click += async (_, _) => await LoadHistory();
                _history.Controls.Add(err);
                _history.Controls.Add(again);
                _retry.Start();
                return;
            }
            _loaded = true;
            _retry.Stop();
            int rw = RowWidth();
            foreach (var rel in list)
                _history.Controls.Add(new ReleaseRow(rel, rw));
            TryFocusRelease();   // a pending "What's new" deep link waits for the list
        }
        finally { _loading = false; }
    }

    // base on the control's full width minus the vertical scrollbar, so a horizontal
    // scrollbar never appears whether or not the vertical one is shown.
    private int RowWidth() => Math.Max(200, _history.Width - SystemInformation.VerticalScrollBarWidth - 6);

    private void SetRowWidths()
    {
        int w = RowWidth();
        foreach (Control c in _history.Controls) if (c is ReleaseRow) c.Width = w;
    }

    /// <summary>
    /// One release: header (tag, date, download count, a real "Details" button that opens
    /// GitHub) + a two-line preview. Clicking the row expands the FULL release notes inline,
    /// rendered from markdown (section headers, bullets, **bold**); clicking again collapses.
    /// </summary>
    private sealed class ReleaseRow : Control
    {
        private const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        private static readonly Font TitleF = Dpi.Font("Segoe UI", 11.5f, FontStyle.Bold);
        private static readonly Font MetaF  = Dpi.Font("Segoe UI", 9.5f);
        private static readonly Font BodyF  = Dpi.Font("Segoe UI", 9.5f);
        private static readonly Font BodyB  = Dpi.Font("Segoe UI", 9.5f, FontStyle.Bold);
        private static readonly Font HeadF  = Dpi.Font("Segoe UI", 10f, FontStyle.Bold);
        private static readonly Font ChevF  = Dpi.Font("Segoe UI", 9f);

        private enum NoteKind { Header, Bullet, Para, Gap }
        private readonly record struct Note(NoteKind Kind, List<(string text, bool bold)> Runs);

        private readonly Updater.ReleaseInfo _r;
        private readonly Button _details = new();
        private readonly Button _wiki = new();     // illustrated what's-new tour on the wiki
        private readonly List<Note> _notes;                       // full formatted notes
        private readonly List<(string text, bool bold)> _preview; // collapsed two-liner
        private bool _open;
        private int _notesHeight;
        private int _lastW;

        private const int TitleY = 14;
        private static int HeaderBottom => TitleY + TitleF.Height;

        public ReleaseRow(Updater.ReleaseInfo r, int width)
        {
            _r = r;
            DoubleBuffered = true; ResizeRedraw = true;
            Width = _lastW = width;
            Margin = new Padding(0, 0, 0, 12);
            Height = CollapsedHeight;
            Cursor = Cursors.Hand;
            _notes = ParseNotes(r.Body);
            _preview = ParseRuns(CleanBody(r.Body));

            _details.AutoSize = true;
            _details.Padding = new Padding(10, 2, 10, 2);
            _details.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(_r.Url) { UseShellExecute = true }); } catch { } };
            Controls.Add(_details);

            _wiki.AutoSize = true;
            _wiki.Padding = new Padding(10, 2, 10, 2);
            _wiki.Click += (_, _) =>
            {
                string ver = (_r.Tag ?? "").TrimStart('v', 'V');
                if (ver.Length == 0) return;
                try { Process.Start(new ProcessStartInfo("https://github.com/wygodad/ghostdeck/wiki/Whats-new-in-GhostDeck-" + ver) { UseShellExecute = true }); } catch { }
            };
            Controls.Add(_wiki);
            Restyle();

            Click += (_, _) => Toggle();
        }

        private static int CollapsedHeight => HeaderBottom + 8 + BodyF.Height * 2 + 14;

        public void Restyle()
        {
            Ui.StyleGhost(_details);
            _details.Text = Lang.T("upd_details") + "  ↗";
            Ui.StyleGhost(_wiki);
            _wiki.Text = Lang.T("upd_wiki") + "  ↗";
            _wiki.Visible = !string.IsNullOrEmpty(_r.Tag);   // the wiki page name derives from the tag
            PlaceButton();
            Invalidate();
        }

        private void PlaceButton()
        {
            _details.Location = new Point(Width - 16 - _details.Width, 9);
            _wiki.Location = new Point(_details.Left - 8 - _wiki.Width, 9);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width != _lastW)
            {
                _lastW = Width;
                PlaceButton();
                if (_open) RecalcHeight();
            }
        }

        private void Toggle()
        {
            if (_notes.Count == 0) return;   // nothing beyond the preview - stay collapsed
            _open = !_open;
            RecalcHeight();
            Invalidate();
        }

        public bool MatchesTag(string tag) =>
            string.Equals(_r.Tag.TrimStart('v', 'V'), tag.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);

        public void Expand() { if (!_open) Toggle(); }

        private void RecalcHeight()
        {
            if (!_open) { Height = CollapsedHeight; return; }
            using var g = CreateGraphics();
            _notesHeight = Math.Max(BodyF.Height, LayoutNotes(g, new Rectangle(18, 0, Width - 36, 0), draw: false));
            Height = HeaderBottom + 10 + _notesHeight + 14;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);
            Ui.FillCard(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1));

            // chevron shows the row itself is clickable (expand/collapse)
            if (_notes.Count > 0)
                TextRenderer.DrawText(g, _open ? "▾" : "▸", ChevF, new Point(16, TitleY + 3), Theme.Accent, F);
            string title = string.IsNullOrEmpty(_r.Tag) ? _r.Name : _r.Tag;
            TextRenderer.DrawText(g, title, TitleF, new Point(32, TitleY), Theme.Text, F);

            // right of the title, against the Details button: "date · Downloads: N"
            // (date stays muted, the download count gets the accent - two facts, two colors)
            string date = (_r.Published?.ToLocalTime().ToString("yyyy-MM-dd") ?? "") + "   ·   ";
            string dl = string.Format(Lang.T("upd_downloads"), _r.Downloads.ToString("N0"));
            int dateW = TextRenderer.MeasureText(g, date, MetaF, Size.Empty, F).Width;
            int dlW = TextRenderer.MeasureText(g, dl, MetaF, Size.Empty, F).Width;
            int metaX = (_wiki.Visible ? _wiki.Left : _details.Left) - 14 - dateW - dlW;
            if (metaX > 32 + TextRenderer.MeasureText(g, title, TitleF, Size.Empty, F).Width + 10)
            {
                TextRenderer.DrawText(g, date, MetaF, new Point(metaX, TitleY + 3), Theme.Muted, F);
                TextRenderer.DrawText(g, dl, MetaF, new Point(metaX + dateW, TitleY + 3), Theme.Accent, F);
            }

            if (_open)
                LayoutNotes(g, new Rectangle(18, HeaderBottom + 10, Width - 36, 0), draw: true);
            else
                DrawRich(g, _preview, new Rectangle(18, HeaderBottom + 8, Width - 36, BodyF.Height * 2 + 2),
                    BodyF, BodyB, Theme.Muted, 2);
        }

        // ---------------- full notes: parse + measure/draw ----------------

        private static readonly Regex MdLink = new(@"\[([^\]]+)\]\([^)]+\)", RegexOptions.Compiled);

        private static List<Note> ParseNotes(string body)
        {
            var notes = new List<Note>();
            if (string.IsNullOrWhiteSpace(body)) return notes;
            foreach (var raw in body.Replace("\r", "").Split('\n'))
            {
                var t = raw.Trim();
                if (t.Length == 0)
                {
                    if (notes.Count > 0 && notes[^1].Kind != NoteKind.Gap) notes.Add(new(NoteKind.Gap, new()));
                    continue;
                }
                if (t.StartsWith("Full Changelog", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("**Full Changelog", StringComparison.OrdinalIgnoreCase)) continue;
                if (t.StartsWith("#"))
                {
                    var h = MdLink.Replace(t.TrimStart('#', ' ').Trim(), "$1").Replace("**", "");
                    if (h.Length > 0) notes.Add(new(NoteKind.Header, ParseRuns(h)));
                    continue;
                }
                bool bullet = t.StartsWith("- ") || t.StartsWith("* ");
                var l = MdLink.Replace(bullet ? t[2..].Trim() : t, "$1");
                if (l.Length == 0) continue;
                if (!bullet && IsSection(l)) { notes.Add(new(NoteKind.Header, ParseRuns(l.TrimEnd(':')))); continue; }

                // An INDENTED line that is not a bullet continues the previous one. Release bodies
                // are CHANGELOG sections, and older ones were hard-wrapped at ~80 columns: every
                // wrapped line used to become its own note, so a long entry rendered as a stack of
                // short ragged lines while an unwrapped one filled the card. Markdown treats a line
                // break inside a paragraph as a space - so do we now, and every past release reads
                // full width without touching what is already published on GitHub.
                if (!bullet && (raw.StartsWith(" ") || raw.StartsWith("\t")) &&
                    notes.Count > 0 && notes[^1].Kind is NoteKind.Bullet or NoteKind.Para)
                {
                    var prev = notes[^1];
                    prev.Runs.AddRange(ParseRuns(" " + l));
                    continue;
                }
                notes.Add(new(bullet ? NoteKind.Bullet : NoteKind.Para, ParseRuns(l)));
            }
            while (notes.Count > 0 && notes[^1].Kind == NoteKind.Gap) notes.RemoveAt(notes.Count - 1);
            while (notes.Count > 0 && notes[0].Kind == NoteKind.Gap) notes.RemoveAt(0);
            return notes;
        }

        /// <summary>Measure (draw=false) or draw the full notes; returns the used height.</summary>
        private int LayoutNotes(Graphics g, Rectangle rect, bool draw)
        {
            int y = rect.Top;
            foreach (var n in _notes)
            {
                switch (n.Kind)
                {
                    case NoteKind.Gap:
                        y += 6;
                        break;
                    case NoteKind.Header:
                        y = DrawWrapped(g, n.Runs, new Rectangle(rect.Left, y, rect.Width, 0), HeadF, HeadF, Theme.Accent, draw) + 4;
                        break;
                    case NoteKind.Bullet:
                        if (draw) TextRenderer.DrawText(g, "•", BodyF, new Point(rect.Left + 2, y), Theme.Muted, F);
                        y = DrawWrapped(g, n.Runs, new Rectangle(rect.Left + 16, y, rect.Width - 16, 0), BodyF, BodyB, Theme.Muted, draw) + 3;
                        break;
                    default:
                        y = DrawWrapped(g, n.Runs, new Rectangle(rect.Left, y, rect.Width, 0), BodyF, BodyB, Theme.Muted, draw) + 3;
                        break;
                }
            }
            return y - rect.Top;
        }

        // word-wrap runs with no line limit; returns the bottom y (draw=false only measures)
        private static int DrawWrapped(Graphics g, List<(string text, bool bold)> runs, Rectangle rect,
                                       Font reg, Font bold, Color color, bool draw)
        {
            int spaceW = TextRenderer.MeasureText(g, " ", reg, Size.Empty, F).Width;
            int lineH = reg.Height;
            int x = rect.Left, y = rect.Top;
            foreach (var (text, b) in runs)
            {
                var f = b ? bold : reg;
                foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    int ww = TextRenderer.MeasureText(g, w, f, Size.Empty, F).Width;
                    if (x > rect.Left && x + ww > rect.Right) { x = rect.Left; y += lineH; }
                    if (draw) TextRenderer.DrawText(g, w, f, new Point(x, y), color, F);
                    x += ww + spaceW;
                }
            }
            return y + lineH;
        }

        // ---------------- collapsed preview (two joined lines) ----------------

        // join up to 2 content lines; drop headers, section words, "Full Changelog", and md links
        private static string CleanBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            var lines = new List<string>();
            foreach (var raw in body.Split('\n'))
            {
                var t = raw.Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                if (t.StartsWith("Full Changelog", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("**Full Changelog", StringComparison.OrdinalIgnoreCase)) continue;
                bool bullet = t.StartsWith("-") || t.StartsWith("*");
                var l = t.TrimStart('-', '*', ' ').Trim();
                l = MdLink.Replace(l, "$1");                 // [text](url) -> text
                if (l.Length == 0) continue;
                if (!bullet && IsSection(l)) continue;
                lines.Add(l);
                if (lines.Count >= 2) break;
            }
            return string.Join("   ·   ", lines);
        }

        private static bool IsSection(string s) => s.TrimEnd(':') is
            "Added" or "Fixed" or "Changed" or "Removed" or "Deprecated" or "Security";

        // split on ** markers into (text, bold) runs
        private static List<(string text, bool bold)> ParseRuns(string s)
        {
            var runs = new List<(string, bool)>();
            var sb = new StringBuilder(); bool bold = false;
            for (int i = 0; i < s.Length;)
            {
                if (i + 1 < s.Length && s[i] == '*' && s[i + 1] == '*')
                { if (sb.Length > 0) { runs.Add((sb.ToString(), bold)); sb.Clear(); } bold = !bold; i += 2; }
                else { sb.Append(s[i]); i++; }
            }
            if (sb.Length > 0) runs.Add((sb.ToString(), bold));
            return runs;
        }

        // word-wrap runs across up to maxLines, switching font for bold words (preview only)
        private static void DrawRich(Graphics g, List<(string text, bool bold)> runs, Rectangle rect,
                                     Font reg, Font bold, Color color, int maxLines)
        {
            int spaceW = TextRenderer.MeasureText(g, " ", reg, Size.Empty, F).Width;
            int lineH = reg.Height;
            int x = rect.Left, y = rect.Top, line = 1;
            foreach (var (text, b) in runs)
            {
                var f = b ? bold : reg;
                foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    int ww = TextRenderer.MeasureText(g, w, f, Size.Empty, F).Width;
                    if (x > rect.Left && x + ww > rect.Right)
                    {
                        if (line >= maxLines) { TextRenderer.DrawText(g, "…", reg, new Point(x, y), color, F); return; }
                        line++; x = rect.Left; y += lineH;
                    }
                    TextRenderer.DrawText(g, w, f, new Point(x, y), color, F);
                    x += ww + spaceW;
                }
            }
        }
    }
}
