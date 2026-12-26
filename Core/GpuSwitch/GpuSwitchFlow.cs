namespace GhostDeck;

/// <summary>What the program finds about the last switch when it starts.</summary>
public enum GpuStartKind
{
    Nothing,              // no switch is open
    CannotRead,           // the firmware variable cannot be read now (no administrator rights): nothing is decided
    Applied,              // the laptop started in the mode asked for
    Waiting,              // the request went to the firmware and the laptop has not been restarted since
    NotApplied,           // restarted, and the laptop is still in the old mode
    Mismatch,             // restarted, and the variable shows neither of the two
    InterruptedPending,   // the switch stopped before its signal and the request is still in the variable
    InterruptedNothing,   // the switch stopped before its signal and nothing was left changed
    Unreadable,           // the journal file cannot be read
    StayOpen,             // a withdrawal ("stay in the current mode") was not confirmed and is not settled yet
}

/// <summary>A switch settled by a read, kept for the card that tells the owner about it.</summary>
public sealed record GpuSettled(GpuStartReport Report, GpuProgress? Progress, bool LastOne)
{
    /// <summary>
    /// Which result of which operation this is: the operation, the kind of result, the two modes
    /// and the reason it stopped. A journal that stays on the disk (a change that waits, a switch
    /// that did not apply, one whose journal could not be removed) is settled again by every read
    /// with the same result: the card is for a result, so the same one is kept and shown once.
    /// What a read happens to see beside the result (the mode now, whether this switch completed
    /// the test) is not part of it.
    /// </summary>
    public string Key { get; init; } = "";
}

public sealed record GpuStartReport(GpuStartKind Kind, GpuMode? From = null, GpuMode? To = null, GpuMode? Now = null)
{
    /// <summary>Why the switch stopped where it did, as its journal keeps it: the card says the same as the message at that moment.</summary>
    public GpuStop Stop { get; init; }

    /// <summary>For a switch that worked: its entry is in the history. False = the history could not be written, and the journal is the only copy of the result.</summary>
    public bool Recorded { get; init; } = true;
}

/// <summary>What stamps a history entry: the versions now, the time now and when Windows started.</summary>
public sealed record GpuStamp(string Firmware, string Bios, string App, DateTime NowUtc, DateTime BootUtc);

/// <summary>
/// The switch as the program uses it: the service does the work, this adds the history. Every
/// switch gets one entry with its result, so the card can show which directions worked on this
/// laptop and a report can carry the whole table.
/// </summary>
public sealed class GpuSwitchFlow
{
    private readonly GpuSwitchService _service;
    private readonly IGpuHistoryPort _history;
    private readonly Func<GpuStamp> _stamp;

    public GpuSwitchFlow(GpuSwitchService service, IGpuHistoryPort history, Func<GpuStamp> stamp)
    {
        _service = service;
        _history = history;
        _stamp = stamp;
    }

    public GpuSwitchService Service => _service;

    public GpuStatus Status() => _service.Status();

    public List<GpuHistoryEntry> History() => _history.Load();

    /// <summary>One switch. A switch that stopped before its signal is entered at once; one that went out gets its entry after the restart.</summary>
    public GpuOutcome Switch(GpuMode target)
    {
        GpuSwitchApp.Forget();   // a result kept for the card belongs to the switch before this one
        var stamp = _stamp();
        var outcome = _service.Switch(target);
        if (outcome.From is { } from && outcome.Result is GpuResult.NothingChanged or GpuResult.PutBack or GpuResult.PutBackFailed or GpuResult.PutBackForeign)
            Record(stamp.NowUtc, from, target, GpuHistoryResult.Stopped, stamp.Firmware, outcome.Detail);
        // A switch that leaves a journal has been told to the owner by the program that made it:
        // Windows is shutting down, or a message says exactly where it stopped. The reads this
        // same program makes afterwards (the views refresh at once) are not to raise the card
        // "a change is waiting" over that. The next start of the program shows it.
        GpuSwitchApp.Told(_service.OpenJournal() is { Unreadable: false } left ? left.StartedUtc : null);
        return outcome;
    }

    /// <summary>"Stay in the current mode". A switch of ours that it withdraws is entered as cancelled.</summary>
    public GpuOutcome Stay()
    {
        GpuSwitchApp.Forget();   // a result kept for the card is about what is being withdrawn now
        // First what the journal already knows. A switch the laptop has carried out gets its entry
        // in the history here, so that its journal is never the only copy of that result when the
        // withdrawal looks at it. When the history cannot be written, nothing is touched and the
        // owner is told: there is nothing to withdraw, and the result must not be lost.
        var settled = AfterStart();
        if (settled is { Kind: GpuStartKind.Applied, Recorded: false })
            return new GpuOutcome(GpuResult.ResultNotRecorded, From: settled.Now);

        var outcome = _service.Stay();
        if (outcome is { Result: GpuResult.Stayed, WithdrawnSwitch: { } w }) EnterCancelled(w.StartedUtc, w.From, w.To);
        return outcome;
    }

    // A switch of ours whose request was taken back is entered as cancelled: once, and never over
    // an entry that already says how that switch ended (it worked, or it failed after a restart).
    private void EnterCancelled(DateTime startedUtc, GpuMode from, GpuMode to)
    {
        if (_history.Load().Any(e => e.StartedUtc == startedUtc
                && e.Result is GpuHistoryResult.Applied or GpuHistoryResult.NotApplied or GpuHistoryResult.Mismatch or GpuHistoryResult.Cancelled)) return;
        Record(startedUtc, from, to, GpuHistoryResult.Cancelled, "", null);
    }

    /// <summary>
    /// Run once when the program starts: what became of the switch the journal describes.
    /// Reads only, and writes the result into the history.
    /// </summary>
    public GpuStartReport AfterStart()
    {
        var journal = _service.OpenJournal();
        if (journal == null) return new GpuStartReport(GpuStartKind.Nothing);
        if (journal.Unreadable) return new GpuStartReport(GpuStartKind.Unreadable);
        if (!_service.VariableReadable()) return new GpuStartReport(GpuStartKind.CannotRead, journal.From, journal.To);

        var stamp = _stamp();
        // A switch that another program's request cut short left nothing of its own behind (it
        // has its entry already): a journal of it that could not be removed then is removed now.
        if (journal is { Kind: GpuJournalKind.Switch, Stop: GpuStop.ForeignRequest, PastTrigger: false })
        {
            _service.ForgetJournal();
            return new GpuStartReport(GpuStartKind.Nothing);
        }
        if (journal.Kind == GpuJournalKind.Stay)
        {
            GpuMode target = journal.Withdraws ?? journal.From;
            // A withdrawal the laptop confirmed, whose journal could not be removed at the time or
            // whose last look did not come back: closed now. The switch of ours it took back gets
            // its entry here if it has none yet (the journal carries which one it was); another
            // program's request has no such mark and gets none. Nothing is sent.
            if (_service.StayHolds(journal))
            {
                if (journal is { WithdrawsStartedUtc: { } began, Withdraws: { } withdrawn }) EnterCancelled(began, journal.From, withdrawn);
                _service.ForgetJournal();
                return new GpuStartReport(GpuStartKind.InterruptedNothing, journal.From, target, journal.From);
            }
            // One that was not confirmed is judged once the laptop has been through a restart:
            // until then nothing shows whether the firmware let the earlier request go.
            if (stamp.BootUtc <= journal.StartedUtc) return new GpuStartReport(GpuStartKind.StayOpen, journal.From, target) { Stop = journal.Stop };
            var held = _service.CheckAfterBoot();
            GpuMode? here = held.Var is { Known: true } hv ? hv.Current : null;
            return held.Kind switch
            {
                GpuBoot.StayHeld => new GpuStartReport(GpuStartKind.InterruptedNothing, journal.From, target, here),
                GpuBoot.StayOpen => new GpuStartReport(GpuStartKind.StayOpen, journal.From, target, here),
                GpuBoot.CannotRead => new GpuStartReport(GpuStartKind.CannotRead, journal.From, target),
                _ => new GpuStartReport(GpuStartKind.Mismatch, journal.From, target, here),
            };
        }
        // a request that went out is judged only once the laptop has been through a restart
        if (journal.PastTrigger && stamp.BootUtc <= journal.StartedUtc)
        {
            var seen = _service.ReadState();
            bool there = seen is { Known: true } v && v.Current == journal.To && v.Requested == journal.To;
            if (!there) return new GpuStartReport(GpuStartKind.Waiting, journal.From, journal.To, seen is { Known: true } w ? w.Current : null) { Stop = journal.Stop };
        }

        // The journal is removed only once the result is in the history: a history that could not
        // be written leaves the journal, and the next look settles the switch again.
        var boot = _service.CheckAfterBoot(clear: false);
        GpuMode? now = boot.Var is { Known: true } s ? s.Current : null;
        switch (boot.Kind)
        {
            case GpuBoot.Verified:
                // Entered once. A journal that could not be removed after its entry was written (a
                // file in use) is only removed at the next look: the entry is there and keeps its date.
                bool recorded = _history.Load().Any(e => e.StartedUtc == journal.StartedUtc && e.Result == GpuHistoryResult.Applied)
                    || Record(journal.StartedUtc, journal.From, journal.To, GpuHistoryResult.Applied, journal.Firmware,
                              journal.Stop == GpuStop.OtherSignal ? "the signal came from another program" : null);
                if (recorded) _service.ForgetJournal();
                return new GpuStartReport(GpuStartKind.Applied, journal.From, journal.To, now) { Recorded = recorded };
            case GpuBoot.NotApplied:
                Record(journal.StartedUtc, journal.From, journal.To, GpuHistoryResult.NotApplied, journal.Firmware, null);
                return new GpuStartReport(GpuStartKind.NotApplied, journal.From, journal.To, now);
            case GpuBoot.Mismatch:
                Record(journal.StartedUtc, journal.From, journal.To, GpuHistoryResult.Mismatch, journal.Firmware,
                       boot.Var is { } raw ? "mode byte 0x" + raw.Raw.ToString("X2") : "the mode byte is not one GhostDeck knows");
                return new GpuStartReport(GpuStartKind.Mismatch, journal.From, journal.To, now);
            case GpuBoot.InterruptedNothingChanged:
                if (Record(journal.StartedUtc, journal.From, journal.To, GpuHistoryResult.Stopped, journal.Firmware, "interrupted before the signal")) _service.ForgetJournal();
                return new GpuStartReport(GpuStartKind.InterruptedNothing, journal.From, journal.To, now);
            case GpuBoot.InterruptedPending:
                return new GpuStartReport(GpuStartKind.InterruptedPending, journal.From, journal.To, now);
            case GpuBoot.CannotRead:
                // the variable did not come back this time: nothing is decided and nothing is entered
                return new GpuStartReport(GpuStartKind.CannotRead, journal.From, journal.To);
            case GpuBoot.Unreadable:
                return new GpuStartReport(GpuStartKind.Unreadable);
            default:
                return new GpuStartReport(GpuStartKind.Nothing);
        }
    }

    /// <summary>
    /// Settles a finished switch (AfterStart) and keeps the result for the card. Reads of the
    /// laptop are made from several places (the check at the program's start, the Settings card,
    /// the hub of the bar and the widget) and whichever comes first settles; the card is shown
    /// from what is kept here, so it does not depend on who was first.
    /// </summary>
    public GpuStartReport Settle()
    {
        var earlier = _history.Load();
        DateTime? operation = _service.OpenJournal() is { Unreadable: false } open ? open.StartedUtc : null;
        var report = AfterStart();
        if (report.Kind is GpuStartKind.Applied or GpuStartKind.Waiting or GpuStartKind.NotApplied
            or GpuStartKind.Mismatch or GpuStartKind.InterruptedPending)
        {
            // The count comes from a read made now, after the switch is settled (the same state the
            // result was judged on); one read that does not come back is tried once more. Without
            // the modes the count is unknown, and the card is then shown rather than hidden.
            var modes = Modes() ?? Modes();
            GpuProgress? progress = modes != null ? GpuHistory.Progress(modes, _history.Load()) : null;
            bool lastOne = report.Kind == GpuStartKind.Applied && modes != null && progress is { Complete: true }
                           && !GpuHistory.Progress(modes, earlier).Complete;
            // this program made that switch a moment ago and has said what there is to say about it
            if (report.Kind is GpuStartKind.Waiting or GpuStartKind.InterruptedPending && GpuSwitchApp.ToldAbout(operation)) return report;
            GpuSwitchApp.Keep(new GpuSettled(report, progress, lastOne)
            {
                Key = string.Join("|", operation?.Ticks, report.Kind, report.From, report.To, report.Stop),
            });
        }
        return report;
    }

    private IReadOnlyList<GpuMode>? Modes() => _service.ReadState() is { NewSwitch: true, Known: true } st ? st.Modes() : null;

    private bool Record(DateTime startedUtc, GpuMode from, GpuMode to, GpuHistoryResult result, string firmware, string? detail)
    {
        var stamp = _stamp();
        var entries = _history.Load();
        GpuHistory.Put(entries, new GpuHistoryEntry
        {
            StartedUtc = startedUtc,
            ResultUtc = stamp.NowUtc,
            From = from,
            To = to,
            Result = result,
            Firmware = firmware.Length > 0 ? firmware : stamp.Firmware,
            Bios = stamp.Bios,
            App = stamp.App,
            Detail = detail,
        });
        return _history.Save(entries);
    }
}

/// <summary>The flow on this computer: the real firmware variable, the real method interface, the files next to the settings.</summary>
public static class GpuSwitchApp
{
    /// <summary>True when a switch is open, without touching the firmware: the cheap question asked at every start.</summary>
    public static bool JournalOnDisk => File.Exists(GpuJournalFile.FilePath);

    private static DateTime BootUtc() => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    private static readonly object Gate = new();
    private static GpuSettled? _settled;
    private static string _keptKey = "";   // the last result that was kept, so the same one is not kept (and shown) again
    private static bool _keptLastOne;      // ... and whether it said "this switch completed the full test"

    /// <summary>
    /// A result has just been kept for the card. Raised on the thread that settled (never the
    /// window's): whoever shows the card goes to its own thread and takes the result there. A read
    /// made at any time can settle a switch, so the card does not depend on one check at the start.
    /// </summary>
    public static event Action? Kept;

    /// <summary>The result of a switch a read has just settled, for the card (GpuSwitchFlow.Settle).</summary>
    internal static void Keep(GpuSettled settled)
    {
        lock (Gate)
        {
            // The same result of the same operation, settled again by another read: it was kept
            // already (and is waiting to be shown, or has been shown). One thing may still be
            // added to it: that this switch completed the full test, when the first read could not
            // tell. It is never taken away again: a later read finds the history complete already
            // and would say "not the last one" about the very switch that completed it.
            if (settled.Key.Length > 0 && settled.Key == _keptKey && !(settled.LastOne && !_keptLastOne)) return;
            _keptKey = settled.Key;
            _keptLastOne = settled.LastOne;
            _settled = settled;
        }
        try { Kept?.Invoke(); } catch { }
    }

    /// <summary>Drops a kept result that was not shown: a new switch or a withdrawal has made it old.</summary>
    internal static void Forget() { lock (Gate) _settled = null; }

    // The switch this program made last and told its owner about (by its beginning); 0 = none.
    // It lives as long as the program: a new start knows nothing of it and shows its card.
    private static long _told;

    internal static void Told(DateTime? startedUtc) { lock (Gate) _told = startedUtc?.Ticks ?? 0; }

    internal static bool ToldAbout(DateTime? startedUtc) { lock (Gate) return startedUtc is { } t && t.Ticks == _told; }

    /// <summary>Hands out the kept result once; null when there is none.</summary>
    public static GpuSettled? TakeSettled()
    {
        lock (Gate)
        {
            var s = _settled;
            _settled = null;
            return s;
        }
    }

    /// <summary>
    /// Runs <paramref name="body"/> with the flow, holding the controller for the whole of it: a
    /// switch is a sequence, and no other read or write of the program may fall into its middle.
    /// </summary>
    /// <param name="look">True: the caller only looks (the status command, the model report). The history file is then read as it is and never set aside or written.</param>
    public static T Run<T>(string firmware, string bios, string app, Func<GpuSwitchFlow, T> body, bool look = false)
    {
        using var acpi = new GpuAcpiWmi();
        var service = new GpuSwitchService(new GpuVarWindows(), acpi, new GpuPowerWindows(), new GpuJournalFile(), null, () => firmware);
        var flow = new GpuSwitchFlow(service, new GpuHistoryFile(look), () => new GpuStamp(firmware, bios, app, DateTime.UtcNow, BootUtc()));
        return Ec.Hold(() => body(flow));
    }

    /// <summary>The address of a filled-in report in the project's issue tracker. Opening it sends nothing: the owner reads it and sends it.</summary>
    public static string ReportUrl(string model, string firmware, string bios, string app, GpuStatus? status, IReadOnlyList<GpuHistoryEntry> entries)
    {
        // The project's tracker takes no blank issues from anyone but its maintainers, so the report
        // has a form of its own (.github/ISSUE_TEMPLATE/gpu-switch-report.yml); the fields are filled by name.
        string title = "[GPU switch] " + model + " (" + firmware + ")";
        string report = GpuHistory.ReportText(model, firmware, bios, app, status, entries);
        return "https://github.com/wygodad/ghostdeck/issues/new?template=gpu-switch-report.yml&labels=gpu-switch"
               + "&title=" + Uri.EscapeDataString(title)
               + "&model=" + Uri.EscapeDataString(model)
               + "&firmware=" + Uri.EscapeDataString(firmware)
               + "&report=" + Uri.EscapeDataString(report);
    }
}
