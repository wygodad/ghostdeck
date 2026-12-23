using System.Windows.Forms;

namespace GhostDeck;

// Games (roadmap #1, #120): what the user picked for a game comes on when the game starts, and
// after the game the laptop goes back to how it was. GameWatch says when a game starts and ends;
// everything here runs on the window thread.
public sealed partial class TrayContext
{
    private GameWatch? _games;
    private GameRule? _game;                    // the game from the list that runs now
    private CrosshairStyle? _gameCrosshair;     // its crosshair: shown instead of the user's own look, never saved over it
    private string _gameCrosshairOver = "";     // the user's own look when the game started: a change of it during the game wins
    private bool _gameCrosshairHidden;          // hidden by hand during the game
    private GameReturn? _gameReturn;            // how the laptop was before the game's scene
    private int _gameStep;                      // a start or an end that waits for a long EC run is dropped when the next one comes

    private void StartGameWatch()
    {
        var ui = _ui;
        if (ui == null) return;
        _games = new GameWatch(a => ui.Post(_ => { if (!_closing) a(); }, null), OnGameStarted, OnGameEnded);
        _games.Refresh(_settings.GameRules);
    }

    /// <summary>The games list, a scene or a crosshair preset changed: the watcher takes the new list over.</summary>
    private void GamesChanged() => _games?.Refresh(_settings.GameRules);

    // A power test or a path test owns the controller while it runs; the game's scene (and the way
    // back) waits for it. Whatever comes later replaces what still waits.
    private void WhenEcFree(Action act)
    {
        int step = ++_gameStep;
        if (_ecBusy == 0) { act(); return; }
        var t = new System.Windows.Forms.Timer { Interval = 1500 };
        t.Tick += (_, _) =>
        {
            if (step == _gameStep && !_closing && _ecBusy > 0) return;
            t.Stop();
            t.Dispose();
            if (step == _gameStep && !_closing) act();
        };
        t.Start();
    }

    private void OnGameStarted(GameRule rule)
    {
        _game = rule;
        if (rule.SceneId is { Length: > 0 } id)
        {
            var scene = _settings.Scenes.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (scene == null) return;
            WhenEcFree(() =>
            {
                if (!AutoWritable) return;   // an automatic write: the firmware guard applies, as for the schedule
                ChangeLog.Add(ChangeSource.Game, string.Format(Lang.T("log_game_start"), rule.Name));
                _gameReturn = TakeReturn(scene);
                ApplyScene(scene, ChangeSource.Game);
            });
        }
        else if (rule.CrosshairPreset is { Length: > 0 } name && _settings.FindCrosshairPreset(name) is { } look)
        {
            _gameStep++;
            _gameCrosshair = look.Clone();
            _gameCrosshairOver = _settings.Crosshair.Encode();
            _gameCrosshairHidden = false;
            ChangeLog.Add(ChangeSource.Game, string.Format(Lang.T("log_game_crosshair"), rule.Name, look.Name));
            SyncGameCrosshair();
        }
    }

    private void OnGameEnded(GameRule rule)
    {
        _game = null;
        if (_gameCrosshair != null)
        {
            _gameCrosshair = null;
            _gameCrosshairHidden = false;
            SyncGameCrosshair();
        }
        var back = _gameReturn;
        _gameReturn = null;
        if (back == null || !rule.ReturnAfter) { _gameStep++; return; }   // nothing was changed, or it should stay
        WhenEcFree(() => PutBack(back, rule));
    }

    // GhostDeck closes while the game runs: there is nobody left to put things back later.
    private void EndGamesForExit()
    {
        _games?.Dispose();
        _games = null;
        if (_gameReturn is { } back && _game is { ReturnAfter: true } rule && _ecBusy == 0)
            try { PutBack(back, rule); } catch { }
        _gameReturn = null;
    }

    // ---------------- the crosshair of the game ----------------

    // On screen: the game's crosshair while its game runs (unless hidden by hand), otherwise the user's own switch.
    private void SyncGameCrosshair()
    {
        ShowCrosshairWindow(_gameCrosshair != null ? !_gameCrosshairHidden : _settings.CrosshairEnabled);
        UpdateCrosshairMenu();
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    // The user picked another look while the game shows its own: they want to see it now. The
    // monitor or an import of other settings leaves the look, and with it the game's crosshair, alone.
    private void FollowLookDuringGame()
    {
        if (_gameCrosshair == null) return;
        string now = _settings.Crosshair.Encode();
        if (now == _gameCrosshairOver) return;
        _gameCrosshairOver = now;
        _gameCrosshair = _settings.Crosshair.Clone();
        if (_crosshair is { IsDisposed: false }) _crosshair.GameStyle = _gameCrosshair;
    }

    // ---------------- before and after the game's scene ----------------

    /// <summary>
    /// What the laptop was set to before a game's scene, for the settings that scene changes -
    /// and only those: everything else is the user's and stays as it is after the game.
    /// </summary>
    private sealed class GameReturn
    {
        public required SceneDef Scene { get; init; }          // which settings to put back
        public PowerLineStatus Power;
        public string ScheduleRule = "";
        public ProfileId Profile;
        public bool CurveActive;
        public string CurveName = "";
        public int[] CpuTemp = Array.Empty<int>(), CpuSpeed = Array.Empty<int>(), GpuTemp = Array.Empty<int>(), GpuSpeed = Array.Empty<int>();
        public (Guid Scheme, uint Ac, uint Dc)? Turbo;
        public Guid? PowerMode;
        public int Hz, BrightnessPct = -1, ChargeLimit, Kbd = -1, Mic = -1, Touchpad = -1;
        public string? HzPath;
        public bool? Hdr;
        public bool Overlay, FanBoost, Webcam, WinLock, CrosshairOn;
        public int? TrueColor;
        public CrosshairStyle Look = new();
        public string? LookPreset;
    }

    // a scene that sets a profile can move the turbo mode and the Windows power mode along with it
    private bool ProfileMovesTurbo(SceneDef s) =>
        s.Profile is { } p && Enum.TryParse<ProfileId>(p, out var id) && (PowerPlan.TurboFor(_settings, id) != (-1, -1) || PowerPlan.TurboFor(_settings, _current) != (-1, -1));

    private GameReturn TakeReturn(SceneDef scene)
    {
        var s = scene.Clone();
        var b = new GameReturn
        {
            Scene = s,
            Power = SystemInformation.PowerStatus.PowerLineStatus,
            ScheduleRule = ActiveScheduleRule(DateTime.Now)?.Id ?? "",
            Profile = _current,
            CurveActive = _settings.CurveActive, CurveName = _settings.CurveName,
            CpuTemp = (int[])_settings.CurveCpuTemp.Clone(), CpuSpeed = (int[])_settings.CurveCpuSpeed.Clone(),
            GpuTemp = (int[])_settings.CurveGpuTemp.Clone(), GpuSpeed = (int[])_settings.CurveGpuSpeed.Clone(),
            ChargeLimit = _settings.ChargeLimit,
            Overlay = OverlayVisible,
            WinLock = _winLock.Enabled,
            CrosshairOn = _settings.CrosshairEnabled, Look = _settings.Crosshair.Clone(), LookPreset = _settings.CrosshairActivePreset,
        };
        // each reading on its own: one that fails is one setting not put back, not a scene not applied
        void Read(Action a) { try { a(); } catch { } }
        if (s.Turbo != null || ProfileMovesTurbo(s))
            Read(() => { if (PowerPlan.TryGetActiveScheme(out var plan) && PowerPlan.TryReadBoost(plan, out uint ac, out uint dc)) b.Turbo = (plan, ac, dc); });
        if (s.Profile != null && _settings.PowerModeSync)
            Read(() => { if (PowerPlan.TryGetUserPowerMode(out var ac, out var dc) && ac == dc) b.PowerMode = ac; });
        if (s.RefreshHz != null) Read(() => { b.Hz = Display.Current(); b.HzPath = Display.TargetPath(); });
        if (s.BrightnessPct != null) Read(() => b.BrightnessPct = Brightness.Get());
        if (s.Hdr != null) Read(() => { if (Hdr.Supported()) b.Hdr = Hdr.Enabled(); });
        if (s.TrueColor != null) Read(() => b.TrueColor = TrueColor.Recorded());
        if (s.KbdLight != null) Read(() => b.Kbd = KbdLevel());
        if (s.Webcam != null) Read(() => { RefreshWebcamState(out _); });
        b.Webcam = _webcamOn;
        if (s.Mic != null) Read(() => b.Mic = Microphone.State());
        if (s.Touchpad != null) Read(() => b.Touchpad = Touchpad.State());
        if (s.FanBoost != null) Read(() => { RefreshBoostState(out _); });
        b.FanBoost = _coolerBoost;
        return b;
    }

    /// <summary>
    /// After the game: every setting the scene changed goes back to what it was, in the same order
    /// and with the same rules as a scene. What changed on its own in the meantime wins where it
    /// has a rule of its own: another power source with the AC / battery switch on brings that
    /// source's profile, and a schedule window that began during the game comes into force.
    /// </summary>
    private void PutBack(GameReturn b, GameRule rule)
    {
        var s = b.Scene;
        using var _ec = EcBusy();
        var failed = new List<string>();
        void Step(string name, Action a)
        {
            _opError = null;
            try { a(); }
            catch (Exception ex) { _opError = ex.Message; }
            if (_opError != null) failed.Add(name + ": " + _opError);
        }
        var power = SystemInformation.PowerStatus.PowerLineStatus;
        bool otherPower = power != b.Power && power != PowerLineStatus.Unknown;

        if ((s.Profile != null || s.CurvePreset != null) && AutoWritable)
            Step("profile", () =>
            {
                if (otherPower && _settings.AutoSwitchEnabled) { ApplyForPower(power, osd: false); return; }
                SetProfile(b.Profile, osd: false, ChangeSource.Game, count: false, applyCurve: false);
                if (_opError == null) PutBackCurve(b);
            });
        if (s.FanBoost != null && AutoWritable)
            Step("fan boost", () =>
            {
                if (!RefreshBoostState(out string? why)) { _opError = why ?? Lang.T("log_read_fail"); return; }
                if (b.FanBoost != _coolerBoost) SetCoolerBoostState(b.FanBoost, osd: false);
            });
        if (b.Turbo is { } turbo)
            Step("turbo", () =>
            {
                string err = PowerPlan.PutBack(_settings, turbo.Scheme, turbo.Ac, turbo.Dc, out bool changed);
                if (err.Length > 0) _opError = "CPU turbo boost: " + err;
                if (changed || err.Length > 0) ChangeLog.Add(ChangeSource.Game, "CPU turbo boost: " + (err.Length == 0 ? PowerPlan.TurboLabels() : err));
            });
        if (b.PowerMode is { } mode && !(otherPower && _settings.AutoSwitchEnabled))
            Step("Windows power mode", () => PowerPlan.TrySetPowerMode(mode));
        if (s.ChargeLimit != null && _settings.TravelUntil == DateTime.MinValue && AutoWritable)
            Step("charge limit", () =>
            {
                if (_settings.ChargeLimit != b.ChargeLimit) { _settings.ChargeLimit = b.ChargeLimit; _settings.Save(); }
                TryApplyChargeLimit();
            });
        if (s.RefreshHz != null && b.Hz > 0)
            Step("refresh rate", () =>
            {
                if (otherPower && _settings.RefreshSwitchEnabled) { ApplyRefreshForPower(power); return; }
                int before = Display.Current();
                if (before == b.Hz) return;
                if (Display.SetRefresh(b.Hz, b.HzPath)) ChangeLog.Add(ChangeSource.Display, $"{before} Hz → {b.Hz} Hz");
                else _opError = "the display refused " + b.Hz + " Hz";
            });
        if (s.BrightnessPct != null && b.BrightnessPct >= 0)
            Step("brightness", () => { Brightness.Set(b.BrightnessPct); ChangeLog.Add(ChangeSource.Game, Lang.T("bri_title") + ": " + b.BrightnessPct + " %"); });
        if (b.Hdr is { } hdr)
            Step("HDR", () =>
            {
                if (Hdr.Enabled() == hdr) return;
                if (Hdr.Set(hdr)) ChangeLog.Add(ChangeSource.Game, "HDR: " + Lang.T(hdr ? "st_on" : "st_off"));
                else _opError = "the display refused the HDR change";
            });
        if (s.Overlay != null && OverlayVisible != b.Overlay) Step("overlay", () => SetOverlay(b.Overlay, osd: false));
        if (s.Crosshair != null)
            Step("crosshair", () =>
            {
                _settings.Crosshair.CopyFrom(b.Look);
                _settings.CrosshairActivePreset = b.LookPreset is { } lp && _settings.FindCrosshairPreset(lp) != null ? lp : null;
                _settings.Save();
                if (b.CrosshairOn != CrosshairVisible) SetCrosshair(b.CrosshairOn, osd: false);
                else ApplyCrosshairSettings();
            });
        if (b.TrueColor is { } tc) Step("True Color", () => ApplyTrueColor(tc, ChangeSource.Game, manual: false));
        if (s.KbdLight != null && b.Kbd >= 0 && AutoWritable) Step("keyboard light", () => SetKbdLight(b.Kbd, ChangeSource.Game, osd: false));
        if (s.Webcam != null && _webcamSupported && AutoWritable)
            Step("webcam", () =>
            {
                if (!RefreshWebcamState(out string? why)) { _opError = why ?? Lang.T("log_read_fail"); return; }
                if (b.Webcam != _webcamOn) SetWebcamState(b.Webcam, ChangeSource.Game, osd: false);
            });
        if (s.Mic != null && b.Mic >= 0) Step("microphone", () => { if (Microphone.State() is >= 0 and var m && m != b.Mic) SetMicState(b.Mic == 1, ChangeSource.Game, osd: false); });
        if (s.WinLock != null && _winLock.Enabled != b.WinLock) Step("Windows key lock", () => SetWinLockState(b.WinLock, ChangeSource.Game, osd: false));
        if (s.Touchpad != null && b.Touchpad >= 0) Step("touchpad", () => { if (Touchpad.State() is >= 0 and var t && t != b.Touchpad) SetTouchpadState(b.Touchpad == 1, ChangeSource.Game, osd: false); });

        string partly = string.Join("; ", failed);
        _opError = failed.Count == 0 ? null : "after the game, not everything went back: " + partly;
        ChangeLog.Add(ChangeSource.Game, string.Format(Lang.T("log_game_back"), rule.Name), partly);
        if (!_closing)
        {
            if (failed.Count == 0) _osd.ShowProfile(OsdPrefix + rule.Name, Lang.T("game_back_osd"), _settings.ColorFor(_current));
            else _osd.ShowProfile(OsdPrefix + rule.Name, string.Format(Lang.T("game_back_partly"), failed.Count), Theme.Amber);
            if (!AutomationPaused && (ActiveScheduleRule(DateTime.Now)?.Id ?? "") is { Length: > 0 } now && now != b.ScheduleRule) CheckSchedule(applyNow: true);
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
    }

    // The profile's recipe has just put the stock fans back; a curve that ran before the game is
    // written again. The record of the live curve goes back with it in either case.
    private void PutBackCurve(GameReturn b)
    {
        _settings.CurveActive = b.CurveActive;
        _settings.CurveName = b.CurveName;
        _settings.CurveCpuTemp = b.CpuTemp; _settings.CurveCpuSpeed = b.CpuSpeed;
        _settings.CurveGpuTemp = b.GpuTemp; _settings.CurveGpuSpeed = b.GpuSpeed;
        _settings.Save();
        RestoreActiveCurve();   // no-op without a live curve, and in Silent
    }
}
