using System.Drawing.Drawing2D;

namespace GhostDeck;

/// <summary>Base for tab pages. Re-themes on demand; refreshes data on enter; supports scrolling.</summary>
public abstract class ThemedPage : UserControl
{
    protected readonly MainDeps D;
    protected ThemedPage(MainDeps d)
    {
        D = d;
        Dock = DockStyle.Fill;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoScroll = true;
        BackColor = Theme.Surface;
        Resize += (_, _) => Invalidate();
    }

    // NB: WS_EX_COMPOSITED was tried here against scroll tearing (discussion #9) and REVERTED -
    // it made every tab visibly slow to paint and flashed white during startup. Do not re-add;
    // the children are individually double-buffered instead.

    // Faint brand grid under every tab's content (cards and controls paint over it).
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if (D.Settings.ShowGrid) Ui.DrawGrid(e.Graphics, ClientRectangle);
    }
    public virtual void OnEnter() { }

    /// <summary>
    /// True when this page can be seen: it is the shown tab and the window is neither hidden nor
    /// minimized. A page of a minimized window keeps <c>Visible</c> = true, so a refresh timer
    /// gated on Visible alone went on asking the hardware every tick with nobody looking
    /// (measured on a minimized window: the same rate of EC reads as with the Status tab open).
    /// MainForm refreshes the shown page once when the window comes back.
    /// </summary>
    protected bool OnScreen => Visible && FindForm() is { Visible: true } f && f.WindowState != FormWindowState.Minimized;

    /// <summary>
    /// The user clicked the tab they are already on. Pages with sub-tabs use it to go back to
    /// their own start view, so the tab icon doubles as a "home" button (discussion #9).
    /// </summary>
    public virtual void OnReenter() { }
    // Lightweight refresh after external state changes (profile/cooler/overlay). Unlike OnEnter it must
    // NOT re-run layout — a re-layout on a scrolled page (Settings) yanks the scroll position to the top.
    public virtual void LiveRefresh() { }

    /// <summary>
    /// The UI language changed while the app was running. Text painted through Lang.T follows by
    /// itself on the next paint; this hook is for text captured into controls at construction
    /// (sub-tab labels, button captions), which would otherwise stay in the old language.
    /// </summary>
    public virtual void OnLanguageChanged() { }

    /// <summary>The model database changed while the app was running: re-read anything derived
    /// from Devices (the detected profile, the fan-curve layout, the catalogue).</summary>
    public virtual void OnDeviceDbChanged() { }

    /// <summary>The display topology changed while the app was running (dock/undock, display-mode
    /// switch, resolution change): re-read anything derived from Display (rate lists, the
    /// controlled-display label). Debounced by MainForm.</summary>
    public virtual void OnDisplayChanged() { }
    public virtual void ApplyTheme() { BackColor = Theme.Surface; WindowChrome.Refresh(this); Invalidate(true); }

    // the page scrolls, and so may panels inside it: their scroll bars follow the theme from the moment they have a window
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowChrome.Watch(this);
    }

    /// <summary>
    /// Translate painting to honour the scroll offset (call at the top of OnPaint).
    /// Labels on such a page MUST be drawn through <see cref="Ui.DrawText"/>: TextRenderer reads
    /// neither this transform nor the clip on its own (docs/RENDERING.md §5.1).
    /// </summary>
    protected void ApplyScroll(Graphics g) => g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

    private bool _laying;

    /// <summary>
    /// Runs a layout pass and then makes WinForms recompute the scroll extent.
    ///
    /// Changing child bounds does NOT by itself make a ScrollableControl re-evaluate its
    /// scrollbars. After clicking maximize and then restore, the page kept showing a horizontal
    /// scrollbar although its content already fitted - measured: the child overhung the client
    /// area by 0 px and the bar was still there. It disappeared on the next tab switch only
    /// because that path forces a full layout. <c>PerformLayout()</c> is what runs
    /// <c>AdjustFormScrollbars</c>, and it is the whole fix (SettingsPage.SelectSub already
    /// relied on this; every page that lays itself out by hand needs it on resize too).
    ///
    /// The guard drops the re-entrant call raised by the layout this method performs.
    /// </summary>
    protected void LayoutAndSyncScroll(Action pass)
    {
        if (_laying) return;
        _laying = true;
        try
        {
            int w = ClientSize.Width;
            pass(); PerformLayout();
            // The pass may have made the vertical scrollbar appear or go, which changes the
            // client width the children were laid out for; the Resize that reports it is the
            // re-entrant call dropped above. One more pass at the settled width, never two.
            if (ClientSize.Width != w) { pass(); PerformLayout(); }
        }
        finally { _laying = false; }
    }

    // We paint the whole surface ourselves, so a partial scroll blit leaves ghosting.
    // Force a full repaint whenever the scroll position changes.
    protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }

    // Stop WinForms from auto-scrolling the page when a child control gains focus (clicking a toggle
    // deep in Settings otherwise yanked the scroll back to the top). Keep the current scroll position.
    protected override Point ScrollToControl(Control activeControl) => AutoScrollPosition;
}
