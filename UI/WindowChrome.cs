using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GhostDeck;

/// <summary>
/// The parts of a window Windows draws itself, in the app's theme: the title bar of a framed
/// window and the scroll bars of scrolling controls. Without this they stay light in the dark
/// theme. Both go through documented switches of Windows (a DWM window attribute, a window's
/// visual style); nothing is drawn by the app, so the look is the system's own dark look.
/// </summary>
internal static class WindowChrome
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    private const int UseDarkMode = 20, UseDarkModeOld = 19;         // DWMWA_USE_IMMERSIVE_DARK_MODE (19 before Windows 10 2004)
    private const int BorderColor = 34, CaptionColor = 35, TextColor = 36;   // Windows 11 only
    private const int ColorDefault = unchecked((int)0xFFFFFFFF);    // DWMWA_COLOR_DEFAULT: back to the system's own colour

    private static readonly ConditionalWeakTable<Control, object> Watched = new();

    /// <summary>
    /// Keeps a framed window's title bar in step with the theme: dark in the dark theme (on
    /// Windows 11 in the window's own background colour, so the bar and the window read as one
    /// surface), the system's own in the light theme. Also watches the window's scroll bars.
    /// </summary>
    public static void Track(Form form)
    {
        void Apply() { try { if (form.IsHandleCreated && !form.IsDisposed) TitleBar(form); } catch { } }
        void OnTheme() { Apply(); Refresh(form); }
        form.HandleCreated += (_, _) => Apply();
        Theme.Changed += OnTheme;
        form.Disposed += (_, _) => Theme.Changed -= OnTheme;
        Apply();
        Watch(form);
    }

    private static void TitleBar(Form form)
    {
        if (form.FormBorderStyle == FormBorderStyle.None) return;   // no bar to colour
        IntPtr h = form.Handle;
        int dark = Theme.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(h, UseDarkMode, ref dark, sizeof(int)) != 0) DwmSetWindowAttribute(h, UseDarkModeOld, ref dark, sizeof(int));
        if (Environment.OSVersion.Version.Build < 22000) return;    // exact colours came with Windows 11
        int caption = Theme.Dark ? ColorRef(Theme.Surface) : ColorDefault;   // the colour of the strip right under the bar
        int text = Theme.Dark ? ColorRef(Theme.Text) : ColorDefault;
        int border = Theme.Dark ? ColorRef(Theme.Border) : ColorDefault;
        DwmSetWindowAttribute(h, CaptionColor, ref caption, sizeof(int));
        DwmSetWindowAttribute(h, TextColor, ref text, sizeof(int));
        DwmSetWindowAttribute(h, BorderColor, ref border, sizeof(int));
    }

    // a COLORREF is 0x00BBGGRR
    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    /// <summary>
    /// Watches a control and everything under it, now and later: whatever scrolls gets the scroll
    /// bars of the current theme as soon as it has a window. Safe to call again on the same control.
    /// </summary>
    public static void Watch(Control root)
    {
        if (Watched.TryGetValue(root, out _)) return;
        Watched.Add(root, root);
        ScrollBars(root);
        root.HandleCreated += (_, _) => ScrollBars(root);
        root.ControlAdded += (_, e) => { if (e.Control is { } added) Watch(added); };
        foreach (Control c in root.Controls) Watch(c);
    }

    /// <summary>The theme changed: every scroll bar under <paramref name="root"/> follows.</summary>
    public static void Refresh(Control root)
    {
        ScrollBars(root);
        foreach (Control c in root.Controls) Refresh(c);
    }

    // Only controls that can show a scroll bar of their own are touched: a visual style set on a
    // button or a text label would change how those are drawn.
    private static bool Scrolls(Control c) =>
        c is ScrollableControl { AutoScroll: true } || c is ListBox || c is ListView || c is TreeView
        || c is TextBoxBase { Multiline: true } || c is DataGridView;

    private static void ScrollBars(Control c)
    {
        if (!c.IsHandleCreated || c.IsDisposed || !Scrolls(c)) return;
        // dark: the dark variant of the Explorer style; light: nothing of ours, the control goes back to the style Windows gives it by default
        try { SetWindowTheme(c.Handle, Theme.Dark ? "DarkMode_Explorer" : null, null); } catch { }
    }
}
