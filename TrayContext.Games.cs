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
    private GameReturn? _gameReturn;            // how the laptop was before the running game's scene
    // What waits while a test owns the controller. Kept apart: the way back of a game that has ended
    // must not be lost when the next game starts before the test is over.
    private (GameReturn Back, GameRule Rule)? _returnDue;
    private GameRule? _sceneDue;
    private System.Windows.Forms.Timer? _dueTimer;

    private void StartGameWatch()
    {
        var ui = _ui;
        if (ui == null) return;
        _games = new GameWatch(a => ui.Post(_ => { if (!_closing) a(); }, null), OnGameStarted, OnGameEnded);
        _games.Refresh(_settings.GameRules);
    }

    /// <summary>The games list, a scene or a crosshair preset changed: the watcher takes the new list over.</summary>
    private void GamesChanged() => _games?.Refresh(_settings.GameRules);

    /// <summary>The rule as the list has it now: the return switch can be moved while the game runs.</summary>
    private GameRule Current(GameRule rule) =>
        _settings.GameRules.FirstOrDefault(r => r.Id.Equals(rule.Id, StringComparison.OrdinalIgnoreCase)) ?? rule;

    // A power test, a path test or a fan test owns the controller while it runs; the way back and the
    // next scene wait for it. The way back goes first: a scene has to find the laptop as it was
    // before any game, or the state of the last game would be remembered as the user's own.
    private void RunGameSteps()
    {
        if (_closing || _returnDue == null && _sceneDue == null) { _dueTimer?.Stop(); return; }
        if (_ecBusy > 0)
        {
            if (_dueTimer == null)
            {
                _dueTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                _dueTimer.Tick += (_, _) => RunGameSteps();
            }
            _dueTimer.Start();
            return;
        }
        _dueTimer?.Stop();
        if (_returnDue is { } due)
        {
            _returnDue = null;
            if (Current(due.Rule).ReturnAfter) PutBack(due.Back, due.Rule);
        }
        if (_sceneDue is { } rule)
        {
            _sceneDue = null;
            ApplyGameScene(rule);
        }
    }

    private void ApplyGameScene(GameRule rule)
    {
        if (!AutoWritable) return;   // an automatic write: the firmware guard applies, as for the schedule
        var scene = _settings.Scenes.FirstOrDefault(s => s.Id.Equals(rule.SceneId, StringComparison.OrdinalIgnoreCase));
        if (scene == null) return;
        ChangeLog.Add(ChangeSource.Game, string.Format(Lang.T("log_game_start"), rule.Name));
        var skipped = new List<string>();
        _gameReturn = TakeReturn(scene, skipped);
        // What could not be read could not be put back either, so the scene leaves it alone and says
        // so. Without the way back there is nothing to put back: the scene comes on whole.
        if (Current(rule).ReturnAfter) ApplyScene(_gameReturn.Scene.Clone(), ChangeSource.Game, skipped);
        else ApplyScene(scene, ChangeSource.Game);
    }

    private void OnGameStarted(GameRule rule)
    {
        _game = rule;
        if (rule.SceneId is { Length: > 0 }) { _sceneDue = rule; RunGameSteps(); }
        else if (rule.CrosshairPreset is { Length: > 0 } name && _settings.FindCrosshairPreset(name) is { } look)
        {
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
        _sceneDue = null;   // its scene was still waiting: nothing was changed
        if (_gameCrosshair != null)
        {
            _gameCrosshair = null;
            _gameCrosshairHidden = false;
            SyncGameCrosshair();
        }
        if (_gameReturn is not { } back) return;
        _gameReturn = null;
        if (!Current(rule).ReturnAfter) return;   // it should stay as the scene left it
        _returnDue = (back, rule);
        RunGameSteps();
    }

    // GhostDeck closes while the game runs, or before a test let the way back through: there is nobody
    // left to put things back later. free = no test holds the controller any more.
    private void EndGamesForExit(bool free)
    {
        _games?.Dispose();
        _games = null;
        _dueTimer?.Stop();
        _sceneDue = null;
        var due = _returnDue ?? (_gameReturn is { } back && _game is { } game ? (back, game) : null);
        _returnDue = null;
        _gameReturn = null;
        if (free && due is { } d && Current(d.Rule).ReturnAfter)
        {
            try { PutBack(d.Back, d.Rule); } catch { }
            // True Color is switched by a worker, which would end with the app
            if (d.Back.TrueColor != null) try { _trueColorWork?.Wait(5000); } catch { }
        }
    }

    // The panic reset puts the laptop into its stock state, and it is newer than anything a game
    // remembers: what it reset does not come back after the game, everything else does.
    private void ForgetGameReturn()
    {
        _sceneDue = null;
        foreach (var b in new[] { _gameReturn, _returnDue?.Back })
        {
            if (b == null) continue;
            var s = b.Scene;
            s.Profile = null; s.CurvePreset = null; s.FanBoost = null;
            s.WinLock = null; s.Touchpad = null; s.Webcam = null;
            b.PowerModes = null;
            if (s.Turbo == null) b.Turbo = null;   // remembered only because the profile can move it
        }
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
        public bool CurveRan;                                  // the controller ran a curve of its own, whatever the settings say
        public (int[] cpuTemp, int[] cpuSpeed, int[] gpuTemp, int[] gpuSpeed) Curve;
        // the settings' record of the last curve goes back as it was, also when no curve ran
        public bool CurveActive;
        public string CurveName = "";
        public int[] CpuTemp = Array.Empty<int>(), CpuSpeed = Array.Empty<int>(), GpuTemp = Array.Empty<int>(), GpuSpeed = Array.Empty<int>();
        public (Guid Scheme, uint Ac, uint Dc)? Turbo;
        public (Guid Ac, Guid Dc)? PowerModes;                 // Windows keeps one for the charger and one for the battery
        public int Hz, BrightnessPct = -1, ChargeLimit, Kbd = -1, Touchpad = -1;
        public string? HzPath;
        public List<Hdr.Screen> Hdr = new();                   // every display and every microphone on its own
        public List<Microphone.Device> Mic = new();
        public bool Overlay, FanBoost, Webcam, WinLock, CrosshairOn;
        public int? TrueColor;
        public CrosshairStyle Look = new();
        public string? LookPreset;
    }

    // The profiles set between here and the end of the way back: the scene's, Balanced when its curve
    // meets Silent, and the present one again after the game. Empty = the scene leaves them alone.
    private List<ProfileId> ProfilesSetBy(SceneDef s)
    {
        var list = new List<ProfileId>();
        if (s.Profile == null && s.CurvePreset == null) return list;
        list.Add(_current);
        if (Enum.TryParse<ProfileId>(s.Profile, out var id)) list.Add(id);
        if (s.CurvePreset is { Length: > 0 } && list[^1] == ProfileId.Silent) list.Add(ProfileId.Balanced);
        return list;
    }

    /// <summary>
    /// Reads the present state of everything the scene changes. The scene inside the result is the
    /// one to put back, and with the way back on also the one to apply: a setting that could not be
    /// read is taken out of it and named in <paramref name="skipped"/>.
    /// </summary>
    private GameReturn TakeReturn(SceneDef scene, List<string> skipped)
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
        // each reading on its own: one that fails takes out one setting, not the scene
        void Read(string name, Func<bool> read, Action leave)
        {
            string why = "";
            try { if (read()) return; } catch (Exception ex) { why = " (" + ex.Message + ")"; }
            leave();
            skipped.Add(name + ": left as it is, its state before the game could not be read" + why);
        }
        if ((s.Profile != null || s.CurvePreset != null) && !_simulate && _device?.FanCurve is { } fc)
            Read("profile and fan curve", () =>
            {
                // the controller is asked, not the settings: their record of a curve stays also after a
                // profile that switched the curve off
                b.CurveRan = FanModeInForce() == fc.AdvancedModeValue;
                if (!b.CurveRan) return true;
                using (Ec.Fresh())
                {
                    if (Ec.ReadFanCurve(_device!) is not { } curve) return false;
                    b.Curve = curve;
                }
                return true;
            }, () => { s.Profile = null; s.CurvePreset = null; });
        // a profile can bring a turbo mode and a Windows power mode along
        var profiles = ProfilesSetBy(s);
        if (s.Turbo != null || profiles.Any(p => PowerPlan.TurboFor(_settings, p) != (-1, -1)))
            Read("turbo", () =>
            {
                if (!PowerPlan.TryGetActiveScheme(out var plan) || !PowerPlan.TryReadBoost(plan, out uint ac, out uint dc)) return false;
                b.Turbo = (plan, ac, dc);
                return true;
            }, () => s.Turbo = null);
        // without an answer there is nothing to put back: a Windows that cannot say it has only the one overlay setting
        if (profiles.Count > 0 && _settings.PowerModeSync && PowerPlan.TryGetUserPowerMode(out var modeAc, out var modeDc)) b.PowerModes = (modeAc, modeDc);
        // travel mode holds the limit: the scene does not touch it, so there is nothing to put back
        if (_settings.TravelUntil != DateTime.MinValue) s.ChargeLimit = null;
        if (s.RefreshHz != null) Read("refresh rate", () => { b.Hz = Display.Current(); b.HzPath = Display.TargetPath(); return b.Hz > 0; }, () => s.RefreshHz = null);
        if (s.BrightnessPct != null && Brightness.Supported) Read("brightness", () => (b.BrightnessPct = Brightness.Get()) >= 0, () => s.BrightnessPct = null);
        if (s.Hdr != null) b.Hdr = Hdr.States();
        if (s.TrueColor != null) try { b.TrueColor = TrueColor.Recorded(); } catch { }
        if (s.KbdLight != null && _kbdAddr != 0) Read("keyboard light", () => (b.Kbd = KbdLevel()) >= 0, () => s.KbdLight = null);
        if (s.Webcam != null && _webcamSupported) Read("webcam", () => RefreshWebcamState(out _), () => s.Webcam = null);
        b.Webcam = _webcamOn;
        if (s.Mic != null) Read("microphone", () => { if (Microphone.States() is not { } mics) return false; b.Mic = mics; return true; }, () => s.Mic = null);
        if (s.Touchpad != null) try { b.Touchpad = Touchpad.State(); } catch { }
        if (s.FanBoost != null) Read("fan boost", () => RefreshBoostState(out _), () => s.FanBoost = null);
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
        bool newSource = otherPower && _settings.AutoSwitchEnabled;   // the profile of the present source counts, not the one from before the game
        if (!AutoWritable && (s.Profile != null || s.CurvePreset != null || s.FanBoost != null || s.ChargeLimit != null || s.KbdLight != null || s.Webcam != null))
            failed.Add("settings of the laptop: automatic writes are paused");

        void Boost(bool on)
        {
            if (!RefreshBoostState(out string? why)) { _opError = why ?? Lang.T("log_read_fail"); return; }
            if (on != _coolerBoost) SetCoolerBoostState(on, osd: false);
        }
        // Fan Boost that has to go off goes first, one that has to come on goes last: switching it off
        // writes the fan mode, and the profile and the curve have to have the last word on that one.
        if (s.FanBoost != null && !b.FanBoost && AutoWritable) Step("fan boost", () => Boost(false));
        if ((s.Profile != null || s.CurvePreset != null) && AutoWritable)
            Step("profile and fan curve", () =>
            {
                PutBackCurveRecord(b);
                if (newSource) { ApplyForPower(power, osd: false); return; }
                SetProfile(b.Profile, osd: false, ChangeSource.Game, count: false, applyCurve: false);
                if (_opError == null && b.CurveRan) PutBackCurve(b);
            });
        if (s.FanBoost != null && b.FanBoost && AutoWritable) Step("fan boost", () => Boost(true));
        if (b.Turbo is { } turbo)
            Step("turbo", () =>
            {
                uint ac = turbo.Ac, dc = turbo.Dc;
                if (newSource && ProfileForPower(power) is { } id && PowerPlan.TryGetActiveScheme(out var plan) && plan == turbo.Scheme)
                    (ac, dc) = PowerPlan.AfterGame(PowerPlan.TurboFor(_settings, id), PowerPlan.BoostModes().Select(m => m.Value), ac, dc);
                string err = PowerPlan.PutBack(_settings, turbo.Scheme, ac, dc, out bool changed);
                if (err.Length > 0) _opError = "CPU turbo boost: " + err;
                if (changed || err.Length > 0) ChangeLog.Add(ChangeSource.Game, "CPU turbo boost: " + (err.Length == 0 ? PowerPlan.TurboLabels() : err));
            });
        if (b.PowerModes is { } modes && !newSource)
            Step("Windows power mode", () => { if (!PowerPlan.TrySetPowerModes(modes.Ac, modes.Dc)) _opError = Lang.T("pw_err_write"); });
        if (s.ChargeLimit != null && AutoWritable)
            Step("charge limit", () =>
            {
                if (_settings.TravelUntil != DateTime.MinValue)
                {
                    // Travel mode began during the game and will go back to the limit it found, the
                    // scene's one: it gets the user's own instead. The limit of now is travel mode's.
                    if (_settings.TravelPrevLimit == s.ChargeLimit) { _settings.TravelPrevLimit = b.ChargeLimit; _settings.Save(); }
                    return;
                }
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
        if (b.Hdr.Count > 0)
            Step("HDR", () =>
            {
                if (!Hdr.PutBack(b.Hdr, out bool changed)) _opError = "the display refused the HDR change";
                if (changed) ChangeLog.Add(ChangeSource.Game, "HDR: " + Lang.T(b.Hdr.Any(d => d.On) ? "st_on" : "st_off"));
            });
        if (s.Overlay != null && OverlayVisible != b.Overlay) Step("overlay", () => SetOverlay(b.Overlay, osd: false));
        if (s.Crosshair != null)
            Step("crosshair", () =>
            {
                _settings.Crosshair.CopyFrom(b.Look);
                _settings.CrosshairActivePreset = b.LookPreset is { } lp && _settings.FindCrosshairPreset(lp) != null ? lp : null;
                if (_gameCrosshair != null)
                {
                    // another game shows a crosshair of its own by now: only what comes after it changes
                    _settings.CrosshairEnabled = b.CrosshairOn;
                    _settings.Save();
                    _gameCrosshairOver = _settings.Crosshair.Encode();
                    UpdateCrosshairMenu();
                    return;
                }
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
        if (b.Mic.Count > 0)
            Step("microphone", () =>
            {
                if (Microphone.PutBack(b.Mic)) ChangeLog.Add(ChangeSource.Game, Lang.T("mic_title") + ": " + Lang.T(b.Mic[0].On ? "st_on" : "st_off"));
            });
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

    // The profile's recipe has just put the stock fans back; the curve that ran before the game is
    // written again. A write that fails is tried once more, then named like any other step.
    private void PutBackCurve(GameReturn b)
    {
        for (int left = 1; ; left--)
        {
            try
            {
                WriteCurveBack(b.Curve.cpuTemp, b.Curve.cpuSpeed, b.Curve.gpuTemp, b.Curve.gpuSpeed, b.CurveActive ? b.CurveName : "", ChangeSource.Game);
                return;
            }
            catch (Exception ex) { if (left == 0) { _opError = "the fan curve: " + ex.Message; return; } }
        }
    }

    private void PutBackCurveRecord(GameReturn b)
    {
        _settings.CurveActive = b.CurveActive;
        _settings.CurveName = b.CurveName;
        _settings.CurveCpuTemp = b.CpuTemp; _settings.CurveCpuSpeed = b.CpuSpeed;
        _settings.CurveGpuTemp = b.GpuTemp; _settings.CurveGpuSpeed = b.GpuSpeed;
        _settings.Save();
    }
}
