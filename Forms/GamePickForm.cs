
namespace GhostDeck;

/// <summary>
/// "Pick a game" (Settings → Gaming → Games → Add a game). Four places a game can come from:
/// the games played with GhostDeck running (Status → Games), the ones installed on this
/// computer, the programs open right now, and a file picked by hand. The installed games are
/// looked for only after the owner agreed on this card, and only in the stores and folders
/// ticked there. The card only picks: what the game switches on is asked by
/// <see cref="GameEditForm"/>.
/// </summary>
public sealed class GamePickForm : ScrollCardForm
{
    private enum View { Played, Installed, Open, File }
    private sealed record Row(string Name, string Sub, GameRule Game, string? Exe);

    private readonly AppSettings _s;
    private readonly Action _save;
    private readonly CardScroll _scroll = new();
    private readonly List<(Rectangle R, Action Run)> _zones = new();
    private View _view;
    private CardTextHost? _search;
    private Rectangle _searchRect;
    private string _store = "";                       // "" = all; a store key or GameLibrary.FolderStore
    private bool _asking;                             // the consent view, shown again by "Change where to look"
    private List<Row>? _played, _open;                // read once per view, by a worker
    private readonly HashSet<string> _stores;         // the ticks of the consent view; saved with the agreement
    private readonly List<string> _folders;
    private int _kb = -1;                             // what the keyboard is on: a game on the list, or a button of the view; -1 = nothing yet
    private bool _kbMoved;                            // the next paint brings it into sight
    private int _kbCount, _rowH, _rowStep;            // from the last paint
    private List<Row> _shown = new();                 // the games drawn by it: only those can be picked with the keyboard
    private string? _marked;                          // the game the keyboard was on then; a new list may have another one in its place
    private int _fileAsk;                             // the file picked last: an answer about an earlier one is dropped
    private bool _wholeDisk;                          // a whole disk was picked as the folder: the card says why it was not added

    /// <summary>The game picked: a rule already on the list, or a new one that is not on it yet. Null = the card was closed.</summary>
    public GameRule? Picked { get; private set; }

    public GamePickForm(AppSettings s, Action save)
        : base("//GAMES", Lang.T("gr_pick_title"), "", Lang.T("gen_cancel"), "")
    {
        _s = s;
        _save = save;
        _stores = new HashSet<string>(s.GameScanStores, StringComparer.OrdinalIgnoreCase);
        _folders = new List<string>(s.GameScanFolders);
        // nothing was played yet: the first view would be empty, the second one has something to do
        _view = GameSessions.All().Count > 0 ? View.Played : View.Installed;
        foreach (var r in s.GameRules) if (r.Path is { Length: > 0 } p) GameFiles.There(p);   // asked now, known by the time a game is picked
    }

    protected override int CardWidth => 660;
    protected override bool HideEmptyFields => true;
    protected override bool FocusFirstFieldOnOpen => false;
    private protected override CardScroll ActiveScroll => _scroll;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        OpenView(_view);
    }

    protected override void CreateTextFields()
    {
        _search = AddTextField("", HorizontalAlignment.Left, () => _searchRect);
        _search.SetCue(Lang.T("gr_search"));
        _search.Box.TextChanged += (_, _) =>
        {
            // what is typed is looked for in the installed games as well, from any view - once the owner agreed
            if (Query.Length > 0 && _s.GameScanAllowed && GameLibrary.Last == null && !GameLibrary.Busy) StartSearch();
            _scroll.Reset();
            _kb = Query.Length > 0 ? 0 : -1;   // Enter takes the first game found, so it is marked
            _marked = null;
            Rerender();
        };
        _search.Wheel += WheelBy;
        _search.ListKey = CardKey;
    }

    // The only button closes the card. Enter in the search field picks a game (CardKey) and never closes it.
    protected override bool Acknowledge() => !IsFocused(_search);

    // ---------------- the keyboard ----------------

    private bool ListView => !Consent && _view != View.File;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => CardKey(keyData) || base.ProcessCmdKey(ref msg, keyData);

    // Up and down walk the games, or the buttons of a view without a list; Enter picks. Ctrl+Tab changes the
    // view, and so do left and right while there is no text for the caret to move in.
    private bool CardKey(Keys key)
    {
        bool typing = IsFocused(_search), text = typing && _search!.Box.TextLength > 0;
        switch (key)
        {
            case Keys.Down: Step(1); return true;
            case Keys.Up: Step(-1); return true;
            case Keys.PageDown when ListView: Step(Math.Max(1, _scroll.View.Height / Math.Max(1, _rowStep))); return true;
            case Keys.PageUp when ListView: Step(-Math.Max(1, _scroll.View.Height / Math.Max(1, _rowStep))); return true;
            case Keys.Control | Keys.Tab: case Keys.Right when !text: OpenView((View)(((int)_view + 1) % 4)); return true;
            case Keys.Control | Keys.Shift | Keys.Tab: case Keys.Left when !text: OpenView((View)(((int)_view + 3) % 4)); return true;
            case Keys.Enter when _kb >= 0: case Keys.Space when _kb >= 0 && !typing: Choose(); return true;
            case Keys.Enter: if (!typing) Step(1); return true;   // nothing is marked: show where the keyboard is, and never close the card
            default: return false;
        }
    }

    private void Step(int by)
    {
        int n = ListView ? _shown.Count : _kbCount;
        if (n == 0) return;
        _kb = _kb < 0 ? by > 0 ? 0 : n - 1 : Math.Clamp(_kb + by, 0, n - 1);
        _kbMoved = true;
        Rerender();
    }

    private void Choose()
    {
        if (!ListView) { if (_kb < _kbCount) _zones[_zones.Count - _kbCount + _kb].Run(); }
        else if (_kb < _shown.Count) Take(_shown[_kb].Game);
    }

    // ---------------- the views ----------------

    private void OpenView(View v)
    {
        _view = v;
        _fileAsk++;
        _scroll.Reset();
        _kb = -1;
        if (_search is { IsDisposed: false }) _search.Box.Text = "";
        if (v == View.Installed && _s.GameScanAllowed && !_asking && GameLibrary.Last == null) StartSearch();
        if (v == View.Played && _played == null) ReadRows(() => PlayedRows(), r => _played = r);
        if (v == View.Open) { _open = null; ReadRows(() => OpenRows(), r => _open = r); }   // programs come and go: read again each time
        Rerender();
    }

    private void ReadRows(Func<List<Row>> read, Action<List<Row>> put)
    {
        var ui = GameLibrary.WindowThread();
        Task.Run(() =>
        {
            List<Row> rows;
            try { rows = read(); } catch (Exception ex) { AppLifecycle.Report(ex, "game-pick"); rows = new(); }
            void Done() { if (IsDisposed) return; put(rows); Rerender(); }
            if (ui != null) ui.Post(_ => Done(), null); else Done();
        });
    }

    private void StartSearch() => GameLibrary.Search(_s, () => { if (!IsDisposed) Rerender(); });

    private static List<Row> PlayedRows() =>
        GameSessions.All()
            .GroupBy(x => x.Process, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Last: g.MaxBy(x => x.End)!, Exe: g.FirstOrDefault(x => x.Exe != null)?.Exe))
            .OrderByDescending(x => x.Last.End)
            .Select(x => new Row(GameLibrary.NameOf(x.Exe, x.Last.Process), string.Format(Lang.T("gr_last"), x.Last.End.ToString("d", Lang.Culture)),
                                 New(GameLibrary.NameOf(x.Exe, x.Last.Process), x.Last.Process, x.Exe, null), x.Exe))
            .ToList();

    private List<Row> OpenRows() =>
        GameLibrary.OpenPrograms(_s)
            .Select(o => new Row(o.Name, o.Process + ".exe", New(o.Name, o.Process, o.Path, null), o.Path))
            .ToList();

    private static string StoreName(string key) =>
        GameLibrary.Stores.FirstOrDefault(s => s.Key == key).Name ?? Lang.T("gr_src_folder");

    private static GameRule New(string name, string process, string? path, string? folder) =>
        new() { Name = name, Process = process, Path = path, Folder = folder };

    private List<Row>? Rows()
    {
        string q = Query;
        List<Row>? rows = _view switch
        {
            View.Played => _played,
            View.Open => _open,
            View.Installed => InstalledRows(_store),
            _ => null,
        };
        if (q.Length == 0 || !HasSearch) return rows;
        List<Row>? Hits(List<Row>? of) => of?.Where(r => GameLibrary.Matches(q, r.Name, r.Game.Process)).ToList();
        var here = Hits(rows);
        if (here is { Count: > 0 }) return here;
        // Not in this view or store: a game the card knows from another place is better than "nothing
        // found". The line under its name says where it comes from.
        var installed = _s.GameScanAllowed ? Hits(InstalledRows("")) : null;
        if (installed is { Count: > 0 }) return installed;
        return _view == View.Installed && Hits(_played) is { Count: > 0 } played ? played : here;
    }

    private string Query => _search?.Box.Text.Trim() ?? "";

    private static List<Row>? InstalledRows(string store) =>
        GameLibrary.Last?.Where(g => store.Length == 0 || g.Store == store)
            .Select(g => new Row(g.Name, StoreName(g.Store), New(g.Name, GameRule.ProcessOf(g.Exe ?? ""), g.Exe, g.Folder), g.Exe)).ToList();

    private bool Consent => _view == View.Installed && (!_s.GameScanAllowed || _asking);
    private bool HasSearch => _view == View.Played || _view == View.Installed && !Consent;

    /// <summary>The rule on the list that already covers this game.</summary>
    private GameRule? Listed(GameRule g) =>
        GameMatcher.Find(_s.GameRules, g.Process, g.Path, p => GameFiles.There(p, _iconReady ??= IconReady)) ??
        (g.Folder is { Length: > 0 } f ? _s.GameRules.FirstOrDefault(r => f.Equals(r.Folder, StringComparison.OrdinalIgnoreCase)) : null);

    private void Take(GameRule game)
    {
        Picked = Listed(game) ?? game;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void PickFile()
    {
        int ask = ++_fileAsk;
        using var dlg = new OpenFileDialog { Filter = Lang.T("gr_file_filter") + " (*.exe)|*.exe", CheckFileExists = true, Title = Lang.T("gr_pick_title") };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string file = dlg.FileName, p = GameRule.ProcessOf(file);
        // the name is read out of the file, and that can be on a disk that takes its time
        var ui = GameLibrary.WindowThread();
        Task.Run(() =>
        {
            string name = GameLibrary.NameOf(file, p);
            void Done() { if (!IsDisposed && ask == _fileAsk && DialogResult == DialogResult.None) Take(New(name, p, file, null)); }
            if (ui != null) ui.Post(_ => Done(), null); else Done();
        });
    }

    private void AddFolder()
    {
        using var dlg = new FolderBrowserDialog { ShowNewFolderButton = false };
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedPath.Length == 0) return;
        string folder = dlg.SelectedPath;
        // whether a folder is a whole disk in disguise is asked of the disk, and that one can take its time
        var ui = GameLibrary.WindowThread();
        Task.Run(() =>
        {
            bool disk = GameLibrary.IsDiskRoot(folder);
            void Done()
            {
                if (IsDisposed) return;
                _wholeDisk = disk;
                if (!disk && !_folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) _folders.Add(folder);
                Rerender();
            }
            if (ui != null) ui.Post(_ => Done(), null); else Done();
        });
    }

    private void RemoveFolder(string folder)
    {
        _folders.Remove(folder);
        _wholeDisk = false;
        // The buttons below move up into the place of the one just pressed, and the last of them is the
        // agreement: the keyboard goes to "Add a folder", which comes right after the stores.
        if (_kb >= 0) { _kb = GameLibrary.Stores.Length; _kbMoved = true; }
        Rerender();
    }

    private void Agree()
    {
        _s.GameScanAllowed = true;
        _s.GameScanStores = GameLibrary.AllStores().Where(_stores.Contains).ToList();
        _s.GameScanFolders = new List<string>(_folders);
        _save();
        _asking = false;
        _kb = -1;
        _store = "";
        _scroll.Reset();
        StartSearch();
        Rerender();
    }

    // ---------------- painting ----------------

    private static int Ce(float v) => (int)Math.Ceiling(v);

    // One height for all views, so the card does not jump from tab to tab.
    protected override int MeasureContent(Graphics g, float k, int width) =>
        Math.Min(Ce(470 * k), Math.Max(Ce(230 * k), ContentRoom));

    protected override void PaintContent(Graphics g, float k, Rectangle area, Point origin)
    {
        _zones.Clear();
        _searchRect = Rectangle.Empty;
        Rectangle Win(Rectangle r) => new(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height);
        bool Zone(Rectangle r, Action run)
        {
            bool hot = HotZone == _zones.Count;
            _zones.Add((Win(r), run));
            return hot;
        }
        using var whiteB = new SolidBrush(White);
        using var mutedB = new SolidBrush(Muted);
        using var inkB = new SolidBrush(Ink);
        using var noteF = Dpi.Font("Segoe UI Semibold", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var nameF = Dpi.Font("Segoe UI", 14f * k, FontStyle.Bold, GraphicsUnit.Pixel);

        // ---- the four places ----
        var tabs = new[] { Lang.T("gr_tab_played"), Lang.T("gr_tab_installed"), Lang.T("gr_tab_open"), Lang.T("gr_tab_file") };
        int inset = Ce(3 * k), tabH = Math.Max(Ce(28 * k), CellFont.Height + Ce(8 * k));
        var tw = tabs.Select(t => Ce(g.MeasureString(t, CellFont).Width + 22 * k)).ToArray();
        int perRow = tw.Sum() + inset * 2 <= area.Width ? 4 : 2;      // a long language takes two rows instead of cut words
        int cell2 = perRow == 2 ? tw.Max() : 0, tabRows = 4 / perRow;
        int trackW = perRow == 4 ? tw.Sum() + inset * 2 : cell2 * 2 + inset * 2;
        var track = new Rectangle(area.X, area.Y, trackW, tabH * tabRows + inset * 2);
        PaintTrack(g, track, true);
        for (int i = 0, x = track.X + inset; i < 4; i++)
        {
            int w = perRow == 4 ? tw[i] : cell2;
            var rc = perRow == 4 ? new Rectangle(x, track.Y + inset, w, tabH) : new Rectangle(track.X + inset + i % 2 * cell2, track.Y + inset + i / 2 * tabH, w, tabH);
            x += w;
            var v = (View)i;
            PaintCell(g, rc, tabs[i], _view == v, true, Zone(rc, () => OpenView(v)));
        }
        int y = track.Bottom + Ce(10 * k);

        if (HasSearch)
        {
            var field = new Rectangle(area.X, y, area.Width, Ce(36 * k));
            _searchRect = Win(PaintField(g, field, IsFocused(_search)));
            Zone(field, () => FocusField(_search));
            y = field.Bottom + Ce(10 * k);
        }
        if (_view == View.Installed && !Consent)
        {
            // where the games came from, then the two actions
            int cx = area.X, ch = Math.Max(Ce(28 * k), CellFont.Height + Ce(8 * k)), cg = Ce(6 * k);
            void Chip(string text, bool on, bool action, Action run)
            {
                int w = Ce(g.MeasureString(text, CellFont).Width + 22 * k);
                if (cx > area.X && cx + w > area.Right) { cx = area.X; y += ch + cg; }
                var rc = new Rectangle(cx, y, w, ch);
                bool hot = Zone(rc, run);
                using (var p = RoundPath(rc, ch / 2))
                using (var b = new SolidBrush(on ? Fill : Color.FromArgb(hot ? 34 : 12, 255, 255, 255)))
                using (var pen = new Pen(on ? Fill : action ? Color.FromArgb(hot ? 255 : 130, Cyan) : Color.FromArgb(hot ? 90 : 40, 243, 247, 255), 1f))
                { g.FillPath(b, p); g.DrawPath(pen, p); }
                using var tb = new SolidBrush(on ? Color.White : action ? Cyan : hot ? White : Ink);
                g.DrawString(text, CellFont, tb, rc, CenterText);
                cx += w + cg;
            }
            var stores = GameLibrary.Stores.Where(s => _s.GameScanStores.Contains(s.Key, StringComparer.OrdinalIgnoreCase)).ToList();
            if (_s.GameScanFolders.Count > 0) stores.Add((GameLibrary.FolderStore, Lang.T("gr_src_folder")));
            Chip(Lang.T("gr_all"), _store.Length == 0, false, () => { _store = ""; _kb = -1; _scroll.Reset(); Rerender(); });
            foreach (var (key, name) in stores) Chip(name, _store == key, false, () => { _store = key; _kb = -1; _scroll.Reset(); Rerender(); });
            Chip(Lang.T("gr_again"), false, true, () => { _kb = -1; _scroll.Reset(); StartSearch(); Rerender(); });
            Chip(Lang.T("gr_where"), false, true, () => { _asking = true; _kb = -1; _scroll.Reset(); Rerender(); });
            y += ch + Ce(10 * k);
        }
        else if (_view is View.Played or View.Open)
        {
            string note = _view == View.Open ? Lang.T("gr_open_note") : string.Format(Lang.T("gr_played_note"), Lang.T("menu_status"), Lang.T("st_sub_gaming"));
            int nh = Ce(g.MeasureString(note, noteF, area.Width).Height);
            g.DrawString(note, noteF, mutedB, new RectangleF(area.X, y, area.Width, nh + k));
            y += nh + Ce(8 * k);
        }

        // ---- the scrolled part ----
        var view = new Rectangle(area.X, y, area.Width, Math.Max(Ce(40 * k), area.Bottom - y));
        int first = _zones.Count, total;
        var state = g.Save();
        g.SetClip(view, System.Drawing.Drawing2D.CombineMode.Intersect);
        if (Consent) total = PaintConsent(g, k, view, Zone, noteF, nameF);
        else if (_view == View.File) total = PaintFile(g, k, view, Zone, noteF);
        else total = PaintRows(g, k, view, Zone, noteF, nameF);
        // the button the keyboard is on; the games mark theirs themselves
        Rectangle at = Rectangle.Empty;
        _kbCount = ListView ? 0 : _zones.Count - first;
        if (!ListView && _kb >= 0 && _kbCount > 0)
        {
            _kb = Math.Min(_kb, _kbCount - 1);
            at = _zones[first + _kb].R;
            at.Offset(-origin.X, -origin.Y);
            var ring = Rectangle.Inflate(at, Ce(2 * k), Ce(2 * k));
            ring.X = Math.Max(ring.X, view.X); ring.Width = Math.Min(ring.Width, view.Right - ring.X - 1);
            using var pen = new Pen(Cyan, Math.Max(1.5f, 1.5f * k));
            using var rp = RoundPath(ring, Ce(8 * k));
            g.DrawPath(pen, rp);
        }
        else if (ListView && _kb >= 0) at = new Rectangle(view.X, view.Y - _scroll.Offset + _kb * _rowStep, 1, _rowH);
        g.Restore(state);
        // a part scrolled out of sight cannot be clicked
        var seen = Win(view);
        for (int i = first; i < _zones.Count; i++) _zones[i] = (Rectangle.Intersect(_zones[i].R, seen), _zones[i].Run);
        int was = _scroll.Offset;
        _scroll.Set(view, origin, total, k);
        if (_kbMoved && !at.IsEmpty) _scroll.Show(at.Top - view.Y + was, at.Bottom - view.Y + was);
        _kbMoved = false;
        _scroll.Paint(g);
        if (_scroll.Offset != was && IsHandleCreated) BeginInvoke(Rerender);   // the content got shorter than the scroll position
    }

    private int PaintRows(Graphics g, float k, Rectangle view, Func<Rectangle, Action, bool> zone, Font noteF, Font nameF)
    {
        using var whiteB = new SolidBrush(White);
        using var mutedB = new SolidBrush(Muted);
        var rows = Rows();
        bool busy = GameLibrary.Busy && (_view == View.Installed || HasSearch && Query.Length > 0 && rows is not { Count: > 0 });
        if (busy || rows is not { Count: > 0 })
        {
            string text = Lang.T(rows == null || busy ? "gr_busy" : "gr_nothing");
            g.DrawString(text, noteF, mutedB, new RectangleF(view.X, view.Y + 4 * k, view.Width, view.Height));
            _shown = new();
            return 0;
        }
        // a list that changed on its own (a search came back): the mark stays on its game, or goes
        static string Id(Row r) => r.Name + "|" + r.Game.Process + "|" + r.Exe;
        if (_kb >= 0 && !_kbMoved && _marked != null) _kb = rows.FindIndex(r => Id(r) == _marked) is >= 0 and var same ? same : Query.Length > 0 ? 0 : -1;
        _kb = Math.Min(_kb, rows.Count - 1);
        _marked = _kb >= 0 ? Id(rows[_kb]) : null;
        _shown = rows;
        int icon = Ce(38 * k), pad = Ce(8 * k), gap = Ce(6 * k);
        int nameH = Ce(nameF.GetHeight(g)), subH = Ce(noteF.GetHeight(g));
        int h = Math.Max(icon, nameH + subH + Ce(1 * k)) + pad * 2;
        (_rowH, _rowStep) = (h, h + gap);
        int width = view.Width - CardScroll.BarRoom(k);
        string pick = Lang.T("gr_pick"), listed = Lang.T("gr_onlist");
        int rightW = Ce(Math.Max(g.MeasureString(pick, noteF).Width, g.MeasureString(listed, noteF).Width) + 4 * k);
        for (int i = 0; i < rows.Count; i++)
        {
            int y = view.Y - _scroll.Offset + i * (h + gap);
            if (y > view.Bottom || y + h < view.Y) continue;
            var row = rows[i];
            var rc = new Rectangle(view.X, y, width, h);
            bool hot = zone(rc, () => Take(row.Game)), at = i == _kb;
            using (var p = RoundPath(new RectangleF(rc.X + 0.5f, rc.Y + 0.5f, rc.Width - 1, rc.Height - 1), Ce(7 * k)))
            using (var b = new SolidBrush(hot || at ? Color.FromArgb(0x20, 0x29, 0x3C) : Color.FromArgb(0x15, 0x1B, 0x28)))
            using (var pen = new Pen(at ? Cyan : hot ? Color.FromArgb(170, Cyan) : Color.FromArgb(0x29, 0x33, 0x47), at ? Math.Max(1.5f, 1.5f * k) : 1f))
            { g.FillPath(b, p); g.DrawPath(pen, p); }
            GameArt.PaintIcon(g, new Rectangle(rc.X + pad + Ce(2 * k), rc.Y + (h - icon) / 2, icon, icon), row.Name, row.Exe, IconReady);
            int tx = rc.X + pad + Ce(2 * k) + icon + Ce(12 * k), room = rc.Right - pad - rightW - Ce(10 * k) - tx;
            int ty = rc.Y + (h - nameH - subH - Ce(1 * k)) / 2;
            g.DrawString(row.Name, nameF, whiteB, new RectangleF(tx, ty, room, nameH), LeftText);   // dpi-ok: a game's own name; one longer than the card ends in dots
            g.DrawString(row.Sub, noteF, mutedB, new RectangleF(tx, ty + nameH + Ce(1 * k), room, subH), LeftText);
            bool on = Listed(row.Game) != null;
            using var rb = new SolidBrush(on ? Muted : hot || at ? White : Cyan);
            using var rf = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            g.DrawString(on ? listed : pick, noteF, rb, new RectangleF(rc.Right - pad - rightW - Ce(2 * k), rc.Y, rightW, h), rf);
        }
        return rows.Count * (h + gap) - gap;
    }

    private Action? _iconReady;
    private void IconReady() { if (!IsDisposed && IsHandleCreated) Rerender(); }

    private int PaintFile(Graphics g, float k, Rectangle view, Func<Rectangle, Action, bool> zone, Font noteF)
    {
        using var inkB = new SolidBrush(Ink);
        string note = Lang.T("gr_file_note"), label = Lang.T("gr_file_btn");
        int y = view.Y - _scroll.Offset + Ce(4 * k), top = y, nh = Ce(g.MeasureString(note, noteF, view.Width).Height);
        g.DrawString(note, noteF, inkB, new RectangleF(view.X, y, view.Width, nh + k));
        y += nh + Ce(14 * k);
        var btn = new Rectangle(view.X, y, ButtonW(g, label), ButtonH);
        PaintButton(g, btn, label, zone(btn, PickFile), filled: true);
        return btn.Bottom - top;
    }

    private int PaintConsent(Graphics g, float k, Rectangle view, Func<Rectangle, Action, bool> zone, Font noteF, Font nameF)
    {
        using var whiteB = new SolidBrush(White);
        using var mutedB = new SolidBrush(Muted);
        using var inkB = new SolidBrush(Ink);
        int width = view.Width - CardScroll.BarRoom(k);
        int y = view.Y - _scroll.Offset, top = y;
        int Text(string t, Font f, Brush b, int gapAfter, int w = 0)
        {
            if (w == 0) w = width;
            int h = Ce(g.MeasureString(t, f, w).Height);
            g.DrawString(t, f, b, new RectangleF(view.X, y, w, h + k));
            y += h + gapAfter;
            return h;
        }
        Text(Lang.T("gr_ask_title"), nameF, whiteB, Ce(3 * k));
        Text(Lang.T("gr_ask_note"), noteF, inkB, Ce(12 * k));

        PaintCaption(g, Lang.T("gr_stores"), view.X, y);
        y += Ce(CaptionFont.GetHeight(g) + 5 * k);
        const int Cols = 3;
        int cw = width / Cols, bh = Math.Max(Ce(28 * k), noteF.Height + Ce(8 * k)), bx = Ce(17 * k);
        for (int i = 0; i < GameLibrary.Stores.Length; i++)
        {
            var (key, name) = GameLibrary.Stores[i];
            var rc = new Rectangle(view.X + i % Cols * cw, y + i / Cols * bh, cw - Ce(6 * k), bh);
            bool on = _stores.Contains(key);
            bool hot = zone(rc, () => { if (!_stores.Remove(key)) _stores.Add(key); Rerender(); });
            PaintTick(g, new Rectangle(rc.X + 1, rc.Y + (bh - bx) / 2, bx, bx), on, hot, k);
            using var nb = new SolidBrush(on || hot ? White : Muted);
            g.DrawString(name, noteF, nb, new RectangleF(rc.X + bx + Ce(9 * k), rc.Y, rc.Width - bx - Ce(9 * k), bh), LeftText);
        }
        y += (GameLibrary.Stores.Length + Cols - 1) / Cols * bh + Ce(12 * k);

        string add = Lang.T("gr_folder_add");
        int addW = ButtonW(g, add), btnH = ButtonH;
        PaintCaption(g, Lang.T("gr_folders"), view.X, y + (btnH - Ce(CaptionFont.GetHeight(g))) / 2);
        var addR = new Rectangle(view.X + width - addW, y, addW, btnH);
        PaintButton(g, addR, add, zone(addR, AddFolder));
        y += btnH + Ce(6 * k);
        if (_wholeDisk)
        {
            using var warnB = new SolidBrush(Theme.Amber);
            Text(Lang.T("gr_folder_disk"), noteF, warnB, _folders.Count == 0 ? 0 : Ce(6 * k));
        }
        else if (_folders.Count == 0) Text(Lang.T("gr_folders_note"), noteF, mutedB, 0);
        if (_folders.Count > 0)
        {
            string rem = Lang.T("scene_delete");
            int remW = ButtonW(g, rem), n = 0;
            foreach (var f in _folders.ToArray())
            {
                if (n++ > 0) y += Ce(5 * k);
                var rr = new Rectangle(view.X + width - remW, y, remW, btnH);
                int fw = width - remW - Ce(12 * k), fh = Ce(g.MeasureString(f, noteF, fw).Height);
                g.DrawString(f, noteF, inkB, new RectangleF(view.X, y + Math.Max(0, (btnH - fh) / 2), fw, fh + k));
                PaintButton(g, rr, rem, zone(rr, () => RemoveFolder(f)), tint: SoftRed);
                y += Math.Max(btnH, fh);
            }
        }
        y += Ce(16 * k);

        bool any = _stores.Count > 0 || _folders.Count > 0;
        string ok = Lang.T("gr_agree");
        var okR = new Rectangle(view.X, y, ButtonW(g, ok), btnH);
        if (any) PaintButton(g, okR, ok, zone(okR, Agree), filled: true);
        else PaintButton(g, okR, ok, false, tint: Color.FromArgb(120, Muted));   // nowhere to look: nothing to agree to
        y += btnH;
        return y - top;
    }

    private void PaintTick(Graphics g, Rectangle r, bool on, bool hot, float k)
    {
        using var p = RoundPath(r, Ce(4 * k));
        using var b = new SolidBrush(on ? Fill : FieldBg);
        g.FillPath(b, p);
        using var pen = new Pen(on ? Fill : Color.FromArgb(hot ? 170 : 90, 243, 247, 255), 1.2f * k);
        g.DrawPath(pen, p);
        if (!on) return;
        using var tick = new Pen(Color.White, 1.9f * k) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        g.DrawLines(tick, new[] { new PointF(r.X + r.Width * .24f, r.Y + r.Height * .52f), new PointF(r.X + r.Width * .43f, r.Y + r.Height * .70f), new PointF(r.X + r.Width * .77f, r.Y + r.Height * .32f) });
    }

    protected override int ContentHit(Point p)
    {
        if (_scroll.OnBar(p)) return -1;
        for (int i = _zones.Count - 1; i >= 0; i--) if (_zones[i].R.Contains(p)) return i;
        return -1;
    }

    protected override void ContentClick(int zone) { if (zone >= 0 && zone < _zones.Count) _zones[zone].Run(); }
}
