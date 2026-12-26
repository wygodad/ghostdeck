using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.IO.Pipes;
using System.Text.Json;
using Microsoft.Win32;

namespace GhostDeck;

public sealed partial class TrayContext : ApplicationContext
{
    // One brand prefix for every OSD toast title ("GhostDeck  ·  SILENT" etc.).
    private const string OsdPrefix = "GhostDeck  ·  ";

    private readonly NotifyIcon _tray = new();
    // (discussion #9) Optional CPU/GPU temperature readouts in the notification area. Two icons,
    // because at 100% scaling an icon is 16x16 px - room for two bold digits, not for two values.
    private NotifyIcon? _cpuTray, _gpuTray, _ssdTray;
    private Icon? _cpuTrayIcon, _gpuTrayIcon, _ssdTrayIcon;
    private string _cpuTrayText = "", _gpuTrayText = "", _ssdTrayText = "";
    private readonly OsdForm _osd = new();
    private readonly HotkeyManager _hotkeys = new();
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 3000 };

    private AppSettings _settings;
    // NOT readonly: a downloaded model database can be applied while the app runs, which
    // re-resolves this and everything derived from it (see TryApplyModelDb).
    private DeviceProfile? _device;
    // >0 while a composed EC operation is running. A model-database swap in the middle of one
    // would mix registers from two generations, so it waits.
    private int _ecBusy;
    private ModelDb.Parsed? _pendingDb;   // swap deferred until the gate opens
    private string _firmware;                       // startup probe result; a successful retry may fill it in
    private FirmwareProbeStatus _probeStatus;       // WHY there is no EC control (drives the unsupported subtitle)
    private int _probeRetries;
    private System.Windows.Forms.Timer? _probeTimer;
    private readonly bool _simulate;   // MSIPS_FORCE_FIRMWARE set -> UI preview, no EC writes
    private ProfileId _current;
    private Icon? _currentIcon;
    private DateTime _profileSince = DateTime.Now;
    private int _switches;
    private PowerLineStatus? _lastPower;
    private MainForm? _main;
    private SynchronizationContext? _ui;
    private string? _updateUrl;
    private Updater.Result? _updateAvail;      // newer release found by the daily check (Settings Start header chip)
    // The last failure of a setter (profile, Fan Boost, curve, keyboard light, webcam, Fn swap,
    // charge limit, scene). The setters are void and show their error on the OSD; the CLI used
    // to answer "0|done" regardless. ExecuteCliCore clears this before a call and builds its
    // exit code from it afterwards; a scene clears it before each step and collects what failed.
    private string? _opError;
    private string CliDone(string ok) => _opError is { } e ? "1|" + e : "0|" + ok;
    // Travel mode is two things: a saved schedule (always done) and the charge limit's write (can
    // fail). A failed write keeps the schedule and reports the limit, never a bare "done".
    private string TravelDone(string ok) => _opError is { } e ? "1|" + ok + ", but not applied: " + e : "0|" + ok;
    private bool _telemetryOnly;               // (#48) no EC interface, but MSI WMI data blocks answer
    private Notices.Notice? _pendingNotice;   // fetched notice waiting to be shown as an in-window banner
    private bool _firmwareChanged;             // EC firmware differs from last-seen -> block auto-writes
    private bool _fwDialogShown;               // the guard dialog opens at most once per run
    private bool _coolerBoost;                 // Cooler Boost (max fans) currently on
    private byte? _fanBeforeBoost;             // fan-mode byte captured before boost, restored on off
    private int _fanBoostMark;                 // Ec.WritesTo(fan mode) when the boost began: moved = a profile or a curve was set during it, and that one counts
    private DateTime? _tempOverSince;          // when CPU/GPU first crossed the thermal-alert threshold
    private DateTime _lastTempAlert = DateTime.MinValue;
    private int _thermalBusy;                  // 1 while a background EC temperature read is in flight
    private readonly Dictionary<string, DateTime> _ssdOverSince = new();   // per disk: the reading (UTC) in which it first crossed the SSD-alert threshold
    private DateTime _lastSsdAlert = DateTime.MinValue;
    private DateTime _ssdReadingAt = DateTime.MinValue;      // the disk reading (UTC) judged last; gap detection: a pause restarts the dwell
    private int _ssdLimitSeen = -1;                          // the limit the counts above were taken against
    private string _ssdSetSeen = "";                         // the set of drives of the reading judged last
    private int _ssdBusy;                      // 1 while a background disk-temperature read is in flight
    private ToolStripMenuItem? _coolerItem;
    private OverlayForm? _overlay;             // gaming status overlay (lazy)
    private ToolStripMenuItem? _overlayItem;
    private ToolStripMenuItem? _overlayLockItem;
    private CrosshairForm? _crosshair;         // the crosshair window (roadmap #118; lazy)
    private ToolStripMenuItem? _crosshairItem;
    private readonly List<(string Name, ToolStripMenuItem Item)> _crosshairPresetItems = new();   // the submenu's presets (dot = active)
    private readonly List<ToolStripMenuItem> _tcItems = new();   // True Color submenu entries (Tag = profile id)
    private bool _statusWantsFps;              // Status → Gaming sub-tab visible (keeps FpsMonitor running)
    private TrayWheel? _wheel;                 // (#23) wheel-over-tray hook, installed only while a wheel mode is set
    private int _wheelAccum;                   // raw wheel delta accumulator (one step per ±120)
    private ProfileId? _wheelTarget;           // pending wheel selection (previewed via OSD, applied after a pause)
    private System.Windows.Forms.Timer? _wheelTimer;
    private Action? _wheelCommit;              // what the wheel timer applies when the spin rests
    private int _wheelSceneIdx = -1;           // (#21) pending scene index while wheeling through scenes
    private byte _kbdAddr;                     // (#26) keyboard-backlight register (0 = model not in the msi-ec map)
    private int _kbdSim;                       // simulated level when MSIPS_FORCE_FIRMWARE is set
    private bool _webcamSupported;             // (#27) EC webcam switch expected on this board
    private bool _webcamOn = true;             // cached switch state, kept in sync by Poll (Fn key changes it too)
    private (byte Addr, bool Invert)? _fnSwap; // Fn/Win swap register (null = model not in the msi-ec map)
    private byte _fnSwapOnly;                  // Fn/Win swap register of a board whose sides are not on record, 0 = none
    private bool _fnLeftSim;                   // simulated Fn side when MSIPS_FORCE_FIRMWARE is set
    private readonly WinKeyLock _winLock = new();   // software Win-key lock (LL keyboard hook)
    private string? _lastScheduleRule;         // schedule engine: rule active at the last check ("" = none)
    private long _scheduleHoldUntil;           // Poll skips schedule checks briefly after resume (EC settle + restore order)
    private int _lastBattPct = -1;             // battery rules: last seen percent (edge detection)
    private bool _battLowFired, _battHighFired;
    private long _battFiredAt, _scheduleFiredAt;   // Environment.TickCount64 of the last action of each engine
    private (bool Low, int Pct, string Action)? _battFired;   // the battery rule that acted last, as it was then

    private bool Known => _device != null;
    // On the backup WMI path the tier and the experimental consent do not apply: writing there is
    // unlocked by the path test passing on this very machine (Core/BackupPathTest.cs).
    private bool Writable => Known && (Ec.OnBackupPath
        ? _settings.BackupPathPassedFor(_firmware)
        : _device!.Tier == Tier.Tested || _settings.ExperimentalWriteAllowedFor(_device!.MatchedPrefix(_firmware)));
    // Automatic (non user-initiated) writes are additionally blocked after a firmware change until acknowledged.
    private bool AutoWritable => Writable && !_firmwareChanged;

    public TrayContext()
    {
        _settings = AppSettings.Load();
        // (#293) the per-model opt-in that mirrors the one curve into both fan tables
        Ec.MirrorToFan2 = dev => _firmware != null && _settings.BothTablesEnabledFor(dev.MatchedPrefix(_firmware));
        SettingsBackups.Keep = _settings.BackupKeep;
        SettingsBackups.Take(SettingsBackups.Kind.Start, onlyIfChanged: true);   // one copy per change of the preferences, BackupKeep kept
        Autostart.Migrate();                       // move a pre-rename "MSIProfileSwitcher" autostart task to "GhostDeck"
        Autostart.Heal();                          // re-point the task if the exe was moved since it was created
        _settings.Autostart = Autostart.IsEnabled();
        // The first read of the Windows counters, the disk list and the graphics adapter takes
        // 0.2-0.4 s each; done here on a worker, the Status tab finds them ready.
        Task.Run(Perf.Warm);
        Lang.Set(_settings.Language);
        Theme.Set(_settings.DarkMode);
        TrayIconFactory.Style = _settings.IconStyle;
        // The taskbar (roadmap #88, #89): icon files for the pin and the jump list, pins made
        // before 1.38 brought under the app's identity, the ghostdeck:// registration (which
        // also follows the exe when it moved, like the autostart task).
        Taskbar.WriteIcons(_settings);
        Taskbar.HealPins();
        if (_settings.ProtocolLinks) Protocol.Register();

        ChangeLog.Load();
        ChangeLog.BackfillHistory();   // entries from before the history file existed go into it once
        GameSessions.Load();

        FpsMonitor.StopOrphan();                   // clear an ETW session a crashed instance left behind
        FpsMonitor.SessionEnded += OnGameSession;
        FpsMonitor.Ticked += OnFpsTick;            // (#3) low-FPS alert
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnMonitorsChanged;

        var forced = Environment.GetEnvironmentVariable("MSIPS_FORCE_FIRMWARE");
        _simulate = !string.IsNullOrEmpty(forced);
        var probe = _simulate ? new FirmwareProbe(FirmwareProbeStatus.Success, forced!, null) : Ec.ProbeFirmware();
        // Windows without any description of the method interface (a fresh install): GhostDeck's
        // own classes, where they are there already or the owner agreed to them earlier.
        if (!_simulate) probe = StartOwnSchema(probe);
        _probeStatus = probe.Status;
        _firmware = probe.Firmware;
        // The method interface refused the call: a model with a backup-path layout on record
        // is read through its data blocks instead (identified by the BIOS version).
        // "not supported" is the firmware refusing the call; "class missing" is Windows without a
        // definition of the interface (an old Dragon Center schema) - the blocks may serve either.
        if (!_simulate && probe.Status is FirmwareProbeStatus.NotSupported or FirmwareProbeStatus.ClassMissing or FirmwareProbeStatus.InstanceMissing
            && Ec.TryBackupPath() is { Active: true } bp)
            _firmware = bp.Firmware;
        _device = Devices.Detect(_firmware);
        if (Ec.OnBackupPath)
        {
            // a path test that never reached its own restore is undone before anything else
            if (BackupPathTest.RecoverPending(_firmware) is { } recovered) ChangeLog.Add(ChangeSource.Test, recovered);
            Ec.OpenBackupWrites(Writable);
        }
        if (_settings.MigrateExperimentalFlag(_device?.MatchedPrefix(_firmware), _device is { Tier: Tier.Experimental }))
            _settings.Save();
        // A hard startup failure finally lands in errors.log (#56 was undiagnosable from logs);
        // a transient one gets a bounded retry - one WMI hiccup at launch used to leave the app
        // "unsupported" until the process was restarted.
        // ClassMissing/InstanceMissing are EXPECTED, fully classified states (fresh Windows,
        // non-MSI hardware) - the diag package's wmi-interface.txt names them; logging the raw
        // exception on every launch would only drip noise into errors.log.
        if (!Ec.OnBackupPath && probe.Status is FirmwareProbeStatus.NotSupported or FirmwareProbeStatus.AccessDenied
                          or FirmwareProbeStatus.Other)
            AppLifecycle.Report(probe.Error, "ec-startup:" + probe.Status);
        if (!_simulate && probe.Status is FirmwareProbeStatus.TransientFailure or FirmwareProbeStatus.EmptyPayload)
            ArmProbeRetry();
        // (#48) No EC interface for this firmware? The vendor WMI data blocks may still report
        // live temperatures - that turns a dead app into a working thermometer. Probed once.
        // MSIPS_FORCE_FIRMWARE=telemetry simulates this state on a normal machine (UI preview only)
        _telemetryOnly = !Known && (_firmware.Equals("telemetry", StringComparison.OrdinalIgnoreCase)
                                    ? MsiTelemetry.Available()
                                    : !_simulate && MsiTelemetry.Available());
        _current = Known ? Ec.GetCurrent(_device!) : ProfileId.Balanced;
        ResolveExtras();
        if (_webcamSupported && !_simulate) { try { _webcamOn = Ec.GetWebcam(); } catch { } }

        DetectFirmwareChange();
        if (Known && !_simulate) { try { _coolerBoost = Ec.GetCoolerBoost(_device!); } catch { } }
        if (_coolerBoost) ArmBoostTimer(true);   // (#172) already on at start: the auto-off applies to it too

        // A trip that ended while the app was off reverts before the first apply. The card
        // comes up with the rest of the start-up state, below.
        string? travelEnded = null;
        if (_settings.TravelUntil != DateTime.MinValue && DateTime.Now >= _settings.TravelUntil)
            travelEnded = EndTravel(notify: false);
        if (AutoWritable) TryApplyChargeLimit();

        BuildMenu();
        UpdateUi(_current);
        _tray.Visible = true;
        ApplyHotkeys();

        _lastPower = SystemInformation.PowerStatus.PowerLineStatus;
        // Some ECs boot (or wake) in Super Battery instead of the last profile; opt-in restore
        // brings back what the user actually chose. AC/battery auto-switch takes precedence.
        // Deliberately NO "already there" short-circuit: a cold boot loses the rest of the
        // profile state (fan mode, curve) even when the EC happens to wake in the same profile,
        // so restore always re-asserts the full recipe (re-writing identical bytes is harmless).
        // (#178) StartupProfile can pin the choice: at APP START an explicit pick wins over the
        // last-used profile ("" = last used, so TryParse falls through). The after-wake path
        // keeps restoring what was active before sleep - that is its whole point, so the pin
        // deliberately does not apply there.
        if (_settings.RestoreProfileOnResume && !_settings.AutoSwitchEnabled && AutoWritable &&
            (Enum.TryParse<ProfileId>(_settings.StartupProfile, out var startProf) ||
             Enum.TryParse<ProfileId>(_settings.LastProfile, out startProf)))
            SetProfile(startProf, osd: false, ChangeSource.Restore, count: false);
        if (AutoWritable && _settings.AutoSwitchEnabled) ApplyForPower(_lastPower.Value, osd: false);
        TryRestoreCurve();   // (#49) after the profile settles; no-op unless opted in
        RestoreOverDrive();
        ApplyRefreshForPower(_lastPower.Value);   // align the panel with the current power source once at start

        _poll.Tick += (_, _) => Poll();
        _poll.Start();

        ShowState();
        CheckGpuSwitchAfterStart();
        if (_firmwareChanged) ShowFirmwareDialog();
        else if (Ec.OnBackupPath && !Writable) PromptBackupTest();
        else if (_telemetryOnly && !_simulate && EcBlocks.LayoutKnown()) PromptBlocksReport();
        // not where the vendor's data blocks answer: that is an older description without the
        // method class, on firmware that has no method interface for ours to describe either
        else if (_askOwnSchema && !_telemetryOnly) PromptOwnSchema();
        if (travelEnded != null) ShowCard("//TRAVEL", Lang.T("set_travel"), travelEnded);
        if (_settings.OverlayEnabled) SetOverlay(true, osd: false);

        _ui = SynchronizationContext.Current;
        // A settings file that cannot be written is said in a card. The start-up above saves too,
        // before a card can be shown: such a failure is kept by AppSettings and said now.
        _onSaveFailed = why => (_ui ?? SynchronizationContext.Current)?.Post(_ => TellSettingsNotSaved(why), null);
        AppSettings.SaveFailed += _onSaveFailed;
        AppSettings.TellPendingSaveFailure();
        ApplyTrayWheel();   // (#23) needs _ui for cross-thread posting, so after it is captured
        // MSI True Color (roadmap #119): a profile recorded by True Color itself (its window, Fn+A)
        // refreshes the tray dots and the Settings card; the watcher only exists when it is installed
        TrueColor.Changed += UpdateTrueColorMenu;
        if (_ui != null && TrueColor.Detect(_settings.TrueColorUserVerified).Installed) TrueColor.StartWatch(_ui);
        if (_settings.CrosshairEnabled) SetCrosshair(true, osd: false);   // its mouse hook posts to _ui too
        StartGameWatch();        // (#120) a crosshair or a scene of its own for a game; idle while the list is empty
        MaybeCheckForUpdates();
        MaybeCheckModelDb();     // own cadence: cheap static file, checked at every start
        MaybeSendStats();        // (1.44) one anonymous report per week + the signed summary every few hours, when switched on
        _statsTimer.Tick += (_, _) => MaybeSendStats();   // hourly: a laptop that never restarts still reports and sees new summaries
        _statsTimer.Start();
        MaybeAskStats();         // (1.44) the consent card, once, a while after start

        // Pre-create the main window HIDDEN shortly after startup: the form, its pages and all
        // their native handles are built off-screen, so the first open (and every tab) shows
        // instantly instead of flashing while dozens of controls are created.
        var prewarm = new System.Windows.Forms.Timer { Interval = 1800 };
        prewarm.Tick += (_, _) =>
        {
            prewarm.Stop();
            prewarm.Dispose();
            var m = EnsureMain();
            if (!m.Visible) { _ = m.Handle; m.EnsureWarm(); }
        };
        prewarm.Start();

        // A second launched exe can't start (single-instance mutex); it sets this named event
        // instead, and we bring the main window up - so double-clicking the exe again doesn't
        // look like "nothing happened".
        var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "GhostDeck_ShowMainWindow");
        new Thread(() =>
        {
            while (showSignal.WaitOne())
                _ui?.Post(_ => OpenMain(GhostDeck.MainForm.StartTabOf(_settings)), null);
        }) { IsBackground = true }.Start();

        StartCliServer();

        // Disk writes: the per-disk counters always; the files and programs behind them only with
        // the user's switch on (Status → Disks). Reads only, on a thread of its own.
        {
            // test builds (x.y.90 and up) keep a small log of what the tracking session does
            var ver = AppVersion().Split('.', '+', '-');
            DiskWrites.Verbose = ver.Length >= 3 && int.TryParse(ver[2], out int patch) && patch >= 90;
        }
        DiskWrites.Alert += a => (_ui ?? SynchronizationContext.Current)?.Post(_ => OnWriteAlert(a), null);
        ApplyDiskAlert();
        DiskWrites.Start(_settings.DiskTrackFiles);

        // Scene schedule: the active window applies at startup too, AFTER the restore logic
        // above - so a boot inside "work hours" lands in the work scene, and the schedule
        // deliberately outranks the restored profile/curve.
        if (!AutomationPaused) CheckSchedule(applyNow: true);
    }

    // ---------------- CLI pipe server ----------------
    // "GhostDeck.exe --profile Silent" from a second process lands here: the command line is
    // sent over a named pipe and executed on the UI thread with the exact same gates as the
    // UI itself. Response format: "<exitcode>|<message>".
    private void StartCliServer()
    {
        new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var srv = Elevation.CreatePipeServer();   // reachable by the user's unelevated processes (jump list, links)
                    srv.WaitForConnection();
                    using var r = new StreamReader(srv);
                    using var w = new StreamWriter(srv) { AutoFlush = true };
                    // One instance serves clients one after another, so a client that connects and
                    // then says nothing, or never ends its line, must not hold the pipe: the read
                    // has a deadline and a length limit (a command line is well under a kilobyte).
                    string? line = Cli.ReadLineLimited(r, Cli.MaxLineChars, Cli.ServerReadMs);
                    if (line == null) continue;   // silent, too long or gone: next client
                    if (line.Length == 0) { Cli.WriteLineWithin(w, "2|empty command", Cli.ServerWriteMs); continue; }
                    string resp = "1|busy";
                    // deliberately NOT disposed here: on a timeout the UI thread may still call
                    // Set() later, which would throw on a disposed event inside a finally
                    var done = new ManualResetEventSlim();
                    var ui = _ui;
                    if (Cli.Parse(line.Split('\t')) is { Kind: CliKind.TrueColor } tcCmd)
                    {
                        // A True Color request waits on MSI's application (up to 4.5 s): it runs on
                        // this thread, never on the window thread; the bookkeeping is posted back.
                        resp = ExecuteTrueColorCli(tcCmd);
                        if (ui != null) { string r2 = resp; ui.Post(_ => LinkRefusalCard(line, r2), null); }
                    }
                    // the graphics mode is a read of the firmware (a moment of its own): on this thread too
                    else if (Cli.Parse(line.Split('\t')) is { Kind: CliKind.GpuMode }) resp = GpuModeCli();
                    else if (ui == null) resp = ExecuteCli(line);
                    else
                    {
                        ui.Post(_ => { try { resp = ExecuteCli(line); } finally { done.Set(); } }, null);
                        done.Wait(8000);
                    }
                    Cli.WriteLineWithin(w, resp, Cli.ServerWriteMs);   // a client that stopped reading cannot hold the pipe either
                }
                catch { Thread.Sleep(300); }
            }
        }) { IsBackground = true, Name = "GhostDeckCli" }.Start();
    }

    private string ExecuteCli(string raw)
    {
        string resp = ExecuteCliCore(raw);
        // A ghostdeck:// link has no console to answer into: a refusal is shown as a GhostDeck
        // card (#212 style, not a Windows notification, which Focus Assist can swallow). The
        // card is a window, so only when this runs on the UI thread - which it does once the
        // message loop is up (_ui set); the few commands that arrive before it get no card.
        if (_ui != null) LinkRefusalCard(raw, resp);
        return resp;
    }

    /// <summary>The card a refused ghostdeck:// link gets (nothing for a console command or a success). UI thread.</summary>
    private static void LinkRefusalCard(string raw, string resp)
    {
        if (resp.StartsWith("0|") || !Protocol.IsLink(raw.Split('\t')[0])) return;
        string text = resp.IndexOf('|') is var bar && bar >= 0 ? resp[(bar + 1)..] : resp;
        var dlg = new GhostCardForm("//LINK", Lang.T("link_title"), raw.Split('\t')[0] + "\n\n" + text,
            Lang.T("gen_ok"), "", () => { });
        dlg.Show();
        dlg.Activate();
    }

    private GhostCardForm? _saveCard;
    private Action<string>? _onSaveFailed;
    private bool _closing;   // the app is on its way out: no card is opened any more

    /// <summary>
    /// The settings file could not be written: said in a card, once per run of failures
    /// (AppSettings.SaveFailed). The change the user just made works until the app closes and is
    /// not on disk; before 1.45 only the log knew. A card still open from an earlier run of
    /// failures gives way to the new one, which carries the reason of now. Nothing is shown once
    /// the app is closing (the message is posted, and may arrive after the windows are gone).
    /// </summary>
    private void TellSettingsNotSaved(string why)
    {
        if (_closing || !AppSettings.SaveFailing) return;   // closing, or the file was written after all before this message arrived
        if (_saveCard is { IsDisposed: false } old) { _saveCard = null; old.Close(); }
        _saveCard = new GhostCardForm("//SETTINGS", Lang.T("set_not_saved_title"), string.Format(Lang.T("set_not_saved_text"), why), Lang.T("gen_ok"), "", () => { });
        _saveCard.Show();
        _saveCard.Activate();
    }

    private string ExecuteCliCore(string raw)
    {
        _opError = null;
        try
        {
            var cmd = Cli.Parse(raw.Split('\t'));
            if (cmd == null) return "2|bad command";
            switch (cmd.Kind)
            {
                case CliKind.Status:
                {
                    var hw = ReadHwOrTelemetry();   // EC when known, else (#48) the vendor WMI blocks
                    var fs = FpsMonitor.Current;   // null unless the FPS monitor is on and a game presents
                    var ps = SystemInformation.PowerStatus;
                    int batt = ps.BatteryLifePercent is >= 0f and <= 1f ? (int)Math.Round(ps.BatteryLifePercent * 100) : -1;
                    bool noBatt = (ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0;
                    int battMin = Perf.BatteryMinutesLeft();
                    int wear = BatteryHealth.Read().WearPct;
                    int kbdLvl = KbdLevel();
                    int fnl = FnLeftState();
                    return "0|" + JsonSerializer.Serialize(new
                    {
                        running = true,
                        model = Known ? _device!.Name : "unsupported",
                        firmware = _firmware,
                        tier = _device?.Tier.ToString() ?? "None",
                        writable = Writable,
                        telemetry = _telemetryOnly,
                        backupPath = Ec.OnBackupPath,
                        profile = Known ? _current.ToString() : null,
                        fanBoost = _coolerBoost,
                        overlay = OverlayVisible,
                        crosshair = CrosshairVisible,
                        winLock = _winLock.Enabled,
                        cpuTemp = hw.CpuTemp, gpuTemp = hw.GpuTemp,
                        cpuFan = hw.CpuFan, gpuFan = hw.GpuFan,
                        cpuRpm = hw.CpuRpm, gpuRpm = hw.GpuRpm,
                        cpuWatts = Perf.CpuWatts() is >= 0 and var cw ? cw : (double?)null,
                        refreshHz = Display.Current(),
                        chargeLimit = _settings.ChargeLimit,
                        kbdLight = kbdLvl >= 0 ? kbdLvl : (int?)null,
                        webcam = _webcamSupported && Writable ? _webcamOn : (bool?)null,
                        fnLeft = fnl >= 0 ? fnl == 1 : (bool?)null,
                        hdr = Hdr.Supported() ? Hdr.Enabled() : (bool?)null,
                        touchpad = Touchpad.State() is >= 0 and var tps ? tps == 1 : (bool?)null,
                        mic = Microphone.State() is >= 0 and var mcs ? mcs == 1 : (bool?)null,
                        trueColor = TrueColor.Recorded() is { } tcr ? TrueColor.Name(tcr) : null,
                        batteryPercent = noBatt || batt < 0 ? (int?)null : batt,
                        batteryCharging = noBatt ? (bool?)null : ps.PowerLineStatus == PowerLineStatus.Online,
                        batteryMinutesLeft = battMin > 0 ? battMin : (int?)null,
                        batteryWearPct = wear >= 0 ? wear : (int?)null,
                        disks = Perf.Disks().Select(dk => new { name = dk.Name, tempC = dk.TempC > 0 ? dk.TempC : (int?)null }).ToArray(),
                        fps = fs is { } f1 ? f1.Fps : (int?)null,
                        frameTimeMs = fs is { } f2 ? Math.Round(f2.FrameTimeMs, 1) : (double?)null,
                        game = fs is { } f3 ? f3.Process : null,
                    });
                }
                case CliKind.StatsDemo:
                    // (1.44) the Dashboard's community views on the built-in sample summary, in this running instance
                    Stats.DemoMode = true;
                    Stats.RaiseSummaryChanged();
                    OpenMain(MainTab.Dashboard);
                    return "0|stats demo on";
                case CliKind.Overlay:
                    SetOverlay(cmd.Arg == "on", osd: false);
                    return CliDone("overlay: " + cmd.Arg);
                case CliKind.Crosshair:
                {
                    // on / off, or on with a preset or a shared code (roadmap #118)
                    if (cmd.Arg == "preset")
                    {
                        if (!LoadCrosshairPreset(cmd.Arg2)) return "1|crosshair preset not found: " + cmd.Arg2;
                        SwitchCrosshair(true, osd: false);
                        return CliDone("crosshair: on (preset " + cmd.Arg2 + ")");
                    }
                    if (cmd.Arg == "code")
                    {
                        if (!ApplyCrosshairCode(cmd.Arg2)) return "1|not a GhostDeck crosshair code";
                        SwitchCrosshair(true, osd: false);
                        return CliDone("crosshair: on (code applied)");
                    }
                    SwitchCrosshair(cmd.Arg == "on", osd: false);
                    return CliDone("crosshair: " + cmd.Arg);
                }
                case CliKind.TrueColor:
                    return ExecuteTrueColorCli(cmd);   // normally taken before the UI post (StartCliServer)
                case CliKind.GpuMode:
                    return GpuModeCli();               // likewise
                case CliKind.Brightness:
                {
                    // Windows-level (WMI), independent of EC writability.
                    int pct = int.Parse(cmd.Arg);
                    Brightness.Set(pct);   // a throw lands in the outer catch -> "1|<message>"
                    ChangeLog.Add(ChangeSource.Cli, Lang.T("bri_title") + ": " + pct + " %");
                    return "0|brightness: " + pct;
                }
                case CliKind.WinLock:
                    SetWinLockState(cmd.Arg == "on", ChangeSource.Cli, osd: false);
                    return CliDone("win key lock: " + cmd.Arg);
                case CliKind.HdrSwitch:
                {
                    // DisplayConfig API, independent of EC writability.
                    if (!Hdr.Supported()) return "1|no HDR-capable display";
                    bool on = cmd.Arg == "on";
                    if (!Hdr.Set(on)) return "1|the display refused the HDR change";
                    ChangeLog.Add(ChangeSource.Cli, $"HDR: {(on ? "on" : "off")}");
                    return "0|hdr: " + cmd.Arg;
                }
                case CliKind.Touchpad:
                {
                    // Devnode switch, independent of EC writability.
                    if (Touchpad.State() < 0) return "1|no precision touchpad found";
                    Touchpad.Set(cmd.Arg == "on");   // a throw lands in the outer catch
                    ChangeLog.Add(ChangeSource.Cli, Lang.T("tp_title") + ": " + cmd.Arg);
                    if (_main is { IsDisposed: false }) _main.RefreshActive();
                    return "0|touchpad: " + cmd.Arg;
                }
                case CliKind.Mic:
                {
                    if (Microphone.State() < 0) return "1|no recording device found";
                    Microphone.Set(cmd.Arg == "on");   // a throw lands in the outer catch
                    ChangeLog.Add(ChangeSource.Cli, Lang.T("mic_title") + ": " + cmd.Arg);
                    if (_main is { IsDisposed: false }) _main.RefreshActive();
                    return "0|microphone: " + cmd.Arg;
                }
                case CliKind.Refresh:
                {
                    // Windows display API, independent of EC writability.
                    var rates = Display.SupportedRates();
                    if (rates.Count == 0) return "1|the display reports no switchable rates";
                    int hz = cmd.Arg == "max" ? rates.Max() : int.Parse(cmd.Arg);
                    if (!rates.Contains(hz)) return "1|unsupported rate: " + hz + " (supported: " + string.Join(", ", rates) + ")";
                    int before = Display.Current();
                    if (before != hz)
                    {
                        if (!Display.SetRefresh(hz)) return "1|the display refused the mode change";
                        ChangeLog.Add(ChangeSource.Display, $"{before} Hz → {hz} Hz");
                    }
                    return "0|refresh rate: " + hz + " Hz";
                }
                case CliKind.Turbo:
                {
                    // Windows power-plan API (#141), independent of EC writability.
                    if (cmd.Arg == "status") return "0|" + PowerPlan.TurboStatus();
                    string err = cmd.Arg == "off" ? PowerPlan.TurboOff(_settings) : PowerPlan.TurboOn(_settings);
                    if (err.Length > 0) return "1|" + err;
                    ChangeLog.Add(ChangeSource.Cli, $"CPU turbo boost: {cmd.Arg}");
                    if (_main is { IsDisposed: false }) _main.RefreshActive();
                    return "0|" + PowerPlan.TurboStatus();
                }
            }

            if (!Writable) return "1|" + (Ec.OnBackupPath ? "backup WMI path - run the path test in the app first (tray menu)"
                                        : Known ? "model is experimental - enable Experimental writes in Settings" : "unsupported hardware");
            switch (cmd.Kind)
            {
                case CliKind.Profile:
                    SetProfile(Enum.Parse<ProfileId>(cmd.Arg), osd: true, ChangeSource.Cli);
                    return CliDone("profile set: " + cmd.Arg);
                case CliKind.Cycle:
                    Cycle(ChangeSource.Cli);
                    return CliDone("profile set: " + _current);
                case CliKind.FanBoost:
                {
                    // The answer says what happened, not what was asked: switched, found already in
                    // that state, or failed with the reason. The time of an auto-off is named only
                    // when a timer was really set for it.
                    _boostSwitched = false;
                    bool boostDone = SetCoolerBoostState(cmd.Arg == "on");
                    if (!boostDone) return "1|fan boost: " + (_opError ?? Lang.T("log_read_fail"));
                    string boostText = "fan boost: " + (_boostSwitched ? cmd.Arg : "already " + cmd.Arg);
                    // optional per-call auto-off (#51): replaces the timer the setter armed; asked for Fan Boost that is already on, it sets the time from now
                    if (_coolerBoost && cmd.Arg == "on" && cmd.Arg2.Length > 0 && int.TryParse(cmd.Arg2, out int fbSecs))
                    {
                        ArmBoostTimer(true, fbSecs);
                        boostText += $" (auto-off in {fbSecs} s)";
                    }
                    return CliDone(boostText);
                }
                case CliKind.Curve:
                    if (_device?.FanCurve is not { } fc) return "1|no fan-curve support on this model";
                    if (cmd.Arg.Equals("auto", StringComparison.OrdinalIgnoreCase)) { ApplyPresetFromTray(null); return CliDone("fan curve: stock"); }
                    if (_settings.FindPreset(cmd.Arg) is not { } p || !p.IsValid(fc)) return "1|preset not found: " + cmd.Arg;
                    ApplyPresetFromTray(p.Name);
                    return CliDone("fan curve applied: " + p.Name);
                case CliKind.Kbd:
                    if (_kbdAddr == 0) return "1|no keyboard-backlight support on this model";
                    SetKbdLight(Cli.ParseKbdLevel(cmd.Arg), ChangeSource.Cli);
                    return CliDone("keyboard backlight: " + cmd.Arg);
                case CliKind.Webcam:
                    if (!_webcamSupported) return "1|no webcam control on this model";
                    SetWebcamState(cmd.Arg == "on", ChangeSource.Cli);
                    return CliDone("webcam: " + cmd.Arg);
                case CliKind.FnSwap:
                    if (cmd.Arg == "toggle" && (_fnSwap != null || _fnSwapOnly != 0))
                        return SwapFnWin(ChangeSource.Cli) ? CliDone("fn and win: swapped") : "1|" + (_opError ?? "not writable");
                    if (_fnSwap == null) return _fnSwapOnly != 0
                        ? "1|the sides of this model are not on record; use --fnswap toggle"
                        : "1|no Fn/Win swap register on this model";
                    if (!SetFnLeftState(cmd.Arg == "left", ChangeSource.Cli)) return "1|" + (_opError ?? "not writable");
                    return CliDone("fn key: " + cmd.Arg);
                case CliKind.Scene:
                {
                    var sc = _settings.Scenes.FirstOrDefault(x => x.Name.Equals(cmd.Arg, StringComparison.OrdinalIgnoreCase));
                    if (sc == null) return "1|scene not found: " + cmd.Arg;
                    ApplyScene(sc, ChangeSource.Cli);
                    return CliDone("scene applied: " + sc.Name);
                }
                case CliKind.Charge:
                {
                    int limit = int.Parse(cmd.Arg);
                    if (limit != _settings.ChargeLimit) CancelTravelOnManualLimit();
                    _settings.ChargeLimit = limit;
                    _settings.Save();
                    TryApplyChargeLimit();   // logs the write itself; 0 = stop managing (no EC write)
                    if (limit == 0) ChangeLog.Add(ChangeSource.Cli, Lang.T("st_charge") + ": " + Lang.T("st_off"));
                    if (_main is { IsDisposed: false }) _main.RefreshActive();
                    return CliDone("charge limit: " + (limit > 0 ? limit + " %" : "off (no longer managed)"));
                }
                case CliKind.Travel:
                {
                    int days = int.Parse(cmd.Arg);
                    if (days <= 0)
                    {
                        if (_settings.TravelUntil == DateTime.MinValue) return "0|travel mode is not active";
                        EndTravel(notify: false);
                        // the schedule is off and the preference saved either way; putting the previous
                        // limit back can still fail (backup path, paused writes), and then the code says so
                        return TravelDone("travel mode: off");
                    }
                    StartTravel(days);
                    // fixed format on purpose: CLI output is machine-readable, same as the one-shot path
                    return TravelDone($"travel mode: 100 % until {_settings.TravelUntil:yyyy-MM-dd}");
                }
                case CliKind.Panic:
                    PanicReset();
                    return CliDone("panic reset done");
                default:
                    return "2|bad command";
            }
        }
        catch (Exception ex) { return "1|" + ex.Message; }
    }

    // ---------------- firmware-change guard ----------------
    private void DetectFirmwareChange()
    {
        if (_simulate || string.IsNullOrEmpty(_firmware)) return;   // only judge on real hardware
        if (!string.IsNullOrEmpty(_settings.LastFirmware) &&
            !_settings.LastFirmware.Equals(_firmware, StringComparison.OrdinalIgnoreCase))
        {
            _firmwareChanged = true;
            ChangeLog.Add(ChangeSource.Firmware,
                string.Format(Lang.T("log_fw_changed"), _settings.LastFirmware, _firmware));
        }
        else if (string.IsNullOrEmpty(_settings.LastFirmware))
        {
            _settings.LastFirmware = _firmware;   // first run: remember silently
            _settings.Save();
        }
    }

    // The guard used to announce itself only through a 9-second tray balloon; whoever missed it
    // had no pointer to the tray item and re-enabled everything by hand every boot (#212). The
    // dialog carries the explanation, the versions and the unblock button; "Later" keeps the
    // tray-menu path. Shown via a one-shot timer so it opens once the message loop is running.
    private void ShowFirmwareDialog()
    {
        if (_fwDialogShown) return;
        _fwDialogShown = true;
        var t = new System.Windows.Forms.Timer { Interval = 1500 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            t.Dispose();
            if (!_firmwareChanged) return;   // acknowledged from the tray in the meantime
            var dlg = new GhostCardForm("//FIRMWARE-GUARD", Lang.T("fw_changed_title"),
                string.Format(Lang.T("fw_dlg_text"), _settings.LastFirmware, _firmware),
                Lang.T("fw_dlg_ack"), Lang.T("fw_dlg_later"),
                AcknowledgeFirmware);
            dlg.Show();
            dlg.Activate();
        };
        t.Start();
    }

    // A graphics mode switch ends with a shutdown, so its result is known only at the next start:
    // the journal of the switch is still on the disk then. One read of the laptop, off the
    // window's thread, says what became of it; the history gets its entry and a card tells the
    // owner. Nothing here writes to the laptop.
    private void CheckGpuSwitchAfterStart()
    {
        if (_simulate) return;
        // Any read can be the one that settles a switch: this check, the window prepared in the
        // background, the Settings card opened an hour later after a read that failed at the
        // start. Whoever settles keeps the result and says so, and the card is shown from here.
        GpuSwitchApp.Kept += () => _ui?.Post(_ => ShowKeptGpuSwitchResult(), null);
        if (!GpuSwitchApp.JournalOnDisk) return;
        var t = new System.Windows.Forms.Timer { Interval = 3000 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            t.Dispose();
            var ui = SynchronizationContext.Current;
            if (ui == null) return;
            string firmware = _firmware, bios = EcBlocks.BiosVersion(), app = AppVersion();
            Task.Run(() =>
            {
                // The switch may have been settled already by a read made for the window prepared in
                // the background (it comes sooner than this check). Whoever settled kept the result:
                // the card is shown from what was kept, never from who happened to be first.
                try { GpuSwitchApp.Run(firmware, bios, app, f => f.Settle()); }
                catch { }
                ui.Post(_ => ShowKeptGpuSwitchResult(), null);
            });
        };
        t.Start();
    }

    // On the window's thread. The kept result is handed out once, so the card is shown once
    // however many times this is called.
    private void ShowKeptGpuSwitchResult()
    {
        if (GpuSwitchApp.TakeSettled() is { } settled) ShowGpuSwitchResult(settled.Report, settled.Progress, settled.LastOne);
    }

    // lastOne: this switch was the last direction of the laptop's own full test. That card is
    // shown even with "do not show again" ticked: it says what has just been unlocked.
    private void ShowGpuSwitchResult(GpuStartReport report, GpuProgress? progress, bool lastOne)
    {
        GpuSwitchHub.Refresh();   // the history has a new entry: the bar and the widget may have just been unlocked
        if (report.Kind is GpuStartKind.Nothing or GpuStartKind.CannotRead or GpuStartKind.InterruptedNothing or GpuStartKind.StayOpen) return;
        // hidden only when it is known that this was not the last direction: without the count
        // (the modes could not be read) nobody can tell, and the card is shown
        if (report.Kind == GpuStartKind.Applied && _settings.GpuSwitchResultCardOff && !lastOne && progress != null) return;
        var card = new GpuSwitchResultForm(report, GpuConsent.BoardConfirmed(_firmware), OpenGpuSwitchReport, dontShow =>
        {
            if (!dontShow || _settings.GpuSwitchResultCardOff) return;
            _settings.GpuSwitchResultCardOff = true;
            _settings.Save();
        }, progress, lastOne);
        card.Show();
        card.Activate();
    }

    // The filled-in report opens in the browser; the owner reads it and sends it.
    private void OpenGpuSwitchReport()
    {
        string firmware = _firmware, bios = EcBlocks.BiosVersion(), app = AppVersion(), model = Smbios.ProductName();
        Task.Run(() =>
        {
            try
            {
                string url = GpuSwitchApp.Run(firmware, bios, app, f => GpuSwitchApp.ReportUrl(model, firmware, bios, app, f.Status(), f.History()));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            catch { }
        });
        _settings.GpuSwitchReportUtc = DateTime.UtcNow;
        _settings.Save();
    }

    private void AcknowledgeFirmware()
    {
        _settings.LastFirmware = _firmware;
        _settings.Save();
        _firmwareChanged = false;
        ChangeLog.Add(ChangeSource.Firmware, Lang.T("log_fw_ack"), _firmware);
        BuildMenu();
        UpdateUi(_current);
        if (AutoWritable) TryApplyChargeLimit();
        if (AutoWritable && _settings.AutoSwitchEnabled)
            ApplyForPower(SystemInformation.PowerStatus.PowerLineStatus, osd: false);
    }

    /// <summary>
    /// Per-firmware extras (keyboard backlight, webcam switch, Fn/Win swap). On the backup WMI
    /// path only what the model's layout gives a slot is there: today the keyboard backlight
    /// where it is on record (#230); the webcam switch and Fn/Win swap have no slot.
    /// </summary>
    private void ResolveExtras()
    {
        bool extras = Known && !Ec.OnBackupPath;
        byte kbd = Known ? Devices.KbdBacklightFor(_firmware) : (byte)0;
        _kbdAddr = kbd != 0 && (!Ec.OnBackupPath || Ec.BackupHasRegister(kbd)) ? kbd : (byte)0;   // (#26, #230)
        _webcamSupported = extras && Devices.WebcamSupported(_firmware);    // (#27)
        _fnSwap = extras ? Devices.FnWinSwapFor(_firmware) : null;
        _fnSwapOnly = extras ? Devices.FnWinSwapAddrOnly(_device, _firmware) : (byte)0;
    }

    private string DeviceName() => Known ? _device!.Name : Lang.T("unsupported_title");

    // ---------------- backup path test ----------------
    private Form? _bptCard;                         // the test's card on screen (intro, running or result)
    private CancellationTokenSource? _bptCts;
    private Task<BackupPathTest.Result>? _bptTask;  // kept so app exit can wait for the restore

    // Offered once per start while the test has not passed here. Via a one-shot timer so the
    // card opens once the message loop is running.
    // A machine whose model is not in the database, but whose data blocks answer in the layout
    // three boards have shown: the one thing that unlocks it is a report, so say so once per start.
    private void PromptBlocksReport()
    {
        var t = new System.Windows.Forms.Timer { Interval = 1800 };
        t.Tick += (_, _) =>
        {
            t.Stop(); t.Dispose();
            if (_bptCard is { IsDisposed: false }) return;
            var card = new GhostCardForm("//REPORT", Lang.T("blocks_hint_title"), Lang.T("blocks_report_hint"),
                Lang.T("blocks_open_report"), Lang.T("fw_dlg_later"), () => OpenMain(MainTab.Report));
            _bptCard = card;
            card.Show();
            card.Activate();
        };
        t.Start();
    }

    private void PromptBackupTest()
    {
        var t = new System.Windows.Forms.Timer { Interval = 1800 };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); ShowBackupTest(); };
        t.Start();
    }

    private void ShowBackupTest()
    {
        if (!Ec.OnBackupPath || !Known) return;
        if (_bptCard is { IsDisposed: false }) { _bptCard.Activate(); return; }
        if (_bptTask is { IsCompleted: false }) return;
        GhostCardForm card = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online
            ? new BackupTestIntroForm(RunBackupTest)
            : new GhostCardForm("//PATH-TEST", Lang.T("bpt_title"), Lang.T("pt_block_battery"), Lang.T("set_close"), "", () => { });
        _bptCard = card;
        card.Show();
        card.Activate();
    }

    private async void RunBackupTest(bool withCurve)
    {
        var dev = _device!;
        _bptCts = new CancellationTokenSource();
        var cts = _bptCts;
        var run = new BackupTestRunForm(withCurve, () => { try { cts.Cancel(); } catch { } });
        _bptCard = run;
        run.Show();
        run.Activate();

        BackupPathTest.Result? result = null;
        string error = "";
        // The run owns the controller: the poll's profile re-detection and a model-database swap
        // both wait until it is over.
        using (EcBusy())
        {
            try
            {
                var sink = new Progress<BackupPathTest.Progress>(run.Advance);
                _bptTask = BackupPathTest.RunAsync(dev, AppVersion(), _firmware, withCurve, sink, cts.Token);
                result = await _bptTask;
            }
            catch (Exception ex) { error = ex.Message; }
        }
        run.Finish();
        if (result == null)
        {
            ShowBackupTestResult(string.Format(Lang.T("bpt_res_error"), error), null);
            return;
        }

        // A pass unlocks profile switching on this machine; a run that shows the path not
        // working locks it again. A cancelled or refused run changes nothing.
        bool had = _settings.BackupPathPassedFor(_firmware);
        if (result.Passed && !had) _settings.BackupPathPassed.Add(_firmware);
        else if (had && result.Verdict is BackupPathTest.Verdict.NoEffect or BackupPathTest.Verdict.WriteNotKept
                                       or BackupPathTest.Verdict.RestoreUnconfirmed)
            _settings.BackupPathPassed.RemoveAll(f => string.Equals(f, _firmware, StringComparison.OrdinalIgnoreCase));
        _settings.Save();
        Ec.OpenBackupWrites(Writable);

        string? path = BackupPathTest.SaveReport(result);
        ChangeLog.Add(ChangeSource.Test, Lang.T("bpt_title"), result.Verdict + (result.Detail.Length > 0 ? " - " + result.Detail : ""));
        try { _current = Ec.GetCurrent(dev); } catch { }
        BuildMenu();
        UpdateUi(_current);

        string text = result.Verdict switch
        {
            BackupPathTest.Verdict.Passed => Lang.T("bpt_res_pass"),
            BackupPathTest.Verdict.NoEffect => Lang.T("bpt_res_noeffect"),
            BackupPathTest.Verdict.WriteNotKept => Lang.T("bpt_res_nowrite"),
            BackupPathTest.Verdict.RestoreUnconfirmed => Lang.T("bpt_res_restore"),
            BackupPathTest.Verdict.Cancelled => Lang.T("bpt_res_cancel"),
            _ => string.Format(Lang.T("bpt_res_error"), result.Detail),
        };
        string? curve = result.Curve.Verdict switch
        {
            BackupPathTest.CurveVerdict.EveryProfile => Lang.T("bpt_curve_all"),
            BackupPathTest.CurveVerdict.ExtremeOnly => Lang.T("bpt_curve_extreme"),
            BackupPathTest.CurveVerdict.NoReaction => Lang.T("bpt_curve_none"),
            _ => null,
        };
        if (curve != null) text += Environment.NewLine + Environment.NewLine + curve;
        ShowBackupTestResult(text, path);
    }

    private void ShowBackupTestResult(string text, string? reportPath)
    {
        if (reportPath != null) text += Environment.NewLine + Environment.NewLine + string.Format(Lang.T("bpt_saved"), reportPath);
        var card = reportPath != null
            ? new GhostCardForm("//PATH-TEST", Lang.T("bpt_title"), text, Lang.T("bpt_open"), Lang.T("set_close"),
                () => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + reportPath + "\""); } catch { } })
            : new GhostCardForm("//PATH-TEST", Lang.T("bpt_title"), text, Lang.T("set_close"), "", () => { });
        _bptCard = card;
        card.Show();
        card.Activate();
    }

    private (string text, Color color) TierBadge()
    {
        // Theme-aware badge colours matching the ghostdeck.dev chips: positive = accent,
        // limited = amber, unsupported = pink/red.
        if (!Known) return _telemetryOnly ? (Lang.T("tier_telemetry"), Theme.Amber)
                                          : (Lang.T("tier_unsupported"), Theme.Red);
        if (Ec.OnBackupPath) return Writable ? (Lang.T("tier_backup"), Theme.Accent) : (Lang.T("tier_backup_pending"), Theme.Amber);
        return _device!.Tier == Tier.Tested
            ? (Lang.T("tier_tested"),       Theme.Accent)
            : (Lang.T("tier_experimental"), Theme.Amber);
    }

    private string DeviceDescriptor()
    {
        // the --own-wmi-only test switch says so in the menu, the way the simulation does
        string ownTest = OwnSchema.OnlyOwn ? "  (test)" : "";
        if (!Known) return (_telemetryOnly ? Lang.T("tier_telemetry") : Lang.T("unsupported_title"))
                         + (_simulate ? "  (test)" : "") + ownTest;
        string tier = Ec.OnBackupPath ? Lang.T(Writable ? "tier_backup" : "tier_backup_pending")
                    : _device!.Tier == Tier.Tested ? Lang.T("tier_tested")
                    : Writable ? Lang.T("tier_experimental")
                    : Lang.T("experimental_locked");
        return _device!.Name + "  ·  " + tier + (_simulate ? "  (test)" : "") + ownTest;
    }

    private void ShowState()
    {
        if (Writable) ShowOsd(_current);
        else if (Ec.OnBackupPath) _osd.ShowProfile(OsdPrefix + _device!.Name, Lang.T("backup_locked_sub"), Color.Gray);
        else if (Known) _osd.ShowProfile(OsdPrefix + _device!.Name, Lang.T("experimental_locked"), Color.Gray);
        else _osd.ShowProfile(OsdPrefix + Lang.T("unsupported_title"), ProbeSubtitle(), Color.Gray);
    }

    /// <summary>
    /// One line naming WHY there is no EC control, shown under "unsupported". A single generic
    /// message used to cover a missing schema, a refusing firmware and a plain unknown model -
    /// which made reports like discussion #56 undiagnosable without a round of scripts.
    /// </summary>
    private string ProbeSubtitle() => _probeStatus switch
    {
        // a laptop of this make whose Windows has no description at all: ours can be added
        FirmwareProbeStatus.ClassMissing when Smbios.IsMsi() && !_telemetryOnly
            => string.Format(Lang.T("fw_schema_missing_own"), SettingsSystemPath()),
        FirmwareProbeStatus.ClassMissing or FirmwareProbeStatus.InstanceMissing => Lang.T("fw_schema_missing"),
        FirmwareProbeStatus.NotSupported => Lang.T("ec_err_unsupported"),
        FirmwareProbeStatus.AccessDenied => Lang.T("ec_err_denied"),
        FirmwareProbeStatus.TransientFailure or FirmwareProbeStatus.EmptyPayload when _probeTimer != null
            => Lang.T("fw_probe_retrying"),
        FirmwareProbeStatus.TransientFailure or FirmwareProbeStatus.EmptyPayload or FirmwareProbeStatus.Other
            => Lang.T("fw_probe_failed"),
        _ => string.IsNullOrEmpty(_firmware) ? Lang.T("unsupported_sub") : _firmware + " · " + Lang.T("unsupported_sub"),
    };

    // ---------------- startup probe retry ----------------

    /// <summary>
    /// Probe again a few times after a transient WMI failure (or an empty first answer) at
    /// launch. On success, rebuild everything derived from the firmware string - the same
    /// recompute a model-database swap does - so the app comes alive without a restart.
    /// </summary>
    private void ArmProbeRetry()
    {
        _probeTimer = new System.Windows.Forms.Timer { Interval = 10_000 };
        _probeTimer.Tick += (_, _) =>
        {
            switch (ProbeAgain(out var probe))
            {
                case Retry.Alive:
                    DisarmProbeRetry();
                    AfterLateProbe(probe);
                    break;
                case Retry.Ask:
                    // nothing to wait for: the owner is asked, as at a start that found Windows answering
                    DisarmProbeRetry();
                    _telemetryOnly = !Known && MsiTelemetry.Available();
                    BuildMenu(); UpdateUi(_current);
                    _main?.OnDeviceDbChanged();
                    if (!_telemetryOnly) AskOwnSchema();
                    break;
                case Retry.GaveUp:
                    DisarmProbeRetry();
                    // wrap: the raw error is either transient (which Report drops by design) or null
                    // (EmptyPayload) - but the EXHAUSTION of the retry is a hard fact worth a log line
                    AppLifecycle.Report(new TimeoutException(
                        "EC startup probe still " + probe.Status + " after retries", probe.Error),
                        "ec-startup-retry");
                    BuildMenu(); UpdateUi(_current);   // the subtitle may have shifted (retrying -> failed)
                    _main?.OnDeviceDbChanged();        // classes on trial may have left Windows: the card under Settings → System follows
                    break;
            }
        };
        _probeTimer.Start();
    }

    private enum Retry { Alive, Ask, Again, GaveUp }

    /// <summary>One round of the retry: everything that decides, nothing of the interface.</summary>
    private Retry ProbeAgain(out FirmwareProbe probe)
    {
        probe = Ec.ProbeFirmware();
        // Windows answers by now and has no description of the interface. The start could not tell
        // while WMI was not up, so GhostDeck's own classes get their turn here, by the same rules.
        bool asked = _askOwnSchema;
        if (probe.Status == FirmwareProbeStatus.ClassMissing && !Ec.OnOwnClasses) probe = StartOwnSchema(probe);
        // On trial, and the laptop refuses the call for good through the classes this start put
        // back: they go at once, as at a start that got this answer straight away. Before the data
        // blocks are asked below, so that their answer is never taken for a proof of these classes.
        if (_ownOnTrial && probe.Status is not (FirmwareProbeStatus.Success or FirmwareProbeStatus.TransientFailure or FirmwareProbeStatus.EmptyPayload))
        {
            EndOwnTrial("the laptop refused the call through it", forGood: true);
            probe = new FirmwareProbe(FirmwareProbeStatus.ClassMissing, "", probe.Error);
        }
        _probeStatus = probe.Status;
        // refused or unknown to Windows: the data blocks may still carry the model
        if (probe.Status is FirmwareProbeStatus.NotSupported or FirmwareProbeStatus.ClassMissing or FirmwareProbeStatus.InstanceMissing
            && Ec.TryBackupPath() is { Active: true } late)
            probe = new FirmwareProbe(FirmwareProbeStatus.Success, late.Firmware, null);
        if (probe.Status == FirmwareProbeStatus.Success)
        {
            // the classes on trial have answered: now the history says so
            if (_ownOnTrial) { _ownOnTrial = false; MarkOwnTrial(false); ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_readded")); }
            return Retry.Alive;
        }
        if (_askOwnSchema && !asked) return Retry.Ask;
        if (++_probeRetries < 3) return Retry.Again;
        // put back by this start and silent to the end: nothing of ours stays without proof
        if (_ownOnTrial) EndOwnTrial("the laptop did not answer through it in time", forGood: false);
        return Retry.GaveUp;
    }

    /// <summary>
    /// The classes this start put back leave Windows again, unproven. <paramref name="forGood"/>:
    /// the laptop refused, so they are not put back at every start (Settings → System still offers
    /// them); a laptop that was only silent keeps the consent, and the next start tries again.
    /// </summary>
    private void EndOwnTrial(string why, bool forGood)
    {
        _ownOnTrial = false;
        DropReadded(why);
        bool save = _settings.OwnSchemaTrial;
        _settings.OwnSchemaTrial = false;   // settled: nothing for the next start to look at
        if (forGood)
        {
            _settings.OwnSchemaConsent = OwnSchema.ConsentDeclined;
            save = true;
        }
        if (save) _settings.Save();
        // where the probe through the vendor's classes left it: Windows has no description, which
        // is what the card under Settings → System goes by
        _probeStatus = FirmwareProbeStatus.ClassMissing;
    }

    /// <summary>
    /// Writes into the settings that classes are on trial, or that the trial is over. The mark is
    /// what lets the next start settle a trial that Windows cut short (a sign-out or a shutdown
    /// ends the app without its ordinary way out, so nothing can be removed then).
    /// </summary>
    private void MarkOwnTrial(bool on)
    {
        if (_settings.OwnSchemaTrial == on) return;
        _settings.OwnSchemaTrial = on;
        _settings.Save();
    }

    /// <summary>The laptop has answered through GhostDeck's own classes: only then are they "in use".</summary>
    private bool OwnInUse => Ec.OnOwnClasses && _probeStatus == FirmwareProbeStatus.Success;

    /// <summary>
    /// GhostDeck closes while the classes this start put back are still on trial. Nothing of ours
    /// stays in Windows without proof, so they go now; the consent stays, and the next start tries
    /// again. Classes that were there before this start are not on trial and stay.
    /// </summary>
    private void EndOwnTrialForExit()
    {
        if (!_ownOnTrial) return;
        if (OwnSchema.RemoveAtExit)
        {
            // "Remove" was pressed meanwhile: Program.Main takes them out and writes that line; the
            // history gets the line of their coming back, since Windows was changed twice
            _ownOnTrial = false;
            ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_readded"));
            return;
        }
        EndOwnTrial("GhostDeck was closed before the laptop answered through it", forGood: false);
    }

    private void DisarmProbeRetry() { _probeTimer?.Stop(); _probeTimer?.Dispose(); _probeTimer = null; }

    /// <summary>
    /// The firmware answered after the start had ended without it (a late retry, or the owner
    /// adding GhostDeck's own description): the app comes alive without a restart.
    /// </summary>
    private void AfterLateProbe(FirmwareProbe probe)
    {
        _firmware = probe.Firmware;
        // detect BEFORE the rebuild: the acknowledge menu item and the guard dialog
        // only exist when the flag is set by the time BuildMenu runs
        DetectFirmwareChange();
        RedetectFromFirmware();
        if (_firmwareChanged) ShowFirmwareDialog();
        if (AutoWritable) TryApplyChargeLimit();
        TryOverDriveDue();   // the start had no laptop to set it on
        // The start registered only the hotkeys that need no controller, and looked at the scene
        // schedule while nothing could be written. The hotkeys are registered now; the schedule
        // window that is running comes into force at the next poll, as a window that has just begun.
        ApplyHotkeys();
        _lastScheduleRule = null;
        // deliberately minimal beyond this point: the profile and the curve of the start are not replayed here
        ShowState();
    }

    // ---------------- GhostDeck's own description of the method interface ----------------
    // (Core/OwnSchema.cs, docs/MSI-WMI-SCHEMA.md) Only for a Windows that has no description of
    // the interface at all. Where the vendor's classes are there, nothing here runs.

    private bool _askOwnSchema;   // the start found nothing and the owner was never asked: the card comes up with the rest
    private bool _ownOnTrial;     // this start put the classes back and the laptop has not answered through them yet: the retry decides

    /// <summary>
    /// The probe through the vendor's classes ended "class missing": GhostDeck's own classes, where
    /// they are there already or the owner agreed to them earlier. Runs at the start, and again
    /// from the retry when the start itself could not ask Windows.
    /// </summary>
    private FirmwareProbe StartOwnSchema(FirmwareProbe probe)
    {
        if (probe.Status != FirmwareProbeStatus.ClassMissing) return probe;
        var step = OwnSchema.Decide(probe.Status, OwnSchema.TryState(), _settings.OwnSchemaConsent, Smbios.IsMsi());
        // One more look before anything is added or asked: the probe's "not found" can come from a
        // call through a class that is there, and then a description of ours changes nothing.
        if (step is OwnSchemaStep.AddQuietly or OwnSchemaStep.Ask && OwnSchema.VendorDescribed() != false) return probe;
        switch (step)
        {
            case OwnSchemaStep.Use:
                var through = ThroughOwn();
                if (!_settings.OwnSchemaTrial) return through ?? probe;
                // A start before this one put these classes back, and Windows ended it (a sign-out,
                // a shutdown) before the laptop had answered through them. This start settles that
                // trial: an answer keeps them, a refusal takes them out, silence leaves it to the retry.
                if (through is { Status: FirmwareProbeStatus.Success })
                {
                    MarkOwnTrial(false);
                    ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_readded"));
                    return through.Value;
                }
                if (through != null) { _ownOnTrial = true; return through.Value; }
                EndOwnTrial("the laptop refused the call through it", forGood: true);
                return probe;
            case OwnSchemaStep.AddQuietly:
                // agreed to on this machine earlier, and Windows has lost the classes since (a
                // repaired WMI repository, a reset): they are put back, and the log says so once
                // the laptop has answered through them
                var added = OwnSchema.Add();
                var back = added.Error == null ? ThroughOwn() : null;
                if (back is { Status: FirmwareProbeStatus.Success })
                {
                    if (added.Created) ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_readded"));
                    MarkOwnTrial(false);
                    return back.Value;
                }
                if (back != null)
                {
                    // no answer for the moment (WMI still coming up): the retry asks again, and
                    // takes the classes out when the laptop stays silent. The mark in the settings
                    // lets the next start do that when Windows ends this one first.
                    _ownOnTrial = added.Created;
                    if (added.Created) MarkOwnTrial(true);
                    return back.Value;
                }
                if (added.Created)
                {
                    DropReadded("the laptop did not answer through it");
                    // the laptop refused for good: not put back at every start, Settings → System still offers it
                    _settings.OwnSchemaConsent = OwnSchema.ConsentDeclined;
                    _settings.OwnSchemaTrial = false;
                    _settings.Save();
                }
                else if (added.Left != null)
                    AppLifecycle.Report(new InvalidOperationException("own WMI description: " + added.Error + "; still in Windows: " + added.Left), "own-schema-add");
                return probe;
            case OwnSchemaStep.Ask:
                _askOwnSchema = true;
                return probe;
        }
        return probe;
    }

    /// <summary>
    /// The classes this start put back did not make the laptop answer: they go again. The history
    /// has both lines, since Windows was changed twice.
    /// </summary>
    private void DropReadded(string why)
    {
        Ec.UseOwnClasses(false);
        string? left = OwnSchema.Remove();
        ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_readded"));
        if (left == null) ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_removed"), why);
        else
        {
            ChangeLog.Add(ChangeSource.Startup, Lang.T("own_remove_failed"), left);
            AppLifecycle.Report(new InvalidOperationException("own WMI description: " + left), "own-schema-remove");
        }
    }

    private static FirmwareProbe? ThroughOwn() => Ec.ThroughOwnClasses();

    private Form? _ownCard;

    // Via a one-shot timer so the card opens once the message loop is running.
    private void PromptOwnSchema()
    {
        var t = new System.Windows.Forms.Timer { Interval = 1800 };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); AskOwnSchema(); };
        t.Start();
    }

    /// <summary>The consent card: what is missing, what GhostDeck would add, and that it can be removed.</summary>
    private void AskOwnSchema()
    {
        if (_ownCard is { IsDisposed: false }) { _ownCard.Activate(); return; }
        if (Known || Ec.OnOwnClasses) return;   // answered in the meantime
        var card = new GhostCardForm("//WMI", Lang.T("own_title"), string.Format(Lang.T("own_ask"), SettingsSystemPath()),
            Lang.T("own_add"), Lang.T("fw_dlg_later"), () => AddOwnSchema());
        _ownCard = card;
        card.Show();
        card.Activate();
    }

    /// <summary>
    /// "Add" under Settings → System: the same question as the card of the start, so nothing is
    /// ever added to Windows on a single click.
    /// </summary>
    private void AskOwnSchemaFromSettings()
    {
        if (_ownCard is { IsDisposed: false } open) { _ownCard = null; open.Close(); }   // the start's card, still up: one question at a time
        bool go = false;
        using (var ask = new GhostCardForm("//WMI", Lang.T("own_title"), string.Format(Lang.T("own_ask"), SettingsSystemPath()),
                   Lang.T("own_add"), Lang.T("gen_cancel"), () => go = true))
            ask.ShowDialog(_main is { IsDisposed: false, Visible: true } ? _main : null);
        if (go) AddOwnSchema();
    }

    /// <summary>
    /// Add the classes, then prove them with a real read. They stay only when the laptop
    /// answers through them; otherwise they are taken out again and the card says so.
    /// </summary>
    private void AddOwnSchema()
    {
        if (Ec.OnOwnClasses && Known) return;
        // MSI's software may have been installed since the start found nothing (the card can wait
        // for hours): then their description is used, and nothing of ours is added. Nothing is
        // added either while Windows does not say whether their class is there: only a plain "no"
        // lets the description in, as for the command line.
        if (!Ec.OnOwnClasses)
        {
            bool? vendor = OwnSchema.VendorDescribed();
            if (vendor == true)
            {
                var theirs = Ec.ProbeFirmware();
                _probeStatus = theirs.Status;
                if (theirs.Status == FirmwareProbeStatus.Success) { DisarmProbeRetry(); AfterLateProbe(theirs); }
                else { BuildMenu(); UpdateUi(_current); }
                ShowCard("//WMI", Lang.T("own_title"), Lang.T("own_not_needed"));
                _main?.OnDeviceDbChanged();
                return;
            }
            if (vendor == null)
            {
                ShowCard("//WMI", Lang.T("own_title"), Lang.T("own_add_nothing")
                    + "\n\nWindows did not say whether the vendor's description is there; try again in a moment");
                return;
            }
        }
        var added = OwnSchema.Add();
        FirmwareProbe? p = added.Error == null ? ThroughOwn() : null;
        if (p is { Status: FirmwareProbeStatus.Success } ok)
        {
            _settings.OwnSchemaConsent = OwnSchema.ConsentGiven;
            _settings.OwnSchemaTrial = false;   // proven by this very read
            _settings.Save();
            if (added.Created) ChangeLog.Add(ChangeSource.Panel, Lang.T("own_log_added"));
            DisarmProbeRetry();
            _ownOnTrial = false;
            _probeStatus = ok.Status;
            AfterLateProbe(ok);
            ShowCard("//WMI", Lang.T("own_title"), Known ? Lang.T("own_added") : string.Format(Lang.T("own_added_unknown"), Lang.T("tab_report")));
        }
        else
        {
            string err = added.Error ?? (p == null ? "the laptop did not answer through the added classes" : "the read through the added classes ended " + p.Value.Status);
            string? left = added.Left;
            if (added.Error == null)
            {
                // Nothing of ours stays in Windows when it does not make the laptop answer. Only
                // what this click put there goes: classes that were there before it stay as they were.
                Ec.UseOwnClasses(false);
                left = added.Created ? OwnSchema.Remove() : "the classes were in Windows before and are left as they were";
            }
            // An attempt that changed Windows and failed is not asked again at every start; the card
            // under Settings → System still offers it. One that ended before it changed anything
            // (Windows did not answer a look) decides nothing: the consent stays as it was.
            if (added.Error == null || added.Changed)
            {
                _settings.OwnSchemaConsent = OwnSchema.ConsentDeclined;
                _settings.OwnSchemaTrial = false;
                _settings.Save();
            }
            AppLifecycle.Report(new InvalidOperationException("own WMI description: " + err + (left == null ? "" : "; still in Windows: " + left)), "own-schema-add");
            // Three things can be true, and the card says the one that is: something of ours is, or
            // may be, in Windows (where to look and remove); the adding itself failed (the text
            // claims nothing about Windows); the laptop did not answer and what was added is out again.
            string lead = left != null ? string.Format(Lang.T("own_add_failed_left"), SettingsSystemPath())
                : added.Error != null ? Lang.T("own_add_nothing")
                : Lang.T("own_add_failed");
            ShowCard("//WMI", Lang.T("own_title"), lead + "\n\n" + err);
        }
        _main?.OnDeviceDbChanged();   // Settings shows the card and its button by this state
    }

    /// <summary>
    /// "Remove" in Settings. Classes the laptop has not answered through go at once. Classes it
    /// HAS answered through go after the tray has shut down, so nothing is cut off in the middle
    /// of a write, and the app starts again without them.
    /// </summary>
    private void RemoveOwnSchema()
    {
        // The question says what removing means: at once and nothing else changes, or the app
        // restarts. The retry of the start goes on behind an open question, and the laptop can
        // answer through the classes meanwhile, which turns the first into the second. So the
        // question is asked again until the answer was given to the question that holds.
        while (true)
        {
            bool inUse = OwnInUse, go = false;
            // "reaches the laptop through it" is said only where the laptop has answered through it
            using (var ask = new GhostCardForm("//WMI", Lang.T("own_title"), Lang.T(inUse ? "own_remove_q_inuse" : "own_remove_q"),
                       Lang.T("own_remove"), Lang.T("gen_cancel"), () => go = true))
                ask.ShowDialog(_main is { IsDisposed: false, Visible: true } ? _main : null);
            if (!go) return;
            if (RemoveAnswerStands(inUse)) break;
        }
        RemoveOwnSchemaNow();
    }

    /// <summary>
    /// Was "Remove" confirmed for what removing means now? False = the laptop has answered through
    /// the classes while the question was open: removing now restarts the app, which the question
    /// did not say.
    /// </summary>
    private bool RemoveAnswerStands(bool askedInUse) => OwnInUse == askedInUse;

    /// <summary>
    /// The owner has said "Remove". The question can stay open for a while, and the retry of the
    /// start goes on behind it, so the state is looked at now and not as it was when the question
    /// came up.
    /// </summary>
    private void RemoveOwnSchemaNow()
    {
        // The refusal is stored before anything is removed. With the earlier consent still in the
        // file, the next start would find the classes gone and put them back without asking.
        if (!OwnSchema.Decline(_settings))
        {
            ShowCard("//WMI", Lang.T("own_title"), Lang.T("own_remove_unsaved"));
            return;
        }
        if (OwnInUse)
        {
            // they go, and the history says so, once the tray has shut down (Program.Main)
            OwnSchema.RemoveAtExit = true;
            // after this click has returned: the window that sent it is closed on the way out
            if (_ui != null) _ui.Post(_ => ExitApp(), null); else ExitApp();
            return;
        }
        // Chosen as the way to the laptop and never answered through: on trial, or a set from
        // before the start that stays silent. Nothing depends on them, so they go at once and the
        // app does not restart.
        bool chosen = Ec.OnOwnClasses, onTrial = _ownOnTrial;
        if (chosen)
        {
            DisarmProbeRetry();   // nothing is left to ask again through
            _ownOnTrial = false;
            Ec.UseOwnClasses(false);
            _probeStatus = FirmwareProbeStatus.ClassMissing;
        }
        // nothing of ours is in Windows any more (a trial that ended by itself behind the question):
        // the refusal is stored, and there is nothing to remove or to write into the history twice
        if (OwnSchema.TryLook() is not { Ours: false })
        {
            string? err = OwnSchema.Remove();
            if (err == null)
            {
                // on trial the line of their coming back was not written yet: Windows was changed twice
                if (onTrial) ChangeLog.Add(ChangeSource.Startup, Lang.T("own_log_readded"));
                ChangeLog.Add(ChangeSource.Panel, Lang.T("own_log_removed"));
            }
            else
            {
                ChangeLog.Add(ChangeSource.Panel, Lang.T("own_remove_failed"), err);
                AppLifecycle.Report(new InvalidOperationException("own WMI description: " + err), "own-schema-remove");
                ShowCard("//WMI", Lang.T("own_title"), Lang.T("own_remove_failed") + "\n\n" + err);
            }
        }
        if (chosen) { BuildMenu(); UpdateUi(_current); }   // the line under the name follows: no description in Windows
        _main?.OnDeviceDbChanged();   // Settings shows the card and its button by this state
    }

    /// <summary>"Settings → System" as the window names them in the language shown.</summary>
    private static string SettingsSystemPath() => Lang.T("menu_settings") + " → " + Lang.T("set_sub_system");

    /// <summary>What Settings → System shows about the description (see <see cref="OwnSchemaView"/>).</summary>
    private OwnSchemaView OwnSchemaInfo()
    {
        var own = OwnSchema.TryLook();
        bool vendorMissing = !Ec.OnOwnClasses && !Ec.OnBackupPath && _probeStatus == FirmwareProbeStatus.ClassMissing;
        return new OwnSchemaView(
            Present: own?.State == OwnSchemaState.Present,
            // one class of the two, or an older set: not usable, yet in Windows, so it can be removed
            Leftover: own is { State: not OwnSchemaState.Present, Ours: true },
            // "in use" only once the laptop has answered through them: not on trial, and not a set
            // from before the start that stays silent
            InUse: OwnInUse,
            // Not where the vendor's data blocks answer, as for the card of the start. And only where
            // Windows says plainly that the vendor's class is missing: the probe's word alone can
            // come from a call that failed for another reason.
            CanAdd: vendorMissing && own?.State == OwnSchemaState.Missing && Smbios.IsMsi() && !_simulate && !_telemetryOnly
                    && OwnSchema.VendorDescribed() == false,
            TestSwitch: OwnSchema.OnlyOwn);
    }

    /// <summary>Recompute everything derived from _firmware after a successful late probe.
    /// Sibling of the recompute in TryApplyModelDb (which additionally handles curve state).</summary>
    private void RedetectFromFirmware()
    {
        _device = Devices.Detect(_firmware);
        if (Ec.OnBackupPath)
        {
            if (BackupPathTest.RecoverPending(_firmware) is { } recovered) ChangeLog.Add(ChangeSource.Test, recovered);
            Ec.OpenBackupWrites(Writable);
            if (!Writable) PromptBackupTest();
        }
        ResolveExtras();
        _telemetryOnly = !Known && MsiTelemetry.Available();
        if (Known)
        {
            try { _current = Ec.GetCurrent(_device!); } catch { }
            try { _coolerBoost = Ec.GetCoolerBoost(_device!); } catch { }
            ArmBoostTimer(_coolerBoost);   // (#172) the auto-off follows the state found here
            if (_webcamSupported) { try { _webcamOn = Ec.GetWebcam(); } catch { } }
        }
        BuildMenu();
        UpdateUi(_current);
        _main?.OnDeviceDbChanged();
    }

    // ---------------- menu ----------------
    // Small state indicator for the toggle menu items: a filled accent dot when ON, a dim hollow ring
    // when OFF - so an inactive toggle still shows a (greyed) marker instead of nothing (discussion #9).
    // Drawn by ThemedMenu in the theme's colours, at the menu's scale.
    private static void SetDot(ToolStripMenuItem it, bool on) => ThemedMenu.Dot(it, on);

    private void BuildMenu()
    {
        // The strip in use is replaced, never rebuilt in place, and it is released LAST: only
        // after the new one hangs on every tray icon. A right-click that arrives while this
        // method runs, or on a temperature icon before its next refresh, must never reach a
        // disposed strip - that was the "Cannot access a disposed object: ContextMenuStrip"
        // of issue #205.
        var oldMenu = _tray.ContextMenuStrip;

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel("GhostDeck") { Font = Dpi.Font("Segoe UI", 10, FontStyle.Bold) });
        var deviceLine = new ToolStripLabel(DeviceDescriptor()) { Font = Dpi.Font("Segoe UI", 9) };
        ThemedMenu.Tone(deviceLine, MenuTone.Muted);
        menu.Items.Add(deviceLine);
        menu.Items.Add(new ToolStripSeparator());

        if (_firmwareChanged)
        {
            var fw = new ToolStripMenuItem(Lang.T("menu_fw_ack"))
            {
                Font = Dpi.Font("Segoe UI", 10, FontStyle.Bold),
                ToolTipText = Lang.T("fw_changed_text"),
            };
            ThemedMenu.Tone(fw, MenuTone.Warn);
            fw.Click += (_, _) => AcknowledgeFirmware();
            menu.Items.Add(fw);
            menu.Items.Add(new ToolStripSeparator());
        }

        if (_updateUrl is { } url)
        {
            var upd = new ToolStripMenuItem(Lang.T("menu_update"))
            {
                Font = Dpi.Font("Segoe UI", 10, FontStyle.Bold),
            };
            ThemedMenu.Tone(upd, MenuTone.Good);
            upd.Click += (_, _) => OpenUrl(url);
            menu.Items.Add(upd);
            menu.Items.Add(new ToolStripSeparator());
        }

        foreach (var id in Profiles.Shown)   // the order the user set (discussion #101)
        {
            var item = new ToolStripMenuItem(Profiles.Get(id).Label)
            {
                Tag = id,
                Enabled = Writable,
            };
            ThemedMenu.Swatch(item, _settings.ColorFor(id));
            item.Click += (_, _) => SetProfile((ProfileId)item.Tag!, osd: true, ChangeSource.Tray);
            menu.Items.Add(item);
        }

        // (#21) scenes right under the profiles - same one-click spirit
        if (Writable && _settings.Scenes.Count > 0)
        {
            var scenesItem = new ToolStripMenuItem(Lang.T("scene_title"));
            foreach (var s in _settings.Scenes)
            {
                var scene = s;
                var it = new ToolStripMenuItem((scene.Glyph.Length > 0 ? scene.Glyph + "  " : "") + scene.Name);
                if (scene.ColorValue is { } own) ThemedMenu.Swatch(it, own);
                it.Click += (_, _) => ApplyScene(scene, ChangeSource.Tray);
                scenesItem.DropDownItems.Add(it);
            }
            menu.Items.Add(scenesItem);
        }

        menu.Items.Add(new ToolStripSeparator());

        _coolerItem = new ToolStripMenuItem(Lang.T("cooler_boost")) { Enabled = Writable && !Ec.OnBackupPath, CheckOnClick = false };
        SetDot(_coolerItem, _coolerBoost);
        _coolerItem.Click += (_, _) => ToggleCoolerBoost();
        menu.Items.Add(_coolerItem);

        if (Ec.OnBackupPath)
        {
            var bpt = new ToolStripMenuItem(Lang.T("bpt_title") + "…");
            bpt.Click += (_, _) => ShowBackupTest();
            menu.Items.Add(bpt);
        }

        // The overlay pair and the crosshair can be hidden from the menu (Settings -> System -> Tray menu).
        _overlayItem = null; _overlayLockItem = null;
        if (_settings.TrayShowOverlay)
        {
            _overlayItem = new ToolStripMenuItem(Lang.T("overlay_title")) { CheckOnClick = false };
            SetDot(_overlayItem, OverlayVisible);
            _overlayItem.Click += (_, _) => ToggleOverlay();
            menu.Items.Add(_overlayItem);

            _overlayLockItem = new ToolStripMenuItem(Lang.T("ov_lock_menu")) { CheckOnClick = false };
            SetDot(_overlayLockItem, _settings.OverlayClickThrough);
            _overlayLockItem.Click += (_, _) => ToggleOverlayLock();
            menu.Items.Add(_overlayLockItem);
        }

        _crosshairItem = null;
        _crosshairPresetItems.Clear();
        if (_settings.TrayShowCrosshair)
        {
            if (_settings.CrosshairPresets.Count == 0)
            {
                _crosshairItem = new ToolStripMenuItem(Lang.T("ch_title")) { CheckOnClick = false };
                SetDot(_crosshairItem, CrosshairVisible);
                _crosshairItem.Click += (_, _) => ToggleCrosshair();
                menu.Items.Add(_crosshairItem);
            }
            else
            {
                // With presets the entry is a submenu, like Scenes: the switch on top, then one
                // entry per preset with the dot on the active one; picking a preset loads it
                // and shows the crosshair (the same path as "--crosshair preset").
                var sub = new ToolStripMenuItem(Lang.T("ch_title"));
                _crosshairItem = new ToolStripMenuItem(Lang.T("ch_enable")) { CheckOnClick = false };
                SetDot(_crosshairItem, CrosshairVisible);
                _crosshairItem.Click += (_, _) => ToggleCrosshair();
                sub.DropDownItems.Add(_crosshairItem);
                sub.DropDownItems.Add(new ToolStripSeparator());
                foreach (var p in _settings.CrosshairPresets)
                {
                    var preset = p;
                    var it = new ToolStripMenuItem(preset.Name) { CheckOnClick = false };
                    SetDot(it, string.Equals(_settings.CrosshairActivePreset, preset.Name, StringComparison.OrdinalIgnoreCase));
                    it.Click += (_, _) => { LoadCrosshairPreset(preset.Name); SwitchCrosshair(true, osd: true); };
                    sub.DropDownItems.Add(it);
                    _crosshairPresetItems.Add((preset.Name, it));
                }
                menu.Items.Add(sub);
            }
        }

        // MSI True Color (roadmap #119): only with the experimental switch on and a confirmed
        // version installed; the dot marks the profile True Color last recorded.
        _tcItems.Clear();
        if (_settings.TrueColorEnabled && TrueColor.Detect(_settings.TrueColorUserVerified) is { Installed: true, Confirmed: true } tcInfo)
        {
            var tcMenu = new ToolStripMenuItem(Lang.T("tc_title"));
            foreach (var p in TrueColor.Profiles)
            {
                int tcId = p.Id;
                var it = new ToolStripMenuItem(p.Name) { Tag = tcId, CheckOnClick = false };
                SetDot(it, tcInfo.Recorded == tcId);
                it.Click += (_, _) => ApplyTrueColor(tcId, ChangeSource.Tray, manual: true);
                tcMenu.DropDownItems.Add(it);
                _tcItems.Add(it);
            }
            menu.Items.Add(tcMenu);
        }

        menu.Items.Add(new ToolStripSeparator());

        var panel = new ToolStripMenuItem(Lang.T("menu_panel"));
        panel.Click += (_, _) => OpenMain(GhostDeck.MainForm.StartTabOf(_settings));
        menu.Items.Add(panel);

        if (_settings.TrayShowStatus)
        {
            var status = new ToolStripMenuItem(Lang.T("menu_status"));
            status.Click += (_, _) => OpenMain(MainTab.Status);
            menu.Items.Add(status);
        }

        if (_settings.TrayShowFanCurve)
        {
            var curve = new ToolStripMenuItem(Lang.T("fc_title"));
            // With saved presets the entry becomes a submenu (editor + quick preset switch);
            // without any it stays the plain "open the editor" click it always was.
            if (Writable && _device?.FanCurve != null && _settings.CurvePresets.Count > 0)
            {
                var open = new ToolStripMenuItem(Lang.T("fc_open_editor"));
                open.Click += (_, _) => OpenMain(MainTab.FanCurve);
                curve.DropDownItems.Add(open);
                curve.DropDownItems.Add(new ToolStripSeparator());
                var auto = new ToolStripMenuItem(Lang.T("fc_preset_auto"));
                auto.Click += (_, _) => ApplyPresetFromTray(null);
                curve.DropDownItems.Add(auto);
                foreach (var p in _settings.CurvePresets)
                {
                    string name = p.Name;
                    var it = new ToolStripMenuItem(name) { Tag = name };
                    it.Click += (_, _) => ApplyPresetFromTray(name);
                    curve.DropDownItems.Add(it);
                }
                // (#100) mark the live state when the submenu opens. The EC fan byte is the
                // truth here: the recorded preset name can outlive a profile switch that already
                // put the fans back on stock, so the byte decides WHETHER a custom curve is
                // running and the name only decides WHICH preset gets the tick. A curve applied
                // straight from the editor carries no preset name and ticks nothing.
                curve.DropDownOpening += (_, _) =>
                {
                    if (_device?.FanCurve is not { } fcv) return;
                    bool curveLive;
                    try { curveLive = Ec.ReadByte(_device.FanMode) == fcv.AdvancedModeValue; }
                    catch { curveLive = _settings.CurveActive; }
                    auto.Checked = !curveLive;
                    foreach (ToolStripItem tsi in curve.DropDownItems)
                        if (tsi is ToolStripMenuItem pmi && pmi.Tag is string pname)
                            pmi.Checked = curveLive && IsActivePreset(pname);
                };
            }
            else curve.Click += (_, _) => OpenMain(MainTab.FanCurve);
            menu.Items.Add(curve);
        }

        // Settings sits right after Fan curve, mirroring the main window's tab order (discussion #9).
        var settings = new ToolStripMenuItem(Lang.T("menu_settings"));
        settings.Click += (_, _) => OpenMain(MainTab.Settings);
        menu.Items.Add(settings);

        if (_settings.TrayShowModels)
        {
            var models = new ToolStripMenuItem(Lang.T("tab_models"));
            models.Click += (_, _) => OpenMain(MainTab.Models);
            menu.Items.Add(models);
        }

        // Grouped "Report / verify" submenu: my model (profiles) + fan curve + power test.
        if (_settings.TrayShowReport)
        {
            var report = new ToolStripMenuItem(Lang.T("tray_report"));
            var reportModel = new ToolStripMenuItem(Lang.T("tray_report_model"));
            reportModel.Click += (_, _) => OpenReportTab(0);
            var reportCurve = new ToolStripMenuItem(Lang.T("tray_report_curve"));
            reportCurve.Click += (_, _) => OpenReportTab(1);
            var reportPower = new ToolStripMenuItem(Lang.T("subtab_power"));
            reportPower.Click += (_, _) => OpenReportTab(2);
            report.DropDownItems.Add(reportModel);
            report.DropDownItems.Add(reportCurve);
            report.DropDownItems.Add(reportPower);
            menu.Items.Add(report);
        }

        if (_settings.TrayShowFeedback)
        {
            var feedback = new ToolStripMenuItem(Lang.T("menu_feedback"));
            feedback.Click += (_, _) => OpenFeedback();
            menu.Items.Add(feedback);
        }

        var langMenu = new ToolStripMenuItem(Lang.T("menu_language"));
        for (int i = 0; i < Lang.Names.Length; i++)
        {
            string code = Lang.Codes[i];
            var li = new ToolStripMenuItem(Lang.Names[i]) { Checked = code == Lang.CurrentCode };
            li.Click += (_, _) => ChangeLanguage(code);
            langMenu.DropDownItems.Add(li);
        }
        menu.Items.Add(langMenu);

        // Change log goes after Language (discussion #9).
        if (_settings.TrayShowChangeLog)
        {
            var log = new ToolStripMenuItem(Lang.T("menu_log"));
            log.Click += (_, _) => OpenLog();
            menu.Items.Add(log);
        }

        menu.Items.Add(new ToolStripSeparator());

        var exit = new ToolStripMenuItem(Lang.T("menu_exit"));
        exit.Click += (_, _) => ExitApp();
        menu.Items.Add(exit);

        ThemedMenu.Apply(menu);   // theme colours for the strip and every submenu
        _tray.ContextMenuStrip = menu;
        if (_cpuTray != null) _cpuTray.ContextMenuStrip = menu;
        if (_gpuTray != null) _gpuTray.ContextMenuStrip = menu;
        if (_ssdTray != null) _ssdTray.ContextMenuStrip = menu;
        _tray.MouseClick -= TrayClick;
        _tray.MouseClick += TrayClick;

        // a strip that is open right now is released only once it has closed
        if (oldMenu is { IsDisposed: false, Visible: true }) oldMenu.Closed += (_, _) => SynchronizationContext.Current?.Post(_ => oldMenu.Dispose(), null);
        else oldMenu?.Dispose();

        RebuildJumpList();   // the taskbar list mirrors the menu, so it follows every rebuild
    }

    /// <summary>
    /// The taskbar jump list (roadmap #88): profiles in the user's order, the scenes, then
    /// Fan Boost on/off and the safe state as tasks - each entry runs this exe with the CLI
    /// command line, which the running instance takes over the pipe. Rebuilt with the menu, so
    /// a new scene, a new order or a new language reaches the taskbar at once.
    /// </summary>
    private void RebuildJumpList()
    {
        var profiles = new List<Taskbar.Entry>();
        var tasks = new List<Taskbar.Entry>();
        if (Writable)
        {
            foreach (var id in Profiles.Shown)
                profiles.Add(new(Profiles.Get(id).Label, "--profile " + id, Taskbar.ProfileIconFile(id)));
            tasks.Add(new(Lang.T("jl_boost_on"), "--fanboost on", Taskbar.AppIconFile));
            tasks.Add(new(Lang.T("jl_boost_off"), "--fanboost off", Taskbar.AppIconFile));
            tasks.Add(new(Lang.T("hk_panic"), "--panic", Taskbar.AppIconFile));
        }
        // the crosshair is a screen-only feature: offered on every machine
        tasks.Add(new(Lang.T("jl_ch_on"), "--crosshair on", Taskbar.AppIconFile));
        tasks.Add(new(Lang.T("jl_ch_off"), "--crosshair off", Taskbar.AppIconFile));
        // the scene name travels quoted on the command line, so a quote inside it is dropped
        var scenes = _settings.Scenes
            .Where(s => !string.IsNullOrWhiteSpace(s.Name))
            .Select(s => new Taskbar.Entry(s.Name, "--scene \"" + s.Name.Replace("\"", "") + "\"", Taskbar.AppIconFile))
            .ToList();
        Taskbar.Rebuild(Lang.T("jl_profiles"), profiles, Lang.T("scene_title"), scenes, tasks);
    }

    private void TrayClick(object? s, MouseEventArgs e)
    {
        // (#23) Left and middle click run whatever the user picked in Settings → System → Tray.
        // Right click stays the context menu (handled by NotifyIcon itself).
        if (e.Button == MouseButtons.Left) RunTrayAction((TrayAction)_settings.TrayClickLeft);
        else if (e.Button == MouseButtons.Middle) RunTrayAction((TrayAction)_settings.TrayClickMiddle);
    }

    private void RunTrayAction(TrayAction a)
    {
        switch (a)
        {
            case TrayAction.CycleProfile: if (Writable) Cycle(ChangeSource.Tray); else ShowState(); break;
            case TrayAction.FanBoost: ToggleCoolerBoost(); break;
            case TrayAction.Overlay: ToggleOverlay(); break;
            case TrayAction.Crosshair: ToggleCrosshair(); break;
            case TrayAction.ShowState: ShowState(); break;
            case TrayAction.PanicReset: PanicReset(); break;
            case TrayAction.OpenScenarios: OpenMain(MainTab.Scenarios); break;
            case TrayAction.OpenStatus: OpenMain(MainTab.Status); break;
            case TrayAction.OpenFanCurve: OpenMain(MainTab.FanCurve); break;
            case TrayAction.OpenSettings: OpenMain(MainTab.Settings); break;
            case TrayAction.OpenModels: OpenMain(MainTab.Models); break;
            case TrayAction.OpenDashboard: OpenMain(MainTab.Dashboard); break;
            case TrayAction.OpenChangeLog: OpenLog(); break;
        }
    }

    // ---------------- tray wheel (#23) ----------------
    // The hook only exists while a wheel mode is selected; "None" removes it entirely.
    private void ApplyTrayWheel()
    {
        bool want = _settings.TrayWheelMode != (int)TrayWheelMode.None && _ui != null;
        if (want && _wheel == null) { _wheel = new TrayWheel(_tray, _ui!, OnTrayWheel); _wheel.SetIcons(WheelIcons()); }
        else if (!want && _wheel != null) { _wheel.Dispose(); _wheel = null; }
    }

    // Every icon the app owns reacts to the wheel: the main one plus the temperature icons
    // while they are shown (the temp icons mirror the main icon's mouse actions).
    private NotifyIcon[] WheelIcons()
    {
        var list = new List<NotifyIcon>(4) { _tray };
        if (_cpuTray != null) list.Add(_cpuTray);
        if (_gpuTray != null) list.Add(_gpuTray);
        if (_ssdTray != null) list.Add(_ssdTray);
        return list.ToArray();
    }

    private void OnTrayWheel(int delta)
    {
        _wheelAccum += delta;
        int steps = _wheelAccum / 120;
        if (steps == 0) return;
        _wheelAccum -= steps * 120;
        switch ((TrayWheelMode)_settings.TrayWheelMode)
        {
            case TrayWheelMode.Profiles: WheelProfileStep(steps); break;
            case TrayWheelMode.Scenes: WheelSceneStep(steps); break;
            case TrayWheelMode.KbdLight: WheelKbdStep(steps); break;
        }
    }

    // Fast spins are coalesced: each notch only moves the previewed target (OSD), and the
    // selection is committed once, when the wheel rests - a 4-notch spin is one apply, not four.
    private void ArmWheelCommit(Action commit)
    {
        _wheelCommit = commit;
        if (_wheelTimer == null)
        {
            _wheelTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _wheelTimer.Tick += (_, _) =>
            {
                _wheelTimer!.Stop();
                var c = _wheelCommit;
                _wheelCommit = null;
                c?.Invoke();
            };
        }
        _wheelTimer.Stop();
        _wheelTimer.Start();
    }

    // Wheel up = next profile, wheel down = previous.
    private void WheelProfileStep(int steps)
    {
        if (!Writable) { ShowState(); return; }
        int n = Profiles.Shown.Length;
        int i = Array.IndexOf(Profiles.Shown, _wheelTarget ?? _current);
        var next = Profiles.Shown[((i + steps) % n + n) % n];
        _wheelTarget = next;
        ShowOsd(next);
        ArmWheelCommit(() =>
        {
            if (_wheelTarget is { } t)
            {
                _wheelTarget = null;
                if (t != _current) SetProfile(t, osd: true, ChangeSource.Tray);
            }
        });
    }

    // (#21) Wheel through the scene list; the previewed scene is applied when the wheel rests.
    private void WheelSceneStep(int steps)
    {
        var list = _settings.Scenes;
        if (!Writable || list.Count == 0) { ShowState(); return; }
        int n = list.Count;
        _wheelSceneIdx = _wheelSceneIdx < 0
            ? (steps > 0 ? 0 : n - 1)
            : ((_wheelSceneIdx + steps) % n + n) % n;
        var s = list[_wheelSceneIdx];
        _osd.ShowProfile(OsdPrefix + Lang.T("scene_title"), s.Name, _settings.ColorFor(_current));
        ArmWheelCommit(() =>
        {
            int idx = _wheelSceneIdx;
            _wheelSceneIdx = -1;
            if (idx >= 0 && idx < _settings.Scenes.Count) ApplyScene(_settings.Scenes[idx], ChangeSource.Tray);
        });
    }

    // (#26) Backlight is a single cheap byte - applied per notch, no coalescing needed.
    private void WheelKbdStep(int steps)
    {
        int cur = KbdLevel();
        if (cur < 0) { ShowState(); return; }
        int next = Math.Clamp(cur + steps, 0, 3);
        if (next != cur) SetKbdLight(next, ChangeSource.Tray);
    }

    // ---------------- profile ----------------
    // applyCurve=false skips the per-profile curve preset: panic reset wants stock fans, and
    // internal switches that write their own curve right after (fan-curve editor) don't need it.
    // follow = which settings of Windows go along: all of them, except when a game's scene could not
    // read one beforehand and so could not put it back.
    private void SetProfile(ProfileId id, bool osd, ChangeSource source, bool count = true, bool applyCurve = true, Follow follow = Follow.All)
    {
        _curveError = null;
        if (!Writable) { ShowState(); return; }
        using var _ec = EcBusy();
        try
        {
            if (_simulate)
                ChangeLog.Add(source, $"{Profiles.Get(id).Label}  ·  {RecipeStr(id)}", "(simulate)");
            else
            {
                ApplyRecipeLogged(id, source);
                if (applyCurve) ApplyAssignedCurve(id);
            }
            if (id != _current && count) _switches++;
            // anonymous statistics (1.44): the switch and the time the old profile ran; nothing when off
            if (count) Stats.CountSwitch(_settings, _current, id, _profileSince); else Stats.AddUsage(_settings, _current, _profileSince);
            _current = id;
            _profileSince = DateTime.Now;
            // remember the deliberate choice (external syncs don't land here) for the
            // startup / resume restore option
            if (_settings.LastProfile != id.ToString()) { _settings.LastProfile = id.ToString(); _settings.Save(); }
            _profileSets++;
            ApplyPowerModeSync(id, source, follow);
            UpdateUi(id);
            if (osd) ShowOsd(id);
        }
        catch (Exception ex)
        {
            ChangeLog.Add(source, Profiles.Get(id).Label, Lang.T("log_err") + ": " + ex.Message);
            Stats.CountError(_settings, "profileApply");
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    /// <summary>The settings of Windows that go along with a profile.</summary>
    [Flags] private enum Follow { None = 0, PowerMode = 1, Turbo = 2, All = PowerMode | Turbo }

    private int _profileSets;      // profiles set by GhostDeck since its start; a count that moved = somebody chose since
    private string? _curveError;   // why the curve assigned to the last profile did not come on; the profile itself did

    // (#36 / discussion #141) Windows power mode follows the profile - fired only HERE, on a
    // profile change, never enforced in the background: if the user then moves the Windows
    // slider by hand, their choice stands until the next profile switch. The mode is a "vote"
    // Windows may temporarily override; the Settings card shows requested and effective apart.
    private void ApplyPowerModeSync(ProfileId id, ChangeSource source, Follow follow = Follow.All)
    {
        // (#117) the profile's turbo modes, only for sources it sets ("no change" = untouched);
        // the same one-shot rule: a later pick on the card stands until the next switch
        if (follow.HasFlag(Follow.Turbo) && PowerPlan.ApplyProfileTurbo(_settings, id) is { } terr)
            ChangeLog.Add(source, "CPU turbo boost: " + (terr.Length == 0 ? PowerPlan.TurboLabels() : terr));
        if (!_settings.PowerModeSync || !follow.HasFlag(Follow.PowerMode)) return;
        var mode = PowerPlan.ModeForProfile(_settings, id);
        if (PowerPlan.TrySetPowerMode(mode))
            ChangeLog.Add(source, Lang.T("pw_mode_now") + ": " + Lang.T(PowerPlan.ModeKey(mode)));
        else
            ChangeLog.Add(source, Lang.T("pw_mode_now"), Lang.T("pw_err_write"));
    }

    private string RecipeStr(ProfileId id) =>
        string.Join(" ", EffectiveRecipe(id).Select(r => $"{r.addr:X2}={r.val:X2}"));

    // ---------------- Apex (fourth shift mode) ----------------
    // With the per-model opt-in on, the Extreme recipe writes the entry's fourth-mode value
    // instead of the turbo one - one substituted byte, the same write path as ever. Detection
    // already reports the fourth-mode value as Extreme (Ec.GetCurrent).
    private bool ApexOn =>
        _device is { FourthMode: not null } d && _settings.ApexEnabledFor(d.MatchedPrefix(_firmware));

    private (byte addr, byte val)[] EffectiveRecipe(ProfileId id)
    {
        var recipe = _device!.Recipes[id];
        if (id != ProfileId.Extreme || _device.FourthMode is not { } fm || !ApexOn) return recipe;
        return recipe.Select(r => r.addr == _device.ShiftMode ? (r.addr, fm.ShiftValue) : r).ToArray();
    }

    // The one-time explainer runs only on the very first enable anywhere; after that the
    // toggle acts immediately. Turning Apex on or off while Extreme is active rewrites the
    // profile so the byte on the wire matches the switch.
    private void SetApex(bool on)
    {
        if (_device?.FourthMode == null) return;
        if (on) Stats.CountUse(_settings, "apex");
        string? fw = _device.MatchedPrefix(_firmware);
        if (fw == null) return;
        if (on && !_settings.ApexConfirmed)
        {
            var dlg = new GhostCardForm("//APEX", Lang.T("apex_dlg_title"), Lang.T("apex_dlg_text"),
                Lang.T("apex_dlg_on"), Lang.T("fw_dlg_later"),
                () => { _settings.ApexConfirmed = true; ApplyApex(fw, true); });
            dlg.Show();
            dlg.Activate();
            return;
        }
        ApplyApex(fw, on);
    }

    private void ApplyApex(string fw, bool on)
    {
        if (on) { if (!_settings.ApexEnabledFor(fw)) _settings.ApexFw.Add(fw); }
        else _settings.ApexFw.RemoveAll(x => string.Equals(x, fw, StringComparison.OrdinalIgnoreCase));
        _settings.Save();
        ChangeLog.Add(ChangeSource.Tray, Lang.T(on ? "log_apex_on" : "log_apex_off"),
            $"{_device!.ShiftMode:X2}={(on ? _device.FourthMode!.ShiftValue : _device.ShiftTurboValue):X2}");
        if (Writable && _current == ProfileId.Extreme)
            SetProfile(ProfileId.Extreme, osd: true, ChangeSource.Tray, count: false);
    }

    // Apply the recipe, then read the same addresses back (informational only, see TECHNICAL §19.4)
    // and record both in the history log.
    private void ApplyRecipeLogged(ProfileId id, ChangeSource source)
    {
        var recipe = EffectiveRecipe(id);
        Ec.Apply(recipe);
        _fanRestoreDue = null;   // the profile set the fan mode on purpose: a mode still owed from a boost that ended is out of date
        string read;
        try
        {
            var addrs = recipe.Select(r => r.addr).ToArray();
            var got = Ec.ReadMany(addrs);
            read = string.Join(" ", addrs.Zip(got, (a, v) => $"{a:X2}={v:X2}"));
        }
        catch { read = Lang.T("log_read_fail"); }
        ChangeLog.Add(source, $"{Profiles.Get(id).Label}  ·  {RecipeStr(id)}", read);
    }

    private void Cycle(ChangeSource source)
    {
        int i = Array.IndexOf(Profiles.Shown, _current);
        SetProfile(Profiles.Shown[(i + 1) % Profiles.Shown.Length], osd: true, source);
    }

    // ---------------- fan-curve presets ----------------
    // Per-profile preset, applied right after the profile recipe. Never for Silent (its power
    // cap shares the fan byte 0xD4 with the curve mode) and never on ExternalSync (a profile
    // set by MSI Center is not ours to re-style). Runs only inside SetProfile, i.e. under the
    // same Writable gate as the recipe itself.
    private void ApplyAssignedCurve(ProfileId id)
    {
        if (id == ProfileId.Silent || _device?.FanCurve is not { } fc) return;
        if (!_settings.ProfileCurves.TryGetValue(Profiles.Get(id).Key, out var name) || string.IsNullOrEmpty(name)) return;
        var p = _settings.FindPreset(name);
        if (p == null || !p.IsValid(fc)) return;
        try
        {
            Ec.WriteFanCurve(_device!, p.CpuTemp, p.CpuSpeed, p.GpuTemp, p.GpuSpeed);
            Ec.SetFanMode(_device!, fc.AdvancedModeValue); _fanRestoreDue = null;   // a curve set on purpose: a fan mode still owed from a boost that ended is out of date
            Ec.VerifyBackupCurveLater(_device!);   // backup path only: was the table kept? (#352)
            _settings.RecordActiveCurve(name, p.CpuTemp, p.CpuSpeed, p.GpuTemp, p.GpuSpeed);   // (#49)
            ChangeLog.Add(ChangeSource.FanCurve,
                string.Format(Lang.T("log_curve_preset"), name),
                $"{_device!.FanMode:X2}={fc.AdvancedModeValue:X2}");
        }
        catch (Exception ex)
        {
            // The curve comes on top of the recipe: the profile is set all the same, and the caller
            // that reports on it (a scene, the way back after a game) says the curve is missing.
            _curveError = ex.Message;
            ChangeLog.Add(ChangeSource.FanCurve, string.Format(Lang.T("log_curve_preset"), name), Lang.T("log_err") + ": " + ex.Message);
        }
    }

    // (#100) A preset is "active" when its points equal the curve recorded as live. The
    // fan-curve page records the points but not the name (its applies are "manual"), so a name
    // comparison would miss presets applied from the page; point equality covers both paths and
    // goes dark the moment the user drags any point away from the preset.
    private bool IsActivePreset(string name)
    {
        if (!_settings.CurveActive || _settings.FindPreset(name) is not { } p) return false;
        return p.CpuTemp.SequenceEqual(_settings.CurveCpuTemp) && p.CpuSpeed.SequenceEqual(_settings.CurveCpuSpeed)
            && p.GpuTemp.SequenceEqual(_settings.CurveGpuTemp) && p.GpuSpeed.SequenceEqual(_settings.CurveGpuSpeed);
    }

    // Tray quick-switch: apply a named preset (or null = back to the profile's stock fans).
    // Scenes (#21) reuse this with osd: false, under their own single toast.
    private void ApplyPresetFromTray(string? name, bool osd = true, Follow follow = Follow.All)
    {
        if (!Writable || _device?.FanCurve is not { } fc) { ShowState(); return; }
        using var _ec = EcBusy();
        try
        {
            if (name == null)
            {
                byte b = _current == ProfileId.Silent ? _device!.FanSilentValue : (byte)0x0D;
                if (!_simulate) Ec.SetFanMode(_device!, b);
                _fanRestoreDue = null;   // the stock fans set on purpose: a fan mode still owed from a boost that ended is out of date
                _settings.ClearActiveCurve();   // (#49) back to profile fans = nothing to restore
                ChangeLog.Add(ChangeSource.FanCurve, Lang.T("log_curve_off"), $"{_device!.FanMode:X2}={b:X2}");
                if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("fc_title"), Lang.T("fc_preset_auto"), _settings.ColorFor(_current));
                return;
            }
            var p = _settings.FindPreset(name);
            if (p == null || !p.IsValid(fc)) { _opError = "preset not found: " + name; return; }
            // A curve in Silent drops the Silent cap (same EC byte) -> leave Silent for Balanced first.
            if (_current == ProfileId.Silent)
            {
                SetProfile(ProfileId.Balanced, osd: false, ChangeSource.Tray, applyCurve: false, follow: follow);
                if (_opError != null) return;   // still in Silent: writing the curve now would drop its cap
            }
            if (!_simulate)
            {
                Ec.WriteFanCurve(_device!, p.CpuTemp, p.CpuSpeed, p.GpuTemp, p.GpuSpeed);
                Ec.SetFanMode(_device!, fc.AdvancedModeValue); _fanRestoreDue = null;   // a curve set on purpose: a fan mode still owed from a boost that ended is out of date
                Ec.VerifyBackupCurveLater(_device!);
            }
            _settings.RecordActiveCurve(p.Name, p.CpuTemp, p.CpuSpeed, p.GpuTemp, p.GpuSpeed);   // (#49)
            ChangeLog.Add(ChangeSource.FanCurve,
                string.Format(Lang.T("log_curve_preset"), p.Name),
                $"{_device!.FanMode:X2}={fc.AdvancedModeValue:X2}");
            if (_main is { IsDisposed: false } mf) mf.SyncFanCurvePreset(p.Name);   // (#100) keep the editor's view current
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("fc_title"), p.Name, _settings.ColorFor(_current));
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    // ---------------- keyboard backlight (#26) ----------------
    // Level 0-3 (off/low/mid/high); the register is read back on demand, so a change made with
    // the laptop's own Fn key stays in sync with what the brick / hotkey shows next.
    private int KbdLevel()
    {
        if (_kbdAddr == 0 || !Writable) return -1;
        if (_simulate) return _kbdSim;
        try { return Ec.GetKbdBacklight(_kbdAddr); } catch { return -1; }
    }

    private void SetKbdLight(int level, ChangeSource source, bool osd = true)
    {
        if (_kbdAddr == 0 || !Writable) { ShowState(); return; }
        level = Math.Clamp(level, 0, 3);
        try
        {
            if (_simulate) _kbdSim = level;
            else Ec.SetKbdBacklight(_kbdAddr, level);
            string name = Lang.T(level switch { 0 => "kbd_off", 1 => "kbd_low", 2 => "kbd_mid", _ => "kbd_high" });
            ChangeLog.Add(source, Lang.T("kbd_title") + ": " + name,
                _simulate ? "(simulate)" : $"{_kbdAddr:X2}={0x80 | level:X2}");
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("kbd_title"), name, Color.FromArgb(0x17, 0xC0, 0xEB));
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    /// <summary>Fn key side: 1 = left, 0 = right, -1 = no fn_win_swap register / not writable.</summary>
    private int FnLeftState()
    {
        if (_fnSwap is not { } fs || !Writable) return -1;
        if (_simulate) return _fnLeftSim ? 1 : 0;
        try { return Ec.GetFnLeft(fs) ? 1 : 0; } catch { return -1; }
    }

    private bool SetFnLeftState(bool left, ChangeSource source, bool osd = true)
    {
        if (_fnSwap is not { } fs || !Writable) { ShowState(); return false; }
        try
        {
            if (_simulate) _fnLeftSim = left;
            else if (!Ec.SetFnLeft(fs, left)) throw new InvalidOperationException(Lang.T("fnswap_no_effect"));
            string name = Lang.T(left ? "fnswap_left" : "fnswap_right");
            string read = "(simulate)";
            if (!_simulate) { try { read = $"{fs.Addr:X2}={Ec.ReadByte(fs.Addr):X2}"; } catch { read = Lang.T("log_read_fail"); } }
            ChangeLog.Add(source, Lang.T("fnswap_title") + ": " + name, read);
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("fnswap_title"), name, Color.FromArgb(0x17, 0xC0, 0xEB));
            if (_main is { IsDisposed: false }) _main.RefreshActive();
            return true;
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
            if (_main is { IsDisposed: false }) _main.RefreshActive();
            return false;
        }
    }

    /// <summary>Fn and Windows change places. Where the map knows the sides this is the other side; elsewhere
    /// the bit is flipped and no side is named.</summary>
    private bool SwapFnWin(ChangeSource source, bool osd = true)
    {
        int side = FnLeftState();
        if (side >= 0) return SetFnLeftState(side == 0, source, osd);
        if (_fnSwapOnly == 0 || !Writable) { ShowState(); return false; }
        try
        {
            if (!_simulate && !Ec.SwapFnWin(_fnSwapOnly)) throw new InvalidOperationException(Lang.T("fnswap_no_effect"));
            string read = "(simulate)";
            if (!_simulate) { try { read = $"{_fnSwapOnly:X2}={Ec.ReadByte(_fnSwapOnly):X2}"; } catch { read = Lang.T("log_read_fail"); } }
            string name = Lang.T("fnswap_swapped");
            ChangeLog.Add(source, Lang.T("fnswap_title") + ": " + name, read);
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("fnswap_title"), name, Color.FromArgb(0x17, 0xC0, 0xEB));
            return true;
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
            return false;
        }
    }

    // ---------------- OverDrive of the built-in screen ----------------
    // Offered when the controller says the laptop can do it AND the panel is on the list MSI's own
    // software goes by (PanelOverDrive). GhostDeck never touches it until the user does; from then
    // on it is set again after a start and after sleep, the way MSI Center does at every start.
    private bool? _odCapable;      // 0x2F bit 4, null = not read yet (a failed read is asked again)
    private bool _odSim = true;

    private bool OverDriveCapable()
    {
        if (!Known || Ec.OnBackupPath || !Writable) return false;
        if (_simulate) return true;
        if (_odCapable is { } c) return c;
        try { _odCapable = Ec.GetOverDriveSupported(); } catch { }
        return _odCapable == true;
    }

    /// <summary>1 = on, 0 = off, -1 = this laptop or its screen has no OverDrive switch, -2 = it has one,
    /// and the controller does not say now how it stands.</summary>
    private int OverDriveState()
    {
        if (!OverDriveCapable() || PanelOverDrive.GroupOf(PanelOverDrive.PanelId()) == 0) return -1;
        if (_simulate) return _odSim ? 1 : 0;
        try { using (Ec.Shared(Ec.SharedMs)) return Ec.GetOverDrive() switch { true => 1, false => 0, null => -2 }; } catch { return -2; }
    }

    private void SetOverDriveState(bool on, ChangeSource source)
    {
        _odDue = false;   // whatever still waits to be set again is older than this
        int group = PanelOverDrive.GroupOf(PanelOverDrive.PanelId());
        if (!OverDriveCapable() || group == 0) { ShowState(); return; }
        try
        {
            if (_simulate) _odSim = on;
            else if (!Ec.SetOverDrive(on, high: group == 2)) throw new InvalidOperationException(Lang.T("od_no_effect"));
            if (_settings.PanelOverDriveOn != on) { _settings.PanelOverDriveOn = on; _settings.Save(); }
            string read = "(simulate)";
            if (!_simulate) { try { read = $"2E={Ec.ReadByte(0x2E):X2}"; } catch { read = Lang.T("log_read_fail"); } }
            ChangeLog.Add(source, "OverDrive: " + Lang.T(on ? "st_on" : "st_off"), read);
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
        if (_main is { IsDisposed: false }) _main.RefreshActive();   // the switch shows what the controller holds, also after a failure
    }

    // The user's choice waits to be set again: true from a start or a wake until it was looked at
    // once. It keeps waiting while there is nothing to look at: the laptop is not recognised yet, or
    // its screen is off (lid closed, only an external monitor). AfterLateProbe and a change of the
    // connected displays then try again; a move of the switch by hand ends the wait.
    private bool _odDue;

    /// <summary>After a start and after sleep: the user's choice again, when the laptop came back with the other one.</summary>
    private void RestoreOverDrive()
    {
        _odDue = _settings.PanelOverDriveOn != null && !_simulate;
        TryOverDriveDue();
    }

    private void TryOverDriveDue()
    {
        if (!_odDue || _settings.PanelOverDriveOn is not { } want || !AutoWritable) return;
        try
        {
            if (!OverDriveCapable())
            {
                if (_odCapable == false) _odDue = false;   // the laptop answered: it has no OverDrive
                return;
            }
            if (PanelOverDrive.PanelId() is not { } panel) return;
            bool? now = null;
            if (PanelOverDrive.GroupOf(panel) != 0)
            {
                using (Ec.Fresh()) now = Ec.GetOverDrive();
                if (now == null) return;
            }
            _odDue = false;
            if (now is { } n && n != want) SetOverDriveState(want, ChangeSource.Restore);
        }
        catch { }   // best effort, like the curve: a refused read or write must not disturb the start
    }

    // ---------------- touchpad ----------------
    // Device-level switch (CM devnode), independent of EC writability - works on any laptop.
    private void ToggleTouchpad()
    {
        int st = Touchpad.State();
        if (st < 0) { ShowState(); return; }
        SetTouchpadState(st != 1, ChangeSource.Hotkey);
    }

    private void SetTouchpadState(bool on, ChangeSource source, bool osd = true)
    {
        try
        {
            Touchpad.Set(on);
            ChangeLog.Add(source, Lang.T("tp_title") + ": " + Lang.T(on ? "st_on" : "st_off"));
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("tp_title"),
                Lang.T(on ? "st_on" : "st_off"), on ? Color.FromArgb(0x17, 0xC0, 0xEB) : Color.Gray);
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    // ---------------- microphone ----------------
    // The mute flag of the default Windows recording device (Core Audio) - no EC, any laptop.
    private void ToggleMic()
    {
        int st = Microphone.State();
        if (st < 0) { ShowState(); return; }
        SetMicState(st != 1, ChangeSource.Hotkey);
    }

    private void SetMicState(bool on, ChangeSource source, bool osd = true)
    {
        try
        {
            Microphone.Set(on);
            ChangeLog.Add(source, Lang.T("mic_title") + ": " + Lang.T(on ? "st_on" : "st_off"));
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("mic_title"),
                Lang.T(on ? "st_on" : "st_off"), on ? Color.FromArgb(0x17, 0xC0, 0xEB) : Color.Gray);
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    /// <summary>
    /// Each of these microphones to its own state, no other one. Returns the ones that changed;
    /// <see cref="_opError"/> says when Windows refused one of them.
    /// </summary>
    private List<Microphone.Device> SwitchMics(IReadOnlyList<Microphone.Device> wanted, ChangeSource source)
    {
        var results = Microphone.SetEach(wanted);
        var changed = results.Where(r => r.Result == Microphone.Outcome.Changed).Select(r => r.Device).ToList();
        if (results.Any(r => r.Result == Microphone.Outcome.Refused)) _opError = "Windows refused the microphone mute change";
        if (changed.Count > 0)
        {
            ChangeLog.Add(source, Lang.T("mic_title") + ": " + Lang.T(changed[0].On ? "st_on" : "st_off"));
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        return changed;
    }

    // ---------------- Windows-key lock ----------------
    // Software feature (LL keyboard hook), independent of EC writability - works on any laptop.
    private void ToggleWinLock() => SetWinLockState(!_winLock.Enabled, ChangeSource.Hotkey);

    private void SetWinLockState(bool on, ChangeSource source, bool osd = true)
    {
        if (on == _winLock.Enabled) return;
        _winLock.Set(on);
        ChangeLog.Add(source, Lang.T("winlock_title") + ": " + Lang.T(on ? "st_on" : "st_off"));
        if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("winlock_title"),
            Lang.T(on ? "st_on" : "st_off"), on ? Color.FromArgb(0x17, 0xC0, 0xEB) : Color.Gray);
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    // Hotkey: cycle like the Fn key does (off -> low -> mid -> high -> off).
    private void CycleKbdLight()
    {
        int cur = KbdLevel();
        if (cur < 0) { ShowState(); return; }
        SetKbdLight((cur + 1) % 4, ChangeSource.Hotkey);
    }

    // ---------------- scenes (#21) ----------------
    // One click applies every field the scene defines, in a deliberate order: profile first
    // (its recipe rewrites the fan byte), then the curve, then everything independent of the
    // EC fan state. Sub-steps run with osd: false - the scene shows ONE toast at the end.
    // skipped = settings the caller took out of the scene, each with the reason: named with the steps that failed.
    // game = what goes back after the game: the scene switches only the displays and microphones known
    // there, and leaves there the ones it did switch.
    // note = a game's scene that comes on whole, because the way back is off: what it really switched is
    // noted there all the same, for a way back that is switched on while the game runs.
    private void ApplyScene(SceneDef s, ChangeSource source, IReadOnlyList<string>? skipped = null, GameReturn? game = null, GameReturn? note = null)
    {
        if (!Writable) { ShowState(); return; }
        var took = game ?? note;   // where the displays, the microphones and the camera this scene really switched are kept
        Stats.CountUse(_settings, "scenes");
        using var _ec = EcBusy();
        // Every step runs on its own: one that fails (a refused write, a display that will not
        // switch) is recorded by name and the next steps still run, so the scene applies what it
        // can. The toast, the log and the CLI then say which steps failed instead of "applied".
        var failed = new List<string>(skipped ?? Array.Empty<string>());
        void Step(string name, Action a)
        {
            _opError = null;
            try { a(); }
            catch (Exception ex) { _opError = ex.Message; }
            if (_opError != null) failed.Add(name + ": " + _opError);
        }
        var follow = game?.Follows ?? Follow.All;
        if (s.Profile is { } pn && Enum.TryParse<ProfileId>(pn, out var pid))
        {
            Step("profile", () => SetProfile(pid, osd: false, source, applyCurve: s.CurvePreset == null, follow: follow));
            if (_curveError is { } noCurve) failed.Add("fan curve of the profile: " + noCurve);
        }
        if (s.CurvePreset is { } cp)
            Step("fan curve", () => ApplyPresetFromTray(cp.Length == 0 ? null : cp, osd: false, follow: follow));
        if (s.FanBoost is { } fb)
            Step("fan boost", () =>
            {
                // the fan key may have changed it since the poll last looked; a controller that
                // does not answer is a failed step, not "already as asked"
                if (!RefreshBoostState(out string? why)) { _opError = why ?? Lang.T("log_read_fail"); return; }
                if (fb != _coolerBoost) SetCoolerBoostState(fb, osd: false, needMode: game != null);
            });
        if (s.Turbo is { } tb) Step("turbo", () => SetTurboFromScene(tb, source));
        // Schedule/battery-rule/game scenes must not defeat an active travel mode: the limit is
        // skipped and the pending revert survives. A scene run by hand is an explicit choice.
        if (s.ChargeLimit is { } cl &&
            !(source is ChangeSource.Schedule or ChangeSource.Battery or ChangeSource.Game && _settings.TravelUntil != DateTime.MinValue))
            Step("charge limit", () =>
            {
                if (_settings.ChargeLimit != cl)
                {
                    CancelTravelOnManualLimit();
                    _settings.ChargeLimit = cl; _settings.Save();
                }
                TryApplyChargeLimit();
            });
        if (s.RefreshHz is { } hz && hz > 0)
            Step("refresh rate", () =>
            {
                int before = Display.Current();
                if (before == hz) return;
                if (Display.SetRefresh(hz, s.RefreshTarget)) ChangeLog.Add(ChangeSource.Display, $"{before} Hz → {hz} Hz");
                else _opError = "the display refused " + hz + " Hz";
            });
        if (s.BrightnessPct is { } bp && Brightness.Supported)
            Step("brightness", () => { Brightness.Set(bp); ChangeLog.Add(source, Lang.T("bri_title") + ": " + bp + " %"); });
        if (s.Hdr is { } hd)
            Step("HDR", () =>
            {
                // Every display on its own: one that is as asked already is not touched. A game's scene
                // goes by the displays read before the game, where they were read: Windows is not
                // asked a second time, so a second answer cannot differ from the first.
                if ((took?.HdrKnown ?? Hdr.States()) is not { } screens) { _opError = "Windows did not say which displays there are"; return; }
                var done = Hdr.SetEach(screens.Where(d => d.On != hd).Select(d => d with { On = hd }).ToList(), out bool all);
                if (took != null) took.Hdr = done.Select(d => d with { On = !hd }).ToList();
                // not read before the game, and read here: what the scene switched has a way back all the same
                if (note != null && done.Count > 0) note.Back.Hdr = hd;
                if (!all) _opError = "the display refused the HDR change";
                if (done.Count > 0) ChangeLog.Add(source, "HDR: " + Lang.T(hd ? "st_on" : "st_off"));
            });
        if (s.Overlay is { } ov && ov != OverlayVisible) Step("overlay", () => SetOverlay(ov, osd: false));
        if (s.Crosshair is { } ch)
            Step("crosshair", () =>
            {
                // a named preset is loaded first; a missing one leaves the current look
                if (ch && s.CrosshairPreset is { Length: > 0 } chp) LoadCrosshairPreset(chp);
                if (ch != CrosshairVisible) SetCrosshair(ch, osd: false);
                else if (ch) ApplyCrosshairSettings();
            });
        // True Color runs on a worker and reports to the history on its own; an automatic
        // scene never shows a card for it, and nothing below waits for it
        if (s.TrueColor is { } tcp) Step("True Color", () => ApplyTrueColor(tcp, source, manual: false));
        if (s.KbdLight is { } kl) Step("keyboard light", () => SetKbdLight(kl, source, osd: false));
        if (s.Webcam is { } wc && _webcamSupported)
            Step("webcam", () =>
            {
                // the camera key may have changed it since the poll last looked; a controller that
                // does not answer is a failed step, not "already as asked"
                if (!RefreshWebcamState(out string? why))
                {
                    _opError = why ?? Lang.T("log_read_fail");
                    if (took != null) took.Back.Webcam = null;   // nothing was switched, so nothing goes back after the game
                    return;
                }
                if (wc == _webcamOn) return;
                SetWebcamState(wc, source, osd: false);
                // Refused (the hard block) or failed: where the controller says the camera is as it
                // was, nothing goes back after the game. Switched by hand during it, it stays so.
                if (took != null && _webcamOn != wc && RefreshWebcamState(out _) && _webcamOn != wc) took.Back.Webcam = null;
            });
        if (s.Mic is { } mc)
            Step("microphone", () =>
            {
                // a game's scene goes by the microphones read before the game, where they were read (see HDR)
                if ((took?.MicKnown ?? Microphone.States()) is { } mics)
                {
                    var done = SwitchMics(Microphone.Targets(mics, mc).Select(d => d with { On = mc }).ToList(), source);
                    if (took != null) took.Mic = done.Select(d => d with { On = !mc }).ToList();
                    // not read before the game, and read here: what the scene switched has a way back all the same
                    if (note != null && done.Count > 0) note.Back.Mic = mc;
                }
                else if (took != null && mc)
                {
                    // A game's scene does not switch on microphones it cannot name: nothing would
                    // know which ones to switch off again after the game.
                    _opError = "the state of the microphone could not be read, so it is left as it is";
                }
                else
                {
                    // one of them does not say how it is: "off" is asked of every one that can be reached
                    int state = Microphone.State();
                    if (state < 0) _opError = "the state of the microphone could not be read";
                    else if (!mc || state == 0)
                    {
                        SetMicState(mc, source, osd: false);
                        // A game's scene that muted all microphones at once: there is no way back
                        // for it, and the end of the game says so. Also when the one that could be
                        // read was muted already: the mute went to every device, and another one
                        // (the one for calls) may have been on.
                        if (took != null && !mc && _opError == null) took.MicMutedForAll = true;
                    }
                }
            });
        if (s.WinLock is { } wl) Step("Windows key lock", () => SetWinLockState(wl, source, osd: false));
        if (s.Touchpad is { } tp && Touchpad.State() is >= 0 and var tst && (tst == 1) != tp)
            Step("touchpad", () => SetTouchpadState(tp, source, osd: false));

        string partly = failed.Count == 0 ? "" : string.Join("; ", failed);
        _opError = failed.Count == 0 ? null : "scene applied partly, failed: " + partly;
        ChangeLog.Add(ChangeSource.Scene, string.Format(Lang.T("log_scene"), s.Name), failed.Count == 0 ? s.Summary() : s.Summary() + "  ·  " + partly);
        // no glyph in the OSD title: the OSD's text renderer has no emoji fallback (tofu)
        if (failed.Count == 0) _osd.ShowProfile(OsdPrefix + s.Name, Lang.T("scene_applied"), s.ColorValue ?? _settings.ColorFor(_current));
        else _osd.ShowProfile(OsdPrefix + s.Name, string.Format(Lang.T("scene_partly"), failed.Count), Theme.Amber);
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    // A scene's turbo field goes through the same snapshot-keeping calls as the Windows power card
    // and --turbo. "On" counts as done only when both sources already boost: TurboOn would otherwise
    // rewrite a working non-default mode with the snapshot or GhostDeck's fallback.
    private void SetTurboFromScene(bool on, ChangeSource source)
    {
        // An unreadable plan or setting is a failed step, not a silent success: the scene cannot
        // know whether the state is the one it asked for. Only a confirmed target state is a no-op.
        if (!PowerPlan.TryGetActiveScheme(out var scheme))
        { _opError = "CPU turbo boost: the active Windows power plan could not be read"; ChangeLog.Add(source, _opError); return; }
        if (!PowerPlan.TryReadBoost(scheme, out uint ac, out uint dc))
        { _opError = "CPU turbo boost: the current setting could not be read"; ChangeLog.Add(source, _opError); return; }
        if (on ? ac != 0 && dc != 0 : ac == 0 && dc == 0) return;
        string err = on ? PowerPlan.TurboOn(_settings) : PowerPlan.TurboOff(_settings);
        if (err.Length > 0) _opError = "CPU turbo boost: " + err;
        ChangeLog.Add(source, "CPU turbo boost: " + (err.Length == 0 ? (on ? "on" : "off") : err));
    }

    // ---------------- webcam (#27) ----------------
    // Soft switch = the same EC bit the Fn camera key flips (device drops off the USB bus).
    // The hard block is a separate Settings-only option; while it is on, this switch (and Fn)
    // cannot re-enable the camera, so turning ON warns instead of silently failing.
    private void ToggleWebcam()
    {
        // toggle from what the controller holds now, not from the poll's last look; when it cannot
        // be read there is no direction to toggle to
        if (!RefreshWebcamState(out string? why)) { ShowReadFailed(why); return; }
        SetWebcamState(!_webcamOn, ChangeSource.Hotkey);
    }

    // The camera switch as the controller holds it NOW. The poll follows it with a delay (a few
    // seconds, more with nothing on screen), so whatever decides on it asks the hardware first.
    // False = the controller did not answer: the caller must not decide on the remembered state.
    private bool RefreshWebcamState(out string? why)
    {
        why = null;
        if (_simulate || !_webcamSupported || !Writable || Ec.OnBackupPath) return true;   // nothing to ask
        try
        {
            bool wc;
            using (Ec.Fresh()) wc = Ec.GetWebcam();
            if (wc != _webcamOn) { _webcamOn = wc; if (_main is { IsDisposed: false }) _main.RefreshActive(); }
            return true;
        }
        catch (Exception ex) { why = ex.Message; return false; }
    }

    private void SetWebcamState(bool on, ChangeSource source, bool osd = true)
    {
        if (!_webcamSupported || !Writable) { ShowState(); return; }
        try
        {
            if (!_simulate)
            {
                if (on && Ec.GetWebcamBlock())
                {
                    _opError = Lang.T("webcam_blocked_warn");
                    _osd.ShowProfile(OsdPrefix + Lang.T("webcam_title"), Lang.T("webcam_blocked_warn"), Theme.Amber);
                    return;
                }
                Ec.SetWebcam(on);
            }
            _webcamOn = on;
            string read = "(simulate)";
            if (!_simulate) { try { read = $"2E={Ec.ReadByte(0x2E):X2}"; } catch { read = Lang.T("log_read_fail"); } }
            ChangeLog.Add(source, Lang.T("webcam_title") + ": " + Lang.T(on ? "st_on" : "st_off"), read);
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("webcam_title"),
                Lang.T(on ? "st_on" : "st_off"), on ? Color.FromArgb(0x17, 0xC0, 0xEB) : Color.Gray);
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    // Advanced privacy option (Settings → System): locks the camera off below the Fn key.
    private void SetWebcamBlockState(bool blocked)
    {
        if (!_webcamSupported || !Writable) { ShowState(); return; }
        try
        {
            if (!_simulate)
            {
                Ec.SetWebcamBlock(blocked);
                if (blocked) { Ec.SetWebcam(false); _webcamOn = false; }   // block implies off
            }
            else if (blocked) _webcamOn = false;
            string read = "(simulate)";
            if (!_simulate) { try { read = $"2F={Ec.ReadByte(0x2F):X2}"; } catch { read = Lang.T("log_read_fail"); } }
            ChangeLog.Add(ChangeSource.Panel, Lang.T("webcam_block") + ": " + Lang.T(blocked ? "st_on" : "st_off"), read);
            _osd.ShowProfile(OsdPrefix + Lang.T("webcam_title"),
                Lang.T(blocked ? "webcam_blocked" : "webcam_unblocked"), blocked ? Theme.Amber : Color.FromArgb(0x17, 0xC0, 0xEB));
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
        }
    }

    // ---------------- cooler boost (max fans) ----------------
    private void ToggleCoolerBoost()
    {
        // toggle from what the controller holds now, not from the poll's last look; when it cannot
        // be read there is no direction to toggle to
        if (!RefreshBoostState(out string? why)) { ShowReadFailed(why); return; }
        SetCoolerBoostState(!_coolerBoost);
    }

    // Fan Boost as the controller holds it NOW. The poll follows it with a delay (a few seconds,
    // more with nothing on screen), so whatever decides or writes on it asks the hardware first.
    // A change found here is taken up the way the poll takes it up (timer, menu).
    // False = the controller did not answer: the caller must not decide on the remembered state.
    private bool RefreshBoostState(out string? why)
    {
        why = null;
        if (_simulate || !Writable || Ec.OnBackupPath) return true;   // nothing to ask: the remembered state is all there is
        try
        {
            bool cb;
            using (Ec.Fresh()) cb = Ec.GetCoolerBoost(_device!);
            TakeUpBoost(cb);
            return true;
        }
        catch (Exception ex) { why = ex.Message; return false; }
    }

    // Fan Boost found in another state than remembered (the fan key, the vendor's app, the
    // firmware): the auto-off timer follows it (#172), and a boost that ended elsewhere takes the
    // remembered fan mode with it - that mode belonged to the boost that is over.
    private void TakeUpBoost(bool cb)
    {
        if (cb == _coolerBoost) return;
        _coolerBoost = cb;
        _fanBeforeBoost = null;       // off: it belonged to the boost that is over; on: started elsewhere, what was set before it is not known
        if (cb)
        {
            _fanRestoreDue = null;    // a new boost: a fan mode still owed from the last one is not this one's
            if (_device != null) _fanBoostMark = Ec.WritesTo(_device.FanMode);
        }
        ArmBoostTimer(cb);
        UpdateCoolerBoostMenu();
    }

    /// <summary>
    /// The fan mode that counts: the one the controller holds, and while Fan Boost runs the one it
    /// gives way to. A profile or a curve set during the boost is newer than what was remembered
    /// before it. Throws when the controller does not answer.
    /// </summary>
    private byte FanModeInForce()
    {
        if (_coolerBoost && Ec.WritesTo(_device!.FanMode) != _fanBoostMark) return Ec.LastWriteTo(_device.FanMode);
        if (_coolerBoost && _fanBeforeBoost is { } before) return before;
        using (Ec.Fresh()) return Ec.ReadByte(_device!.FanMode);
    }

    private void ShowReadFailed(string? why)
    {
        _opError = why ?? Lang.T("log_read_fail");
        _osd.ShowProfile(OsdPrefix + Lang.T("err"), _opError, Color.Firebrick);
    }

    // (#51) Optional auto-off timer: Fan Boost is the one control users forget to switch back,
    // so it can hand itself back to the profile after N minutes. Started whenever boost goes ON
    // (tray, hotkey, Scenarios brick, CLI) and cancelled on any OFF - including a panic reset.
    private System.Windows.Forms.Timer? _boostTimer;

    // (roadmap #37) "off once cooled": when Fan Boost went on, and how many readings in a row
    // have been below the target since.
    private long _boostOnAt;
    private int _boostCoolReads;
    private const int BoostCoolMinMs = 30_000;   // a boost always runs at least this long
    private const int BoostCoolReadsNeeded = 3;  // three polls in a row, about 10 s

    // keepRetries: the timer is being taken down because its tries ran out while Fan Boost is still
    // on. The count stays, so the "off once cooled" path does not start its own tries from zero on
    // the same boost; it is cleared when Fan Boost really changes state.
    private void ArmBoostTimer(bool on, int? overrideSeconds = null, bool keepRetries = false)
    {
        _boostOnAt = on ? Environment.TickCount64 : 0;
        _boostCoolReads = 0;
        if (!keepRetries) _boostRetries = 0;
        _boostTimer?.Stop();
        _boostTimer?.Dispose();
        _boostTimer = null;
        int cfg = overrideSeconds ?? _settings.FanBoostSeconds;   // per-call value: CLI --fanboost on <s>
        if (!on || cfg <= 0) return;
        int seconds = Math.Clamp(cfg, 10, 7200);
        _boostTimer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
        _boostTimer.Tick += (_, _) =>
        {
            // Turning the fans down in the middle of a composed EC operation would change what that
            // operation is measuring or writing. Wait for it instead of dropping the auto-off.
            if (_ecBusy > 0) return;
            // off and nothing owed: this timer has no work left (a fan mode still to be put back keeps it going)
            if (!_coolerBoost && _fanRestoreDue == null) { ArmBoostTimer(false); return; }
            // Done (switched off, or found already off, the fan mode back): the call disarmed this timer itself.
            if (SetCoolerBoostState(false, auto: true)) return;
            // The controller could not be read or written. The auto-off is not dropped: it tries
            // again every 10 s, for a minute, and then gives up with a line in the history.
            if (++_boostRetries > BoostRetriesMax)
            {
                ArmBoostTimer(false, keepRetries: true);
                _fanRestoreDue = null;
                ChangeLog.Add(ChangeSource.CoolerBoost, Lang.T("cooler_boost") + ": " + Lang.T("log_read_fail"), _opError ?? "");
            }
            else if (_boostTimer is { } t) t.Interval = 10_000;
        };
        _boostTimer.Start();
    }

    private int _boostRetries;
    private bool _boostSwitched;   // set by SetCoolerBoostState when it wrote the bit; cleared by the caller that wants to know
    private const int BoostRetriesMax = 6;
    // Fan Boost was switched off but the fan mode could not be written back: the mode still owed.
    // The automatic paths try it again (the fans may stay at full speed until the mode is written).
    // It is owed only until something else sets the fan mode: a profile, a curve switched on in
    // the editor, the stock fans. _fanRestoreMark is how many writes to the fan mode register had
    // gone through when the mode became owed; a higher count means a newer decision, and the old
    // mode must not be written over it. Every path that writes the register is covered this way,
    // also one that failed half way through after the fan mode was already set.
    private byte? _fanRestoreDue;
    private int _fanRestoreMark;

    private void DropStaleFanRestore()
    {
        if (_fanRestoreDue != null && _device != null && Ec.WritesTo(_device.FanMode) != _fanRestoreMark) _fanRestoreDue = null;
    }

    // (roadmap #37) Fan Boost hands the fans back once the hotter of CPU and GPU has stayed below
    // the chosen temperature. Called with every hardware reading while the option is on; the
    // timer above keeps running beside it and stays the upper limit.
    private void OnBoostCoolSample(HwSnapshot hw)
    {
        // a fan mode still owed from a boost that is over: tried again with every reading, up to the same number of tries
        DropStaleFanRestore();
        if (!_coolerBoost && _fanRestoreDue != null && Writable && _ecBusy == 0)
        {
            if (_boostRetries > BoostRetriesMax)
            {
                // given up: the history says so once, with the last reason, so fans left at full speed are not a mystery
                _fanRestoreDue = null;
                ChangeLog.Add(ChangeSource.CoolerBoost, Lang.T("cooler_boost") + ": " + Lang.T("log_read_fail"), _opError ?? "");
                return;
            }
            if (!SetCoolerBoostState(false, auto: true, osd: false)) _boostRetries++;
            return;
        }
        int target = _settings.FanBoostUntilTemp;
        if (target <= 0 || !_coolerBoost || !Writable || _ecBusy > 0) { _boostCoolReads = 0; return; }
        if (_boostRetries > BoostRetriesMax) return;   // the switch-off failed repeatedly: left to the user until Fan Boost changes state
        int worst = Math.Max(hw.CpuTemp, hw.GpuTemp);
        if (worst <= 0) return;                                   // no reading this time
        if (worst >= target) { _boostCoolReads = 0; return; }
        if (Environment.TickCount64 - _boostOnAt < BoostCoolMinMs) return;
        if (++_boostCoolReads < BoostCoolReadsNeeded) return;
        // The reading that ends the boost is asked from the hardware now: the one that came with
        // the poll may be a few seconds old, and the laptop may have warmed up again since. One
        // read of two bytes, only at the moment the condition is met. Not read, or not switched
        // off: the next reading tries again (the count stays one short of the goal).
        _boostCoolReads = BoostCoolReadsNeeded - 1;
        try
        {
            using (Ec.Fresh())
            {
                var t = Ec.ReadMany(new[] { _device!.CpuTemp, _device!.GpuTemp });
                worst = Math.Max(t[0], t[1]);
            }
        }
        catch { return; }
        if (worst <= 0) return;
        if (worst >= target) { _boostCoolReads = 0; return; }
        if (!SetCoolerBoostState(false, auto: true, autoText: string.Format(Lang.T("fb_cooled"), worst))) _boostRetries++;
    }

    // auto = the boost timer fired (#51) or the laptop cooled down (#37); it only changes the
    // on-screen wording (autoText replaces the timer's line).
    // osd = false lets a scene (#21) flip boost silently under its own single toast.
    // True = Fan Boost is in the asked state now (switched, or found there already). False = it
    // is not known to be: unsupported here, or the controller could not be read or written
    // (_opError says why). The automatic callers use it to try again.
    // needMode: on only when the fan mode it takes the place of could be read (a game's scene, which has to give it back).
    private bool SetCoolerBoostState(bool next, bool auto = false, bool osd = true, string? autoText = null, bool needMode = false)
    {
        autoText ??= Lang.T("fb_auto_off");
        DropStaleFanRestore();
        if (!Writable) { ShowState(); UpdateCoolerBoostMenu(); return false; }
        if (next && !auto) Stats.CountUse(_settings, "fanBoost");
        if (Ec.OnBackupPath)   // the Fan Boost register has no slot there
        {
            _opError = Lang.T("backup_na");
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("cooler_boost"), Lang.T("backup_na"), Color.Gray);
            UpdateCoolerBoostMenu();
            return false;
        }
        // Decide on the state the controller holds now. An automatic OFF that finds Fan Boost
        // already switched off elsewhere must not write the fan mode back: the mode may have
        // been set since (a curve switched on), and re-asserting the old one would undo it.
        // When the controller does not answer nothing is written: the remembered state may be the
        // old one, and the fan mode kept from before the boost with it.
        if (!RefreshBoostState(out string? why))
        {
            _opError = why ?? Lang.T("log_read_fail");
            if (osd && !auto) _osd.ShowProfile(OsdPrefix + Lang.T("err"), _opError, Color.Firebrick);
            return false;
        }
        if (next == _coolerBoost)
        {
            // Already off, but the fan mode of the boost that ended could not be written back then: try it now.
            if (!next && _fanRestoreDue is { } due && !_simulate)
            {
                using var _owed = EcBusy();
                // The look at "has anything set the fan mode since" and the write are one step in Ec:
                // a profile or a curve applied from another thread cannot land between them.
                bool written;
                try { written = Ec.SetFanModeIfUnchanged(_device!, due, _fanRestoreMark); }
                catch (Exception ex) { _opError = "Fan Boost is off, but the fan mode could not be put back: " + ex.Message; return false; }
                _fanRestoreDue = null;   // written, or out of date: either way nothing is owed any more
                if (written) ChangeLog.Add(ChangeSource.CoolerBoost, Lang.T("cooler_boost") + ": " + Lang.T("st_off"), $"{_device!.FanMode:X2}={due:X2}");
            }
            UpdateCoolerBoostMenu();
            return true;
        }
        using var _ec = EcBusy();
        try
        {
            string read = "(simulate)";
            string? modeNotBack = null;
            bool wrote = true;   // did this call change the bit: the setter says so (it reads and writes in one step)
            if (!_simulate)
            {
                if (next)
                {
                    // Remember the active fan mode (Silent 0x1D / auto 0x0D / curve 0x8D) so we can
                    // restore it precisely when boost is turned off.
                    _fanBoostMark = Ec.WritesTo(_device!.FanMode);
                    try { _fanBeforeBoost = Ec.ReadByte(_device!.FanMode); } catch when (!needMode) { _fanBeforeBoost = null; }
                    _fanRestoreDue = null;
                    wrote = Ec.SetCoolerBoost(_device!, true);
                }
                else
                {
                    // The bit is read and cleared in one step. When that step finds Fan Boost off
                    // already, it ended somewhere else between the look above and now, and the fan
                    // mode is whatever was set since: it is left alone.
                    bool cleared = Ec.SetCoolerBoost(_device!, false);
                    wrote = cleared;
                    if (cleared)
                    {
                        // Clearing the boost bit alone does not always spin the fans back down on this EC —
                        // the firmware keeps them at max until the fan mode is re-asserted. Re-write the fan
                        // byte that was active before boost to hand control back to the profile / curve.
                        // A profile or a curve set while the boost ran took that byte's place: Silent
                        // picked during the boost has to be Silent after it, not the mode from before.
                        byte fallback = 0x0D;   // auto fan, if the recipe somehow lacks the fan byte
                        foreach (var (a, v) in _device!.Recipes[_current]) if (a == _device!.FanMode) { fallback = v; break; }
                        byte restore = Ec.WritesTo(_device!.FanMode) != _fanBoostMark ? Ec.LastWriteTo(_device!.FanMode) : _fanBeforeBoost ?? fallback;
                        // noted before the attempt: a setting made by something else while this write was failing counts as "since"
                        int mark = Ec.WritesTo(_device!.FanMode);
                        try { Ec.SetFanMode(_device!, restore); _fanRestoreDue = null; }
                        catch (Exception ex)
                        {
                            // half done: the mode is owed, and the call does not report success
                            _fanRestoreDue = restore;
                            _fanRestoreMark = mark;
                            modeNotBack = "Fan Boost is off, but the fan mode could not be put back: " + ex.Message;
                        }
                    }
                    else _fanRestoreDue = null;
                    _fanBeforeBoost = null;
                }
                try { read = $"{_device!.CoolerBoost:X2}={Ec.ReadByte(_device!.CoolerBoost):X2} {_device!.FanMode:X2}={Ec.ReadByte(_device!.FanMode):X2}"; }
                catch { read = Lang.T("log_read_fail"); }
            }
            _coolerBoost = next;
            // the command line's answer tells "switched" from "already so": only a bit this call changed counts,
            // not one that something else brought to the asked state between the look above and the write
            _boostSwitched = wrote;
            if (modeNotBack != null)
            {
                // Fan Boost itself is off (that much is true and shown); the automatic paths keep
                // their timer and try the fan mode again, a manual switch-off says what is missing.
                _opError = modeNotBack;
                ChangeLog.Add(ChangeSource.CoolerBoost, Lang.T("cooler_boost") + ": " + Lang.T("st_off") + "  ·  " + Lang.T("log_read_fail"), read);
                if (!auto) { ArmBoostTimer(false); if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("err"), modeNotBack, Color.Firebrick); }
                UpdateCoolerBoostMenu();
                return false;
            }
            ArmBoostTimer(next);   // (#51) start the auto-off countdown, or cancel it on OFF
            ChangeLog.Add(ChangeSource.CoolerBoost,
                Lang.T("cooler_boost") + ": " + (next ? Lang.T("st_on") : Lang.T("st_off"))
                    + (auto ? "  ·  " + autoText : ""),
                read);
            if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("cooler_boost"),
                auto ? autoText : Lang.T(next ? "cooler_boost_on" : "cooler_boost_off"),
                next ? Color.FromArgb(0x17, 0xC0, 0xEB) : Color.Gray);
            UpdateCoolerBoostMenu();
            return true;
        }
        catch (Exception ex)
        {
            _opError = ex.Message;
            // an automatic OFF tries again on its own; one message, not one every 10 s
            if (!auto || _boostRetries == 0) _osd.ShowProfile(OsdPrefix + Lang.T("err"), ex.Message, Color.Firebrick);
            return false;
        }
    }

    private void UpdateCoolerBoostMenu()
    {
        if (_coolerItem is { } it && !it.IsDisposed) SetDot(it, _coolerBoost);
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    // ---------------- gaming overlay ----------------
    private bool OverlayVisible => _overlay is { IsDisposed: false, Visible: true };

    private void ToggleOverlay() => SetOverlay(!OverlayVisible, osd: true);

    private void SetOverlay(bool on, bool osd)
    {
        if (on)
        {
            if (_overlay is not { IsDisposed: false })
            {
                _overlay = new OverlayForm(_settings, BuildOverlaySample);
                _overlay.Moved += () =>
                {
                    if (_main is { IsDisposed: false }) _main.RefreshActive();
                };
                _overlay.FormClosed += (_, _) => _overlay = null;
            }
            _overlay.ApplySettings();
            if (!_overlay.Visible) _overlay.Show();
        }
        else _overlay?.Hide();

        if (_settings.OverlayEnabled != on) { _settings.OverlayEnabled = on; _settings.Save(); }
        UpdateOverlayMenu();
        UpdateFpsActive();
        if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("overlay_title"),
            Lang.T(on ? "st_on" : "st_off"), Color.FromArgb(0x17, 0xC0, 0xEB));
    }

    // Re-read overlay options after the user edits them in Settings.
    private void ApplyOverlaySettings() { _overlay?.ApplySettings(); UpdateOverlayMenu(); UpdateFpsActive(); }

    // ---------------- crosshair (roadmap #118) ----------------
    private bool CrosshairVisible => _crosshair is { IsDisposed: false, Visible: true };

    private void ToggleCrosshair()
    {
        // the game's own crosshair: the shortcut hides and shows it for this game only, the
        // user's switch for the rest of the time stays as it is
        SwitchCrosshair(!CrosshairVisible, osd: true);
    }

    /// <summary>
    /// The switch in the app (tiles, Settings, the tray menu) and the command line. While a game shows
    /// a crosshair of its own it does what the shortcut does: hides or shows that one, for this game only.
    /// </summary>
    private void SwitchCrosshair(bool on, bool osd)
    {
        if (_gameCrosshair == null) { SetCrosshair(on, osd); return; }
        _gameCrosshairHidden = !on;
        SyncGameCrosshair();
        if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("ch_title"), Lang.T(on ? "st_on" : "st_off"), _gameCrosshair.ColorValue);
    }

    private void SetCrosshair(bool on, bool osd)
    {
        if (_gameCrosshair != null) _gameCrosshairHidden = !on;   // "off" means off also for the game's crosshair
        if (_settings.CrosshairEnabled != on) { _settings.CrosshairEnabled = on; _settings.Save(); }
        ShowCrosshairWindow(on);
        UpdateCrosshairMenu();
        if (_main is { IsDisposed: false }) _main.RefreshActive();
        if (osd) _osd.ShowProfile(OsdPrefix + Lang.T("ch_title"),
            Lang.T(on ? "st_on" : "st_off"), (_gameCrosshair ?? _settings.Crosshair).ColorValue);
    }

    // The window alone: shown or hidden, with the game's crosshair while a game shows its own.
    private void ShowCrosshairWindow(bool on)
    {
        if (on)
        {
            if (_crosshair is not { IsDisposed: false })
            {
                _crosshair = new CrosshairForm(_settings, _ui ?? SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());
                _crosshair.FormClosed += (_, _) => _crosshair = null;
            }
            _crosshair.GameStyle = _gameCrosshair;
            if (!_crosshair.Visible) _crosshair.Show();   // Show runs ApplySettings through OnVisibleChanged
            else _crosshair.ApplySettings();
        }
        else _crosshair?.Hide();
    }

    // Re-read the crosshair style after an edit in Settings, a preset or a code.
    private void ApplyCrosshairSettings() { FollowLookDuringGame(); _crosshair?.ApplySettings(); UpdateCrosshairMenu(); }

    private void UpdateCrosshairMenu()
    {
        if (_crosshairItem is { } it && !it.IsDisposed) SetDot(it, CrosshairVisible);
        foreach (var (name, pi) in _crosshairPresetItems)
            if (!pi.IsDisposed) SetDot(pi, string.Equals(_settings.CrosshairActivePreset, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Copies a saved preset into the live look. False = no preset of that name.</summary>
    private bool LoadCrosshairPreset(string name)
    {
        if (_settings.FindCrosshairPreset(name) is not { } p) return false;
        _settings.Crosshair.CopyFrom(p);
        _settings.CrosshairActivePreset = p.Name;
        _settings.Save();
        ApplyCrosshairSettings();
        return true;
    }

    /// <summary>Applies a shared crosshair code to the live look. False = not a valid code.</summary>
    private bool ApplyCrosshairCode(string code)
    {
        if (CrosshairStyle.Decode(code) is not { } st) return false;
        _settings.Crosshair.CopyFrom(st);
        _settings.CrosshairActivePreset = null;
        _settings.Save();
        ApplyCrosshairSettings();
        return true;
    }

    // ---------------- MSI True Color (roadmap #119, discussions #150 and #204) ----------------
    // Every entry (Settings card, tray, scene, CLI, link) ends in TrueColor.Set on a worker; the
    // bookkeeping (settings, history, menu dots, the Settings card) comes back to the UI thread.
    // A manual request gets a card on failure; an automatic one (a scene) only a history line.

    private Task _trueColorWork = Task.CompletedTask;   // the last request: the next one runs after it, and leaving the app can wait for it
    private int? _trueColorAsked;                       // the profile asked for last, while its request is on its way
    private int _trueColorRequests;

    /// <summary>The profile True Color holds, or the one it is about to hold: a request takes a moment. Null = unknown.</summary>
    private int? TrueColorNow() => _trueColorAsked ?? TrueColor.Recorded();

    /// <summary>
    /// A profile request from the UI thread; returns at once. Requests run one after another in the
    /// order they were made: the way back after a short game must not overtake that game's own scene.
    /// <paramref name="done"/> hears on the UI thread whether True Color took the profile.
    /// </summary>
    private void ApplyTrueColor(int id, ChangeSource source, bool manual, Action<bool>? done = null)
    {
        string name = TrueColor.Name(id) ?? id.ToString();
        if (!_settings.TrueColorEnabled)
        {
            ChangeLog.Add(source, string.Format(Lang.T("tc_log_skipped"), name), Lang.T("tc_err_disabled"));
            if (manual) TrueColorCard(Lang.T("tc_err_disabled"));
            done?.Invoke(false);
            return;
        }
        _trueColorAsked = id;
        int request = ++_trueColorRequests;
        _trueColorWork = _trueColorWork.ContinueWith(_ =>
        {
            var (r, detail) = TrueColorApplyCore(id, source);
            bool ok = r is TrueColor.Result.Ok or TrueColor.Result.AlreadySet;
            void After()
            {
                if (request == _trueColorRequests) _trueColorAsked = null;
                if (!ok && manual) TrueColorCard(TrueColorReason(r, detail));
                done?.Invoke(ok);
            }
            if (_ui is { } ui) ui.Post(_ => After(), null); else After();
        }, TaskScheduler.Default);
    }

    /// <summary>The blocking part, on whatever worker called it; the bookkeeping is posted to the UI thread.</summary>
    private (TrueColor.Result r, string detail) TrueColorApplyCore(int id, ChangeSource source)
    {
        var r = TrueColor.Set(id, _settings.TrueColorUserVerified, out string detail);
        void Done() => AfterTrueColor(id, source, r, detail);
        // while the app closes its window thread takes nothing in any more: a failure still gets its line in the history
        if (_closing) { if (r is not (TrueColor.Result.Ok or TrueColor.Result.AlreadySet)) TrueColorFailed(id, source, r, detail); }
        else if (_ui is { } ui) ui.Post(_ => Done(), null);
        else Done();
        return (r, detail);
    }

    private void AfterTrueColor(int id, ChangeSource source, TrueColor.Result r, string detail)
    {
        string name = TrueColor.Name(id) ?? id.ToString();
        if (r is TrueColor.Result.Ok or TrueColor.Result.AlreadySet)
        {
            _settings.TrueColorLast = id;
            _settings.TrueColorLastUtc = DateTime.UtcNow;
            _settings.Save();
            ChangeLog.Add(source, string.Format(Lang.T(r == TrueColor.Result.Ok ? "tc_log_set" : "tc_log_already"), name), detail);
        }
        else TrueColorFailed(id, source, r, detail);
        UpdateTrueColorMenu();
        TrueColor.RaiseChanged();
    }

    private static void TrueColorFailed(int id, ChangeSource source, TrueColor.Result r, string detail) =>
        ChangeLog.Add(source, string.Format(Lang.T("tc_log_failed"), TrueColor.Name(id) ?? id.ToString()), TrueColorReason(r, detail));

    /// <summary>The in-app CLI / link path: runs on the pipe thread (StartCliServer), answers "<code>|<text>".</summary>
    // --gpu-mode status: the same read as the Settings card, as one line of JSON. Nothing is written.
    private string GpuModeCli() =>
        "0|" + GpuSwitchInfo.StatusJson(GpuSwitchInfo.Read(_simulate, _firmware, EcBlocks.BiosVersion(), AppVersion(), settle: false),
                                        _settings.GpuSwitchOnFor(_firmware), GpuConsent.BoardConfirmed(_firmware));

    private string ExecuteTrueColorCli(CliCommand cmd)
    {
        if (cmd.Arg == "status") return "0|" + Cli.TrueColorStatusJson(_settings);
        if (!_settings.TrueColorEnabled) return "1|True Color switching is off - enable it under Settings -> System first";
        int id = int.Parse(cmd.Arg);
        var (r, detail) = TrueColorApplyCore(id, ChangeSource.Cli);
        if (r is TrueColor.Result.Ok or TrueColor.Result.AlreadySet)
            return "0|true color: " + TrueColor.Name(id) + (r == TrueColor.Result.AlreadySet ? " (already recorded)" : "");
        return "1|" + Cli.TrueColorFailure(r, detail);
    }

    private static string TrueColorReason(TrueColor.Result r, string detail) => TrueColor.ReasonText(r, detail);

    private static void TrueColorCard(string body)
    {
        var dlg = new GhostCardForm("//TRUECOLOR", Lang.T("tc_title"), body, Lang.T("gen_ok"), "", () => { });
        dlg.Show();
        dlg.Activate();
    }

    private void UpdateTrueColorMenu()
    {
        int? rec = TrueColor.Recorded();
        foreach (var it in _tcItems)
            if (!it.IsDisposed && it.Tag is int id) SetDot(it, rec == id);
    }

    // The ETW-based FPS monitor runs only while someone is looking: the overlay with an FPS metric
    // enabled, or the Status → Gaming sub-tab. Off otherwise — zero idle cost by design.
    private void UpdateFpsActive()
    {
        bool overlayWants = OverlayVisible &&
            _settings.HasMetric(OverlayMetric.Fps | OverlayMetric.FrameTime | OverlayMetric.FrameChart);
        FpsMonitor.SetActive(overlayWants || _statusWantsFps);
    }

    // Game-session summary: the FPS side comes from the monitor; the EC side (temps / fan RPM /
    // profile) is read out of the HW-history ring for the session's timespan — the combination
    // only GhostDeck has. Raised on a worker thread → marshal the UI bits.
    private void OnGameSession(GameSession s)
    {
        int maxCpu = 0, maxGpu = 0; long rpmCpu = 0, rpmGpu = 0; int rpmN = 0;
        var prof = new Dictionary<ProfileId, int>();
        foreach (var h in HwHistory.Window(DateTime.Now - s.Start))
        {
            if (h.Time < s.Start || h.Time > s.End) continue;
            maxCpu = Math.Max(maxCpu, h.CpuTemp);
            maxGpu = Math.Max(maxGpu, h.GpuTemp);
            if (h.CpuRpm > 0 || h.GpuRpm > 0) { rpmCpu += h.CpuRpm; rpmGpu += h.GpuRpm; rpmN++; }
            prof[h.Profile] = prof.GetValueOrDefault(h.Profile) + 1;
        }
        var full = s with
        {
            MaxCpuTemp = maxCpu, MaxGpuTemp = maxGpu,
            AvgCpuRpm = rpmN > 0 ? (int)(rpmCpu / rpmN) : 0,
            AvgGpuRpm = rpmN > 0 ? (int)(rpmGpu / rpmN) : 0,
            Profile = prof.Count > 0 ? Profiles.Get(prof.MaxBy(kv => kv.Value).Key).Label : "",
        };
        FpsMonitor.LastSession = full;
        GameSessions.Add(full, _settings.GameSessionKeep);   // persisted picker on Status → Gaming
        _ui?.Post(_ =>
        {
            string dur = FmtDur(full.End - full.Start);
            string text = string.Format(Lang.T("gm_sess_text"), dur, full.AvgFps, full.P1LowFps);
            if (full.MaxCpuTemp > 0) text += string.Format(Lang.T("gm_sess_ec"), full.MaxCpuTemp);
            ChangeLog.Add(ChangeSource.Game, full.Process + "  ·  " + text);
            if (_settings.SessionPopupEnabled)
            {
                // The measuring can end before the game does: its scene switched the overlay off. A
                // window over the running game helps nobody, so the report waits for the end of it.
                if (_game != null && _games?.Runs(full.Process) == true) _heldReport = full;
                else { _heldReport = null; ShowSessionReport(full); }
            }
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }, null);
    }
    private GameSession? _heldReport;

    // (#3) Low-FPS alert: the rules live in LowFpsAlert; this feeds it the monitor's 1 s tick
    // (worker thread, serialised by the monitor) and shows the toast. The temperatures are the
    // newest sample of the 3 s hardware poll - no extra EC read, and nothing is written.
    private readonly LowFpsAlert _lowFps = new();

    private void OnFpsTick(FpsTick t)
    {
        int threshold = _settings.LowFpsAlert;
        if (_lowFps.Feed(t, threshold, DateTime.Now) is not { } fps) return;
        var hw = HwHistory.Window(TimeSpan.FromSeconds(10)).LastOrDefault();
        _ui?.Post(_ =>
        {
            string text = string.Format(Lang.T("lfa_text"), fps, threshold);
            if (hw.CpuTemp > 0) text += $" · CPU {hw.CpuTemp} °C";
            if (hw.GpuTemp > 0) text += $" · GPU {hw.GpuTemp} °C";
            _osd.ShowProfile(OsdPrefix + Lang.T("lfa_title"), text, Theme.Amber, minSeconds: 4);
            ChangeLog.Add(ChangeSource.Game, t.Process + "  ·  " + text);
        }, null);
    }

    // ---- profile restore around sleep/hibernation ----
    // Observed on the GE78HX: the EC sometimes comes back from S3/S4 in Super Battery on its own
    // (no MSI software running). The poll's external sync would faithfully ADOPT that, so instead
    // we remember the profile at suspend and re-assert it a few seconds after resume (opt-in).
    private ProfileId? _profileBeforeSleep;
    private int _setsBeforeSleep;   // _profileSets at that moment

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            _profileBeforeSleep = Writable ? _current : null;
            _setsBeforeSleep = _profileSets;
            _odDue = false;   // asked anew after the wake, once the controller has settled
            return;
        }
        if (e.Mode != PowerModes.Resume) return;
        Ec.DropSession();   // the WMI session from before sleep is gone; reconnect on the next read
        bool wantProfile = _settings.RestoreProfileOnResume && !_settings.AutoSwitchEnabled && _profileBeforeSleep is { };
        bool wantCurve = _settings.RestoreCurveOnResume && _settings.CurveActive;   // (#49)
        bool wantSchedule = _settings.ScheduleEnabled;
        bool wantCharge = AppSettings.ChargeManaged(_settings.ChargeLimit);
        bool wantOverDrive = _settings.PanelOverDriveOn != null;
        // Poll would otherwise run the schedule check ~3 s after wake - before the EC settled
        // and BEFORE the restore below, which would then overwrite the scheduled scene.
        _scheduleHoldUntil = Environment.TickCount64 + 8000;
        if (!wantProfile && !wantCurve && !wantSchedule && !wantCharge && !wantOverDrive) return;
        var want = _profileBeforeSleep;
        int sets = _setsBeforeSleep;
        _ui?.Post(_ =>
        {
            // the EC needs a moment after wake; one delayed shot on the UI thread
            var t = new System.Windows.Forms.Timer { Interval = 6000 };
            t.Tick += (_, _) =>
            {
                t.Stop();
                t.Dispose();
                // a profile picked in these seconds, by hand or by the end of a game, is newer than the one from before sleep
                if (wantProfile && sets == _profileSets && AutoWritable && !_settings.AutoSwitchEnabled && want is { } w)
                    SetProfile(w, osd: true, ChangeSource.Restore, count: false);
                TryRestoreCurve();   // after the profile, so its recipe can't overwrite the fan mode
                RestoreOverDrive();
                if (wantCharge) TryApplyChargeLimit();   // hibernation can drop the EC threshold; same byte again is harmless
                if (!AutomationPaused) CheckSchedule();     // last, so a window crossed during sleep outranks the restore
            };
            t.Start();
        }, null);
    }

    // (#49) The EC cold-boots into its factory fan mode, losing any custom curve; some machines
    // do the same out of hibernation. Opt-in: re-assert the last ACTIVE curve at startup and
    // after resume, once the profile logic has settled. Same gates as every automatic write.
    private void TryRestoreCurve()
    {
        if (!_settings.RestoreCurveOnResume || !AutoWritable) return;
        RestoreActiveCurve();
    }

    /// <summary>
    /// Re-assert the curve the settings record as live. Anything that rewrites the fan-mode byte
    /// drops it, and a curve applied straight from the editor carries no preset name, so the
    /// per-profile preset in <see cref="ApplyAssignedCurve"/> cannot bring it back. Used by the
    /// startup/resume restore above (behind its opt-in) and by the power test, whose profile
    /// recipes necessarily overwrite that byte.
    /// </summary>
    private void RestoreActiveCurve()
    {
        if (!_settings.CurveActive) return;
        if (!Writable || _simulate || _device?.FanCurve is not { } fc) return;
        if (_current == ProfileId.Silent) return;   // a curve would drop Silent's power cap (shared byte)
        var s = _settings;
        if (s.CurveCpuTemp.Length != fc.Points || s.CurveCpuSpeed.Length != fc.Points) return;
        if (!fc.SingleFan && (s.CurveGpuTemp.Length != fc.Points || s.CurveGpuSpeed.Length != fc.Points)) return;
        try { WriteCurveBack(s.CurveCpuTemp, s.CurveCpuSpeed, s.CurveGpuTemp, s.CurveGpuSpeed, s.CurveName, ChangeSource.Restore); }
        catch { }   // best-effort: a refused write must not disturb startup/resume
    }

    /// <summary>Puts a curve and the curve fan mode back on the controller, with a line in the history. Throws when the controller refuses.</summary>
    private void WriteCurveBack(int[] cpuTemp, int[] cpuSpeed, int[] gpuTemp, int[] gpuSpeed, string name, ChangeSource source)
    {
        var fc = _device!.FanCurve!;
        using var _ec = EcBusy();
        Ec.WriteFanCurve(_device!, cpuTemp, cpuSpeed, gpuTemp, gpuSpeed);
        Ec.SetFanMode(_device!, fc.AdvancedModeValue); _fanRestoreDue = null;   // a curve set on purpose: a fan mode still owed from a boost that ended is out of date
        Ec.VerifyBackupCurveLater(_device!);
        ChangeLog.Add(source,
            string.Format(Lang.T("log_curve_restore"), name.Length > 0 ? name : Lang.T("fc_custom")),
            $"{_device!.FanMode:X2}={fc.AdvancedModeValue:X2}");
    }

    // The custom borderless report popup replaced the plain tray balloon (user request).
    private SessionReportForm? _report;
    private void ShowSessionReport(GameSession s)
    {
        try
        {
            if (_report is { IsDisposed: false }) _report.Close();
            _report = new SessionReportForm(s, () =>
            {
                OpenMain(MainTab.Status);
                if (_main is { IsDisposed: false }) _main.ShowStatusGaming();
            }, _settings.SessionPopupSeconds, _settings, () =>
            {
                // a crosshair was picked for this game: the watcher takes the list over, and a
                // ready-made shape saved on the way is a new preset for the menu and the pages
                _settings.Save();
                GamesChanged();
                BuildMenu(); UpdateUi(_current);
                if (_main is { IsDisposed: false }) _main.RefreshActive();
            });
            _report.FormClosed += (_, _) => _report = null;
            _report.Show();
        }
        catch { }
    }

    private static string FmtDur(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min"
        : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min"
        : $"{t.Seconds} s";

    // Snap the overlay to a corner of the monitor it is on (0=TL 1=TR 2=BL 3=BR); persists and re-applies.
    private void SnapOverlayCorner(int corner)
    {
        var wa = MonitorPlacement.Target(_settings).Work;
        const int m = 24;
        int w = _overlay?.Width ?? 240, h = _overlay?.Height ?? 120;
        int x = (corner is 1 or 3) ? wa.Right - w - m : wa.X + m;
        int y = (corner is 2 or 3) ? wa.Bottom - h - m : wa.Y + m;
        MonitorPlacement.Remember(_settings, new Rectangle(x, y, w, h));
        _settings.Save();
        _overlay?.ApplySettings();
    }

    // Settings → Gaming → Gaming overlay → Monitor: the same place, on the monitor just picked.
    private void SetOverlayMonitor(MonitorSpot to)
    {
        MonitorPlacement.MoveTo(_settings, MonitorPlacement.Monitors(), to, _overlay?.Size ?? new Size(240, 120));   // dpi-ok: a stand-in size while there is no overlay window; the real one is kept on the screen when it opens
        _settings.Save();
        _overlay?.ApplySettings();
    }

    // Windows reports one plugged-in cable as several changes, and moves windows around meanwhile;
    // the overlay and the crosshair go to their monitor once it has settled.
    private System.Windows.Forms.Timer? _monitorTimer;
    private void OnMonitorsChanged(object? sender, EventArgs e)
    {
        MonitorPlacement.Forget();
        _ui?.Post(_ =>
        {
            if (AppLifecycle.ShuttingDown || _closing) return;
            if (_monitorTimer == null)
            {
                _monitorTimer = new System.Windows.Forms.Timer { Interval = 700 };
                _monitorTimer.Tick += (_, _) =>
                {
                    _monitorTimer.Stop();
                    if (_closing) return;
                    if (_overlay is { IsDisposed: false }) _overlay.OnMonitorsChanged();
                    _crosshair?.ApplySettings();
                    TryOverDriveDue();   // the laptop's own screen may have just come on
                };
            }
            _monitorTimer.Stop();
            _monitorTimer.Start();
        }, null);
    }

    // Lock = click-through (mouse passes to the game, panel can't be dragged); unlock to reposition.
    private void ToggleOverlayLock()
    {
        _settings.OverlayClickThrough = !_settings.OverlayClickThrough;
        _settings.Save();
        _overlay?.ApplySettings();
        UpdateOverlayMenu();
        _osd.ShowProfile(OsdPrefix + Lang.T("overlay_title"),
            Lang.T(_settings.OverlayClickThrough ? "ov_locked" : "ov_unlocked"), Color.FromArgb(0x17, 0xC0, 0xEB));
    }

    private void UpdateOverlayMenu()
    {
        if (_overlayItem is { } it && !it.IsDisposed) SetDot(it, OverlayVisible);
        if (_overlayLockItem is { } lk && !lk.IsDisposed) SetDot(lk, _settings.OverlayClickThrough);
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    // Hardware readings for the UI: the EC when we have it, otherwise (#48) the vendor WMI
    // data blocks - temperatures only, everything else stays zero.
    private HwSnapshot ReadHwOrTelemetry()
    {
        // a display reading: the poll, the overlay and the pages share one hardware read (Ec.Shared)
        using (Ec.Shared())
            if (Known && Ec.TryReadHw(_device!, out var hw)) return hw;
        if (_telemetryOnly)
        {
            var t = MsiTelemetry.Read();
            return new HwSnapshot(t.CpuTemp, t.GpuTemp, t.CpuFan, t.GpuFan, 0, _firmware, t.CpuRpm, t.GpuRpm);
        }
        return new HwSnapshot(0, 0, 0, 0, 0, _firmware);
    }

    // Snapshot for the overlay: EC hardware + OS metrics + the active profile/cooler state.
    // null = the EC read was refused this tick; the overlay keeps showing its previous sample.
    private OverlaySample? BuildOverlaySample()
    {
        HwSnapshot hw;
        bool lost = false;
        if (Known)
        {
            bool read;
            using (Ec.Shared()) read = Ec.TryReadHw(_device!, out hw);
            if (!read)
            {
                // a refused read keeps the previous sample; a long run of them shows "--" instead
                if (!Ec.ReadsLost) return null;
                hw = new HwSnapshot(0, 0, 0, 0, 0, _firmware);
                lost = true;
            }
        }
        else hw = ReadHwOrTelemetry();
        int load = SysInfo.CpuUsage();
        var (ramPct, _, ramUsed) = SysInfo.Ram();
        var ps = SystemInformation.PowerStatus;
        int batt = ps.BatteryLifePercent is >= 0f and <= 1f ? (int)Math.Round(ps.BatteryLifePercent * 100) : -1;
        bool charging = ps.PowerLineStatus == PowerLineStatus.Online && (ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0;
        return new OverlaySample(
            Known, Writable,
            Profiles.Get(_current).Label, _settings.ColorFor(_current), _coolerBoost,
            hw.CpuTemp, hw.GpuTemp, hw.CpuRpm, hw.GpuRpm, hw.CpuFan, hw.GpuFan,
            // overlay shows the app-managed limit: OFF unless we actively enforce 60/80/100
            // (the EC byte keeps the last value even when the app stops managing it)
            load, ramPct, ramUsed, AppSettings.ChargeManaged(_settings.ChargeLimit) ? _settings.ChargeLimit : 0, batt, charging,
            Perf.GpuUsage(), Perf.VramUsedMb(), Perf.CpuClockMhz(),
            FpsMonitor.Current?.Fps ?? -1, FpsMonitor.Current?.FrameTimeMs ?? -1,
            Perf.DiskTemps2().First, Perf.BatteryMinutesLeftCached(), Perf.DiskTemps2().Second,
            Perf.IgpuUsage(), SysInfo.CpuShortName(), lost, Perf.CpuWatts(),
            _settings.HasMetric(OverlayMetric.DiskWrite) ? DiskWrites.WritingNow() : -1,
            _settings.HasMetric(OverlayMetric.FrameChart) ? FpsMonitor.Trace() : null);
    }

    private void ShowOsd(ProfileId id)
    {
        var def = Profiles.Get(id);
        string label = id == ProfileId.Extreme && ApexOn ? def.Label + " · APEX" : def.Label;
        _osd.ShowProfile(OsdPrefix + label, Lang.T(def.SubKey), _settings.ColorFor(id));
    }

    private void UpdateUi(ProfileId id)
    {
        TrayIconFactory.Style = _settings.IconStyle;   // follow the Settings icon-style choice
        if (Taskbar.WriteIcons(_settings)) RebuildJumpList();   // a new style or profile colour reaches the pin and the list
        _osd.HoldSeconds = _settings.OsdSeconds;       // follow the OSD display-time choice
        var color = Writable ? _settings.ColorFor(id) : Color.Gray;
        var newIcon = TrayIconFactory.Create(color);
        _tray.Icon = newIcon;
        _currentIcon?.Dispose();
        _currentIcon = newIcon;
        _trayBase = Writable ? "GhostDeck · " + Profiles.Get(id).Label : "GhostDeck · " + DeviceDescriptor();
        UpdateTrayText();

        if (_tray.ContextMenuStrip is { } menu)
            foreach (var it in menu.Items)
                if (it is ToolStripMenuItem mi && mi.Tag is ProfileId pid)
                    mi.Checked = Writable && pid == id;

        if (_main is { IsDisposed: false })
        {
            var appIcon = TrayIconFactory.AppIcon();
            if (!ReferenceEquals(_main.Icon, appIcon)) _main.Icon = appIcon;   // follows an icon-style change
            _main.SyncStrip();                                                 // follows a tabs-as-icons change
            _main.RefreshActive();
        }
    }

    // ---------------- hotkeys ----------------
    private void ApplyHotkeys()
    {
        _hotkeys.UnregisterAll();
        HotkeysRefused.Clear();
        Reg("Overlay", ToggleOverlay);       // read-only, so both work even when EC writes are disabled
        Reg("OverlayLock", ToggleOverlayLock);
        Reg("EcView", ShowEcViewer);         // live EC dump viewer - read-only diagnostics
        Reg("WinLock", ToggleWinLock);       // software hook, no EC needed
        if (Touchpad.Present()) Reg("Touchpad", ToggleTouchpad);   // devnode switch, no EC needed
        Reg("Mic", ToggleMic);                                     // Core Audio mute flag, no EC needed
        Reg("Crosshair", ToggleCrosshair);                         // a window over the screen, no EC needed
        Reg("FpsSnapshot", SaveFpsSnapshot);                       // (#35) a text file; reads only
        if (!Writable) return;
        Reg("Silent", () => SetProfile(ProfileId.Silent, true, ChangeSource.Hotkey));
        Reg("Balanced", () => SetProfile(ProfileId.Balanced, true, ChangeSource.Hotkey));
        Reg("Extreme", () => SetProfile(ProfileId.Extreme, true, ChangeSource.Hotkey));
        Reg("SuperBattery", () => SetProfile(ProfileId.SuperBattery, true, ChangeSource.Hotkey));
        Reg("Cycle", () => Cycle(ChangeSource.Hotkey));
        Reg("CoolerBoost", ToggleCoolerBoost);
        Reg("PanicReset", PanicReset);
        if (_kbdAddr != 0) Reg("KbdLight", CycleKbdLight);   // (#26) only when the model has the register
        if (_webcamSupported) Reg("Webcam", ToggleWebcam);   // (#27)
        foreach (var s in _settings.Scenes)                  // (#21) per-scene hotkeys ("Scene:<id>")
        {
            var scene = s;
            Reg(scene.HotkeyKey, () => ApplyScene(scene, ChangeSource.Hotkey));
        }
        ReportRefusedHotkeys();
    }

    // Told once per app run: repeating it on every settings save would nag. The Settings page
    // keeps showing the warning for as long as the clash lasts.
    private bool _refusedTold;

    /// <summary>
    /// A message from the tray as a GhostDeck card (#212), not a Windows notification - those
    /// can be silenced by Focus Assist and look like someone else's. Acknowledge-only unless an
    /// <paramref name="open"/> action is given (then "Open" / "Later"). Shown without taking the
    /// focus: these arrive on their own and may land in the middle of a game, where the OSD
    /// toast remains the in-game channel.
    /// </summary>
    private static void ShowCard(string tag, string title, string body, Action? open = null, string? openLabel = null)
    {
        var dlg = open == null
            ? new GhostCardForm(tag, title, body, Lang.T("gen_ok"), "", () => { }) { Quiet = true }
            : new GhostCardForm(tag, title, body, openLabel ?? Lang.T("gen_open"), Lang.T("fw_dlg_later"), open) { Quiet = true };
        dlg.Show();
    }

    private void ReportRefusedHotkeys()
    {
        if (_refusedTold || HotkeysRefused.Count == 0 || !_tray.Visible) return;
        _refusedTold = true;
        // a GhostDeck card (#212), not a Windows notification - those can be silenced by Focus Assist
        var dlg = new GhostCardForm("//HOTKEYS", Lang.T("hk_refused_title"),
            string.Format(Lang.T("hk_refused_body"), HotkeysRefused.Count), Lang.T("gen_ok"), "", () => { });
        dlg.Show();
        dlg.Activate();
    }

    // Live EC viewer (Ctrl+Shift+E; also a button in the Ctrl+Shift+T test dialog): read-only
    // 256-byte dump with change highlighting - lets an owner see which register reacts to an
    // Fn key without diffing diagnostic zips.
    private void ShowEcViewer()
    {
        if (_simulate || (!Known && !_telemetryOnly && string.IsNullOrEmpty(_firmware))) { ShowState(); return; }
        EcViewForm.ShowSingleton();
    }

    // (#35) "FPS snapshot" shortcut: the last 30 s of the foreground game plus the hardware
    // state, written to a text file next to the other reports and named in an OSD toast. The
    // FPS side is copied on the UI thread (the monitor's own lock), the hardware read is the
    // overlay's and runs off it; nothing is written to the EC. Without a running FPS monitor the
    // file still gets the hardware part and says how to turn the measurement on.
    private int _snapBusy;

    private void SaveFpsSnapshot()
    {
        if (Interlocked.Exchange(ref _snapBusy, 1) != 0) return;   // a held key repeats; one file per press
        var now = DateTime.Now;
        bool measuring = FpsMonitor.Active;
        var cur = FpsMonitor.Current;
        var frames = measuring ? FpsMonitor.RecentFrames(FpsSnapshotReport.WindowSeconds) : new();
        string target = cur?.Process ?? FpsMonitor.TargetName;
        string profile = Known ? Profiles.Get(_current).Label : "";
        string model = Known ? $"{_device!.Name} ({_firmware})" : _firmware ?? "";
        var ui = _ui;
        Task.Run(() =>
        {
            string? path = null, error = null;
            bool hasFps = false;
            try
            {
                HwSnapshot? hw = null;
                try { hw = ReadHwOrTelemetry(); } catch { }   // a refused read still leaves the FPS part
                var input = new FpsSnapshotReport.Input(now, measuring, cur, target, frames, hw, profile, model, AppVersion());
                hasFps = FpsSnapshotReport.HasFps(input);
                path = FpsSnapshotReport.Save(FpsSnapshotReport.Build(input), hasFps ? target : "", now);
            }
            catch (Exception ex) { error = ex.Message; }
            finally { Interlocked.Exchange(ref _snapBusy, 0); }
            ui?.Post(_ =>
            {
                if (path == null) { _osd.ShowProfile(OsdPrefix + Lang.T("err"), error ?? "", Color.Firebrick); return; }
                string saved = string.Format(Lang.T("fps_snap_saved"), Path.GetFileName(path));
                string sub = hasFps ? saved : Lang.T(measuring ? "fps_snap_nogame" : "fps_snap_off") + "\n" + saved;
                _osd.ShowProfile(OsdPrefix + Lang.T("fps_snap_title"), sub,
                    hasFps ? Color.FromArgb(0x17, 0xC0, 0xEB) : Theme.Amber, minSeconds: hasFps ? 0 : 6);
                ChangeLog.Add(ChangeSource.Hotkey, Lang.T("fps_snap_title") + "  ·  " + Path.GetFileName(path));   // no user folder in the history
            }, null);
        });
    }

    // "Panic" hotkey: one press back to a safe stock state — Fan Boost off, Balanced profile.
    // The Balanced recipe rewrites the fan-mode byte to auto (0x0D), which also releases a
    // custom fan curve (0x8D) and the Silent cap (0x1D), so no separate fan write is needed.
    private void PanicReset()
    {
        // Every step on its own: a step that fails is recorded by name and the rest still run,
        // because a panic reset must do as much as it can; the result (OSD, log, CLI exit code)
        // then says what did not happen instead of "done".
        var failed = new List<string>();
        void Step(string name, Action a)
        {
            _opError = null;
            try { a(); } catch (Exception ex) { _opError = ex.Message; }
            if (_opError != null) failed.Add(name + ": " + _opError);
        }
        ForgetGameReturn();   // during a game: what is reset here must not come back when the game ends
        // Software locks lift first - they must release even on hardware where EC writes are off.
        Step("Windows key lock", () => SetWinLockState(false, ChangeSource.Hotkey, osd: false));
        Step("touchpad", () => { if (Touchpad.State() == 0) Touchpad.Set(true); });   // keyboard-only escape hatch
        if (!Writable) { ShowState(); _opError = failed.Count == 0 ? null : "panic reset: " + string.Join("; ", failed); return; }
        Step("Fan Boost", () => { if (!_simulate) Ec.SetCoolerBoost(_device!, false); });
        _coolerBoost = false;
        _fanBeforeBoost = null;
        UpdateCoolerBoostMenu();
        Step("profile", () => SetProfile(ProfileId.Balanced, osd: false, ChangeSource.Hotkey, applyCurve: false));   // panic = stock fans, no preset
        _settings.ClearActiveCurve();   // (#49) panic means "stock state" - don't restore the curve at next boot
        // (#27) stock state includes a working camera: lift the hard block and re-enable the switch
        if (_webcamSupported && !_simulate) Step("webcam", () => { Ec.SetWebcamBlock(false); Ec.SetWebcam(true); _webcamOn = true; });
        string note = failed.Count == 0 ? "" : "  ·  " + string.Join("; ", failed);
        ChangeLog.Add(ChangeSource.Hotkey, Lang.T("hk_panic") + "  ·  " + Lang.T("panic_sub") + note);
        _osd.ShowProfile(OsdPrefix + Lang.T("hk_panic"), failed.Count == 0 ? Lang.T("panic_sub") : string.Format(Lang.T("scene_partly"), failed.Count), failed.Count == 0 ? Theme.Amber : Color.Firebrick);
        _opError = failed.Count == 0 ? null : "panic reset done partly, failed: " + string.Join("; ", failed);
    }

    // RegisterHotKey fails when another running app already owns the combination. That result
    // used to be dropped on the floor, so a shortcut Windows had refused simply did nothing and
    // the user had no way to tell it apart from a broken feature (issue #92: the Fan Boost
    // shortcut was dead while the Scenarios toggle worked). Failures are collected here and
    // surfaced once - as a balloon on startup and as a warning in Settings -> Hotkeys.
    private void Reg(string key, Action action)
    {
        if (!_settings.HotkeysEnabled || !_settings.Hotkeys.TryGetValue(key, out var hd) || !hd.IsSet || !hd.Enabled) return;
        if (!_hotkeys.Register(hd.Mods, hd.Vk, action)) HotkeysRefused.Add(key);
    }

    /// <summary>Shortcut keys Windows refused this round; read by Settings to flag the row.</summary>
    public static readonly HashSet<string> HotkeysRefused = new();

    // ---------------- settings / language / status ----------------
    private void ChangeLanguage(string code)
    {
        _settings.Language = code;
        Lang.Set(code);
        _settings.Save();
        BuildMenu();
        UpdateUi(_current);
    }

    private MainDeps BuildDeps() => new()
    {
        Settings = _settings,
        Status = () =>
        {
            var (tier, color) = TierBadge();
            return new StatusInfo(_current, Writable, Known, DeviceName(), tier, color,
                                  _switches, DateTime.Now - _profileSince, Autostart.Known, AppVersion(),
                                  _telemetryOnly, Ec.OnBackupPath,
                                  _probeStatus is FirmwareProbeStatus.ClassMissing or FirmwareProbeStatus.InstanceMissing);
        },
        Hw = () => ReadHwOrTelemetry(),
        Current = () => _current,
        SetProfile = id => SetProfile(id, osd: true, ChangeSource.Panel),
        Writable = () => Writable,
        ColorOf = id => _settings.ColorFor(id),
        ApexAvailable = () => _device?.FourthMode != null,
        ShowBackupPathTest = ShowBackupTest,
        ApexOn = () => ApexOn,
        SetApex = SetApex,
        Firmware = () => _firmware,
        AppVersion = AppVersion,
        SaveSettings = () => _settings.Save(),
        ReloadPages = () => { if (_main is { IsDisposed: false }) _main.ReloadPages(); },
        CheckNoticesNow = CheckNoticesNow,
        CheckModelDbNow = cb => MaybeCheckModelDb(force: true, done: cb),
        PollModelDb = () => MaybeCheckModelDb(),
        SettingsChanged = () =>
        {
            ApplyHotkeys(); BuildMenu(); UpdateUi(_current);
            ApplyTrayWheel();   // (#23) follow a just-edited wheel mode (install or remove the hook)
            SyncTempTrays();    // drop a temperature icon the user just switched off
            // apply a just-edited refresh preference right away (no-op when disabled)
            ApplyRefreshForPower(SystemInformation.PowerStatus.PowerLineStatus);
            GameSessions.ApplyLimit(_settings.GameSessionKeep);   // a lowered keep-count trims at once
            // an imported or restored settings file changes the switch without the user touching it:
            // the engine follows the setting, so "off" on screen is off in fact
            DiskWrites.SetTracking(_settings.DiskTrackFiles);
            ApplyDiskAlert();
            GamesChanged();   // an imported file or a restored copy brings its own list
        },
        GamesChanged = GamesChanged,
        StartReportWizard = OpenReport,
        SetChargeLimit = limit =>
        {
            if (limit != _settings.ChargeLimit) CancelTravelOnManualLimit();
            _settings.ChargeLimit = limit;
            _settings.Save();
            TryApplyChargeLimit();
        },
        SetTravelDays = days =>
        {
            if (days <= 0) EndTravel(notify: false);
            else StartTravel(days);
        },
        PauseAutomation = SetAutomationPause,
        SetAutoSwitch = on =>
        {
            _settings.AutoSwitchEnabled = on;
            _settings.Save();
            if (on && AutoWritable) ApplyForPower(SystemInformation.PowerStatus.PowerLineStatus, osd: false);
        },
        CoolerBoost = () => _coolerBoost,
        SetCoolerBoost = on => SetCoolerBoostState(on),
        StatsChanged = MaybeSendStats,
        StatsRefresh = () => MaybeSendStats(TimeSpan.FromMinutes(10)),    // the Statistics view opened (ten minutes = the file's cache time at the edge)
        StatsRefreshNow = () => MaybeSendStats(TimeSpan.FromSeconds(20)), // the view's Refresh button
        KbdLevel = KbdLevel,                                        // (#26) -1 = no support on this model
        SetKbdLevel = l => SetKbdLight(l, ChangeSource.Panel),
        WebcamState = () => !_webcamSupported || !Writable ? -1 : _webcamOn ? 1 : 0,   // (#27)
        SetWebcam = on => SetWebcamState(on, ChangeSource.Panel),
        WebcamBlocked = () =>
        {
            if (!_webcamSupported || !Writable || _simulate) return false;
            try { return Ec.GetWebcamBlock(); } catch { return false; }
        },
        SetWebcamBlock = SetWebcamBlockState,
        FnLeft = FnLeftState,
        SetFnLeft = left => { SetFnLeftState(left, ChangeSource.Panel); },
        FnSwapOnly = () => _fnSwapOnly != 0 && Writable,
        SwapFnWin = () => SwapFnWin(ChangeSource.Panel),
        OverDriveState = OverDriveState,
        SetOverDrive = on => SetOverDriveState(on, ChangeSource.Panel),
        WinLockOn = () => _winLock.Enabled,
        SetWinLock = on => SetWinLockState(on, ChangeSource.Panel),
        TouchpadState = Touchpad.State,
        MicState = Microphone.State,
        SetMic = on => SetMicState(on, ChangeSource.Panel),
        SetTouchpad = on => SetTouchpadState(on, ChangeSource.Panel),
        OpenScenSettings = () => { OpenMain(MainTab.Settings); _main!.FocusScenVisibility(); },
        OpenDiskAlertSettings = OpenDiskAlertSettings,
        ShowDiskWeek = () => ShowDiskWeek(DiskWrites.LastWeek(), asked: true),
        DiskAlertChanged = ApplyDiskAlert,
        RunScene = s => ApplyScene(s, ChangeSource.Panel),          // (#21)
        HasFanCurve = () => _device?.FanCurve != null,
        PanicReset = PanicReset,
        OverlayOn = () => OverlayVisible,
        SetOverlay = on => SetOverlay(on, osd: false),
        ApplyOverlaySettings = ApplyOverlaySettings,
        SnapOverlay = SnapOverlayCorner,
        SetOverlayMonitor = SetOverlayMonitor,
        CrosshairOn = () => CrosshairVisible,
        SetCrosshair = on => SwitchCrosshair(on, osd: false),
        ApplyCrosshairSettings = ApplyCrosshairSettings,
        SetTrueColor = id => ApplyTrueColor(id, ChangeSource.Panel, manual: true),
        OwnSchema = OwnSchemaInfo,
        GpuSwitch = () => GpuSwitchInfo.Read(_simulate, _firmware, EcBlocks.BiosVersion(), AppVersion()),
        GpuSwitchLook = () => GpuSwitchInfo.Read(_simulate, _firmware, EcBlocks.BiosVersion(), AppVersion(), settle: false),
        OwnSchemaAdd = AskOwnSchemaFromSettings,
        OwnSchemaRemove = RemoveOwnSchema,
        SetFpsViewer = on => { _statusWantsFps = on; UpdateFpsActive(); },
        ExitApp = ExitApp,
        UpdateAvail = () => _updateAvail,
        OpenUpdates = tag => { OpenMain(MainTab.Updates); if (_main is { IsDisposed: false }) _main.ShowUpdates(tag); },
        WithEcWrite = act =>
        {
            if (Writable && !_simulate && _device != null)
            {
                try { act(_device); } catch { }
            }
        },
        Simulating = () => _simulate,
        EcSession = () => EcBusy(),
        RestoreActiveCurve = RestoreActiveCurve,
    };

    private MainForm EnsureMain()
    {
        if (_main is { IsDisposed: false }) return _main;
        var deps = BuildDeps();
        GpuSwitchHub.Attach(deps);   // the Scenarios bar and the Dashboard widget show the graphics mode from here
        _main = new MainForm(deps);
        _main.FormClosed += (_, _) => _main = null;   // real close = app exit; user close only hides
        return _main;
    }

    // The change history lives on Status since 1.42 (it was a window of its own before).
    private void OpenLog()
    {
        OpenMain(MainTab.Status);
        if (_main is { IsDisposed: false }) _main.ShowStatusLog();
    }

    private void OpenMain(MainTab tab)
    {
        var m = EnsureMain();
        if (m.WindowState == FormWindowState.Minimized) m.WindowState = FormWindowState.Normal;
        m.Show();
        m.ShowTab(tab);
        m.BringToFront();
        m.Activate();
        if (_pendingNotice is { } pn) ShowNoticeBanner(pn);
    }

    private void OpenReport()
    {
        using var form = new ReportForm(_firmware, Known ? _device!.Name : "", AppVersion());
        if (_main is { IsDisposed: false }) form.ShowDialog(_main);
        else form.ShowDialog();
    }

    // Open the in-window Report page on a specific sub-tab (0 = profiles, 1 = fan curve).
    private void OpenReportTab(int sub)
    {
        OpenMain(MainTab.Report);
        if (_main is { IsDisposed: false }) _main.ShowReport(sub);
    }

    // ---------------- update check ----------------
    // ---------------- anonymous statistics (1.44) ----------------
    // One report per ISO week once the user switched it on, the signed weekly summary every six
    // hours (an hour when the Statistics view asks; while the server has no file yet, every check
    // retries, because a failed fetch does not move the clock). Checked at start, at consent, from
    // the view and once an hour, so a laptop that sleeps instead of restarting still reports every
    // week. Both run on a worker; nothing here blocks the tray. A week the app was never running
    // in is simply missing on the server, it is not sent later.
    private static readonly TimeSpan StatsFetchEvery = TimeSpan.FromHours(6);
    private readonly System.Windows.Forms.Timer _statsTimer = new() { Interval = 60 * 60 * 1000 };
    private CancellationTokenSource? _statsCts;
    private Task? _statsTask;

    private void MaybeSendStats() => MaybeSendStats(StatsFetchEvery);

    private void MaybeSendStats(TimeSpan fetchAfter)
    {
        if (!_settings.StatsEnabled) return;
        if (_statsTask is { IsCompleted: false }) return;   // one run at a time; the next check picks up what is still due
        string week = Stats.CurrentWeek();
        // A consent given to an older text holds the report back (the card asks again at start);
        // the signed summary is still fetched, it is read-only and the Dashboard shows it.
        bool sendDue = _settings.StatsLastWeek != week && !Stats.NeedsReconsent(_settings);
        bool fetchDue = DateTime.UtcNow - _settings.StatsLastFetchUtc >= fetchAfter;
        if (!sendDue && !fetchDue) return;
        var cts = _statsCts ??= new CancellationTokenSource();
        int powBits = Stats.Current?.PowBits ?? Stats.DefaultPowBits;
        byte[]? body = null;
        if (sendDue)
        {
            try { body = Stats.Serialize(Stats.BuildReport(_settings, _firmware, AppVersion(), _current, _profileSince)); }
            catch { body = null; }
        }
        var ui = _ui;
        _statsTask = Task.Run(async () =>
        {
            Stats.SendResult? sent = null;
            string info = "";
            if (body != null) (sent, info) = await Stats.SendAsync(body, powBits, cts.Token).ConfigureAwait(false);
            var (summary, fresh) = fetchDue ? await Stats.FetchSummaryAsync(cts.Token).ConfigureAwait(false) : (null, false);
            void Apply()
            {
                if (cts.IsCancellationRequested) return;
                if (sent is Stats.SendResult.Sent or Stats.SendResult.Rejected)
                {
                    // counted, or refused for its shape (our bug: noted in the log, not retried this week)
                    _settings.StatsLastWeek = week;
                    Stats.ResetCounters(_settings);
                    if (sent == Stats.SendResult.Rejected) { ChangeLog.Add(ChangeSource.Startup, "Stats", "report refused: " + info); Stats.CountError(_settings, "statsRejected"); }
                }
                else if (sent == Stats.SendResult.Unreachable) Stats.CountError(_settings, "statsSend");
                if (fetchDue && summary != null) _settings.StatsLastFetchUtc = DateTime.UtcNow;
                _settings.Save();
                if (fresh) { Stats.Current = summary; Stats.RaiseSummaryChanged(); }   // the catalogue's badges follow
            }
            if (ui != null) ui.Post(_ => Apply(), null); else Apply();
        });
    }

    /// <summary>The consent card: once, a while after start, so it does not land on top of the firmware or notice cards.</summary>
    private void MaybeAskStats()
    {
        bool first = !_settings.StatsAsked && !_settings.StatsEnabled;
        if (!first && !Stats.NeedsReconsent(_settings)) return;
        var t = new System.Windows.Forms.Timer { Interval = 25000 };
        t.Tick += (_, _) =>
        {
            t.Stop(); t.Dispose();
            if (Stats.NeedsReconsent(_settings)) ShowStatsReconsent();
            else if (!_settings.StatsAsked && !_settings.StatsEnabled) ShowStatsConsent();
        };
        t.Start();
    }

    private void ShowStatsConsent()
    {
        var card = new StatsConsentCard(
            () => { Stats.Consent(_settings); _settings.Save(); Stats.RaiseSummaryChanged(); MaybeSendStats(); },
            ShowStatsReport) { Quiet = true };
        // "No, thanks" and the ✕ both close the card: asked and answered, never nagged again
        card.FormClosed += (_, _) => { if (!_settings.StatsAsked) { _settings.StatsAsked = true; _settings.Save(); } };
        card.Show();
    }

    /// <summary>
    /// (1.46) The report gained fields since this user said yes (Stats.ConsentVersion): the same
    /// card with a lead that names what is new. "Keep sharing" records the new consent and lets the
    /// week's report go; "Stop sharing" turns the statistics off; the ✕ decides nothing, the card
    /// comes back at the next start and no report goes out meanwhile.
    /// </summary>
    private void ShowStatsReconsent()
    {
        // RaiseSummaryChanged after either answer: the Dashboard rebuilds on it, so a Statistics
        // view open behind the card fills in (or empties) at once instead of at the next tab switch.
        var card = new StatsConsentCard(
            () => { Stats.Consent(_settings); _settings.Save(); Stats.RaiseSummaryChanged(); MaybeSendStats(); },
            ShowStatsReport, again: true,
            onStop: () =>
            {
                _settings.StatsEnabled = false; _settings.StatsAsked = true;
                _settings.StatsConsentVersion = Stats.ConsentVersion;   // answered: not asked again
                _settings.Save();
                Stats.RaiseSummaryChanged();
            }) { Quiet = true };
        card.Show();
    }

    /// <summary>The report exactly as it would go out now (also reachable from Settings > System).</summary>
    private void ShowStatsReport()
    {
        System.Text.Json.Nodes.JsonObject? report = null;
        string? error = null;
        try { report = Stats.BuildReport(_settings, _firmware, AppVersion(), _current, _profileSince); }
        catch (Exception ex) { error = ex.GetType().Name; }
        new StatsReportCard(report, error).Show();
    }

    /// <summary>
    /// A test build made for one reporter (version x.y.90 and up, e.g. 1.46.97): it must not
    /// offer a release, or the reporter installs it over the test and the test is gone (#48).
    /// </summary>
    internal static bool IsTestBuild => (typeof(TrayContext).Assembly.GetName().Version?.Build ?? 0) >= 90;

    private void MaybeCheckForUpdates()
    {
        if (IsTestBuild) return;
        if (!_settings.UpdateCheckEnabled) return;
        if (DateTime.UtcNow - _settings.LastUpdateCheckUtc < TimeSpan.FromHours(24)) return;

        var current = typeof(TrayContext).Assembly.GetName().Version ?? new Version(1, 0, 0);
        var ui = _ui;
        Task.Run(async () =>
        {
            var res = await Updater.CheckAsync(current);
            var notices = await Notices.FetchAsync(current, _settings.SeenNoticeIds);
            void Apply()
            {
                // a failed check is not remembered as done: the next start tries again
                if (!res.Failed) OnUpdateResult(res.Newer);
                OnNoticesResult(notices);
            }
            if (ui != null) ui.Post(_ => Apply(), null);
            else Apply();
        });
    }

    // ---------------- signed model database ----------------
    // Kept apart from the release check on purpose. This one is a static file on the CDN with no
    // request limit, so it can be checked at every start and when the user opens the Models tab;
    // the release check goes to the rate-limited GitHub API and stays on its 24 h window.
    private const int ModelDbDebounceMinutes = 15;

    /// <summary>
    /// Fetch a newer signed database and put it in effect. <paramref name="force"/> is the
    /// Settings button: it skips the debounce and reports back through <paramref name="done"/>
    /// (version applied, 0 = already current, -1 = failed, -2 = downloaded but deferred).
    /// </summary>
    private void MaybeCheckModelDb(bool force = false, Action<int>? done = null)
    {
        if (!force)
        {
            if (!_settings.UpdateCheckEnabled) { done?.Invoke(0); return; }
            if (DateTime.UtcNow - _settings.LastModelDbCheckUtc < TimeSpan.FromMinutes(ModelDbDebounceMinutes))
            { done?.Invoke(0); return; }
        }
        var ui = _ui;
        Task.Run(async () =>
        {
            int? fetched;
            try { fetched = await ModelDb.FetchUpdateAsync(); }
            catch (Exception ex) { AppLifecycle.Report(ex, "model-db fetch"); done?.Invoke(-1); return; }

            void Apply()
            {
                _settings.LastModelDbCheckUtc = DateTime.UtcNow;
                _settings.Save();
                if (fetched is not { } v) { done?.Invoke(0); return; }   // nothing newer on the server
                if (ModelDb.LoadOverride() is { } parsed && TryApplyModelDb(parsed))
                {
                    ChangeLog.Add(ChangeSource.Startup, string.Format(Lang.T("log_modeldb"), v));
                    done?.Invoke(v);
                }
                else done?.Invoke(-2);   // valid and stored, but a curve edit or an EC write is in flight
            }
            if (ui != null) ui.Post(_ => Apply(), null);
            else Apply();
        });
    }

    /// <summary>
    /// Put a downloaded database in effect NOW. UI thread only. Returns false when it is not
    /// newer, or when the moment is unsafe - then it is parked in <c>_pendingDb</c> and retried
    /// as soon as the gate opens.
    /// </summary>
    private bool TryApplyModelDb(ModelDb.Parsed p)
    {
        if (p.DataVersion <= Devices.EffectiveDataVersion) return false;
        // A composed EC operation reads the profile several times; the fan-curve editor holds its
        // own copy of the register layout and writes on every mouse-up. Swapping under either
        // would mix two generations of addresses in one write.
        if (_ecBusy > 0 || (_main is { IsDisposed: false } && _main.CurveEditorHot))
        {
            _pendingDb = p;
            return false;
        }
        if (!Devices.ApplyOverride(p)) return false;

        _device = Devices.Detect(_firmware);
        Ec.RebindBackupPath(_device);   // the backup path follows the entry now in effect
        ResolveExtras();
        _telemetryOnly = !Known && !_simulate && MsiTelemetry.Available();
        // captured from the OLD fan-mode register, meaningless against the new tables
        _fanBeforeBoost = null;
        if (Known && !_simulate) { try { _current = Ec.GetCurrent(_device!); } catch { } }

        BuildMenu();
        UpdateUi(_current);
        _main?.OnDeviceDbChanged();
        return true;
    }

    /// <summary>Called when an EC operation finishes, or the curve editor stops being hot.</summary>
    private void DrainPendingDb()
    {
        if (_pendingDb is not { } p) return;
        _pendingDb = null;
        if (!TryApplyModelDb(p)) _pendingDb ??= p;   // still not safe: keep waiting
    }

    /// <summary>Scope guard for a composed EC operation (several Ec.* calls that belong together).</summary>
    private readonly struct EcScope : IDisposable
    {
        private readonly TrayContext _t;
        public EcScope(TrayContext t) { _t = t; t._ecBusy++; }
        public void Dispose() { _t._ecBusy--; if (_t._ecBusy == 0) _t.DrainPendingDb(); }
    }

    private EcScope EcBusy() => new(this);

    private void OnUpdateResult(Updater.Result? res)
    {
        _settings.LastUpdateCheckUtc = DateTime.UtcNow;
        _settings.Save();

        if (res is not { } r) return;
        _updateAvail = r;
        _updateUrl = r.Url;
        BuildMenu();
        // "Install vX": the Updates tab opens with the download already running (progress bar
        // and restart as from its own Install button)
        ShowCard("//UPDATE", Lang.T("update_available"), string.Format(Lang.T("update_available_text"), r.Tag),
            () => { OpenMain(MainTab.Updates); if (_main is { IsDisposed: false }) _main.InstallUpdate(r); },
            string.Format(Lang.T("upd_install"), r.Tag));
    }

    // Announcements (one-way notices): show the newest unseen as a card now, and as an in-window
    // banner when the panel is (or gets) opened. Seen ids are persisted so each notice shows once.
    private void OnNoticesResult(List<Notices.Notice> notices)
    {
        if (notices.Count == 0) return;
        var n = notices[0];               // newest-first by convention in announcements.json
        _pendingNotice = n;

        // One place at a time: banner if the window is open (marks it seen → never nags again),
        // otherwise a card to nudge. The card doesn't mark it seen, so it keeps nudging on the
        // daily check until the user actually opens the app once.
        if (_main is { IsDisposed: false }) ShowNoticeBanner(n);
        else ShowCard("//NOTICE", n.Title, n.Body, string.IsNullOrEmpty(n.Url) ? null : () => OpenUrl(n.Url));
    }

    // Manual "Check now": respect SeenNoticeIds so an already-read notice does NOT pop up again.
    private void CheckNoticesNow()
    {
        var current = typeof(TrayContext).Assembly.GetName().Version ?? new Version(1, 0, 0);
        var ui = _ui;
        Task.Run(async () =>
        {
            var notices = await Notices.FetchAsync(current, _settings.SeenNoticeIds);
            if (ui != null) ui.Post(_ => OnNoticesResult(notices), null);
            else OnNoticesResult(notices);
        });
    }

    private void ShowNoticeBanner(Notices.Notice n)
    {
        if (_main is not { IsDisposed: false }) return;
        _main.ShowNotice(n.Title, n.Body, string.IsNullOrEmpty(n.Url) ? null : n.Url, () => MarkNoticeSeen(n.Id));
    }

    private void MarkNoticeSeen(string id)
    {
        if (_pendingNotice?.Id == id) _pendingNotice = null;
        if (_settings.SeenNoticeIds.Contains(id)) return;
        _settings.SeenNoticeIds.Add(id);
        _settings.Save();
    }

    // Two-way feedback: open a prefilled GitHub Discussion in the browser (no data collected by the app;
    // the user chooses what to post). Model reports keep going to Issues via the Report wizard.
    private void OpenFeedback()
    {
        string body = Uri.EscapeDataString(
            $"\n\n---\nApp: {AppVersion()}  |  Model: {(Known ? _device!.Name : "unknown")}  |  Firmware: {_firmware}");
        OpenUrl($"https://github.com/wygodad/ghostdeck/discussions/new?category=ideas&body={body}");
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private static string AppVersion()
    {
        var v = typeof(TrayContext).Assembly.GetName().Version;
        return v == null ? "1.0" : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    private void TryApplyChargeLimit()
    {
        // the limit GhostDeck manages, or the one threshold still owed to a laptop whose limit it does not
        int limit = AppSettings.ChargeManaged(_settings.ChargeLimit) ? _settings.ChargeLimit : _settings.ChargeOwed();
        if (limit == 0 || _simulate) return;   // nothing to write, or a preview
        // Saved, not written: the caller (CLI, scene) must not call that "set". The preference
        // stays and is applied as soon as the gate opens again (the guard lifted, a tested model).
        if (Ec.OnBackupPath) { _opError = "the charge limit has no register on the backup WMI path; the preference was saved"; return; }
        if (!AutoWritable) { _opError = "the charge limit was saved but not written: automatic writes are paused (firmware guard or model not writable)"; return; }
        {
            using var _ec = EcBusy();
            try
            {
                Ec.SetChargeLimit(_device!, limit);
                _chargeWroteAt = Environment.TickCount64;   // silences the external-change check briefly
                ChangeLog.Add(ChangeSource.ChargeLimit,
                    string.Format(Lang.T("log_charge"), limit),
                    $"{_device!.ChargeCtrl:X2}={(0x80 | limit):X2}");
                // written, or out of date because a limit has been set since: owed no longer
                if (_settings.TravelPrevOnLaptop != 0 && _settings.TravelUntil == DateTime.MinValue) { _settings.TravelPrevOnLaptop = 0; _settings.Save(); }
            }
            catch (Exception ex) { _opError = ex.Message; }
        }
    }

    // ---------------- charge-limit travel mode ----------------
    // One-shot override: charge to 100 % until a date, then the previous limit comes back on
    // its own. Any explicit charge-limit change (UI, CLI, scene) cancels the pending revert -
    // the user took over.

    private void StartTravel(int days)
    {
        if (_settings.TravelUntil == DateTime.MinValue)
        {
            _settings.TravelPrevLimit = _settings.ChargeLimit;   // re-stamping while active keeps the original
            _settings.TravelPrevOnLaptop = 0;
        }
        // Full days from NOW, not calendar midnights: "1 day" picked at 23:50 must not end
        // ten minutes later.
        _settings.TravelUntil = DateTime.Now.AddDays(days);
        _settings.ChargeLimit = 100;
        _settings.Save();
        TryApplyChargeLimit();
        ChangeLog.Add(ChangeSource.ChargeLimit,
            string.Format(Lang.T("log_travel_on"), _settings.TravelUntil.ToShortDateString()));
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    /// <summary>Returns the "ended" text so the ctor can balloon it later (icon not in the shell yet).</summary>
    private string? EndTravel(bool notify)
    {
        if (_settings.TravelUntil == DateTime.MinValue) return null;
        int back = _settings.TravelPrevLimit;
        _settings.TravelUntil = DateTime.MinValue;
        _settings.ChargeLimit = back;
        _settings.Save();
        if (back == 0) back = _settings.ChargeOwed();
        TryApplyChargeLimit();   // no-op when back == 0: stop managing, the EC keeps its threshold
        string text = string.Format(Lang.T("log_travel_off"), back > 0 ? back + " %" : Lang.T("st_off"));
        ChangeLog.Add(ChangeSource.ChargeLimit, text);
        if (notify) ShowCard("//TRAVEL", Lang.T("set_travel"), text);
        if (_main is { IsDisposed: false }) _main.RefreshActive();
        return text;
    }

    private void CheckTravelMode()
    {
        if (_settings.TravelUntil != DateTime.MinValue && DateTime.Now >= _settings.TravelUntil)
            EndTravel(notify: true);
    }

    /// <summary>The user set a limit themselves - a pending travel revert would undo their choice.</summary>
    private void CancelTravelOnManualLimit()
    {
        if (_settings.TravelUntil == DateTime.MinValue) return;
        _settings.TravelUntil = DateTime.MinValue;   // the caller saves settings right after
        _settings.TravelPrevOnLaptop = 0;
        ChangeLog.Add(ChangeSource.ChargeLimit, Lang.T("log_travel_cancel"));
    }

    // ---------------- background HW sampler (history + thermal alert) ----------------
    // One EC read per 3 s poll, off the UI thread (same reasoning as the Status page's
    // RefreshAsync). Every sample lands in the local HwHistory ring buffer (Status -> History
    // charts); the thermal alert consumes the same sample when enabled - one read, two features.
    private static readonly TimeSpan ThermalCooldown = TimeSpan.FromMinutes(5);

    // Every EC byte read is a WMI call, and Windows 11 26H2 writes to the registry on each one
    // (see Ec.Shared). While neither the window nor the overlay is on screen nobody watches the
    // fans or the switches second by second, so those are asked for less often: fans every second
    // poll (6 s), switched states (Fan Boost, camera, profile, charge limit) every third (9 s).
    private const int HiddenFansMs = 5500, HiddenStateMs = 8500;
    private bool AnythingShown =>
        OverlayVisible || (_main is { IsDisposed: false, Visible: true } m && m.WindowState != FormWindowState.Minimized);

    private void SampleHw()
    {
        if (!Known || _simulate) return;
        if (Interlocked.Exchange(ref _thermalBusy, 1) != 0) return;
        var dev = _device!;
        var ui = _ui;
        bool shown = AnythingShown;   // read here, on the window thread
        Task.Run(() =>
        {
            // The processor-power trail (the CPU power widget's "trail" look) lives in Perf and
            // only grows when Perf is read. The Status page, the overlay and the Dashboard read it
            // while they are on screen; nothing did while the window was hidden, so the trail
            // started at the moment the Dashboard opened while the history widgets, fed from this
            // loop, already had their five minutes. One tick here, every poll, keeps the trail
            // filling the whole time the app runs, the way HwHistory does below.
            try { Perf.Tick(); } catch { }
            try
            {
                bool read; HwSnapshot hw;
                // With nothing of the app on screen the temperatures are still read every poll (the
                // alert, the tray numbers and "Fan Boost until cooled" follow them), the fans every
                // second poll and the charge limit every third.
                using (shown ? Ec.Shared() : Ec.Shared(Ec.SharedMs, HiddenFansMs, HiddenStateMs))
                    read = Ec.TryReadHw(dev, out hw);
                if (!read)
                {
                    // refused read = no history sample this tick. A long run of them would leave
                    // the tray temperatures frozen at their last values: blank them instead.
                    if (Ec.ReadsLost)
                    {
                        int ssdNow = _settings.TempTraySsd ? Perf.Disks().Select(d => d.TempC).DefaultIfEmpty(-1).Max() : -1;
                        ui?.Post(_ => OnReadsLost(ssdNow), null);
                    }
                    return;
                }
                if (_readsLost) ui?.Post(_ => OnReadsBack(), null);
                int load = SysInfo.CpuUsage();
                HwHistory.Add(new HwSample(DateTime.Now, (short)hw.CpuTemp, (short)hw.GpuTemp,
                    (short)hw.CpuFan, (short)hw.GpuFan, hw.CpuRpm, hw.GpuRpm, (short)load, _current,
                    (short)FpsMonitor.CurrentFps));
                if (_settings.TempAlertEnabled) ui?.Post(_ => OnThermalSample(hw), null);
                // The two below act on the sample (an EC write, a saved setting): one read for a
                // model entry that was replaced meanwhile (a model-database update) is dropped.
                if (_settings.FanBoostUntilTemp > 0 && _coolerBoost)
                    ui?.Post(_ => { if (ReferenceEquals(dev, _device)) OnBoostCoolSample(hw); }, null);
                if (!Ec.OnBackupPath)   // the charge register has no slot on the backup path
                    ui?.Post(_ => { if (ReferenceEquals(dev, _device)) OnChargeSample(hw.ChargeLimit); }, null);   // someone else may have moved the threshold
                if (_settings.TempTrayCpu || _settings.TempTrayGpu || _settings.TempTraySsd)
                {
                    // hottest disk, as the SSD alert sees it; Disks() caches for 10 s, so this
                    // costs a storage query at most every few polls, and never on the UI thread
                    int ssd = _settings.TempTraySsd ? Perf.Disks().Select(d => d.TempC).DefaultIfEmpty(-1).Max() : -1;
                    ui?.Post(_ => UpdateTempTrays(hw, ssd), null);
                }
            }
            catch { }
            finally { Interlocked.Exchange(ref _thermalBusy, 0); }
        });
    }

    // Hardware readings unavailable (Ec.ReadsLost): one History line when they go and one when
    // they come back, and the tray temperatures show "--" meanwhile (the SSD keeps its own reading).
    private volatile bool _readsLost;
    private void OnReadsLost(int ssdTemp)
    {
        if (!_readsLost)
        {
            _readsLost = true;
            ChangeLog.Add(ChangeSource.Firmware, Lang.T("log_hw_lost"));
        }
        if (_settings.TempTrayCpu || _settings.TempTrayGpu || _settings.TempTraySsd)
            UpdateTempTrays(new HwSnapshot(0, 0, 0, 0, 0, _firmware), ssdTemp);
    }
    private void OnReadsBack()
    {
        if (!_readsLost) return;
        _readsLost = false;
        ChangeLog.Add(ChangeSource.Firmware, Lang.T("log_hw_back"));
    }

    /// <summary>
    /// Refresh the temperature icons. Rebuilt only when the displayed TEXT changes (a new icon
    /// every 3 s would be ~1200 GDI icons an hour for nothing), and the previous icon is always
    /// disposed AFTER the new one is assigned - the same order UpdateUi uses for the main icon.
    /// </summary>
    private void UpdateTempTrays(HwSnapshot hw, int ssdTemp)
    {
        ApplyTempTray(ref _cpuTray, ref _cpuTrayIcon, ref _cpuTrayText,
            _settings.TempTrayCpu, hw.CpuTemp, Lang.T("st_cpu_temp"), Mark(_settings.TempTrayMarkCpu));
        ApplyTempTray(ref _gpuTray, ref _gpuTrayIcon, ref _gpuTrayText,
            _settings.TempTrayGpu, hw.GpuTemp, Lang.T("st_gpu_temp"), Mark(_settings.TempTrayMarkGpu));
        // (discussion #150) the same thresholds and colours: 70 / 85 °C defaults sit where NVMe
        // drives report their own warning and critical temperatures
        ApplyTempTray(ref _ssdTray, ref _ssdTrayIcon, ref _ssdTrayText,
            _settings.TempTraySsd, ssdTemp, Lang.T("st_ssd_temp"), Mark(_settings.TempTrayMarkSsd));
        _wheel?.SetIcons(WheelIcons());   // no-op unless an icon appeared or went away
    }

    private Color? Mark(string hex)
    {
        if (_settings.TempTrayMarkStyle == (int)TrayMarker.None) return null;
        try { return ColorTranslator.FromHtml(hex); } catch { return null; }
    }

    private void ApplyTempTray(ref NotifyIcon? icon, ref Icon? current, ref string shown,
                               bool wanted, int temp, string label, Color? mark)
    {
        if (!wanted)
        {
            if (icon != null) { icon.Visible = false; icon.Dispose(); icon = null; }
            current?.Dispose(); current = null; shown = "";
            return;
        }
        // A sleeping dGPU reports no temperature. Show "--" instead of hiding the icon: a
        // vanishing icon reads as a bug and makes the neighbouring tray icons jump around.
        // Deliberately none of the user's Ok/Warn/Hot colours, so a dash never reads as "fine".
        bool noReading = temp <= 0;
        string text = noReading ? "--" : temp >= 100 ? "99+" : temp.ToString();
        if (icon == null)
        {
            // The temperature icons mirror the main icon's mouse behaviour: the same shared
            // right-click menu (strip below), the same configurable left/middle-click actions
            // (TrayClick), and the wheel hook watches them too (WheelIcons/SetIcons).
            icon = new NotifyIcon { Visible = true };
            icon.MouseClick += TrayClick;
        }
        // Re-assigned on every update, not just at creation: BuildMenu replaces the strip
        // object (language change, menu options), and a stale reference would leave these
        // icons with the previous menu.
        icon.ContextMenuStrip = _tray.ContextMenuStrip;
        icon.Text = noReading ? $"{label} --" : $"{label} {temp} °C";
        var fg = noReading ? Theme.Faint : TempTrayColor(temp);
        // the key carries the colours and the mark style, so a change in Settings shows on the next update
        var style = (TrayMarker)_settings.TempTrayMarkStyle;
        string key = $"{text}|{fg.ToArgb()}|{mark?.ToArgb()}|{style}";
        if (key == shown) return;                        // nothing to redraw
        var next = TrayIconFactory.TextIcon(text, fg, mark, style);
        icon.Icon = next;
        current?.Dispose();
        current = next;
        shown = key;
    }

    private Color TempTrayColor(int temp)
    {
        string hex = temp >= _settings.TempTrayHot ? _settings.TempTrayColorHot
                   : temp >= _settings.TempTrayWarn ? _settings.TempTrayColorWarn
                   : _settings.TempTrayColorOk;
        try { return ColorTranslator.FromHtml(hex); } catch { return Color.White; }
    }

    /// <summary>Settings changed the on/off state - drop an icon that is no longer wanted.</summary>
    private void SyncTempTrays()
    {
        if (!_settings.TempTrayCpu && _cpuTray != null)
        { _cpuTray.Visible = false; _cpuTray.Dispose(); _cpuTray = null; _cpuTrayIcon?.Dispose(); _cpuTrayIcon = null; _cpuTrayText = ""; }
        if (!_settings.TempTrayGpu && _gpuTray != null)
        { _gpuTray.Visible = false; _gpuTray.Dispose(); _gpuTray = null; _gpuTrayIcon?.Dispose(); _gpuTrayIcon = null; _gpuTrayText = ""; }
        if (!_settings.TempTraySsd && _ssdTray != null)
        { _ssdTray.Visible = false; _ssdTray.Dispose(); _ssdTray = null; _ssdTrayIcon?.Dispose(); _ssdTrayIcon = null; _ssdTrayText = ""; }
        _wheel?.SetIcons(WheelIcons());
    }

    private void OnThermalSample(HwSnapshot hw)
    {
        if (!_settings.TempAlertEnabled) return;
        int worst = Math.Max(hw.CpuTemp, hw.GpuTemp);
        if (worst < _settings.TempAlertDegrees) { _tempOverSince = null; return; }
        var now = DateTime.Now;
        _tempOverSince ??= now;
        if ((now - _tempOverSince.Value).TotalSeconds < _settings.TempAlertSeconds) return;
        if (now - _lastTempAlert < ThermalCooldown) return;
        _lastTempAlert = now;
        string text = string.Format(Lang.T("ta_alert_text"),
            hw.CpuTemp, hw.GpuTemp, _settings.TempAlertDegrees, _settings.TempAlertSeconds);
        // two channels, each the user's choice (Settings → Automation): the on-screen toast, the card
        if (_settings.TempAlertOsd) _osd.ShowProfile(OsdPrefix + Lang.T("ta_alert_title"), text, Theme.Red, minSeconds: 5);
        if (_settings.TempAlertCard) ShowThermalCard(text);
        ChangeLog.Add(ChangeSource.Thermal, text);
    }

    // (roadmap #50) The temperature card offers the two things that cool the laptop, each only
    // where it applies: Fan Boost (not on the backup path, not already on) and the Silent
    // profile (unless it is the active one). Both act as a click on the tray
    // menu would; the corner cross only closes the card. Without either, the card is the plain
    // acknowledge-only message.
    private void ShowThermalCard(string text)
    {
        bool canBoost = Writable && !Ec.OnBackupPath && !_coolerBoost;
        bool canSilent = Writable && _current != ProfileId.Silent;
        void Boost() { if (RefreshBoostState(out _) && _coolerBoost) return; SetCoolerBoostState(true); }   // unread: the call asks again and reports it
        void Silent() { if (_current != ProfileId.Silent) SetProfile(ProfileId.Silent, osd: true, ChangeSource.Thermal); }
        string title = Lang.T("ta_alert_title");
        GhostCardForm dlg =
            canBoost && canSilent ? new GhostCardForm("//THERMAL", title, text, Lang.T("ta_btn_boost"), Lang.T("ta_btn_silent"), Boost) { Quiet = true, LaterAction = Silent }
            : canBoost ? new GhostCardForm("//THERMAL", title, text, Lang.T("ta_btn_boost"), Lang.T("fw_dlg_later"), Boost) { Quiet = true }
            : canSilent ? new GhostCardForm("//THERMAL", title, text, Lang.T("ta_btn_silent"), Lang.T("fw_dlg_later"), Silent) { Quiet = true }
            : new GhostCardForm("//THERMAL", title, text, Lang.T("gen_ok"), "", () => { }) { Quiet = true };
        dlg.Show();
    }

    // ---------------- SSD temperature alert ----------------
    // Disk temperatures come from Windows storage APIs (Perf.Disks, cached 10 s), not the EC,
    // so this works on every machine including unrecognised firmware. Disk heat moves slowly
    // and one hot blip is not an alert, hence a fixed dwell instead of a second setting.
    private const int SsdAlertDwellSeconds = 30;

    private void SampleSsd()
    {
        if (!_settings.SsdAlertEnabled) { _ssdOverSince.Clear(); return; }
        if (Interlocked.Exchange(ref _ssdBusy, 1) != 0) return;
        var ui = _ui;
        Task.Run(() =>
        {
            try
            {
                // the list and the time it was read, as one object; several polls share one reading
                var reading = Perf.DisksReading();
                ui?.Post(_ => OnSsdSample(reading), null);
            }
            catch { }
            finally { Interlocked.Exchange(ref _ssdBusy, 0); }
        });
    }

    // The charge threshold can be changed behind our back: installing MSI Center resets it to 100 %
    // and the battery charges to full while our Status tile still shows the 80 % the user chose
    // (reported after a clean MSI Center install). The value is already in every hardware sample,
    // it was simply never compared with ours.
    //
    // We ADOPT the new value instead of writing ours back. Re-asserting would be two applications
    // fighting over one register in a loop - exactly what this app does not do (the profile sync
    // above adopts for the same reason). The user is told once and puts their limit back in one
    // click if they want it.
    private int _chargeReported;        // EC value already reported, so one external change = one notice
    private long _chargeWroteAt;        // Environment.TickCount64 of our own last write to the register

    private void OnChargeSample(int ecLimit)
    {
        if (!AppSettings.ChargeManaged(_settings.ChargeLimit)) return;   // we are not managing it
        if (ecLimit is < 10 or > 100) return;                            // register unreadable / not set
        if (_settings.TravelUntil != DateTime.MinValue) return;          // travel mode owns the limit for now
        // Our own writes must not come back as someone else's change. A hardware sample is taken on
        // a worker and can be READ BEFORE a write that lands while it is in flight, so the stale
        // value would arrive here right after the user moved the slider - which is exactly what the
        // first build did: setting 55 % raised an "external change" toast about ourselves.
        if (Environment.TickCount64 - _chargeWroteAt < 6000) return;
        int mine = _settings.ChargeLimit;
        if (ecLimit == mine) { _chargeReported = 0; return; }
        if (ecLimit == _chargeReported) return;                          // already said this
        _chargeReported = ecLimit;

        string text = string.Format(Lang.T("charge_ext_text"), mine, ecLimit);
        _settings.ChargeLimit = ecLimit;
        _settings.Save();
        ChangeLog.Add(ChangeSource.ExternalSync, text, $"{_device!.ChargeCtrl:X2}={(0x80 | ecLimit):X2}");
        BuildMenu();
        if (_main is { IsDisposed: false }) _main.RefreshActive();
        if (!_settings.ChargeExternalNotify) return;
        _osd.ShowProfile(OsdPrefix + Lang.T("charge_ext_title"), text, Theme.Amber);
        ShowCard("//CHARGE", Lang.T("charge_ext_title"), text);
    }

    private void OnSsdSample(Perf.DiskReading reading)
    {
        if (!_settings.SsdAlertEnabled) return;
        // The dwell is counted between READINGS of the disks, not between polls: the same reading
        // arrives with several polls (the list is refreshed every 10 s, 20 s with nothing on
        // screen), and the alert needs one taken at least 30 s after the first hot one.
        if (reading.At <= _ssdReadingAt) return;   // judged already (or an older one arriving late)
        // A gap between readings (sleep, the toggle off and on) or a query that did not answer
        // restarts the dwell - a stale start time would let a single hot blip alert instantly.
        if (!reading.Ok || (reading.At - _ssdReadingAt).TotalSeconds > 60) _ssdOverSince.Clear();
        _ssdReadingAt = reading.At;
        int limit = _settings.SsdAlertDegrees;
        // A drive is followed by Windows' own object id, so another drive of the same model that
        // took its place under the same number does not inherit its time above the limit. Without
        // an id only number, name and size are left; then any change in the set of drives starts
        // every count over, and so does a change of the limit itself.
        static string Key(Perf.DiskInfo d) => d.Uid.Length > 0 ? d.Uid : d.Index + ":" + d.Name + ":" + d.SizeGb.ToString("F0");
        string set = string.Join("|", reading.List.Select(Key).OrderBy(k => k, StringComparer.Ordinal));
        if (limit != _ssdLimitSeen || (set != _ssdSetSeen && reading.List.Any(d => d.Uid.Length == 0))) _ssdOverSince.Clear();
        _ssdLimitSeen = limit; _ssdSetSeen = set;
        // Each drive has its own dwell: one that cooled, reports no temperature or is gone from
        // this reading starts over, and two drives each hot for a moment do not add up.
        foreach (var k in _ssdOverSince.Keys.ToList())
            if (!reading.List.Any(d => d.TempC >= limit && Key(d) == k)) _ssdOverSince.Remove(k);
        string name = ""; int temp = -1;
        foreach (var d in reading.List)
        {
            if (d.TempC < limit) continue;
            if (!_ssdOverSince.TryGetValue(Key(d), out var since)) { _ssdOverSince[Key(d)] = reading.At; continue; }
            if ((reading.At - since).TotalSeconds >= SsdAlertDwellSeconds && d.TempC > temp) { temp = d.TempC; name = d.Name; }
        }
        if (temp < 0) return;
        var now = DateTime.Now;
        if (now - _lastSsdAlert < ThermalCooldown) return;
        _lastSsdAlert = now;
        string text = string.Format(Lang.T("ssd_alert_text"), name, temp, _settings.SsdAlertDegrees);
        if (_settings.SsdAlertOsd) _osd.ShowProfile(OsdPrefix + Lang.T("ssd_alert_title"), text, Theme.Red, minSeconds: 5);
        if (_settings.SsdAlertCard) ShowCard("//SSD", Lang.T("ssd_alert_title"), text);
        ChangeLog.Add(ChangeSource.Thermal, text);
    }

    // ---------------- disk write alert ----------------
    // The engine (Core/DiskWrites.cs) compares every program's writes of the last hour and of
    // today with the two limits, once a minute while files are tracked, and reports one program
    // (or, where the program is not known, one folder) at most once a day. A third limit is for a
    // whole disk, everything written to it today; it needs no tracking. Here the report becomes
    // what the user chose in Settings → Automation: the on-screen message, the card, and always a
    // line in the change history. Nothing is stopped and nothing leaves the computer.
    private void ApplyDiskAlert() =>
        DiskWrites.SetAlert(_settings.DiskAlertEnabled, _settings.DiskAlertHourGb * 1_000_000_000L, _settings.DiskAlertDayGb * 1_000_000_000L, _settings.DiskAlertSkip, _settings.DiskAlertDiskGb * 1_000_000_000L);

    private void OnWriteAlert(DiskWrites.WriteAlert a)
    {
        if (!_settings.DiskAlertEnabled) return;
        if (a.DiskLimit > 0 ? _settings.DiskAlertDiskGb == 0 : DiskWrites.AlertSkipped(_settings.DiskAlertSkip, a.Subject, a.Folder)) return;   // put on the list since the engine looked
        // a report about the day that has just ended says so everywhere: its sentence speaks of "today"
        var at = a.At ?? DateTime.Now;
        string when = DiskAlertWhen(at), text = (when.Length > 0 ? when + "  ·  " : "") + StatusPage.DiskAlertText(a);
        if (_settings.DiskAlertOsd) _osd.ShowProfile(OsdPrefix + Lang.T("da_title"), text, Theme.Amber, minSeconds: 5);
        if (_settings.DiskAlertCard)
        {
            _diskAlertWaiting.Enqueue((a, at));
            ShowNextDiskAlertCard();
        }
        ChangeLog.Add(ChangeSource.Disk, text, a.Path.Length > 1 ? a.Path : "");
    }

    // One card of the disk write alert at a time. Alerts can follow each other a minute apart (the
    // alert switched on late in a day of heavy writing), and cards opened at the same spot would
    // lie on top of each other, the first one hidden. A card that waited says the time of its alert,
    // and its date when it waited past midnight.
    private readonly Queue<(DiskWrites.WriteAlert Alert, DateTime At)> _diskAlertWaiting = new();
    private GhostCardForm? _diskAlertCard;

    /// <summary>The time an alert is about, when that is not now, with its date when that day is over: its sentence speaks of "today" as it was then. "" = now.</summary>
    private static string DiskAlertWhen(DateTime at) =>
        at.Date != DateTime.Today ? at.ToString("dd.MM.yyyy") + ", " + at.ToShortTimeString() : (DateTime.Now - at).TotalMinutes >= 2 ? at.ToShortTimeString() : "";

    private void ShowNextDiskAlertCard()
    {
        if (_diskAlertCard is { IsDisposed: false }) return;
        while (_diskAlertWaiting.Count > 0)
        {
            var (a, at) = _diskAlertWaiting.Dequeue();
            if (!_settings.DiskAlertEnabled || !_settings.DiskAlertCard) { _diskAlertWaiting.Clear(); return; }   // switched off while cards waited
            if (a.DiskLimit > 0 ? _settings.DiskAlertDiskGb == 0 : DiskWrites.AlertSkipped(_settings.DiskAlertSkip, a.Subject, a.Folder)) continue;   // put on the list, or the limit switched off, while it waited
            // the card names the file written to most, opens the list, or puts the program on the list of exceptions
            void Details() { OpenMain(MainTab.Status); if (_main is { IsDisposed: false }) _main.ShowStatusDisks(); }
            void Second() { if (a.DiskLimit > 0) OpenDiskAlertSettings(); else SkipDiskAlert(a.Subject, a.Folder); }
            var card = StatusPage.DiskAlertCard(a, Details, Second, DiskAlertWhen(at));
            _diskAlertCard = card;
            // the next card comes once this one's closing is over, not from inside it
            card.FormClosed += (_, _) => { _diskAlertCard = null; (_ui ?? SynchronizationContext.Current)?.Post(_ => ShowNextDiskAlertCard(), null); };
            card.Show();
            return;
        }
    }

    private void OpenDiskAlertSettings() { OpenMain(MainTab.Settings); _main!.FocusDiskAlert(); }

    // ---------------- the weekly summary of the disks (roadmap #Z13) ----------------
    // Once for every calendar week that ended, when the user turned it on: from the figures the
    // engine has already counted, nothing is read for it. It comes a while after the start, not on
    // top of a game or another full-screen program, and not behind an alert's card.
    private long _diskWeekNext = Environment.TickCount64 + 120_000;

    [System.Runtime.InteropServices.DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Windows says a full-screen program, a presentation or the locked screen is in front (1 to 4), so a card would land on it.</summary>
    private static bool ScreenTaken() => SHQueryUserNotificationState(out int state) == 0 && state is >= 1 and <= 4;

    private void CheckDiskWeek()
    {
        if (!_settings.DiskWeekCard || Environment.TickCount64 < _diskWeekNext) return;
        _diskWeekNext = Environment.TickCount64 + 60_000;
        var monday = DiskWrites.LastWeek();
        if (_settings.DiskWeekShown == DiskWrites.DayKey(monday) || _diskAlertCard is { IsDisposed: false } || ScreenTaken()) return;
        if (DiskWrites.HistoryHold.Length > 0) return;   // the history could not be read in this run: the card waits for a run that can
        try { ShowDiskWeek(monday, asked: false); }
        catch (Exception ex)
        {
            // the card is not on the screen: the week is not marked as shown, and the card comes in ten minutes
            _diskWeekNext = Environment.TickCount64 + 600_000;
            AppLifecycle.Note("the weekly disk card could not be opened, tried again in ten minutes: " + ex.Message);
        }
    }

    private Form? _diskWeekCard;   // the one on the screen: asked for again, it is replaced and not joined by a second

    /// <param name="asked">Opened from Settings or Status → Disks: a week without figures gets a card that says so, and there is nothing to switch off on it.</param>
    private void ShowDiskWeek(DateTime monday, bool asked)
    {
        var (disks, programs) = DiskWrites.Week(monday, 3);
        void Shown() { _settings.DiskWeekShown = DiskWrites.DayKey(monday); _settings.Save(); }
        if (!asked && disks.Count == 0) { Shown(); return; }   // nothing to show for that week
        if (_diskWeekCard is { IsDisposed: false } open) open.Close();
        if (disks.Count == 0)
        {
            var none = new StatusPage.DiskCard(Lang.T("dwk_title"), Lang.T("dwk_none"));
            _diskWeekCard = none;
            none.Show();
            none.Activate();
            return;
        }
        void Details() { OpenMain(MainTab.Status); if (_main is { IsDisposed: false }) _main.ShowStatusDisks(); }
        void Stop()
        {
            _settings.DiskWeekCard = false;
            _settings.Save();
            if (_main is { IsDisposed: false }) _main.RefreshActive();
        }
        var card = new DiskWeekForm(monday, disks, programs, _settings.DiskTrackFiles, Details, asked ? null : Stop);
        _diskWeekCard = card;
        card.Show();
        if (asked) { card.Activate(); return; }
        // it counts as shown only once it is on the screen
        if (card is { Visible: true, Drawn: true }) { Shown(); return; }
        _diskWeekCard = null;
        card.Dispose();
        throw new InvalidOperationException("Windows did not draw it");
    }

    /// <summary>Puts a program (by name) or a folder (by path) on the list the disk write alert leaves alone.</summary>
    private void SkipDiskAlert(string subject, bool folder)
    {
        if (DiskWrites.AlertSkipped(_settings.DiskAlertSkip, subject, folder)) return;
        _settings.DiskAlertSkip.Add(subject);
        _settings.Save();
        ApplyDiskAlert();
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    // ---------------- display refresh-rate switch (AC/battery, discussion #18) ----------------
    // Pure Windows display API (no EC write), so this runs OUTSIDE the Writable gates and works
    // on every model, including unrecognised firmware.
    private void ApplyRefreshForPower(PowerLineStatus power)
    {
        if (!_settings.RefreshSwitchEnabled || power == PowerLineStatus.Unknown) return;
        int hz = power == PowerLineStatus.Online ? _settings.RefreshOnAC : _settings.RefreshOnBattery;
        if (hz <= 0) return;
        int before = Display.Current();
        if (before == hz) return;
        if (!Display.SetRefresh(hz)) return;
        ChangeLog.Add(ChangeSource.Display, $"{before} Hz → {hz} Hz");
        _osd.ShowProfile(OsdPrefix + Lang.T("ref_title"), $"{before} Hz → {hz} Hz", Theme.Accent);
    }

    // (#15) Tray tooltip carries Windows' battery-time estimate while discharging.
    // NotifyIcon.Text throws above 127 chars, so the suffix is appended defensively.
    private string _trayBase = "GhostDeck";

    private void UpdateTrayText()
    {
        string text = _trayBase;
        // runs on the window thread from every poll: the cached estimate, refreshed on a worker
        if (Perf.BatteryMinutesLeftCached() is int m and > 0)
        {
            string t = $"{text} · ~{m / 60} h {m % 60:00} min";
            if (t.Length <= 127) text = t;
        }
        if (_tray.Text != text) _tray.Text = text;
    }

    // ---------------- poll: auto-switch + external sync ----------------
    // ---------------- scene schedule + battery rules ----------------
    // Both engines are EDGE-triggered: they act on transitions (a window begins, a threshold
    // is crossed), never continuously - so a manual change in between is always respected.

    private ScheduleRule? ActiveScheduleRule(DateTime now)
    {
        if (!_settings.ScheduleEnabled) return null;
        foreach (var r in _settings.Schedules)          // list order = priority on overlap
            if (r.Enabled && r.ActiveAt(now)) return r;
        return null;
    }

    // applyNow = startup: apply the currently active window even without a transition.
    private void CheckSchedule(bool applyNow = false)
    {
        var r = ActiveScheduleRule(DateTime.Now);
        string id = r?.Id ?? "";
        string prev = _lastScheduleRule ?? "";
        _lastScheduleRule = id;
        if (id.Length == 0 || (!applyNow && id == prev)) return;
        var sc = _settings.Scenes.FirstOrDefault(s => s.Id.Equals(r!.SceneId, StringComparison.OrdinalIgnoreCase));
        if (sc == null || !AutoWritable) return;        // automatic write - firmware guard applies
        _scheduleFiredAt = Environment.TickCount64;
        ChangeLog.Add(ChangeSource.Schedule, string.Format(Lang.T("log_schedule"), sc.Name, r!.Start, r.End));
        ApplyScene(sc, ChangeSource.Schedule);
    }

    private void CheckBatteryRules()
    {
        if (!_settings.BattRulesEnabled) return;   // master switch for the whole feature
        if (!_settings.BattLowEnabled && !_settings.BattHighEnabled) return;
        var ps = SystemInformation.PowerStatus;
        if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0) return;
        if (ps.BatteryLifePercent is not (>= 0f and <= 1f)) return;
        int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
        bool online = ps.PowerLineStatus == PowerLineStatus.Online;
        int prev = _lastBattPct;
        _lastBattPct = pct;
        if (prev < 0) return;   // first sample is the baseline

        // re-arm once the level moves 3 pp past the threshold again
        if (_battLowFired && pct >= _settings.BattLowPct + 3) _battLowFired = false;
        if (_battHighFired && pct <= _settings.BattHighPct - 3) _battHighFired = false;

        if (_settings.BattLowEnabled && !online && !_battLowFired
            && prev > _settings.BattLowPct && pct <= _settings.BattLowPct)
        {
            _battLowFired = true;
            _battFiredAt = Environment.TickCount64;
            _battFired = (true, _settings.BattLowPct, _settings.BattLowAction);
            ChangeLog.Add(ChangeSource.Battery, string.Format(Lang.T("log_batt_low"), pct, _settings.BattLowPct));
            RunBatteryAction(_settings.BattLowAction);
        }
        else if (_settings.BattHighEnabled && online && !_battHighFired
            && prev < _settings.BattHighPct && pct >= _settings.BattHighPct)
        {
            _battHighFired = true;
            _battFiredAt = Environment.TickCount64;
            _battFired = (false, _settings.BattHighPct, _settings.BattHighAction);
            ChangeLog.Add(ChangeSource.Battery, string.Format(Lang.T("log_batt_high"), pct, _settings.BattHighPct));
            RunBatteryAction(_settings.BattHighAction);
        }
    }

    // ---------------- automation pause (roadmap #75) ----------------
    // The scene schedule and the battery rules do nothing until a chosen moment and come back on
    // their own: "on holiday until the 24th" without switching every rule off and on again. The
    // AC / battery profile switch, the alerts and travel mode are not part of it.
    private bool AutomationPaused => _settings.AutomationPausedUntil > DateTime.Now;

    private static string PauseStamp(DateTime t) => t.ToShortDateString() + " " + t.ToShortTimeString();

    private void SetAutomationPause(DateTime until)
    {
        if (until > DateTime.Now)
        {
            _settings.AutomationPausedUntil = until;
            _settings.Save();
            ChangeLog.Add(ChangeSource.Schedule, string.Format(Lang.T("log_ap_on"), PauseStamp(until)));
        }
        else if (_settings.AutomationPausedUntil != DateTime.MinValue) EndAutomationPause(byUser: true);
    }

    private void EndAutomationPause(bool byUser)
    {
        _settings.AutomationPausedUntil = DateTime.MinValue;
        _settings.Save();
        _lastBattPct = -1;   // the battery rules take a fresh baseline: a threshold crossed during the pause does not fire late
        ChangeLog.Add(ChangeSource.Schedule, Lang.T("log_ap_end"));
        if (!byUser) ShowCard("//AUTOMATION", Lang.T("ap_grp"), Lang.T("log_ap_end"));
        CheckSchedule(applyNow: true);   // the schedule window that is running now comes into force, as at startup
        if (_main is { IsDisposed: false }) _main.RefreshActive();
    }

    private void CheckAutomationPause()
    {
        if (_settings.AutomationPausedUntil != DateTime.MinValue && DateTime.Now >= _settings.AutomationPausedUntil)
            EndAutomationPause(byUser: false);
    }

    private void RunBatteryAction(string action)
    {
        if (!AutoWritable) return;                      // automatic write - firmware guard applies
        try
        {
            if (action.StartsWith("S:", StringComparison.OrdinalIgnoreCase))
            {
                var sc = _settings.Scenes.FirstOrDefault(s => s.Id.Equals(action[2..], StringComparison.OrdinalIgnoreCase));
                if (sc != null) ApplyScene(sc, ChangeSource.Battery);
            }
            else if (action.StartsWith("P:", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<ProfileId>(action[2..], out var pid))
                SetProfile(pid, osd: true, ChangeSource.Battery);
        }
        catch { }
    }

    private void Poll()
    {
        // Windows is going down: WMI already refuses every call, so stop polling the EC for good.
        if (AppLifecycle.ShuttingDown) { _poll.Stop(); return; }

        Perf.NothingShown = !AnythingShown;   // the disk list is asked for less often then
        SampleHw();   // reads only; also works on non-writable (Experimental locked) models
        SampleSsd();  // reads only; storage APIs, so it works even on unrecognised firmware
        UpdateTrayText();   // battery-time suffix follows discharge state (#15)
        DrainPendingDb();   // a swap parked by a busy EC write or an open curve editor

        // A composed EC operation owns the controller. The tray's own writes hold this scope inside
        // one synchronous UI-thread call, so the only thing that can be in flight when the timer
        // ticks is a long run like the power test - and during one, the automatic engines below
        // would fight it and the re-detection would report its phases as external changes.
        if (_ecBusy > 0) return;

        // Power-transition actions live BEFORE the Writable gate: the refresh-rate switch is
        // not an EC write and must work on every machine. Profile auto-switch keeps its gates.
        var power = SystemInformation.PowerStatus.PowerLineStatus;
        if (power != PowerLineStatus.Unknown && power != _lastPower)
        {
            ApplyRefreshForPower(power);
            if (AutoWritable && _settings.AutoSwitchEnabled) ApplyForPower(power, osd: true);
            _lastPower = power;
            // a graphics mode switch starts on the power adapter only: the card, the bar and the widget follow
            if (GpuSwitchHub.Last != null) GpuSwitchHub.Refresh();
        }

        CheckDiskWeek();       // a week is over -> the disks' summary card, when it is turned on
        CheckTravelMode();     // travel date passed -> previous charge limit comes back
        CheckAutomationPause();   // pause time passed -> the two engines below act again
        if (!AutomationPaused)
        {
            CheckBatteryRules();   // both engines gate their own writes (AutoWritable inside)
            if (Environment.TickCount64 >= _scheduleHoldUntil) CheckSchedule();
        }

        if (Ec.OnBackupPath)
        {
            // No Fan Boost or webcam register on this path: the one thing to follow is the
            // profile the hardware reports (the vendor's own software may switch it).
            try { SyncProfileFromEc(); } catch { }
            return;
        }
        if (!Writable) return;

        try
        {
            // Cooler Boost may be toggled elsewhere (or cleared by the firmware) — keep the menu in sync.
            // These reads only follow a state; inside Ec.Shared they ride on a hardware read another
            // reader made in the last seconds instead of asking again.
            int age = AnythingShown ? Ec.SharedMs : HiddenStateMs;
            bool cb;
            using (Ec.Shared(age)) cb = Ec.GetCoolerBoost(_device!);
            // (#172) Turned on by the laptop's own fan key or by MSI's app: the auto-off timer is the
            // user's rule for Fan Boost as such, so it starts here too (and stops when it goes off).
            TakeUpBoost(cb);

            // (#27) The Fn camera key flips the same EC bit — keep the Scenarios brick in sync.
            if (_webcamSupported)
            {
                bool wc;
                using (Ec.Shared(age)) wc = Ec.GetWebcam();
                if (wc != _webcamOn) { _webcamOn = wc; if (_main is { IsDisposed: false }) _main.RefreshActive(); }
            }

            SyncProfileFromEc();
        }
        catch { }
    }

    private void SyncProfileFromEc()
    {
        ProfileId actual;
        byte fanNow = 0;
        using (Ec.Shared(AnythingShown ? Ec.SharedMs : HiddenStateMs))
        {
            // While a custom fan curve runs (Advanced fan mode) the fan byte no longer tells
            // Silent from Balanced, so don't re-detect — keep the profile the user chose.
            if (Ec.ReadByte(_device!.FanMode) == 0x8D) return;
            actual = Ec.GetCurrent(_device!);
        }
        if (actual != _current)
        {
            // A change is taken up only when the hardware says so NOW: the bytes above may be of
            // different ages (one refreshed by another reader, the other remembered), and a profile
            // put together from an old half and a new half would be logged as a change that never was.
            // Both bytes in one go, and a read that fails is no answer: "Balanced" standing in for
            // a failed read would be logged as a change.
            using (Ec.Fresh())
                if (!Ec.TryGetCurrent(_device!, out actual, out fanNow) || fanNow == 0x8D) return;
        }
        if (actual != _current)
        {
            ChangeLog.Add(ChangeSource.ExternalSync,
                string.Format(Lang.T("log_external"), Profiles.Get(_current).Label, Profiles.Get(actual).Label));
            _current = actual;
            _profileSince = DateTime.Now;
            // Another program changed the profile during a boost: the fans go to that profile after it.
            // The mode it wrote is the one to go back to, whatever GhostDeck itself wrote before.
            _fanBeforeBoost = _coolerBoost ? fanNow : null;
            if (_coolerBoost) _fanBoostMark = Ec.WritesTo(_device!.FanMode);
            UpdateUi(actual);
        }
    }

    private ProfileId? ProfileForPower(PowerLineStatus power) =>
        Enum.TryParse<ProfileId>(power == PowerLineStatus.Online ? _settings.ProfileOnAC : _settings.ProfileOnBattery, out var id) ? id : null;

    private void ApplyForPower(PowerLineStatus power, bool osd)
    {
        if (ProfileForPower(power) is { } id) SetProfile(id, osd, ChangeSource.AutoAc);
    }

    private void ExitApp()
    {
        // from here on a failed save opens no card: the listener is gone and a message already posted is dropped
        _closing = true;
        if (_onSaveFailed != null) { AppSettings.SaveFailed -= _onSaveFailed; _onSaveFailed = null; }
        if (_saveCard is { IsDisposed: false } saveCard) { _saveCard = null; saveCard.Close(); }
        _poll.Stop();
        _monitorTimer?.Stop();
        // A power test and the two fan tests restore the controller on a background thread; ExitThread
        // would kill it mid-sequence, so give that restore a bounded chance to finish first.
        bool free = _main is not { IsDisposed: false } open || open.StopTests(wait: true);
        // Same for a path test: cancel it and let its restore run before the process goes.
        if (_bptTask is { IsCompleted: false }) { try { _bptCts?.Cancel(); free &= _bptTask.Wait(8000); } catch { } }
        // A scene that came on with a game goes back now: nobody is left to do it later. After the
        // tests, so that their restore does not land on top of it.
        EndGamesForExit(free);
        DisarmProbeRetry();
        EndOwnTrialForExit();   // GhostDeck's own description, put back at this start and not proven yet, does not stay behind
        _wheelTimer?.Stop();
        _wheel?.Dispose();
        _winLock.Dispose();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnMonitorsChanged;
        FpsMonitor.Shutdown();   // stop the ETW session (also flushes an open game session)
        DiskWrites.Stop();       // its kernel session must not outlive the app; the history file is written here
        _tray.Visible = false;
        _hotkeys.Dispose();
        _main?.Close();
        _overlay?.Close();
        _crosshair?.Close();
        _report?.Close();
        _osd.Dispose();
        if (_cpuTray != null) { _cpuTray.Visible = false; _cpuTray.Dispose(); }
        if (_gpuTray != null) { _gpuTray.Visible = false; _gpuTray.Dispose(); }
        if (_ssdTray != null) { _ssdTray.Visible = false; _ssdTray.Dispose(); }
        _cpuTrayIcon?.Dispose(); _gpuTrayIcon?.Dispose(); _ssdTrayIcon?.Dispose();
        _tray.Dispose();
        _currentIcon?.Dispose();
        ExitThread();
    }
}
