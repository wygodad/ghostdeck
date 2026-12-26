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
        int sets = _profileSets;
        // What could not be read could not be put back either, so the scene leaves it alone and says
        // so. Without the way back there is nothing to put back: the scene comes on whole.
        if (Current(rule).ReturnAfter) ApplyScene(_gameReturn.Scene.Clone(), ChangeSource.Game, skipped, _gameReturn);
        else
        {
            // The way back can still be switched on during the game. The scene notes the displays,
            // the microphones and the camera it really switched, and only those go back then: one
            // that Windows or the controller refused was never the scene's, and stays as the user
            // has it by the end of the game.
            ApplyScene(scene, ChangeSource.Game, note: _gameReturn);
        }
        _gameReturn.ProfileAfter = _current;
        if (_profileSets == sets) _gameReturn.SetsProfile = false;   // the laptop refused the profile, so nothing followed it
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
        if (_gameReturn is { } back)
        {
            _gameReturn = null;
            if (Current(rule).ReturnAfter) { _returnDue = (back, rule); RunGameSteps(); }   // otherwise it stays as the scene left it
        }
        // A report whose measuring ended with the overlay, while the game went on. It still waits when
        // another game from the list has taken over by now (the next game, or this one under a new
        // choice): a window over a running game helps nobody.
        if (_heldReport is { } report && _games?.GameOn != true) { _heldReport = null; ShowSessionReport(report); }
    }

    // GhostDeck closes while the game runs, or before a test let the way back through: there is nobody
    // left to put things back later. free = no test holds the controller any more; while one does, the
    // settings of Windows go back all the same.
    private void EndGamesForExit(bool free)
    {
        _games?.Dispose();
        _games = null;
        _dueTimer?.Stop();
        _sceneDue = null;
        var due = _returnDue ?? (_gameReturn is { } back && _game is { } game ? (back, game) : null);
        _returnDue = null;
        _gameReturn = null;
        if (due is { } d && Current(d.Rule).ReturnAfter)
        {
            try { PutBack(d.Back, d.Rule, laptop: free); } catch { }
            // True Color is switched by a worker, which would end with the app
            if (d.Back.Back.TrueColor != null) try { _trueColorWork.Wait(5000); } catch { }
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
            var s = b.Back;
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
        public required SceneDef Scene { get; init; }          // the scene as it is applied: without what could not be read
        public required SceneDef Back { get; init; }           // which settings go back: without those the scene found as it wants them
        public readonly long At = Environment.TickCount64;
        public PowerLineStatus Power;
        public string ScheduleRule = "";
        public ProfileId Profile, ProfileAfter;                // before the scene, and as the scene left it
        public bool CurveRan;                                  // the controller ran a curve of its own, whatever the settings say
        public (int[] cpuTemp, int[] cpuSpeed, int[] gpuTemp, int[] gpuSpeed)? Curve;   // that curve, or the tables a scene's curve takes the place of
        public FanCurvePage.Shown? CurvePage;                  // what the Fan curve page showed
        // the settings' record of the last curve goes back as it was, also when no curve ran
        public bool CurveActive;
        public string CurveName = "";
        public int[] CpuTemp = Array.Empty<int>(), CpuSpeed = Array.Empty<int>(), GpuTemp = Array.Empty<int>(), GpuSpeed = Array.Empty<int>();
        public (Guid Scheme, uint Ac, uint Dc)? Turbo;
        public (Guid Ac, Guid Dc)? PowerModes;                 // Windows keeps one for the charger and one for the battery
        public Follow Follows = Follow.All;                    // what may follow the scene's profile: not what could not be read
        // The scene set a profile, and Windows' power mode and turbo mode may have followed it. A scene
        // of a curve alone sets none: those two are the user's then, also when moved during the game.
        public bool SetsProfile;
        public int Hz, BrightnessPct = -1, ChargeLimit, Kbd = -1, Touchpad = -1;
        public int ChargeOnLaptop;                             // the threshold the controller held while GhostDeck did not manage it; 0 = not needed
        public string? HzPath;
        // Every display and every microphone on its own. Known = as read before the game (null = not
        // read): the scene goes by these. The other two = the ones the scene switched, with the state
        // to put back; empty until the scene has switched something.
        public List<Hdr.Screen>? HdrKnown;
        public List<Microphone.Device>? MicKnown;
        public List<Hdr.Screen> Hdr = new();
        public List<Microphone.Device> Mic = new();
        // The scene muted every microphone at once, because Windows did not say which ones there
        // are: nothing knows which of them were on, so the end of the game names it.
        public bool MicMutedForAll;
        public bool Overlay, FanBoost, Webcam, WinLock, CrosshairOn;
        public int? TrueColor;
        public CrosshairStyle Look = new();
        public string? LookPreset;
    }

    // The profiles set between here and the end of the way back: the scene's, Balanced when its curve
    // meets Silent, and the present one again after the game. Empty = the scene sets no profile: it
    // brings none, and its curve runs under the present one.
    private List<ProfileId> ProfilesSetBy(SceneDef s)
    {
        var list = new List<ProfileId>();
        var at = _current;
        if (Enum.TryParse<ProfileId>(s.Profile, out var id)) list.Add(at = id);
        if (s.CurvePreset is { Length: > 0 } && at == ProfileId.Silent) list.Add(ProfileId.Balanced);
        if (list.Count > 0) list.Insert(0, _current);
        return list;
    }

    // The curve a scene writes: its own preset, or the one assigned to its profile. Null = none.
    private FanCurvePreset? CurveOf(SceneDef s)
    {
        string? name = s.CurvePreset;
        if (name == null && Enum.TryParse<ProfileId>(s.Profile, out var id) && id != ProfileId.Silent)
            _settings.ProfileCurves.TryGetValue(Profiles.Get(id).Key, out name);
        return string.IsNullOrEmpty(name) ? null : _settings.FindPreset(name);
    }

    /// <summary>
    /// Reads the present state of everything the scene changes. The result holds two scenes: the one
    /// to apply, without the settings that could not be read (they are named in
    /// <paramref name="skipped"/>), and the one that says what goes back, without the switches that
    /// already are as the scene wants them: those are the user's, also when moved during the game.
    /// </summary>
    private GameReturn TakeReturn(SceneDef scene, List<string> skipped)
    {
        var s = scene.Clone();
        var b = new GameReturn
        {
            Scene = s, Back = scene.Clone(),
            Power = SystemInformation.PowerStatus.PowerLineStatus,
            ScheduleRule = ActiveScheduleRule(DateTime.Now)?.Id ?? "",
            Profile = _current, ProfileAfter = _current,
            CurvePage = _main is { IsDisposed: false } ? _main.CurvePageShows : null,
            CurveActive = _settings.CurveActive, CurveName = _settings.CurveName,
            CpuTemp = (int[])_settings.CurveCpuTemp.Clone(), CpuSpeed = (int[])_settings.CurveCpuSpeed.Clone(),
            GpuTemp = (int[])_settings.CurveGpuTemp.Clone(), GpuSpeed = (int[])_settings.CurveGpuSpeed.Clone(),
            ChargeLimit = _settings.ChargeLimit,
            Overlay = OverlayVisible,
            WinLock = _winLock.Enabled,
            CrosshairOn = _settings.CrosshairEnabled, Look = _settings.Crosshair.Clone(), LookPreset = _settings.CrosshairActivePreset,
        };
        var back = b.Back;
        // each reading on its own: one that fails takes out one setting, not the scene
        void Read(string name, Func<bool> read, Action<SceneDef> leave)
        {
            string why = "";
            try { if (read()) return; } catch (Exception ex) { why = " (" + ex.Message + ")"; }
            leave(s); leave(back);
            skipped.Add(name + ": left as it is, its state before the game could not be read" + why);
        }
        if ((s.Profile != null || s.CurvePreset != null) && !_simulate && _device?.FanCurve is { } fc)
            Read("profile and fan curve", () =>
            {
                // the controller is asked, not the settings: their record of a curve stays also after a
                // profile that switched the curve off
                b.CurveRan = FanModeInForce() == fc.AdvancedModeValue;
                if (!b.CurveRan && CurveOf(s) == null) return true;
                using (Ec.Fresh()) return (b.Curve = Ec.ReadFanCurve(_device!)) != null;
            }, x => { x.Profile = null; x.CurvePreset = null; });
        // a profile can bring a turbo mode and a Windows power mode along
        var profiles = ProfilesSetBy(s);
        b.SetsProfile = profiles.Count > 0;
        bool turboFollows = profiles.Any(p => PowerPlan.TurboFor(_settings, p) != (-1, -1));
        if (s.Turbo != null || turboFollows)
            Read("turbo", () =>
            {
                if (!PowerPlan.TryGetActiveScheme(out var plan) || !PowerPlan.TryReadBoost(plan, out uint ac, out uint dc)) return false;
                if (turboFollows || s.Turbo is { } want && !(want ? ac != 0 && dc != 0 : ac == 0 && dc == 0)) b.Turbo = (plan, ac, dc);
                else back.Turbo = null;   // it is so already
                return true;
            }, x => { x.Turbo = null; b.Follows &= ~Follow.Turbo; });
        // A Windows that has no answer to give (before 11) holds one power mode, which only follows the
        // profile: it follows it back as well. One that has an answer and does not give it keeps its mode.
        if (profiles.Count > 0 && _settings.PowerModeSync && PowerPlan.UserModeReadable)
            Read("Windows power mode", () =>
            {
                if (!PowerPlan.TryGetUserPowerMode(out var ac, out var dc)) return false;
                b.PowerModes = (ac, dc);
                return true;
            }, _ => b.Follows &= ~Follow.PowerMode);
        // travel mode holds the limit: the scene does not touch it, so there is nothing to put back
        if (_settings.TravelUntil != DateTime.MinValue) s.ChargeLimit = back.ChargeLimit = null;
        // "not managed" writes nothing, so it cannot undo the scene's limit: the threshold the laptop
        // holds is what goes back
        if (s.ChargeLimit != null && s.ChargeLimit != _settings.ChargeLimit && !AppSettings.ChargeManaged(_settings.ChargeLimit) && !_simulate && !Ec.OnBackupPath && AutoWritable)
            Read("charge limit", () =>
            {
                byte held;
                using (Ec.Fresh()) held = Ec.ReadByte(_device!.ChargeCtrl);
                b.ChargeOnLaptop = (held & 0x80) != 0 && (held & 0x7F) is >= 10 and <= 100 ? held & 0x7F : 0;
                return b.ChargeOnLaptop > 0;
            }, x => x.ChargeLimit = null);
        else if (s.ChargeLimit == _settings.ChargeLimit) back.ChargeLimit = null;
        if (s.RefreshHz != null)
            Read("refresh rate", () => { b.Hz = Display.Current(); b.HzPath = Display.TargetPath(); if (b.Hz == s.RefreshHz) back.RefreshHz = null; return b.Hz > 0; }, x => x.RefreshHz = null);
        if (s.BrightnessPct != null && Brightness.Supported)
            Read("brightness", () => { b.BrightnessPct = Brightness.Get(); if (b.BrightnessPct == s.BrightnessPct) back.BrightnessPct = null; return b.BrightnessPct >= 0; }, x => x.BrightnessPct = null);
        if (s.Hdr != null) Read("HDR", () => { if (Hdr.States() is not { } screens) return false; b.HdrKnown = screens; return true; }, x => x.Hdr = null);
        // not installed: the request says so itself, in the history
        if (s.TrueColor != null && _settings.TrueColorEnabled && TrueColor.Detect(_settings.TrueColorUserVerified).Installed)
            Read("True Color", () => { b.TrueColor = TrueColorNow(); if (b.TrueColor == s.TrueColor) back.TrueColor = null; return b.TrueColor != null; }, x => x.TrueColor = null);
        if (s.KbdLight != null && _kbdAddr != 0)
            Read("keyboard light", () => { b.Kbd = KbdLevel(); if (b.Kbd == s.KbdLight) back.KbdLight = null; return b.Kbd >= 0; }, x => x.KbdLight = null);
        if (s.Webcam != null && _webcamSupported) Read("webcam", () => RefreshWebcamState(out _), x => x.Webcam = null);
        b.Webcam = _webcamOn;
        if (s.Mic != null) Read("microphone", () => { if (Microphone.States() is not { } mics) return false; b.MicKnown = mics; return true; }, x => x.Mic = null);
        if (s.Touchpad != null)
        {
            if (Touchpad.Present()) Read("touchpad", () => { b.Touchpad = Touchpad.State(); if (b.Touchpad == (s.Touchpad == true ? 1 : 0)) back.Touchpad = null; return b.Touchpad >= 0; }, x => x.Touchpad = null);
            else s.Touchpad = back.Touchpad = null;   // none here
        }
        if (s.FanBoost != null)
            Read("fan boost", () =>
            {
                if (!RefreshBoostState(out _)) return false;
                // the fan mode a boost takes the place of is what has to come back after it
                if (s.FanBoost == true && !_coolerBoost && !_simulate && Writable && !Ec.OnBackupPath) using (Ec.Fresh()) Ec.ReadByte(_device!.FanMode);
                return true;
            }, x => x.FanBoost = null);
        b.FanBoost = _coolerBoost;
        if (b.FanBoost == s.FanBoost) back.FanBoost = null;
        if (b.Webcam == s.Webcam) back.Webcam = null;
        if (b.Overlay == s.Overlay) back.Overlay = null;
        if (b.WinLock == s.WinLock) back.WinLock = null;
        // a preset replaces the look as well
        if (b.CrosshairOn == s.Crosshair && !(s.Crosshair == true && s.CrosshairPreset is { Length: > 0 })) back.Crosshair = null;
        return b;
    }

    /// <summary>
    /// After the game: every setting the scene changed goes back to what it was, in the same order
    /// and with the same rules as a scene. What changed on its own in the meantime wins where it
    /// has a rule of its own: another power source with the AC / battery switch on brings that
    /// source's profile, and a schedule window or a battery rule that began during the game comes
    /// into force. <paramref name="laptop"/> is false when GhostDeck closes while a test still holds
    /// the controller: then only the settings of Windows go back, and the rest is named.
    /// </summary>
    private void PutBack(GameReturn b, GameRule rule, bool laptop = true)
    {
        var s = b.Back;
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
        bool fans = s.Profile != null || s.CurvePreset != null;
        // the scene says nothing about the profile, and another one was set during the game: that one is newer than its curve
        bool profileStays = s.Profile == null && fans && _current != b.ProfileAfter;
        if ((!AutoWritable || !laptop) && (fans || s.FanBoost != null || s.ChargeLimit != null || s.KbdLight != null || s.Webcam != null))
            failed.Add("settings of the laptop: " + (laptop ? "automatic writes are paused" : "a test still held the controller when GhostDeck was closed"));
        laptop &= AutoWritable;

        void Boost(bool on)
        {
            if (!RefreshBoostState(out string? why)) { _opError = why ?? Lang.T("log_read_fail"); return; }
            if (on != _coolerBoost) SetCoolerBoostState(on, osd: false);
        }
        // Fan Boost that has to go off goes first, one that has to come on goes last: switching it off
        // writes the fan mode, and the profile and the curve have to have the last word on that one.
        if (s.FanBoost != null && !b.FanBoost && laptop) Step("fan boost", () => Boost(false));
        if (fans)
        {
            // the settings' record first: it is what the app restores at its next start, whatever the controller says now
            if (!profileStays || _settings.CurveActive && IsActivePreset(s.CurvePreset ?? "")) PutBackCurveRecord(b);
            if (!laptop) { if (!profileStays && _settings.LastProfile != b.Profile.ToString()) { _settings.LastProfile = b.Profile.ToString(); _settings.Save(); } }
            else Step("profile and fan curve", () =>
            {
                if (profileStays) { }
                else if (newSource)
                {
                    ApplyForPower(power, osd: false);
                    if (_opError == null && _curveError != null) _opError = "the fan curve of the profile: " + _curveError;
                }
                else
                {
                    // The turbo and the power mode of before the game have steps of their own below. Where the
                    // scene set no profile, this one only brings the fans back, and Windows is left as it is.
                    SetProfile(b.Profile, osd: false, ChangeSource.Game, count: false, applyCurve: false,
                               follow: b.SetsProfile && b.PowerModes == null ? b.Follows & Follow.PowerMode : Follow.None);
                    if (_opError == null && b.CurveRan) { PutBackCurve(b); return; }
                }
                // No curve ran before the game, and the scene's is still in the controller's tables, where
                // the curve switch would bring it back. The factory mode does not read them.
                if (_opError == null && !b.CurveRan && b.Curve is { } c && FanModeInForce() != _device!.FanCurve!.AdvancedModeValue)
                    Ec.WriteFanCurve(_device, c.cpuTemp, c.cpuSpeed, c.gpuTemp, c.gpuSpeed,
                                     bothTables: _device.FanCurve.SingleFan && (Ec.MirrorToFan2?.Invoke(_device) ?? false));
            });
        }
        if (s.FanBoost != null && b.FanBoost && laptop) Step("fan boost", () => Boost(true));
        if (b.Turbo is { } turbo && (s.Turbo != null || b.SetsProfile && !profileStays))
            Step("turbo", () =>
            {
                uint ac = turbo.Ac, dc = turbo.Dc;
                if ((profileStays ? _current : newSource ? ProfileForPower(power) : null) is { } id && PowerPlan.TryGetActiveScheme(out var plan) && plan == turbo.Scheme)
                    (ac, dc) = PowerPlan.AfterGame(PowerPlan.TurboFor(_settings, id), PowerPlan.BoostModes().Select(m => m.Value), ac, dc);
                string err = PowerPlan.PutBack(_settings, turbo.Scheme, ac, dc, out bool changed);
                if (err.Length > 0) _opError = "CPU turbo boost: " + err;
                if (changed || err.Length > 0) ChangeLog.Add(ChangeSource.Game, "CPU turbo boost: " + (err.Length == 0 ? PowerPlan.TurboLabels() : err));
            });
        if (b.PowerModes is { } modes && b.SetsProfile && !newSource && !profileStays)
            Step("Windows power mode", () => { if (!PowerPlan.TrySetPowerModes(modes.Ac, modes.Dc)) _opError = Lang.T("pw_err_write"); });
        if (s.ChargeLimit != null)
            Step("charge limit", () =>
            {
                if (_settings.TravelUntil != DateTime.MinValue)
                {
                    // Travel mode began during the game and will go back to the limit it found, the
                    // scene's one: it gets the user's own instead. The limit of now is travel mode's. Where
                    // GhostDeck does not manage the limit, the user's own is the threshold the laptop held.
                    if (_settings.TravelPrevLimit == s.ChargeLimit)
                    {
                        _settings.TravelPrevLimit = b.ChargeLimit;
                        _settings.TravelPrevOnLaptop = b.ChargeOnLaptop;
                        _settings.Save();
                    }
                    return;
                }
                if (_settings.ChargeLimit != b.ChargeLimit) { _settings.ChargeLimit = b.ChargeLimit; _settings.Save(); }
                if (!laptop) return;
                if (b.ChargeOnLaptop == 0) { TryApplyChargeLimit(); return; }
                Ec.SetChargeLimit(_device!, b.ChargeOnLaptop);   // not managed: the threshold the laptop had, once
                _chargeWroteAt = Environment.TickCount64;
                ChangeLog.Add(ChangeSource.Game, string.Format(Lang.T("log_charge"), b.ChargeOnLaptop), $"{_device!.ChargeCtrl:X2}={(0x80 | b.ChargeOnLaptop):X2}");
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
        if (s.Hdr != null && b.Hdr.Count > 0)
            Step("HDR", () =>
            {
                var done = Hdr.SetEach(b.Hdr, out bool all);
                if (!all) _opError = "the display refused the HDR change";
                if (done.Count > 0) ChangeLog.Add(ChangeSource.Game, "HDR: " + Lang.T(done[0].On ? "st_on" : "st_off"));
            });
        if (s.Overlay != null && OverlayVisible != b.Overlay)
            Step("overlay", () =>
            {
                if (!_closing) SetOverlay(b.Overlay, osd: false);
                else if (_settings.OverlayEnabled != b.Overlay) { _settings.OverlayEnabled = b.Overlay; _settings.Save(); }   // no window for the last moment of the app
            });
        if (s.Crosshair != null)
            Step("crosshair", () =>
            {
                _settings.Crosshair.CopyFrom(b.Look);
                _settings.CrosshairActivePreset = b.LookPreset is { } lp && _settings.FindCrosshairPreset(lp) != null ? lp : null;
                if (_gameCrosshair != null || _closing)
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
        if (s.KbdLight != null && b.Kbd >= 0 && laptop) Step("keyboard light", () => SetKbdLight(b.Kbd, ChangeSource.Game, osd: false));
        if (s.Webcam != null && _webcamSupported && laptop)
            Step("webcam", () =>
            {
                if (!RefreshWebcamState(out string? why)) { _opError = why ?? Lang.T("log_read_fail"); return; }
                if (b.Webcam != _webcamOn) SetWebcamState(b.Webcam, ChangeSource.Game, osd: false);
            });
        if (s.Mic != null && b.Mic.Count > 0) Step("microphone", () => SwitchMics(b.Mic, ChangeSource.Game));
        // Muted for all at once at the start of the game: which of them were on is not known, so nothing
        // is switched on blindly, and that is said like any other step that did not go back.
        if (b.MicMutedForAll) failed.Add("microphone: the scene muted every microphone at once, so one that was on before the game stays muted");
        if (s.WinLock != null && _winLock.Enabled != b.WinLock) Step("Windows key lock", () => SetWinLockState(b.WinLock, ChangeSource.Game, osd: false));
        if (s.Touchpad != null && b.Touchpad >= 0)
            Step("touchpad", () =>
            {
                int now = Touchpad.State();
                if (now < 0) _opError = "its state could not be read";
                else if (now != b.Touchpad) SetTouchpadState(b.Touchpad == 1, ChangeSource.Game, osd: false);
            });
        if (fans && laptop && !_closing && _main is { IsDisposed: false }) _main.PutBackCurvePage(b.CurvePage, CurveOf(b.Scene));

        // True Color answers later, from its own worker: what the message on the screen says waits for it
        void Tell(int notBack)
        {
            if (_closing) return;
            if (notBack == 0) _osd.ShowProfile(OsdPrefix + rule.Name, Lang.T("game_back_osd"), _settings.ColorFor(_current));
            else _osd.ShowProfile(OsdPrefix + rule.Name, string.Format(Lang.T("game_back_partly"), notBack), Theme.Amber);
        }
        string partly = string.Join("; ", failed);
        ChangeLog.Add(ChangeSource.Game, string.Format(Lang.T("log_game_back"), rule.Name), partly);
        if (s.TrueColor != null && b.TrueColor is { } tc) ApplyTrueColor(tc, ChangeSource.Game, manual: false, done: ok => Tell(failed.Count + (ok ? 0 : 1)));
        else Tell(failed.Count);
        if (!_closing)
        {
            AutomationAfterGame(b);
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        _opError = failed.Count == 0 ? null : "after the game, not everything went back: " + partly;
    }

    // A schedule window that began during the game and a battery rule that acted during it come into
    // force after it, the newer one last: what they set has just been replaced by the way back. A
    // battery rule the user has changed since does not: the old one is not wanted any more, and the
    // new one has not been met yet. It acts when the battery reaches its level, as on any other day.
    private void AutomationAfterGame(GameReturn b)
    {
        if (AutomationPaused) return;
        void Schedule() { if ((ActiveScheduleRule(DateTime.Now)?.Id ?? "") is { Length: > 0 } now && now != b.ScheduleRule) CheckSchedule(applyNow: true); }
        void Battery()
        {
            if (!_settings.BattRulesEnabled || _battFiredAt < b.At || _battFired is not { } acted) return;
            bool online = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
            bool stands = acted.Low
                ? _battLowFired && _settings.BattLowEnabled && !online && acted == (true, _settings.BattLowPct, _settings.BattLowAction)
                : _battHighFired && _settings.BattHighEnabled && online && acted == (false, _settings.BattHighPct, _settings.BattHighAction);
            if (stands) RunBatteryAction(acted.Action);
        }
        if (_battFiredAt >= _scheduleFiredAt) { Schedule(); Battery(); } else { Battery(); Schedule(); }
    }

    // The profile's recipe has just put the stock fans back; the curve that ran before the game is
    // written again. A write that fails is tried once more, then named like any other step.
    private void PutBackCurve(GameReturn b)
    {
        var c = b.Curve!.Value;
        for (int left = 1; ; left--)
        {
            try
            {
                WriteCurveBack(c.cpuTemp, c.cpuSpeed, c.gpuTemp, c.gpuSpeed, b.CurveActive ? b.CurveName : "", ChangeSource.Game);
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
