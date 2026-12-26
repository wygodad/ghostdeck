namespace GhostDeck;

/// <summary>Which graphics switch the laptop reports. Only the three-mode one is ever written.</summary>
public enum GpuFamily
{
    None,
    ThreeMode,      // the firmware variable carries bit 4 of byte 5
    TwoModeOlder,   // no such bit; Get_Device(1) reports the older two-mode switch (read only here)
}

/// <summary>Why a switch cannot start. Each one is decided before anything is written.</summary>
public enum GpuBlock
{
    None,
    NoVariable,        // the firmware variable cannot be read
    ShortVariable,     // it does not reach byte 5
    NoSwitch,          // bit 4 is clear
    UnknownMode,       // mode value 3 in the variable
    ModeNotOffered,    // the firmware does not offer the mode asked for
    JournalOpen,       // an earlier switch has not been settled
    Pending,           // the variable already asks for another mode
    NoEndpoint,        // no instance of the method interface answers with version 2 or later
    ApFailed,          // Get_AP did not answer
    ReadyAlreadySet,   // the firmware says a request is already taken
    NoAc,              // on battery
    JournalWrite,      // the journal could not be put on the disk
    VarChanged,        // another program changed the variable between the first read and the write: nothing was written
}

public sealed record GpuStatus(
    GpuFamily Family,
    GpuVarState? Var,
    int VarLength,
    uint VarAttributes,
    string VarHead,                 // bytes 0-7 as hex, for the report
    GpuEndpoint? Endpoint,
    bool ApGood,
    byte ApByte,
    IReadOnlyList<GpuMode> Modes,
    GpuBlock Block,
    string? Detail,
    bool? OlderDiscrete)
{
    public bool CanSwitch => Family == GpuFamily.ThreeMode && Block == GpuBlock.None;
    /// <summary>
    /// Whether a mode can be picked: also on battery, where the question before the switch says
    /// that the power adapter is missing and does not let the switch start. A greyed tile would
    /// say nothing about why.
    /// </summary>
    public bool CanPick => Family == GpuFamily.ThreeMode && Block is GpuBlock.None or GpuBlock.NoAc;
}

public enum GpuResult
{
    AlreadyThere,          // the laptop is in that mode and nothing else is asked for
    Blocked,               // not started; see Block
    NothingChanged,        // stopped before the trigger, the variable is as it was
    PutBack,               // stopped before the trigger, the earlier request was put back and read back
    PutBackFailed,         // stopped before the trigger, putting it back did not verify
    PossiblyArmed,         // the trigger was sent, no answer came and the firmware does not show it taken
    ArmedNotReady,         // the trigger was accepted, the firmware did not report ready in time
    ArmedVarChanged,       // armed, then another program changed the variable; no shutdown
    ArmedShutdownFailed,   // armed and ready, Windows did not start the shutdown
    ShutdownRequested,     // all done, Windows is shutting down
    Stayed,                // "stay in the current mode": no request is waiting any more
    StayFailed,            // "stay": the request could not be withdrawn, nothing was sent to the firmware
    StayNotConfirmed,      // "stay": the request for the present mode was sent, the firmware did not confirm it
    PutBackForeign,        // stopped before the trigger; the variable holds a state another program wrote, so nothing more was written
    ArmedWakeUnconfirmed,  // armed and ready, the wake request was not confirmed: no shutdown, the owner shuts down
    ArmedJournalFailed,    // armed, then a step could not be put on the disk: stopped there, nothing more was sent
    OtherSignal,           // before the trigger the laptop reported a request taken (another program's signal): nothing sent, nothing put back
    ArmedVarUnread,        // armed, then the variable could not be read; no shutdown
    ResultNotRecorded,     // "stay": the last switch worked and its result is not in the history yet; nothing was changed
}

public sealed record GpuOutcome(GpuResult Result, GpuBlock Block = GpuBlock.None, string? Detail = null, bool WakeUnconfirmed = false,
                                GpuMode? From = null)
{
    /// <summary>The firmware may hold the request: nothing is put back and nothing is sent again.</summary>
    public bool PastTrigger => Result is GpuResult.PossiblyArmed or GpuResult.ArmedNotReady
        or GpuResult.ArmedVarChanged or GpuResult.ArmedShutdownFailed or GpuResult.ShutdownRequested or GpuResult.StayNotConfirmed
        or GpuResult.ArmedWakeUnconfirmed or GpuResult.ArmedJournalFailed or GpuResult.OtherSignal or GpuResult.ArmedVarUnread;

    /// <summary>"Stay": a request that was waiting has been taken back (and not merely found gone).</summary>
    public bool Withdrew { get; init; }

    /// <summary>
    /// "Stay": the switch of this program whose request was taken back, when it was one (the
    /// history enters it as cancelled). A request another program had written is not one.
    /// </summary>
    public (DateTime StartedUtc, GpuMode From, GpuMode To)? WithdrawnSwitch { get; init; }

    /// <summary>Why it stopped, the same word the journal keeps.</summary>
    public GpuStop Stop { get; init; }
}

public enum GpuBoot
{
    Nothing,                     // no journal
    Verified,                    // the laptop started in the mode asked for
    InterruptedNothingChanged,   // stopped before the trigger and no request is left
    InterruptedPending,          // stopped before the trigger with the request still in the variable
    NotApplied,                  // past the trigger, the laptop is still in the old mode and the request stands
    Mismatch,                    // past the trigger, the variable shows something else
    Unreadable,                  // the journal file cannot be read
    CannotRead,                  // the variable cannot be read right now: nothing is decided, the journal stays
    StayHeld,                    // a withdrawal: the laptop is in the mode it was to stay in and nothing is asked for
    StayOpen,                    // a withdrawal that is not settled: a request is (again) in the variable
}

public sealed record GpuBootReport(GpuBoot Kind, GpuJournal? Journal = null, GpuVarState? Var = null);

/// <summary>
/// The graphics mode switch as the vendor's software does it: the mode goes into the firmware
/// variable, the trigger register is written from the Get_AP answer, the firmware reports ready,
/// the wake register is written and Windows shuts down; the laptop then starts by itself in the
/// new mode. The trigger is the point of no return. Before it, any failure puts the earlier
/// request back. From it on, nothing is put back and nothing is sent a second time: the caller
/// is told exactly how far it got.
/// </summary>
public sealed class GpuSwitchService
{
    public const int ReadyStepMs = 250;
    public const int ReadyTimeoutMs = 5000;

    private readonly IGpuVarPort _var;
    private readonly IGpuAcpiPort _acpi;
    private readonly IGpuPowerPort _power;
    private readonly IGpuJournalPort _journal;
    private readonly Action<int> _sleep;
    private readonly Func<string> _firmware;

    public GpuSwitchService(IGpuVarPort variable, IGpuAcpiPort acpi, IGpuPowerPort power, IGpuJournalPort journal,
                            Action<int>? sleep = null, Func<string>? firmware = null)
    {
        _var = variable;
        _acpi = acpi;
        _power = power;
        _journal = journal;
        _sleep = sleep ?? Thread.Sleep;
        _firmware = firmware ?? (() => "");
    }

    /// <summary>Everything the laptop says about its graphics switch. Reads only.</summary>
    public GpuStatus Status()
    {
        var v = _var.Read(out string? varError);
        var state = GpuSwitchCodec.Decode(v?.Data);
        var ep = _acpi.Find(out string? epError);
        GpuAcpiAnswer ap = ep != null ? _acpi.GetAp() : default;

        var family = GpuFamily.None;
        bool? olderDiscrete = null;
        if (state is { NewSwitch: true }) family = GpuFamily.ThreeMode;
        else if (ep != null)
        {
            var dev = _acpi.GetDevice();
            if (dev.Good && (dev.Data(1) & 0x40) != 0)
            {
                family = GpuFamily.TwoModeOlder;
                olderDiscrete = (dev.Data(0) & 0x40) != 0;
            }
        }

        var modes = state is { NewSwitch: true, Known: true } known ? known.Modes() : new List<GpuMode>();

        GpuBlock block;
        string? detail = null;
        if (v == null) { block = GpuBlock.NoVariable; detail = varError; }
        else if (state == null) block = GpuBlock.ShortVariable;
        else if (!state.Value.NewSwitch) block = GpuBlock.NoSwitch;
        else if (!state.Value.Known) block = GpuBlock.UnknownMode;
        else if (_journal.Load() != null) block = GpuBlock.JournalOpen;
        else if (ep == null) { block = GpuBlock.NoEndpoint; detail = epError; }
        else if (!ap.Good) { block = GpuBlock.ApFailed; detail = ap.Error; }
        else if (state.Value.Pending) block = GpuBlock.Pending;
        else if (GpuSwitchCodec.Ready(ap.Data(1))) block = GpuBlock.ReadyAlreadySet;
        else if (!_power.OnAc()) block = GpuBlock.NoAc;   // a switch refuses on battery, so "ready" would not be true
        else block = GpuBlock.None;

        string head = v == null ? "" : GpuSwitchCodec.Hex(v.Data.AsSpan(0, Math.Min(8, v.Data.Length)).ToArray());
        return new GpuStatus(family, state, v?.Data.Length ?? 0, v?.Attributes ?? 0, head, ep,
                             ap.Good, ap.Data(1), modes, block, detail, olderDiscrete);
    }

    /// <summary>
    /// One whole switch to <paramref name="target"/>, ending in the shutdown of Windows. The
    /// caller has the user's confirmation and holds the EC lock for the whole call.
    /// </summary>
    public GpuOutcome Switch(GpuMode target)
    {
        var outcome = SwitchCore(target, out GpuMode? from);
        return outcome with { From = from };   // the mode the laptop was in, once the variable had been read
    }

    private GpuOutcome SwitchCore(GpuMode target, out GpuMode? from)
    {
        from = null;
        // ---- nothing is written in this part ----
        if (_journal.Load() != null) return Blocked(GpuBlock.JournalOpen);

        var before = _var.Read(out string? error);
        if (before == null) return Blocked(GpuBlock.NoVariable, error);
        var decoded = GpuSwitchCodec.Decode(before.Data);
        if (decoded == null) return Blocked(GpuBlock.ShortVariable);
        var state = decoded.Value;
        if (!state.NewSwitch) return Blocked(GpuBlock.NoSwitch);
        if (!state.Known) return Blocked(GpuBlock.UnknownMode);
        from = state.Current;
        if ((byte)target > 2 || !state.Offers(target)) return Blocked(GpuBlock.ModeNotOffered);
        if (state.Pending) return Blocked(GpuBlock.Pending);
        if (state.Current == target) return new GpuOutcome(GpuResult.AlreadyThere);
        if (!_power.OnAc()) return Blocked(GpuBlock.NoAc);

        var endpoint = _acpi.Find(out error);
        if (endpoint == null) return Blocked(GpuBlock.NoEndpoint, error);
        var ap = _acpi.GetAp();
        if (!ap.Good) return Blocked(GpuBlock.ApFailed, ap.Error);
        if (GpuSwitchCodec.Ready(ap.Data(1))) return Blocked(GpuBlock.ReadyAlreadySet);

        var staged = new GpuFirmwareVar(GpuSwitchCodec.Stage(before.Data, target), before.Attributes);   // made again from a fresh read before the write
        var journal = new GpuJournal
        {
            StartedUtc = DateTime.UtcNow,
            Firmware = _firmware(),
            From = state.Current,
            To = target,
            VarBefore = GpuSwitchCodec.Hex(before.Data),
            VarTarget = GpuSwitchCodec.Hex(staged.Data),
            Attributes = before.Attributes,
            Instance = endpoint.Instance,
            Wmi = endpoint.Major + "." + endpoint.Minor,
            Stage = GpuStage.Prepared,
        };
        if (!_journal.Save(journal)) return Blocked(GpuBlock.JournalWrite);

        // ---- the variable: can be put back ----
        int earlier = state.RequestedRaw;
        if (!Step(journal, GpuStage.VarWriteStarting))
        {
            _journal.Clear();
            return Blocked(GpuBlock.JournalWrite);
        }
        // The variable once more, straight before it is written. The interface was asked and the
        // journal put on the disk since the first read, and another program (the vendor's own, for
        // one) may have written meanwhile. What is written is made from this fresh read, so nothing
        // of theirs goes back to an older value; a change in the mode byte, the length or the
        // attributes stops the switch with nothing written. No lock exists between programs: the
        // window is made as short as it can be, it cannot be closed.
        var fresh = _var.Read(out string? freshError);
        if (fresh == null)
        {
            // not read is not "changed": nothing is said about another program here
            _journal.Clear();
            return Blocked(GpuBlock.NoVariable, freshError ?? "the variable could not be read again");
        }
        if (fresh.Attributes != before.Attributes || fresh.Data.Length != before.Data.Length
            || fresh.Data[GpuSwitchCodec.ModeByte] != before.Data[GpuSwitchCodec.ModeByte])
        {
            _journal.Clear();
            return Blocked(GpuBlock.VarChanged, "another program changed the variable");
        }
        if (!_power.OnAc()) { _journal.Clear(); return Blocked(GpuBlock.NoAc); }
        staged = new GpuFirmwareVar(GpuSwitchCodec.Stage(fresh.Data, target), fresh.Attributes);
        journal.VarBefore = GpuSwitchCodec.Hex(fresh.Data);
        journal.VarTarget = GpuSwitchCodec.Hex(staged.Data);
        _var.Write(staged, out string? writeError);
        var back = _var.Read(out _);
        if (!staged.Same(back))
        {
            if (fresh.Same(back))
            {
                _journal.Clear();
                return new GpuOutcome(GpuResult.NothingChanged, Detail: writeError ?? "the firmware did not keep the new value");
            }
            return PutBack(journal, earlier, staged, back == null ? "the variable could not be read back" : "the variable read back differs from what was written");
        }
        if (!Step(journal, GpuStage.VarWritten)) return PutBack(journal, earlier, staged, "the journal could not be saved");

        // Before the trigger: the firmware's state once more.
        ap = _acpi.GetAp();
        if (!ap.Good) return PutBack(journal, earlier, staged, "Get_AP stopped answering");
        if (GpuSwitchCodec.Ready(ap.Data(1)))
        {
            // The laptop says a request was taken, and none was sent from here: another program's
            // signal fell between the first look and this one. If it fell after the write above,
            // the laptop holds the very mode asked for here. Nothing is sent and nothing is put
            // back (the variable going back would not take the request out of the laptop). The
            // journal stands as past the signal, so every later look treats the request as one
            // the laptop may hold.
            return Stopped(journal, GpuStage.TriggerAboutToSend, GpuStop.OtherSignal, GpuResult.OtherSignal,
                           "the laptop reported a request before the signal was sent");
        }

        byte trigger = GpuSwitchCodec.TriggerValue(ap.Data(1));
        journal.Trigger = trigger.ToString("X2");
        if (!Step(journal, GpuStage.TriggerAboutToSend)) return PutBack(journal, earlier, staged, "the journal could not be saved");

        // The last looks come after the journal is on the disk (that write takes its time) and
        // straight before the trigger: the power adapter, then the variable. So the trigger goes
        // out on mains power, for the request that was checked and for no other.
        if (!_power.OnAc())
        {
            Step(journal, GpuStage.VarWritten);   // nothing was sent: the journal says so again
            return PutBack(journal, earlier, staged, "the power adapter was disconnected");
        }
        var last = _var.Read(out _);
        if (!staged.Same(last))
        {
            Step(journal, GpuStage.VarWritten);
            return PutBack(journal, earlier, staged, last == null ? "the variable could not be read" : "another program changed the variable");
        }

        // ---- the trigger: sent once ----
        var sent = _acpi.SetData(GpuSwitchCodec.TriggerRegister, trigger, out string? detail);
        if (sent == GpuWrite.Refused)
        {
            // The firmware said no, so the journal goes back to before the trigger: should putting
            // the request back fail now, it can still be done at the next start.
            Step(journal, GpuStage.VarWritten);
            return PutBack(journal, earlier, staged, detail ?? "the firmware refused the trigger");
        }
        if (sent == GpuWrite.Confirmed) Step(journal, GpuStage.TriggerConfirmed);

        // ---- from here nothing is put back and nothing is sent again ----
        bool ready = false;
        for (int waited = 0; waited < ReadyTimeoutMs && !ready; waited += ReadyStepMs)
        {
            _sleep(ReadyStepMs);
            var now = _acpi.GetAp();
            ready = now.Good && GpuSwitchCodec.Ready(now.Data(1));
        }
        if (!ready)
            return sent == GpuWrite.Confirmed
                ? Stopped(journal, null, GpuStop.NotReady, GpuResult.ArmedNotReady, detail)
                : Stopped(journal, null, GpuStop.NoAnswer, GpuResult.PossiblyArmed, detail);
        Step(journal, GpuStage.Ready);

        // not read and changed are two things, and each is said as what it is
        var after = _var.Read(out _);
        if (after == null)
            return Stopped(journal, null, GpuStop.VarUnread, GpuResult.ArmedVarUnread, "the variable could not be read after the trigger");
        if (!staged.Same(after))
            return Stopped(journal, null, GpuStop.VarChanged, GpuResult.ArmedVarChanged, "another program changed the variable after the trigger");

        // From here on each action has its step on the disk before it is taken. A step that
        // cannot be written stops the switch where it stands: the request is with the firmware,
        // nothing more is sent and nothing is put back, and the owner is told.
        if (!Step(journal, GpuStage.WakeAboutToSend))
            return Stopped(journal, null, GpuStop.JournalFailed, GpuResult.ArmedJournalFailed, "the journal could not be saved before the wake request");
        var wake = _acpi.SetData(GpuSwitchCodec.WakeRegister, GpuSwitchCodec.WakeValue, out string? wakeDetail);
        if (wake != GpuWrite.Confirmed)
        {
            // The laptop did not confirm that it will switch itself on. Shut down now, it might
            // stay off without a word: the owner is told first and shuts it down themselves.
            journal.WakeUnconfirmed = true;
            return Stopped(journal, null, GpuStop.WakeUnconfirmed, GpuResult.ArmedWakeUnconfirmed, wakeDetail) with { WakeUnconfirmed = true };
        }
        if (!Step(journal, GpuStage.WakeConfirmed) || !Step(journal, GpuStage.ShutdownRequested))
            return Stopped(journal, null, GpuStop.JournalFailed, GpuResult.ArmedJournalFailed, "the journal could not be saved before the shutdown");
        if (!_power.Shutdown(out string? shutdownError))
            return Stopped(journal, null, shutdownError == GpuPower.NotFinished ? GpuStop.ShutdownUnconfirmed : GpuStop.ShutdownFailed,
                           GpuResult.ArmedShutdownFailed, shutdownError);
        return new GpuOutcome(GpuResult.ShutdownRequested);
    }

    // An operation that stops where it stands. The reason goes into the journal (as far as the
    // disk takes it), so a later look says the same as this result.
    private GpuOutcome Stopped(GpuJournal journal, GpuStage? stage, GpuStop stop, GpuResult result, string? detail)
    {
        journal.Stop = stop;
        if (stage is { } s) journal.Stage = s;
        _journal.Save(journal);
        return new GpuOutcome(result, Detail: detail) { Stop = stop };
    }

    /// <summary>
    /// What became of the switch the journal describes. Reads only; it removes the journal when
    /// the matter is closed (the mode is there, or nothing was left changed).
    /// </summary>
    /// <param name="clear">False: the caller removes the journal itself (ForgetJournal), once it has written the result down.</param>
    public GpuBootReport CheckAfterBoot(bool clear = true)
    {
        var journal = _journal.Load();
        if (journal == null) return new GpuBootReport(GpuBoot.Nothing);
        if (journal.Unreadable) return new GpuBootReport(GpuBoot.Unreadable, journal);

        var v = _var.Read(out _);
        // one read that did not come back decides nothing: the journal stays and the matter is looked at again
        if (v == null) return new GpuBootReport(GpuBoot.CannotRead, journal);
        var decoded = GpuSwitchCodec.Decode(v.Data);
        if (decoded == null || !decoded.Value.Known)
            return new GpuBootReport(journal.PastTrigger ? GpuBoot.Mismatch : GpuBoot.InterruptedPending, journal, decoded);
        var state = decoded.Value;

        if (journal.Kind == GpuJournalKind.Stay)
        {
            // a withdrawal: the laptop was to stay in journal.From
            if (state.Current != journal.From) return new GpuBootReport(GpuBoot.Mismatch, journal, state);
            if (state.Pending) return new GpuBootReport(GpuBoot.StayOpen, journal, state);
            if (clear) _journal.Clear();
            return new GpuBootReport(GpuBoot.StayHeld, journal, state);
        }
        if (!journal.PastTrigger)
        {
            if (state.Pending) return new GpuBootReport(GpuBoot.InterruptedPending, journal, state);
            if (clear) _journal.Clear();
            return new GpuBootReport(GpuBoot.InterruptedNothingChanged, journal, state);
        }
        if (state.Current == journal.To && state.Requested == journal.To)
        {
            if (clear) _journal.Clear();
            return new GpuBootReport(GpuBoot.Verified, journal, state);
        }
        if (state.Current == journal.From && state.Requested == journal.To)
            return new GpuBootReport(GpuBoot.NotApplied, journal, state);
        return new GpuBootReport(GpuBoot.Mismatch, journal, state);
    }

    /// <summary>
    /// For a switch that stopped before its trigger (the journal proves it): puts the request
    /// back to the mode the laptop is in. Refuses once the trigger may have been sent.
    /// </summary>
    public bool RestoreInterrupted()
    {
        var journal = _journal.Load();
        if (journal == null || journal.PastTrigger) return false;
        var state = GpuSwitchCodec.Decode(_var.Read(out _)?.Data);
        if (state == null || !state.Value.Known) return false;
        if (PutRequestBack(state.Value.CurrentRaw, state.Value.Raw) != PutBackResult.Done) return false;
        _journal.Clear();
        return true;
    }

    /// <summary>The owner has read the report of an unsettled switch: the journal goes, nothing else.</summary>
    public bool ForgetJournal() => _journal.Clear();

    /// <summary>The journal of a switch that is not settled yet, if there is one. Reads only.</summary>
    public GpuJournal? OpenJournal() => _journal.Load();

    /// <summary>Whether the firmware variable can be read at all right now (it cannot without administrator rights).</summary>
    public bool VariableReadable() => _var.Read(out _) != null;

    /// <summary>The mode byte of the variable as it is now; null when it cannot be read or does not reach that byte.</summary>
    public GpuVarState? ReadState() => GpuSwitchCodec.Decode(_var.Read(out _)?.Data);

    /// <summary>
    /// For a withdrawal's journal that is still on the disk: whether the withdrawal is known to
    /// have gone through, so that the journal is all that is left to remove. True when the laptop
    /// confirmed the signal (the journal's stage says so, or the confirmed signal together with
    /// the laptop's "request taken" mark now) and the variable still asks for the mode the laptop
    /// is in. Reads only.
    /// </summary>
    public bool StayHolds(GpuJournal? journal)
    {
        // StayUnread: the laptop confirmed and only the last look at the variable was missing; this look is that one
        if (journal is not { Unreadable: false, Kind: GpuJournalKind.Stay, Stop: GpuStop.None or GpuStop.StayUnread } || journal.Stage < GpuStage.TriggerConfirmed) return false;
        if (GpuSwitchCodec.Decode(_var.Read(out _)?.Data) is not { NewSwitch: true, Known: true } state
            || state.Pending || state.Current != journal.From) return false;
        if (journal.Stage >= GpuStage.Ready) return true;
        // The signal was confirmed and the journal got no further. A confirmed signal clears the
        // laptop's mark, so the mark standing now is the laptop's answer to that signal.
        if (_acpi.Find(out _) == null) return false;
        var ap = _acpi.GetAp();
        return ap.Good && GpuSwitchCodec.Ready(ap.Data(1));
    }

    /// <summary>
    /// "Stay in the mode the laptop is in": withdraws a request that is waiting. A request of a
    /// switch of ours that the laptop never got (its journal shows it stopped before the signal,
    /// the laptop shows no request taken, and the variable still holds that switch's own request)
    /// is put back in the variable and that is all. Any other request is replaced the only way the
    /// firmware offers: the variable asks for the present mode and the signal is sent once, so the
    /// firmware's own settings memory takes that request in place of the earlier one. Nothing is
    /// shut down, and the wake register is not touched.
    /// </summary>
    public GpuOutcome Stay()
    {
        var journal = _journal.Load();
        var before = _var.Read(out string? error);
        if (before == null) return Blocked(GpuBlock.NoVariable, error);
        var decoded = GpuSwitchCodec.Decode(before.Data);
        if (decoded == null) return Blocked(GpuBlock.ShortVariable);
        var state = decoded.Value;
        if (!state.NewSwitch) return Blocked(GpuBlock.NoSwitch);
        if (!state.Known) return Blocked(GpuBlock.UnknownMode);
        // A withdrawal asks the laptop for the mode it is in. A variable that says the laptop does
        // not offer that mode contradicts itself, and nothing is written into it.
        if (!state.Offers(state.Current)) return Blocked(GpuBlock.ModeNotOffered, "the laptop does not list the mode it is in among the modes it offers");

        // nothing is waiting: no journal of ours and the variable asks for the mode the laptop is in
        if (journal == null && !state.Pending) return new GpuOutcome(GpuResult.Stayed, From: state.Current);

        // A withdrawal the laptop has confirmed, with its journal left behind (it could not be
        // removed at the time): removing it is all that is left. Nothing is sent a second time.
        if (StayHolds(journal))
        {
            _journal.Clear();
            return new GpuOutcome(GpuResult.Stayed, From: state.Current);
        }

        // A switch of ours that the laptop has carried out, with its journal left behind: nothing
        // waits and nothing is sent. The journal is not removed here: until the history has the
        // result, it is the only copy of it (GpuSwitchFlow settles it).
        if (journal is { Unreadable: false, Kind: GpuJournalKind.Switch } done && !state.Pending && state.Current == done.To)
            return new GpuOutcome(GpuResult.Stayed, From: state.Current);

        // ---- from here the laptop is asked what it holds: nothing is written before both of these answer ----
        var endpoint = _acpi.Find(out error);
        if (endpoint == null) return Blocked(GpuBlock.NoEndpoint, error);
        var ap = _acpi.GetAp();
        if (!ap.Good) return Blocked(GpuBlock.ApFailed, ap.Error);
        // The firmware keeps "a request was taken" from the moment it takes one until the laptop
        // is switched off.
        bool taken = GpuSwitchCodec.Ready(ap.Data(1));

        // A switch of ours that stopped before its signal: the short way is taken only when the
        // laptop cannot hold anything. That is so when it shows no request taken and the variable
        // holds this switch's own request (or none). With another program's request in the
        // variable, or a request the laptop shows as taken, the whole withdrawal below is made.
        if (journal is { Unreadable: false, PastTrigger: false, Kind: GpuJournalKind.Switch, Stop: GpuStop.None or GpuStop.PutBackFailed } own
            && !taken && (!state.Pending || state.Requested == own.To))
            switch (PutRequestBack(state.CurrentRaw, state.Raw))
            {
                case PutBackResult.Done:
                    _journal.Clear();
                    return new GpuOutcome(GpuResult.Stayed, From: state.Current)
                    {
                        Withdrew = state.Pending,
                        WithdrawnSwitch = state.Pending ? (own.StartedUtc, own.From, own.To) : null,
                    };
                case PutBackResult.Foreign:
                    return new GpuOutcome(GpuResult.StayFailed, Detail: "another program changed the variable", From: state.Current);
                default:
                    return new GpuOutcome(GpuResult.StayFailed, Detail: "the variable did not take the request back", From: state.Current);
            }

        // With the laptop's mark clear and the variable asking for the mode the laptop is in,
        // nothing can be waiting, whatever a damaged or left-over journal was about: the journal
        // goes and nothing is sent.
        if (!state.Pending && !taken)
        {
            _journal.Clear();
            return new GpuOutcome(GpuResult.Stayed, From: state.Current);
        }

        // ---- the withdrawal gets a journal of its own before anything is written ----
        // It replaces the journal that was there and says what is being taken back: the request
        // the variable holds now. That is a switch of this program only when that switch may have
        // reached the laptop and asked for this very mode; a request another program wrote is
        // never entered in the history as a switch of ours.
        var earlier = journal is { Unreadable: false } readable ? readable : null;
        GpuMode? withdraws = state.Pending ? state.Requested
                             : earlier == null ? null
                             : earlier.Kind == GpuJournalKind.Switch ? earlier.To : earlier.Withdraws;
        DateTime? withdrawsStarted =
            earlier is { Kind: GpuJournalKind.Switch, PastTrigger: true } sw && sw.Stop != GpuStop.ForeignRequest && withdraws == sw.To ? sw.StartedUtc
            : earlier is { Kind: GpuJournalKind.Stay } st && withdraws == st.Withdraws ? st.WithdrawsStartedUtc
            : null;
        var mine = new GpuJournal
        {
            Kind = GpuJournalKind.Stay,
            StartedUtc = DateTime.UtcNow,
            Firmware = _firmware(),
            From = state.Current,
            To = state.Current,
            Withdraws = withdraws,
            WithdrawsStartedUtc = withdrawsStarted,
            VarBefore = GpuSwitchCodec.Hex(before.Data),
            Attributes = before.Attributes,
            Instance = endpoint.Instance,
            Wmi = endpoint.Major + "." + endpoint.Minor,
            Stage = GpuStage.Prepared,
        };
        GpuOutcome Failed(string why) => new(GpuResult.StayFailed, Detail: why, From: state.Current);
        if (!_journal.Save(mine)) return Blocked(GpuBlock.JournalWrite);
        if (!Step(mine, GpuStage.VarWriteStarting)) return Failed("the journal could not be saved");

        // The variable once more, straight before it is written, and what is written is made from
        // this read. A change in the mode byte, the length or the attributes since the first read
        // stops here with nothing written: the request there is no longer the one that was judged.
        var fresh = _var.Read(out _);
        if (fresh == null) return Failed("the variable could not be read again");
        if (fresh.Attributes != before.Attributes || fresh.Data.Length != before.Data.Length
            || fresh.Data[GpuSwitchCodec.ModeByte] != before.Data[GpuSwitchCodec.ModeByte])
            return Failed("another program changed the variable");
        var staged = new GpuFirmwareVar(GpuSwitchCodec.WithRequested(fresh.Data, state.CurrentRaw), fresh.Attributes);
        mine.VarTarget = GpuSwitchCodec.Hex(staged.Data);
        if (!staged.Same(fresh))
        {
            _var.Write(staged, out _);
            if (!staged.Same(_var.Read(out _))) return Failed("the variable did not take the request back");
        }
        if (!Step(mine, GpuStage.VarWritten)) return Failed("the journal could not be saved");

        ap = _acpi.GetAp();
        if (!ap.Good) return Failed("Get_AP stopped answering");
        // "Ready" may be standing from the request that is being withdrawn. By itself it then says
        // nothing about the trigger that follows, so it is remembered as it was before.
        bool readyBefore = GpuSwitchCodec.Ready(ap.Data(1));
        byte trigger = GpuSwitchCodec.TriggerValue(ap.Data(1));
        mine.Trigger = trigger.ToString("X2");
        if (!Step(mine, GpuStage.TriggerAboutToSend)) return Failed("the journal could not be saved");

        // Straight before the trigger the variable has to be exactly what was written: the request
        // for the mode the laptop is in, that mode still offered, and nothing else changed.
        var last = _var.Read(out _);
        if (!staged.Same(last))
        {
            Step(mine, GpuStage.VarWritten);
            return Failed(last == null ? "the variable could not be read" : "another program changed the variable");
        }

        // ---- the trigger: sent once, with the variable asking for the present mode ----
        var sent = _acpi.SetData(GpuSwitchCodec.TriggerRegister, trigger, out string? detail);
        if (sent == GpuWrite.Refused)
        {
            Step(mine, GpuStage.VarWritten);   // nothing was sent
            return Failed(detail ?? "the firmware refused the trigger");
        }
        if (sent == GpuWrite.Confirmed) Step(mine, GpuStage.TriggerConfirmed);
        bool ready = false;
        for (int waited = 0; waited < ReadyTimeoutMs && !ready; waited += ReadyStepMs)
        {
            _sleep(ReadyStepMs);
            var answer = _acpi.GetAp();
            ready = answer.Good && GpuSwitchCodec.Ready(answer.Data(1));
        }
        GpuOutcome Unsure(GpuStop stop, string? why)
        {
            mine.Stop = stop;
            _journal.Save(mine);
            return new GpuOutcome(GpuResult.StayNotConfirmed, Detail: why, From: state.Current) { Stop = stop };
        }
        // The withdrawal counts as done only with proof that belongs to this trigger: the firmware
        // answered the trigger itself (the trigger value clears "ready", so seeing it afterwards
        // is the firmware's new answer), or "ready" was not standing before. Without that the
        // journal stays and the owner is told that it is not confirmed; nothing is sent again.
        if (!ready || (sent != GpuWrite.Confirmed && readyBefore)) return Unsure(GpuStop.StayUnconfirmed, detail);

        // The wait above can take seconds, and another program may have asked for a mode again
        // meanwhile. The variable is read once more: only one that still asks for the mode the
        // laptop is in lets this say "nothing is waiting". Nothing is sent or written for it.
        var seen = _var.Read(out _);
        if (seen == null)
        {
            // Not read is not "a request again". The laptop's answer stands and is kept in the
            // journal (its stage), so the next look only reads: with the variable as it should be
            // the withdrawal is closed, and nothing is ever sent for it a second time.
            Step(mine, GpuStage.Ready);
            return Unsure(GpuStop.StayUnread, "the laptop confirmed; the variable could not be read afterwards");
        }
        if (GpuSwitchCodec.Decode(seen.Data) is not { NewSwitch: true, Known: true } held || held.Pending || held.Current != state.Current)
            return Unsure(GpuStop.StayRequestAgain, "a request stood in the variable again after the laptop's answer");

        // The withdrawal is through, and the journal says so before it goes: one that cannot be
        // removed now (a file in use) is then only removed at the next look, with nothing sent.
        Step(mine, GpuStage.Ready);
        _journal.Clear();
        return new GpuOutcome(GpuResult.Stayed, From: state.Current)
        {
            Withdrew = true,
            WithdrawnSwitch = mine is { WithdrawsStartedUtc: { } began, Withdraws: { } target } ? (began, mine.From, target) : null,
        };
    }

    private static GpuOutcome Blocked(GpuBlock block, string? detail = null) => new(GpuResult.Blocked, block, detail);

    // A step that did not reach the disk leaves the journal object at the stage the disk has.
    private bool Step(GpuJournal journal, GpuStage stage)
    {
        var was = journal.Stage;
        journal.Stage = stage;
        if (_journal.Save(journal)) return true;
        journal.Stage = was;
        return false;
    }

    // Only ever called with nothing sent (before the trigger, or after the firmware refused it).
    private GpuOutcome PutBack(GpuJournal journal, int earlierRequest, GpuFirmwareVar staged, string why)
    {
        journal.Stage = GpuStage.VarWritten;
        switch (PutRequestBack(earlierRequest, staged.Data[GpuSwitchCodec.ModeByte]))
        {
            case PutBackResult.Done:
                _journal.Clear();
                return new GpuOutcome(GpuResult.PutBack, Detail: why);
            case PutBackResult.Foreign:
                // The variable holds what another program wrote. Nothing this switch wrote is left
                // there and it sent nothing, so it is over and its journal goes: what waits now is
                // the other program's request, and it is shown and handled as that, not as a
                // switch of this program that stopped half-way. A journal that cannot be removed
                // says why it stopped.
                journal.Stop = GpuStop.ForeignRequest;
                _journal.Save(journal);
                _journal.Clear();
                return new GpuOutcome(GpuResult.PutBackForeign, Detail: why) { Stop = GpuStop.ForeignRequest };
            default:
                journal.Stop = GpuStop.PutBackFailed;
                _journal.Save(journal);   // the journal stays for the next start
                return new GpuOutcome(GpuResult.PutBackFailed, Detail: why) { Stop = GpuStop.PutBackFailed };
        }
    }

    private enum PutBackResult { Done, Failed, Foreign }

    // Only bits 0-1 of byte 5, on the variable as it is now: whatever else another program wrote
    // in the meantime stays. And only where the mode byte is the one this code expects to find
    // (its own request, or the state it has just read): a byte another program has written since
    // is theirs, and nothing is written over it.
    private PutBackResult PutRequestBack(int requested, byte expected)
    {
        var fresh = _var.Read(out _);
        var state = GpuSwitchCodec.Decode(fresh?.Data);
        if (fresh == null || state == null) return PutBackResult.Failed;
        var want = new GpuFirmwareVar(GpuSwitchCodec.WithRequested(fresh.Data, requested), fresh.Attributes);
        if (want.Same(fresh)) return PutBackResult.Done;   // already as wanted, nothing to write
        if (state.Value.Raw != expected || !state.Value.NewSwitch || !state.Value.Known) return PutBackResult.Foreign;
        _var.Write(want, out _);
        return want.Same(_var.Read(out _)) ? PutBackResult.Done : PutBackResult.Failed;
    }
}
