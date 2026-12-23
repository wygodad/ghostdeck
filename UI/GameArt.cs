using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace GhostDeck;

/// <summary>
/// What the games screens draw with (Settings → Gaming → Games, the "Pick a game" card, the game's
/// own card, the after-game report): the icon of a game, and small pictures of crosshairs.
/// </summary>
internal static class GameArt
{
    // ---------------- the icon of a game ----------------

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string file, int index, int cx, int cy, IntPtr[] icons, IntPtr ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    private static readonly object Gate = new();
    private static readonly Dictionary<(string Path, int Size), Bitmap?> Icons = new();
    private static readonly Queue<(string Path, int Size)> Wanted = new();
    private static readonly Dictionary<Action, Action> Waiting = new();   // who asked → the call on their thread
    private static bool _working;
    private const int MaxIcons = 400;

    /// <summary>
    /// The icon out of the game's program, or null while it is being read (and when there is
    /// none). A worker reads it - a program on a slow disk must not hold the window -
    /// and <paramref name="ready"/> is called on the window's thread when there is something new.
    /// </summary>
    public static Bitmap? Icon(string? path, int size, Action ready)
    {
        if (string.IsNullOrEmpty(path) || size < 8) return null;
        var key = (path.ToLowerInvariant(), size);
        lock (Gate)
        {
            if (Icons.TryGetValue(key, out var have)) return have;
            if (Icons.Count >= MaxIcons) Icons.Clear();
            Icons[key] = null;
            Wanted.Enqueue(key);
            var ui = GameLibrary.WindowThread() ?? new WindowsFormsSynchronizationContext();   // asked while a window is drawn: there is one
            Waiting[ready] = () => ui.Post(_ => ready(), null);
            if (_working) return null;
            _working = true;
        }
        Task.Run(Work);
        return null;
    }

    private static void Work()
    {
        long told = Environment.TickCount64;
        while (true)
        {
            (string Path, int Size) next;
            lock (Gate)
            {
                if (Wanted.Count == 0) { _working = false; Tell(); return; }
                next = Wanted.Dequeue();
            }
            var bmp = Read(next.Path, next.Size);
            lock (Gate)
            {
                Icons[next] = bmp;
                // a long list fills in a few times a second, not once per icon
                if (Environment.TickCount64 - told >= 200) { Tell(); told = Environment.TickCount64; }
            }
        }

        static void Tell()
        {
            var calls = Waiting.Values.ToArray();
            if (Wanted.Count == 0) Waiting.Clear();
            foreach (var c in calls) try { c(); } catch { }   // the window has gone
        }
    }

    private static Bitmap? Read(string path, int size)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var h = new IntPtr[1];
            if (PrivateExtractIconsW(path, 0, size, size, h, IntPtr.Zero, 1, 0) is 0 or uint.MaxValue || h[0] == IntPtr.Zero) return null;
            try { using var ic = System.Drawing.Icon.FromHandle(h[0]); return ic.ToBitmap(); }
            finally { DestroyIcon(h[0]); }
        }
        catch { return null; }
    }

    // Deep enough for white letters on both themes.
    private static readonly Color[] Tiles =
    {
        Color.FromArgb(0x7A, 0x22, 0x30), Color.FromArgb(0xA3, 0x3D, 0x22), Color.FromArgb(0x2B, 0x7F, 0x8C), Color.FromArgb(0x4B, 0x5D, 0x8F),
        Color.FromArgb(0x6B, 0x4A, 0x22), Color.FromArgb(0x3F, 0x6A, 0x72), Color.FromArgb(0x4D, 0x5A, 0x2C), Color.FromArgb(0x5F, 0x3C, 0x86),
    };

    /// <summary>"System Shock" → "SS", "ISLANDERS" → "I".</summary>
    public static string Initials(string name)
    {
        var words = name.Split(new[] { ' ', '-', '_', ':', '.' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToArray();
        string s = string.Concat(words.Take(2).Select(w => w[0]));
        return s.Length == 0 ? "?" : Lang.Upper(s);
    }

    /// <summary>The game's icon, or a tile with its initials while there is none.</summary>
    public static void PaintIcon(Graphics g, Rectangle r, string name, string? exe, Action ready)
    {
        if (Icon(exe, r.Width, ready) is { } bmp)
        {
            g.DrawImage(bmp, r);
            return;
        }
        int h = 0;
        foreach (char c in name) h = (h * 31 + char.ToLowerInvariant(c)) & 0x7FFFFFFF;
        using (var p = Theme.RoundRect(new RectangleF(r.X, r.Y, r.Width, r.Height), r.Width * 0.2f))
        using (var b = new SolidBrush(Tiles[h % Tiles.Length]))
            g.FillPath(b, p);
        using var f = Dpi.Font("Segoe UI", r.Height * 0.36f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString(Initials(name), f, Brushes.White, r, fmt);
        g.TextRenderingHint = hint;
    }
}

/// <summary>Small pictures of crosshairs at their real size, made smaller only when they do not fit. Keeps what it drew.</summary>
internal sealed class CrosshairThumbs : IDisposable
{
    private readonly Dictionary<(string Look, int Px), Bitmap> _made = new();
    private Bitmap? _image;
    private bool _imageRead;

    /// <summary>The backing a crosshair is shown on in both themes: the usual colours of one are bright.</summary>
    public static readonly Color Back = Color.FromArgb(0x16, 0x1B, 0x26);

    public void Draw(Graphics g, CrosshairStyle look, RectangleF box, float k)
    {
        int px = Math.Max(8, (int)Math.Floor(Math.Min(box.Width, box.Height)));
        var key = (look.Encode(), px);
        if (!_made.TryGetValue(key, out var bmp))
        {
            if (_made.Count > 200) Clear();
            _made[key] = bmp = Make(look, px, k);
        }
        g.DrawImage(bmp, new RectangleF((int)(box.X + (box.Width - px) / 2f), (int)(box.Y + (box.Height - px) / 2f), px, px));
    }

    private Bitmap Make(CrosshairStyle look, int px, float k)
    {
        if (look.KindId == CrosshairKind.Image && !_imageRead) { _imageRead = true; _image = CrosshairPainter.LoadImage(); }
        var st = look.Clone();
        st.OffsetX = st.OffsetY = 0;
        using var full = CrosshairPainter.Render(st, st.KindId == CrosshairKind.Image ? _image : null, k);
        var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        // the bitmap of a look carries its empty margin; only the drawing has to fit
        var ink = Ink(full);
        float sc = Math.Min(1f, px / (float)Math.Max(1, Math.Max(ink.Width, ink.Height)));
        float w = ink.Width * sc, h = ink.Height * sc;
        g.DrawImage(full, new RectangleF((px - w) / 2f, (px - h) / 2f, w, h), ink, GraphicsUnit.Pixel);
        return bmp;
    }

    private static Rectangle Ink(Bitmap b)
    {
        int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            var row = new int[b.Width];
            for (int y = 0; y < b.Height; y++)
            {
                Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length);
                for (int x = 0; x < row.Length; x++)
                {
                    if ((row[x] >>> 24) < 10) continue;
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (y < y0) y0 = y; if (y > y1) y1 = y;
                }
            }
        }
        finally { b.UnlockBits(d); }
        if (x1 < 0) return new Rectangle(0, 0, b.Width, b.Height);
        // the same margin on both sides, so an uneven look (the T shape) keeps its centre
        int mx = Math.Min(x0, b.Width - 1 - x1), my = Math.Min(y0, b.Height - 1 - y1);
        return new Rectangle(mx, my, b.Width - 2 * mx, b.Height - 2 * my);
    }

    private void Clear() { foreach (var b in _made.Values) b.Dispose(); _made.Clear(); }

    public void Dispose() { Clear(); _image?.Dispose(); _image = null; _imageRead = false; }
}

/// <summary>
/// The crosshairs a game (or the after-game report) offers: the saved presets, and for someone
/// who has not saved any, the ready-made shapes in the colour of their crosshair. Taking a
/// ready-made one saves it as a preset, so it can be changed later like any other.
/// </summary>
internal static class CrosshairChoices
{
    public sealed record Item(string Name, CrosshairStyle Look, bool ReadyMade);

    public static List<Item> Of(AppSettings s)
    {
        if (s.CrosshairPresets.Count > 0) return s.CrosshairPresets.Select(p => new Item(p.Name, p, false)).ToList();
        var list = new List<Item>();
        for (int i = 0; i < SettingsPage.KindKeys.Length; i++)
        {
            if (i == (int)CrosshairKind.Image) continue;
            var look = s.Crosshair.Clone();
            look.Kind = i;
            look.Name = Lang.T(SettingsPage.KindKeys[i]);
            list.Add(new Item(look.Name, look, true));
        }
        return list;
    }

    /// <summary>The preset name to write into a rule. Does not save the settings.</summary>
    public static string Take(AppSettings s, Item it)
    {
        if (it.ReadyMade && s.FindCrosshairPreset(it.Name) == null)
        {
            var p = it.Look.Clone();
            p.Name = it.Name;
            s.CrosshairPresets.Add(p);
        }
        return it.Name;
    }
}

/// <summary>What a rule switches on, ready to be shown as a chip: a scene with its icon and colour, or a crosshair.</summary>
internal readonly record struct GameChoice(string Text, string Glyph, Color? Color, CrosshairStyle? Cross, bool IsScene, bool IsSet)
{
    public static GameChoice Of(GameRule r, AppSettings s)
    {
        if (r.SceneId is { Length: > 0 } id && s.Scenes.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } sc) return Of(sc, s);
        if (r.CrosshairPreset is { Length: > 0 } n && s.FindCrosshairPreset(n) is { } look) return new(look.Name, "", null, look, false, true);
        return new(Lang.T("gr_none"), "", null, null, false, false);
    }

    public static GameChoice Of(SceneDef sc, AppSettings s) => new(sc.Name, sc.Glyph, sc.ColorValue, CrossOf(sc, s), true, true);

    /// <summary>The crosshair a scene switches on; null when it leaves the crosshair alone or switches it off.</summary>
    public static CrosshairStyle? CrossOf(SceneDef sc, AppSettings s) =>
        sc.Crosshair != true ? null : sc.CrosshairPreset is { Length: > 0 } p && s.FindCrosshairPreset(p) is { } look ? look : s.Crosshair;
}

/// <summary>
/// The chip of a game's choice: a scene in its colour with its icon (and the crosshair it brings),
/// or a crosshair with its name. The same on the games list, in the scene editor and on both themes.
/// </summary>
internal static class GameChipPaint
{
    // Parts of the chip's height. The crosshair keeps a quarter of it free above and below, and
    // the same to the round end: a chip is a pill, so a taller picture would touch its outline.
    private const float Pad = 0.42f;        // the end of the pill to a text
    private const float CrossPad = 0.36f;   // the end of the pill to the crosshair's place
    private const float Place = 0.62f;      // that place; on a light page it is the dark tile
    private const float Look = 0.50f;       // the crosshair in it
    private const float ToText = 0.10f;     // from the place to the name
    private const float ToLine = 0.16f;     // from the name to the line, and from the line to the place

    private static int Ce(float v) => (int)Math.Ceiling(v);
    private static Font TextFont(int height) => Dpi.Font("Segoe UI Semibold", height * 0.46f, FontStyle.Regular, GraphicsUnit.Pixel);
    private static Font GlyphFont(int height) => Dpi.Font("Segoe UI Emoji", height * 0.50f, FontStyle.Regular, GraphicsUnit.Pixel);

    public static int Width(Graphics g, GameChoice c, int height, float k)
    {
        using var f = TextFont(height);
        float w = height * 2 * Pad + g.MeasureString(c.Text, f).Width;
        if (c.IsScene && c.Glyph.Length > 0) { using var gf = GlyphFont(height); w += g.MeasureString(c.Glyph, gf).Width; }
        if (c.Cross != null) w += height * (Place + CrossPad - Pad + (c.IsScene ? 2 * ToLine : ToText));
        return Ce(w) + 2;
    }

    /// <summary>Paints the chip into <paramref name="r"/>; a name longer than the room ends in dots (it is in full on the card behind "Change").</summary>
    public static void Paint(Graphics g, Rectangle r, GameChoice c, CrosshairThumbs thumbs, float k, bool dark)
    {
        var smooth = g.SmoothingMode; var hint = g.TextRenderingHint;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        Color ink = dark ? Color.FromArgb(0xF3, 0xF7, 0xFF) : Color.FromArgb(0x1F, 0x24, 0x30);
        Color edge = !c.IsSet ? (dark ? Color.FromArgb(0xFF, 0xC1, 0x5D) : Color.FromArgb(0xCC, 0x7A, 0x12))
                   : c.Color ?? (dark ? Color.FromArgb(0x3A, 0x47, 0x63) : Color.FromArgb(0xB9, 0xC1, 0xCE));
        bool tinted = c.Color != null || !c.IsSet;
        float line = Math.Max(1.2f, 1.6f * k);
        using (var p = Theme.RoundRect(new RectangleF(r.X + line / 2, r.Y + line / 2, r.Width - line, r.Height - line), (r.Height - line) / 2f))
        {
            using var b = new SolidBrush(tinted ? Color.FromArgb(dark ? 40 : 26, edge) : dark ? Color.FromArgb(0x16, 0x1D, 0x2B) : Color.White);
            g.FillPath(b, p);
            using var pen = new Pen(edge, line);
            g.DrawPath(pen, p);
        }
        using var fmt = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        float x = r.X + r.Height * Pad, right = r.Right - r.Height * Pad, place = r.Height * Place;
        void Cross(CrosshairStyle look, float at)
        {
            var box = new RectangleF(at, r.Y + (r.Height - place) / 2f, place, place);
            if (!dark) { using var bp = Theme.RoundRect(box, place * 0.25f); using var bb = new SolidBrush(CrosshairThumbs.Back); g.FillPath(bb, bp); }   // a bright crosshair on a light page
            float inset = r.Height * (Place - Look) / 2f;
            thumbs.Draw(g, look, RectangleF.Inflate(box, -inset, -inset), k);
        }
        if (c.IsScene)
        {
            if (c.Glyph.Length > 0)
            {
                using var gf = GlyphFont(r.Height);
                using var gb = new SolidBrush(c.Color ?? (dark ? Color.FromArgb(0x3D, 0xE3, 0xFF) : Color.FromArgb(0x3C, 0x7D, 0xFF)));
                float gw = g.MeasureString(c.Glyph, gf).Width;
                g.DrawString(c.Glyph, gf, gb, new RectangleF(x - r.Height * 0.08f, r.Y, gw + 2, r.Height), fmt);
                x += gw;
            }
            if (c.Cross != null)
            {
                right = r.Right - r.Height * CrossPad - place;
                Cross(c.Cross, right);
                right -= r.Height * ToLine;
                using var sp = new Pen(Color.FromArgb(70, edge), 1f);
                g.DrawLine(sp, right, r.Y + r.Height * 0.24f, right, r.Bottom - r.Height * 0.24f);
                right -= r.Height * ToLine;
            }
        }
        else if (c.Cross != null)
        {
            x = r.X + r.Height * CrossPad;
            Cross(c.Cross, x);
            x += place + r.Height * ToText;
        }
        using var f = TextFont(r.Height);
        using var tb = new SolidBrush(c.IsSet ? ink : edge);
        g.DrawString(c.Text, f, tb, new RectangleF(x, r.Y, Math.Max(4, right - x + 2 * k), r.Height), fmt);
        g.SmoothingMode = smooth; g.TextRenderingHint = hint;
    }
}
