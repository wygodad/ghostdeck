namespace GhostDeck;

/// <summary>
/// One connected monitor. <paramref name="Id"/> is Windows' monitorDevicePath, which names the
/// physical monitor and survives a restart and a re-plug; "\\.\DISPLAY2" does not, Windows hands
/// those numbers out again on every change (it is the fallback when the path cannot be read).
/// </summary>
public sealed record MonitorSpot(string Id, string Name, bool Internal, bool Primary, Rectangle Bounds, Rectangle Work);

/// <summary>
/// Which monitor the gaming overlay and the crosshair are on (roadmap #20, #120). The overlay
/// remembers the monitor it was left on and the place on it; the crosshair has a monitor of its own,
/// because the game and the overlay are often on different ones. While a remembered monitor is not
/// connected, the main one is used; nothing is rewritten then, so both go back by themselves when
/// the monitor returns. TECHNICAL.md §20.7.
/// </summary>
public static class MonitorPlacement
{
    /// <summary>The saved name of the laptop's own screen; it is shown translated.</summary>
    public const string BuiltIn = "*";

    private const int DefaultMargin = 24;

    // GDI name -> identity. Asking Windows costs milliseconds and the crosshair asks on every frame
    // of its click effect, so it is kept until the monitors change (Forget).
    private static volatile Dictionary<string, Display.MonitorIdentity>? _ids;

    /// <summary>Preview tool only: these monitors instead of the connected ones. Null in the application.</summary>
    public static IReadOnlyList<MonitorSpot>? Override { get; set; }

    /// <summary>
    /// A window brought back onto a screen: no larger than that screen's working area, and in its
    /// middle. A window taller than the screen, only centred, would have its title bar above the
    /// top edge, out of reach again.
    /// </summary>
    public static Rectangle CentredOn(Rectangle window, Rectangle workingArea)
    {
        int w = Math.Min(window.Width, workingArea.Width), h = Math.Min(window.Height, workingArea.Height);
        return new Rectangle(workingArea.X + (workingArea.Width - w) / 2, workingArea.Y + (workingArea.Height - h) / 2, w, h);
    }

    /// <summary>
    /// Whether a saved window position can still be reached: enough of the window's top strip,
    /// where its title bar is, has to lie on some screen to be grabbed with the mouse. A window
    /// that only touches a screen with its border does not count: that is what is left of it
    /// after the second monitor it stood on has moved to the other side of the laptop.
    /// </summary>
    public static bool Reachable(Rectangle window, IEnumerable<Rectangle> workingAreas, int grab, int bar)
    {
        var strip = new Rectangle(window.X, window.Y, window.Width, bar);
        foreach (var area in workingAreas)
        {
            var part = Rectangle.Intersect(area, strip);
            if (part.Width >= grab && part.Height * 2 >= bar) return true;
        }
        return false;
    }

    /// <summary>The monitors changed (SystemEvents.DisplaySettingsChanged): read their identities again.</summary>
    public static void Forget() => _ids = null;

    /// <summary>The connected monitors, left to right.</summary>
    public static IReadOnlyList<MonitorSpot> Monitors()
    {
        if (Override is { } fake) return fake;
        var ids = _ids ?? Display.MonitorIdentities();
        if (ids.Count > 0) _ids = ids;   // no answer is not remembered: the next call asks again
        return Screen.AllScreens.Select(sc =>
        {
            ids.TryGetValue(sc.DeviceName, out var id);
            return new MonitorSpot(id.Path ?? sc.DeviceName, id.Name ?? "", id.Internal, sc.Primary, sc.Bounds, sc.WorkingArea);
        }).OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
    }

    // "\\?\DISPLAY#DELA0EC#5&2f8d4a3&0&UID4352#{guid}" -> "DELA0EC". The part after it changes with
    // the port, so the same monitor on another socket is still recognised by its model.
    private static string? Model(string id)
    {
        var parts = id.Split('#');
        return parts.Length >= 3 ? parts[1] : null;
    }

    /// <summary>The monitor with this identity when it is connected, else null.</summary>
    public static MonitorSpot? Find(string? id, IReadOnlyList<MonitorSpot> mons)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (mons.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        if (Model(id) is not { } model) return null;
        var same = mons.Where(m => string.Equals(Model(m.Id), model, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.Count == 1 ? same[0] : null;   // two of the same model: guessing would be wrong half the time
    }

    // Saved by a version before 1.51: desktop coordinates only. (-1, -1) = never moved.
    private static bool HasOldPosition(AppSettings s) => string.IsNullOrEmpty(s.OverlayMonitor) && (s.OverlayX != -1 || s.OverlayY != -1);

    private static MonitorSpot MainOne(IReadOnlyList<MonitorSpot> mons) =>
        mons.FirstOrDefault(m => m.Primary) ?? mons.FirstOrDefault()
        ?? new MonitorSpot("", "", false, true, new Rectangle(0, 0, 1600, 900), new Rectangle(0, 0, 1600, 900));

    public static MonitorSpot Target(AppSettings s) => Target(s, Monitors());

    /// <summary>The monitor the overlay shows on right now.</summary>
    public static MonitorSpot Target(AppSettings s, IReadOnlyList<MonitorSpot> mons) =>
        Find(s.OverlayMonitor, mons)
        ?? (HasOldPosition(s) ? mons.FirstOrDefault(m => m.Bounds.Contains(s.OverlayX, s.OverlayY)) : null)
        ?? MainOne(mons);

    /// <summary>The monitor the crosshair shows on right now: the chosen one, else the main one.</summary>
    public static MonitorSpot CrosshairTarget(AppSettings s, IReadOnlyList<MonitorSpot> mons) => Find(s.CrosshairMonitor, mons) ?? MainOne(mons);

    public static void SetCrosshair(AppSettings s, MonitorSpot to) => (s.CrosshairMonitor, s.CrosshairMonitorName) = (to.Id, SavedName(to));

    private static string SavedName(MonitorSpot m) => m.Internal ? BuiltIn : m.Name;

    public static Point Place(AppSettings s, Size size) { var mons = Monitors(); return Place(s, mons, Target(s, mons), size); }

    /// <summary>The top-left corner for an overlay of this size on <paramref name="on"/>, always fully visible.</summary>
    public static Point Place(AppSettings s, IReadOnlyList<MonitorSpot> mons, MonitorSpot on, Size size)
    {
        Point p;
        bool own = true;   // its own monitor: exactly where it was left, over the taskbar too
        if (!string.IsNullOrEmpty(s.OverlayMonitor))
        {
            own = Find(s.OverlayMonitor, mons) == on;
            p = new Point(on.Bounds.X + s.OverlayMonX, on.Bounds.Y + s.OverlayMonY);
        }
        else if (HasOldPosition(s))
        {
            own = on.Bounds.Contains(s.OverlayX, s.OverlayY);
            p = new Point(s.OverlayX, s.OverlayY);
        }
        else p = new Point(on.Work.X + DefaultMargin, on.Work.Y + DefaultMargin);
        return Inside(p, size, own ? on.Bounds : on.Work);
    }

    private static Point Inside(Point p, Size size, Rectangle area) => new(
        Math.Clamp(p.X, area.X, Math.Max(area.X, area.Right - size.Width)),
        Math.Clamp(p.Y, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));

    public static void Remember(AppSettings s, Rectangle window) => Remember(s, Monitors(), window);

    /// <summary>
    /// The user left the overlay here (dragged it, picked a corner): keep the monitor holding its
    /// middle and the place on it. The desktop coordinates are still written for older versions.
    /// </summary>
    public static void Remember(AppSettings s, IReadOnlyList<MonitorSpot> mons, Rectangle window)
    {
        var mid = new Point(window.X + window.Width / 2, window.Y + window.Height / 2);
        var on = mons.FirstOrDefault(m => m.Bounds.Contains(mid))
              ?? mons.OrderByDescending(m => { var r = Rectangle.Intersect(m.Bounds, window); return (long)r.Width * r.Height; }).FirstOrDefault()
              ?? MainOne(mons);
        Keep(s, on, Inside(window.Location, window.Size, on.Bounds));
    }

    /// <summary>The user picked a monitor in Settings: the same place, on that one.</summary>
    public static void MoveTo(AppSettings s, IReadOnlyList<MonitorSpot> mons, MonitorSpot to, Size size)
    {
        var from = Target(s, mons);
        var at = Place(s, mons, from, size);
        Keep(s, to, Inside(new Point(to.Bounds.X + at.X - from.Bounds.X, to.Bounds.Y + at.Y - from.Bounds.Y), size, to.Work));
    }

    private static void Keep(AppSettings s, MonitorSpot on, Point at)
    {
        s.OverlayMonitor = on.Id;
        s.OverlayMonitorName = SavedName(on);
        s.OverlayMonX = at.X - on.Bounds.X; s.OverlayMonY = at.Y - on.Bounds.Y;
        s.OverlayX = at.X; s.OverlayY = at.Y;
    }

    // ---------------- the lists in Settings ----------------

    public static (List<(string Label, MonitorSpot? Spot)> Items, int Selected) OverlayChoices(AppSettings s, IReadOnlyList<MonitorSpot> mons) =>
        Choices(s.OverlayMonitor, s.OverlayMonitorName, Target(s, mons), mons);

    public static (List<(string Label, MonitorSpot? Spot)> Items, int Selected) CrosshairChoices(AppSettings s, IReadOnlyList<MonitorSpot> mons) =>
        Choices(s.CrosshairMonitor, s.CrosshairMonitorName, CrosshairTarget(s, mons), mons);

    /// <summary>
    /// What a "Monitor" list shows: the connected monitors, then the remembered one when it is not
    /// connected (Spot = null). Selected = the remembered one, or the one in use when none is.
    /// </summary>
    private static (List<(string Label, MonitorSpot? Spot)> Items, int Selected) Choices(string? id, string? savedName, MonitorSpot on, IReadOnlyList<MonitorSpot> mons)
    {
        static string Named(string name) => name == BuiltIn ? Lang.T("ov_mon_builtin") : name.Length > 0 ? name : Lang.T("ov_monitor");
        var names = mons.Select(m => Named(m.Internal ? BuiltIn : m.Name)).ToList();
        var items = new List<(string, MonitorSpot?)>();
        for (int i = 0; i < mons.Count; i++)
        {
            string label = names[i];
            if (names.Count(n => n == names[i]) > 1) label += " " + names.Take(i + 1).Count(n => n == names[i]);   // two of the same: 1 is the one on the left
            label += $"  ·  {mons[i].Bounds.Width} × {mons[i].Bounds.Height}";
            if (mons[i].Primary && mons.Count > 1) label += "  ·  " + Lang.T("ov_mon_main");
            items.Add((label, mons[i]));
        }
        if (!string.IsNullOrEmpty(id) && Find(id, mons) == null)
        {
            items.Add((string.Format(Lang.T("ov_mon_gone"), Named(savedName ?? "")), null));
            return (items, items.Count - 1);
        }
        int at = -1;
        for (int i = 0; i < mons.Count; i++) if (mons[i] == on) { at = i; break; }
        return (items, at);
    }
}
