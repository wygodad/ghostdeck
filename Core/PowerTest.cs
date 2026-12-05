using System.Runtime.InteropServices;
using System.Text;

namespace GhostDeck;

/// <summary>
/// A measured comparison of what the profiles actually do, and a probe for a board's fourth
/// shift-mode value. Everything a model report asks the owner to judge by ear ("is Silent
/// quieter?", "does Extreme unlock full power?") is a number here instead: the same synthetic
/// CPU load runs in every profile while temperatures, fan duty, fan RPM, the PDH clock estimate
/// and the amount of work completed are sampled once a second.
///
/// This is the only place in the app that writes an EC value that is NOT part of a profile
/// recipe, so it is deliberately narrow: the ONLY extra address is the model's own shift-mode
/// register, and the ONLY extra value is the one the model database records for that board. The
/// register is read back after the write and again after the revert, and the caller restores the
/// user's profile through the normal path afterwards. EC writes are volatile, so a reboot returns
/// the firmware defaults regardless.
///
/// No UI, no timers, no Control references - the page only feeds it a progress sink and a token.
/// </summary>
public static class PowerTest
{
    // One phase = settle (fans and power policy stop moving) + load (the measurement).
    // The steady window is the tail of the load, so the ramp is not averaged into the result.
    public const int SettleSeconds = 15;
    public const int LoadSeconds = 60;
    public const int SteadySeconds = 25;
    // The extended run (v1.46): the same measurement with a reference next to every phase. The
    // standard run came back unreadable on some machines twice over (#210: 19 % and 17 % drift,
    // the same picture both times), and a repeat cannot help there, because the design itself is
    // what they trip over: Silent runs first on a cold heatsink and every later phase inherits the
    // heat; one repeat of Balanced says "something moved" but not when; 60 s is shorter than some
    // firmware's power windows, so a phase can change state inside its own window; and the
    // graphics load is a second variable the test does not control. The extended run warms the
    // machine up first on a phase nobody scores, measures Balanced before AND after every profile
    // so that each profile is read against its own two neighbours, holds every phase longer, and
    // can leave the graphics chip idle. About twelve minutes instead of seven.
    public const int ExtendedLoadSeconds = 90;
    public const int WarmUpSeconds = 120;
    // The fourth-mode probe compares two idle dumps taken this far apart BEFORE writing anything:
    // whatever moves on its own in that gap is drift, and is subtracted from what the write moved.
    private const int ProbeSettleSeconds = 10;
    private const int ProbeGapSeconds = 3;
    // Sustained load on a laptop is meant to be hot; this only catches a machine that is not
    // coping at all, so the run stops instead of sitting at the ceiling for another minute.
    private const int HotCeiling = 99;
    private const int HotSamplesToAbort = 5;
    // A clean run's share of the machine is (threads - headroom) / threads: 90 % on a 20-thread
    // CPU but only 83 % on a 12-thread one, so the busy bar has to scale with the processor or a
    // small machine can never pass it (issue #146: a perfectly idle 12-thread board was flagged
    // on every run against the old fixed 85). The bar sits this many points below that expected
    // share; below it, or with a sample this far from its second, the load was not the only
    // thing running and the comparison stops meaning what it says.
    private const int OwnShareSlack = 5;
    private const int SlowSampleMs = 3000;
    // A shortfall shared equally by every phase cancels out of the ratio the table reports. An
    // UNEVEN one does not: it bends the comparison itself, which is the only thing the table is
    // for. Past this much difference against the baseline phase, say so and say which way.
    private const double MaxShareSkew = 0.08;
    // Measured before anything is written. Catching a busy machine here costs three seconds;
    // catching it afterwards costs five minutes of hot fans and a report that has to be thrown
    // away, which is what happened to three runs out of four while this was being built.
    private const int PreflightSeconds = 3;
    private const int BusyBeforeStartPct = 15;
    // Two logical processors are left out of the load. Every EC read goes through the WMI provider
    // service, which needs a core to answer on, and saturating literally all of them starves it:
    // measured on the reference board, the phase that kept 95 % of the machine waited up to 44 s
    // for one read and ran for eleven minutes, while the phase that happened to keep only 89 %
    // never waited at all. The two spare threads cost the same in every phase, so the ratio the
    // table reports is untouched, and the sampler gets its answers back in about a second.
    private const int LoadThreadHeadroom = 2;

    /// <summary>
    /// One second of the loaded run. <see cref="Ms"/> is the MEASURED gap since the previous
    /// sample, and <see cref="Work"/> is already divided by it: the loop waits a second and then
    /// reads the controller, so the gap is never exactly a second, and a slow read would otherwise
    /// show up as a burst of computation. A GPU that has powered down reports its whole block as
    /// zeros, which is why <see cref="GpuTemp"/> being 0 means "no reading", not "cold".
    /// <see cref="Own"/> is this process's share of the machine's total CPU capacity over that
    /// interval. The comparison only means something if the load had the machine to itself, and
    /// the load threads run below normal priority, so anything else that wants the CPU wins and
    /// the work column ends up describing the competition rather than the profile.
    /// </summary>
    public readonly record struct Sample(
        // Elapsed seconds into the loaded phase, NOT a sample number. The phase is bounded by the
        // clock, so a slow controller yields fewer samples across the same minute, and the steady
        // window has to be carved out of TIME or it swallows the ramp.
        int Sec, int Ms, int Own, int CpuTemp, int GpuTemp, int CpuFan, int GpuFan,
        int CpuRpm, int GpuRpm, int ClockMhz, int GpuUsage, long Work,
        double CpuW = -1);   // processor package power (W) from the Energy Meter counters, -1 = none (1.46)

    public sealed record Phase(
        string Name,
        (byte addr, byte val)[] Written,
        Sample[] Samples,
        byte[] Dump);

    /// <summary>
    /// What happened when the fourth shift value was written from outside the vendor software.
    /// <see cref="Drift"/> = addresses that moved on their own between two idle dumps taken before
    /// the write, so <see cref="Moved"/> can exclude them.
    /// </summary>
    public sealed record FourthProbe(
        string Name, byte Addr, byte Requested,
        byte ShiftBefore, byte ShiftAfterWrite, byte ShiftAfterRevert,
        bool Accepted, bool Cleared,
        byte[] Drift,
        (byte addr, byte before, byte after)[] Moved,
        Sample[] Samples,
        byte[] DumpBefore, byte[] DumpAfterWrite, byte[] DumpLoaded, byte[] DumpAfterRevert);

    public sealed record Result(
        DateTime Started, string AppVersion, string Firmware, string Model, string Tier,
        bool OnAc, bool FanBoost, int Threads, ProfileId StartProfile, byte StartShift,
        byte[] DumpBefore, Phase[] Phases, FourthProbe? Fourth, string? Aborted,
        // >0 = refused before writing anything, because the machine was already this busy.
        int PreBusyPct = 0,
        // Whether an EC write was ATTEMPTED. Ec.Apply writes a recipe byte by byte, so a write
        // that threw may still have changed the first bytes; the caller restores the machine
        // whenever a write was started, and "nothing was written" is only said for a run that
        // never reached one (refused or cancelled before the first recipe).
        bool Wrote = false,
        // Whether the discrete graphics chip was loaded too, and which one. Without this the
        // report cannot be compared against one from a machine where that load never started.
        bool GpuLoaded = false, string GpuAdapter = "",
        // Windows plan, turbo boost and power mode at the start (#236). The run itself never
        // changes them, so the line holds for every phase.
        string WinPower = "",
        // The run's own restore of the starting profile threw: what it said. The caller still
        // re-applies the profile through the normal path, and the report says the restore
        // inside the run did not go through instead of hiding it.
        string? RestoreError = null,
        // The kind of run and its steps in order (v1.46). The report walks the steps to find the
        // Balanced phases either side of a profile. Null steps = a result from before the field,
        // read as a standard run.
        Options Options = default, Step[]? Steps = null);

    /// <summary>What kind of run, chosen on the page before the start.</summary>
    public readonly record struct Options(bool Extended = false, bool CpuOnly = false);

    public enum StepKind { WarmUp, Baseline, Profile, Fourth, Restore }

    /// <summary>One step of a run, in order: what the page lists and what <see cref="Run"/> executes.</summary>
    public readonly record struct Step(StepKind Kind, string Name, ProfileId Profile);

    /// <summary>The phase every other work figure is a percentage of: the first Balanced.</summary>
    public static string BaselineName(bool extended) => extended ? ProfileId.Balanced + " (1)" : ProfileId.Balanced.ToString();
    public const string WarmUpName = "Warm-up";

    /// <summary>
    /// The steps of a run, in order. Standard: Silent, Balanced, Extreme, the fourth mode where the
    /// board has one, Balanced again, the restore. Extended: a warm-up on Balanced, then Balanced
    /// numbered (1), (2), ... before and after every measured profile, the fourth mode included.
    /// Names are invariant English: the report is read on GitHub, not in the reporter's language.
    /// </summary>
    public static Step[] Plan(DeviceProfile dev, Options o) => Plan(dev.FourthMode, o);

    /// <summary>The same, from the one thing about the board the plan depends on (the page lists rows before a model is known).</summary>
    public static Step[] Plan(FourthModeSpec? fourthMode, Options o)
    {
        var steps = new List<Step>();
        bool fourth = fourthMode != null;
        if (!o.Extended)
        {
            foreach (var id in Order)
                steps.Add(new(id == ProfileId.Balanced ? StepKind.Baseline : StepKind.Profile, id.ToString(), id));
            if (fourth) steps.Add(new(StepKind.Fourth, fourthMode!.Name, ProfileId.Extreme));
            steps.Add(new(StepKind.Baseline, ProfileId.Balanced + RepeatSuffix, ProfileId.Balanced));
        }
        else
        {
            int b = 0;
            void Baseline() => steps.Add(new(StepKind.Baseline, $"{ProfileId.Balanced} ({++b})", ProfileId.Balanced));
            steps.Add(new(StepKind.WarmUp, WarmUpName, ProfileId.Balanced));
            Baseline();
            steps.Add(new(StepKind.Profile, ProfileId.Silent.ToString(), ProfileId.Silent));
            Baseline();
            steps.Add(new(StepKind.Profile, ProfileId.Extreme.ToString(), ProfileId.Extreme));
            Baseline();
            if (fourth) { steps.Add(new(StepKind.Fourth, fourthMode!.Name, ProfileId.Extreme)); Baseline(); }
        }
        steps.Add(new(StepKind.Restore, "", ProfileId.Balanced));
        return steps.ToArray();
    }

    /// <summary>Where the run is, for the page's progress bar and live line.</summary>
    public readonly record struct Progress(
        int StepIndex, int StepCount, string Step, string Stage, double Fraction, string Live);

    // The profiles that get a loaded run, in the order that keeps the machine coolest first.
    private static readonly ProfileId[] Order =
        { ProfileId.Silent, ProfileId.Balanced, ProfileId.Extreme };

    /// <summary>
    /// BALANCED is measured a second time, last, after everything else. Every other number in the
    /// table is a percentage of the FIRST BALANCED, so anything that made the machine slower over
    /// the course of the run - a chassis that soaked up heat, a firmware limit tightening as it did
    /// - moved all of those numbers together, and nothing in a single-baseline report can tell the
    /// reader that happened. Measuring the baseline again at the end turns that drift into a number
    /// on the page: the repeat row's work column IS the drift, because it is normalised to the
    /// first one. 100 means the run held; 92 means it finished 8 % slower than it started, and
    /// differences of that size between profiles are then not safe to read as profile differences.
    /// </summary>
    public const string RepeatSuffix = " (repeat)";

    /// <summary>Drift at or beyond this, in percent, gets an explicit warning rather than a note.</summary>
    private const int DriftWarnPct = 5;

    /// <summary>
    /// How a phase's processor clock behaved across its whole minute, not only inside the steady
    /// window. The window is carved out of the end of the phase, so a step that lands before it
    /// leaves the window measuring a different machine from the one the phase started on, and a
    /// burst inside it moves the average by however long it lasted. The case that motivated it
    /// (#170): the first Balanced phase fell from 2.49 to 2.05 GHz 35 s in, in two runs nine days
    /// apart, with the temperature falling alongside - and the drift figure, comparing that
    /// window with a full-speed repeat, reported a machine that "got faster", which sent the
    /// reader to the heat-soak explanation the samples rule out.
    /// </summary>
    public sealed record ClockShape(
        string Name, int EarlyMhz, int SteadyMhz, int MedianMhz, int StepSec,
        int PeakMhz, int PeakSec, int LowMhz, int LowSec, bool Step, bool Burst);

    /// <summary>Early and steady averages this far apart (percent) = the phase changed speed.</summary>
    private const int ShapeStepPct = 12;
    /// <summary>One second this far (percent) from the window's median = a burst, not noise.</summary>
    private const int ShapeBurstPct = 25;
    /// <summary>The ramp: seconds at the start of a phase left out of the early average.</summary>
    private const int ShapeRampSeconds = 5;

    private static ClockShape? Shape(string name, Sample[] s)
    {
        if (s.Length == 0) return null;
        int windowStart = s[^1].Sec - SteadySeconds;
        var early = s.Where(x => x.Sec >= ShapeRampSeconds && x.Sec <= windowStart && x.ClockMhz > 0).ToArray();
        var win = Steady(s).Where(x => x.ClockMhz > 0).ToArray();
        if (early.Length < 5 || win.Length < 5) return null;
        int e = (int)Avg(early.Select(x => x.ClockMhz)), w = (int)Avg(win.Select(x => x.ClockMhz));
        bool step = Math.Abs(e - w) * 100 > ShapeStepPct * Math.Max(e, w);
        int stepSec = 0;
        if (step)
            foreach (var x in s.Where(x => x.Sec >= ShapeRampSeconds && x.ClockMhz > 0))
                if (Math.Abs(x.ClockMhz - e) * 100 > ShapeStepPct * e) { stepSec = x.Sec; break; }
        var sorted = win.Select(x => x.ClockMhz).OrderBy(v => v).ToArray();
        int median = sorted[sorted.Length / 2];
        var peak = win.MaxBy(x => x.ClockMhz);
        var low = win.MinBy(x => x.ClockMhz);
        bool burst = (peak.ClockMhz - median) * 100 > ShapeBurstPct * median
                  || (median - low.ClockMhz) * 100 > ShapeBurstPct * median;
        return new ClockShape(name, e, w, median, stepSec, peak.ClockMhz, peak.Sec, low.ClockMhz, low.Sec, step, burst);
    }

    private static bool Uneven(Sample[] s) => Shape("", s) is { } sh && (sh.Step || sh.Burst);

    /// <summary>Steps in the page's checklist: one per entry of <see cref="Plan"/>, the restore included.</summary>
    public static int StepCount(DeviceProfile dev, Options o) => Plan(dev, o).Length;

    public static Task<Result> RunAsync(
        DeviceProfile dev, string appVersion, string firmware, Options o,
        IProgress<Progress> progress, CancellationToken ct) =>
        Task.Run(() => Run(dev, appVersion, firmware, o, progress, ct), ct);

    private static Result Run(
        DeviceProfile dev, string appVersion, string firmware, Options o,
        IProgress<Progress> pr, CancellationToken ct)
    {
        int threads = Environment.ProcessorCount;
        var plan = Plan(dev, o);
        int steps = plan.Length;
        int loadSeconds = o.Extended ? ExtendedLoadSeconds : LoadSeconds;
        var phases = new List<Phase>();
        FourthProbe? fourth = null;
        string? aborted = null;
        var started = DateTime.Now;
        bool onAc = OnAc();
        string winPower = PowerPlan.ReportLine();

        // Nothing has been written yet, so refusing here is free. Five minutes of load on a machine
        // that is already busy produces a report whose work column describes the other program.
        Report(pr, 0, steps, "", "check", 0, "");
        Result Nothing(string? why, int busy) => new(
            started, appVersion, firmware, dev.Name, dev.Tier.ToString(), onAc, false, threads,
            ProfileId.Balanced, 0, Array.Empty<byte>(), Array.Empty<Phase>(), null, why, busy, WinPower: winPower,
            Options: o, Steps: plan);

        int preBusy;
        // Cancel is live from the moment the page shows its Cancel button, which is before this
        // wait. Letting it escape would fault the task and the page would blame the WMI interface
        // for something the user did on purpose.
        try { preBusy = MachineBusy(ct); }
        catch (OperationCanceledException) { return Nothing("cancelled", 0); }

        if (preBusy > BusyBeforeStartPct)
            return Nothing($"the machine was already {preBusy} % busy before the run started, so nothing was written", preBusy);

        Report(pr, 0, steps, "", "dump", 0, "");
        // Captured before anything is written: the run ends by putting this back, and the report
        // states which profile the machine was in when it started. The raw shift byte is kept as
        // well, because a machine already sitting in its fourth mode is not any of the four
        // profiles and the recipe alone would not put it back.
        var startProfile = Ec.GetCurrent(dev);
        byte[] before = SafeDump();
        byte startShift = before.Length == 256 ? before[dev.ShiftMode] : (byte)0;
        // Max fans flatten every fan and temperature column, so the report has to say whether they
        // were on. It is recorded rather than refused: it changes what the numbers mean, not their
        // validity, and turning it off would be a write the consent screen did not list.
        bool boost = false;
        try { boost = Ec.GetCoolerBoost(dev); } catch { }
        // Set BEFORE each Ec.Apply, not after: a recipe is written byte by byte, and a write that
        // fails on its second byte has already changed the first. "Nothing written" is only true
        // for a run that never got this far.
        bool wrote = false;
        string? restoreError = null;

        // Held for the whole run, started before the first settle so temperatures stabilise with it
        // already going. A processor-only load can miss a profile that raises a budget the two chips
        // share, and it must be identical in every phase or the comparison between them means
        // nothing. If it cannot come up, the run continues and the report says so.
        // Left idle on request (the extended run's "processor only"): the one way to tell a cap
        // that comes with the graphics load from one that does not.
        using var gpu = o.CpuOnly ? null : new GpuLoad();

        try
        {
            // The plan in order. The standard run ends with Balanced again so that the drift it
            // reports covers everything the table compares; the extended run has Balanced on both
            // sides of every profile, and a warm-up first that the report shows but never scores.
            for (int i = 0; i < plan.Length && aborted == null; i++)
            {
                var step = plan[i];
                if (step.Kind == StepKind.Restore) break;
                if (step.Kind == StepKind.Fourth)
                {
                    fourth = Probe(dev, dev.FourthMode!, pr, i, steps, threads, loadSeconds, ct, ref aborted);
                    continue;
                }
                var recipe = dev.Recipes[step.Profile];

                wrote = true;
                try { Ec.Apply(recipe); }
                catch (Exception ex) { aborted = $"could not apply the {step.Name} recipe: {ex.Message} (the write may have gone through partly; see the restore line)"; break; }
                Settle(pr, i, steps, step.Name, SettleSeconds, ct);

                var samples = Loaded(dev, pr, i, steps, step.Name, threads,
                    step.Kind == StepKind.WarmUp ? WarmUpSeconds : loadSeconds, ct, ref aborted);
                phases.Add(new Phase(step.Name, recipe, samples, SafeDump()));
            }
        }
        catch (OperationCanceledException)
        {
            aborted = "cancelled";
        }
        finally
        {
            // Belt and braces: put the shift and fan registers back to the state the run found,
            // straight away, without waiting for the caller's restore. The caller then re-applies
            // through the normal path so the fan curve comes back too.
            // Nothing to put back if no write was ever started. A failed restore is not
            // swallowed: the result carries it, the caller's restore runs anyway, and the
            // report says so.
            if (wrote)
            {
                try
                {
                    Ec.Apply(dev.Recipes[startProfile]);
                    if (dev.FourthMode is { } fm4 && startShift == fm4.ShiftValue)
                        Ec.Apply(new[] { (dev.ShiftMode, startShift) });
                }
                catch (Exception ex) { restoreError = ex.Message; }
            }
        }

        return new Result(started, appVersion, firmware, dev.Name, dev.Tier.ToString(),
            onAc, boost, threads, startProfile, startShift, before, phases.ToArray(), fourth, aborted,
            0, wrote, gpu?.Active ?? false, gpu?.Adapter ?? "", winPower, restoreError, o, plan);
    }

    // ---------------- fourth-mode probe ----------------

    private static FourthProbe Probe(
        DeviceProfile dev, FourthModeSpec fm, IProgress<Progress> pr,
        int step, int steps, int threads, int loadSeconds, CancellationToken ct, ref string? aborted)
    {
        Ec.Apply(dev.Recipes[ProfileId.Extreme]);
        Settle(pr, step, steps, fm.Name, ProbeSettleSeconds, ct);

        // Two idle dumps before touching anything: their difference is the drift floor. Cancelling
        // here is free, nothing has been written yet.
        byte[] control = SafeDump();
        Wait(ProbeGapSeconds * 1000, ct);
        byte[] dumpBefore = SafeDump();
        byte[] drift = Differ(control, dumpBefore).Select(d => d.addr).ToArray();
        byte shiftBefore = At(dumpBefore, dev.ShiftMode);

        // From here to the revert the waits are NOT cancellable. Cancel must not be able to leave
        // the register holding a value the user never asked for, and the readbacks either side of
        // the write are the whole point of the probe - losing them would waste the write.
        Report(pr, step, steps, fm.Name, "write", 0, "");
        Ec.Apply(new[] { (dev.ShiftMode, fm.ShiftValue) });
        Thread.Sleep(ProbeGapSeconds * 1000);
        byte[] dumpAfter = SafeDump();
        byte shiftAfter = At(dumpAfter, dev.ShiftMode);
        bool accepted = shiftAfter == fm.ShiftValue;

        var moved = Differ(dumpBefore, dumpAfter)
            .Where(d => d.addr != dev.ShiftMode && !drift.Contains(d.addr))
            .ToArray();

        // A value the register refused is not worth a minute of load - the answer is already in.
        var samples = accepted
            ? Loaded(dev, pr, step, steps, fm.Name, threads, loadSeconds, ct, ref aborted)
            : Array.Empty<Sample>();
        byte[] loaded = accepted ? SafeDump() : Array.Empty<byte>();

        Report(pr, step, steps, fm.Name, "revert", 1, "");
        Ec.Apply(new[] { (dev.ShiftMode, dev.ShiftTurboValue) });
        Thread.Sleep(ProbeGapSeconds * 1000);
        byte[] dumpRevert = SafeDump();
        byte shiftRevert = At(dumpRevert, dev.ShiftMode);

        return new FourthProbe(fm.Name, dev.ShiftMode, fm.ShiftValue,
            shiftBefore, shiftAfter, shiftRevert,
            accepted, shiftRevert == dev.ShiftTurboValue,
            drift, moved, samples, dumpBefore, dumpAfter, loaded, dumpRevert);
    }

    /// <summary>
    /// A dump that fails costs one section of the report, not the whole run: a WMI provider recycle
    /// mid-read is documented as normal (see Ec), and 256 reads is a wide window for one.
    /// </summary>
    private static byte[] SafeDump()
    {
        try { return Ec.DumpAll(); } catch { return Array.Empty<byte>(); }
    }

    private static byte At(byte[] dump, byte addr) => dump.Length == 256 ? dump[addr] : (byte)0;

    private static (byte addr, byte before, byte after)[] Differ(byte[] a, byte[] b) =>
        Enumerable.Range(0, Math.Min(a.Length, b.Length))
                  .Where(i => a[i] != b[i])
                  .Select(i => ((byte)i, a[i], b[i]))
                  .ToArray();

    // ---------------- load + sampling ----------------

    private static Sample[] Loaded(
        DeviceProfile dev, IProgress<Progress> pr, int step, int steps, string name,
        int threads, int loadSeconds, CancellationToken ct, ref string? aborted)
    {
        var samples = new List<Sample>(loadSeconds);
        int hot = 0;
        long lastWork = 0, lastMs = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var lastCpu = self.TotalProcessorTime;
        using var load = new CpuLoad(Math.Max(1, threads - LoadThreadHeadroom));

        for (int s = 1; clock.ElapsedMilliseconds < loadSeconds * 1000; s++)
        {
            // Cancel ends the phase rather than unwinding it: the seconds already measured are
            // worth keeping, and the caller promises the report holds whatever was measured.
            try { Wait(1000, ct); }
            catch (OperationCanceledException) { aborted = "cancelled"; break; }

            long nowMs = clock.ElapsedMilliseconds;
            long work = load.Iterations;
            var cpu = self.TotalProcessorTime;
            int ms = (int)Math.Max(1, nowMs - lastMs);
            int own = (int)Math.Round((cpu - lastCpu).TotalMilliseconds / (ms * (double)threads) * 100);
            // A refused WMI read is a MISSING second, not a cold, stopped, zero-RPM one. Recording
            // the defaulted struct would pull every average down and, worse, clear the hot counter.
            if (!Ec.TryReadHw(dev, out var hw)) { lastWork = work; lastMs = nowMs; lastCpu = cpu; continue; }

            var sample = new Sample((int)(nowMs / 1000), ms, Math.Clamp(own, 0, 999),
                hw.CpuTemp, hw.GpuTemp, hw.CpuFan, hw.GpuFan,
                hw.CpuRpm, hw.GpuRpm, Perf.CpuClockMhz(), Perf.GpuUsage(),
                (work - lastWork) * 1000 / ms, Perf.CpuWatts());
            lastWork = work; lastMs = nowMs; lastCpu = cpu;
            samples.Add(sample);

            Report(pr, step, steps, name, "load", clock.ElapsedMilliseconds / (loadSeconds * 1000.0),
                $"{hw.CpuTemp} °C  ·  {hw.CpuFan} %  ·  {sample.ClockMhz} MHz");

            // Losing mains mid-run does not spoil one number, it spoils every number after it:
            // the firmware caps power on battery, which is exactly why the run refuses to start there.
            if (!OnAc()) { aborted = $"the charger was unplugged during {name}"; break; }

            // The run heats the graphics chip as well, so the ceiling watches both. A sensor that is
            // not there reads zero and so never trips it.
            bool cpuHot = hw.CpuTemp >= HotCeiling, gpuHot = hw.GpuTemp >= HotCeiling;
            hot = cpuHot || gpuHot ? hot + 1 : 0;
            if (hot >= HotSamplesToAbort)
            {
                string which = cpuHot && gpuHot ? "CPU and GPU" : cpuHot ? "CPU" : "GPU";
                aborted = $"{which} stayed at {HotCeiling} °C or above for {HotSamplesToAbort} s during {name}";
                break;
            }
        }
        return samples.ToArray();
    }

    private static void Settle(IProgress<Progress> pr, int step, int steps, string name, int seconds, CancellationToken ct)
    {
        for (int s = 1; s <= seconds; s++)
        {
            Wait(1000, ct);
            Report(pr, step, steps, name, "settle", s / (double)seconds, "");
        }
    }

    private static void Report(IProgress<Progress> pr, int step, int steps, string name, string stage, double f, string live) =>
        pr.Report(new Progress(step, steps, name, stage, Math.Clamp(f, 0, 1), live));

    /// <summary>Sleep that a cancel actually interrupts.</summary>
    private static void Wait(int ms, CancellationToken ct)
    {
        if (ct.WaitHandle.WaitOne(ms)) ct.ThrowIfCancellationRequested();
    }

    private static bool OnAc() =>
        SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>
    /// How much of the machine is ALREADY in use, sampled over a few seconds before a single byte
    /// is written. Kernel time includes idle on Windows, so the busy fraction is what is left of it.
    /// Returns -1 when the call is unavailable, which is treated as "cannot tell, carry on".
    /// </summary>
    private static int MachineBusy(CancellationToken ct)
    {
        if (!GetSystemTimes(out long i0, out long k0, out long u0)) return -1;
        Wait(PreflightSeconds * 1000, ct);
        if (!GetSystemTimes(out long i1, out long k1, out long u1)) return -1;
        double total = (k1 - k0) + (u1 - u0);
        if (total <= 0) return -1;
        return (int)Math.Round(Math.Clamp((total - (i1 - i0)) / total, 0, 1) * 100);
    }

    /// <summary>Whether a run may start, and why not when it may not (already localised).</summary>
    public static string? Blocked(DeviceProfile? dev, bool writable, bool simulating)
    {
        if (simulating) return Lang.T("pt_block_sim");
        if (dev == null) return Lang.T("pt_block_unknown");
        // The report is built on full register snapshots, which the backup WMI path cannot take.
        if (Ec.OnBackupPath) return Lang.T("ec_err_backup_path");
        if (!writable) return Lang.T("pt_block_locked");
        if (!OnAc()) return Lang.T("pt_block_battery");
        return null;
    }

    // ---------------- synthetic load ----------------

    /// <summary>
    /// All-core busy work whose completed iterations are the measurement. The absolute number means
    /// nothing; the ratio between phases is the point, and it is the one figure here that reflects
    /// delivered performance rather than a sensor. Threads run below normal priority so the window
    /// keeps repainting, which costs the same in every phase and so cancels out of the comparison.
    /// </summary>
    internal sealed class CpuLoad : IDisposable
    {
        private const int Block = 50_000;
        private readonly Thread[] _threads;
        private volatile bool _stop;
        private long _work;
        private double _sink;

        public CpuLoad(int threads)
        {
            _threads = new Thread[Math.Max(1, threads)];
            for (int i = 0; i < _threads.Length; i++)
            {
                _threads[i] = new Thread(Spin)
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = "ghostdeck-load-" + i,
                };
                _threads[i].Start();
            }
        }

        public long Iterations => Interlocked.Read(ref _work);

        private void Spin()
        {
            double x = 0, y = 0;
            while (!_stop)
            {
                // Seeded per block, so every block is identical work. Carrying x and y across blocks
                // lets y climb by a fixed factor until it wraps at 1e12, which takes 9.21e9 iterations
                // and therefore a fixed number of ITERATIONS rather than of seconds. Throughput drifts
                // across that cycle, the cycle lands differently in a fast phase than in a slow one,
                // and the steady window then averages a different part of it in each phase. Measured
                // on the reference board, that alone moved a 25 s window by 9 % with no laptop
                // involved; reseeding brings it under 5 %.
                x = 1.0000001; y = 0.9999999;
                for (int i = 0; i < Block; i++)
                {
                    x = x * y + 1e-9;
                    y = y * 1.000000003 + 1e-9;
                    if (x > 1e12) x *= 1e-12;
                    if (y > 1e12) y *= 1e-12;
                }
                Interlocked.Add(ref _work, Block);
            }
            Interlocked.Exchange(ref _sink, x + y);   // keeps the loop from being optimised away
        }

        public void Dispose()
        {
            _stop = true;
            foreach (var t in _threads) { try { t.Join(3000); } catch { } }
        }
    }

    // ---------------- report ----------------

    private static double Avg(IEnumerable<int> v) { var l = v.ToList(); return l.Count == 0 ? 0 : l.Average(); }

    /// <summary>
    /// Mean of a per-second RATE, weighted by the second it was actually measured over. A plain
    /// mean would let a long, starved interval count the same as a short clean one, which is
    /// exactly the case the figure is supposed to expose.
    /// </summary>
    private static double AvgRate(Sample[] s, Func<Sample, double> pick)
    {
        long ms = s.Sum(x => (long)x.Ms);
        return ms <= 0 ? 0 : s.Sum(x => pick(x) * x.Ms) / ms;
    }

    private static Sample[] Steady(Sample[] s) =>
        s.Length == 0 ? s : s.Where(x => x.Sec > s[^1].Sec - SteadySeconds).ToArray();

    public static string BuildReport(Result r, DeviceProfile dev) => Invariant(() => BuildReportCore(r, dev));

    /// <summary>
    /// How long the copy for the GitHub form may be. GitHub refuses an issue whose text is longer
    /// than 65,536 characters, the other fields of the form included, so the report keeps this
    /// much and leaves the rest of the room to them (#376).
    /// </summary>
    public const int FormBudget = 60000;

    /// <summary>
    /// The text that goes to the clipboard for the issue form. A report that fits is the full
    /// report, unchanged. A longer one (the extended run on a board with a fourth mode: about
    /// 75,000 characters) leaves out the per-second samples of the warm-up and of the repeated
    /// Balanced phases, whose figures stay in the tables above them; if that is still too long,
    /// all per-second samples. The full report is the saved file, named in the copy.
    /// </summary>
    public static (string Text, bool Shortened) BuildFormReport(Result r, DeviceProfile dev, string full, string? savedFile)
    {
        if (full.Length <= FormBudget) return (full, false);
        var leaveOut = RepeatPhases(r);
        string text = Invariant(() => BuildReportCore(r, dev, leaveOut, savedFile));
        if (text.Length > FormBudget)
        {
            leaveOut = new HashSet<string>(r.Phases.Select(p => p.Name));
            if (r.Fourth is { } f) leaveOut.Add(f.Name);
            text = Invariant(() => BuildReportCore(r, dev, leaveOut, savedFile));
        }
        return (text, true);
    }

    /// <summary>The phases whose per-second samples a shortened copy leaves out first: the warm-up and every Balanced after the first.</summary>
    private static HashSet<string> RepeatPhases(Result r)
    {
        var names = new HashSet<string> { WarmUpName };
        if (r.Steps is { } steps)
        {
            string first = BaselineName(r.Options.Extended);
            foreach (var s in steps)
                if (s.Kind == StepKind.Baseline && s.Name != first) names.Add(s.Name);
        }
        return names;
    }

    private static string Invariant(Func<string> build)
    {
        // The report is read on GitHub, not in the reporter's locale, so it is written in invariant
        // English throughout. Without this a Polish machine emits "13,9 s" and "81,0 %" into an
        // otherwise English file, and anything parsing it later has to guess the separator.
        var culture = System.Threading.Thread.CurrentThread.CurrentCulture;
        System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { return build(); }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = culture; }
    }

    private static string BuildReportCore(Result r, DeviceProfile dev, HashSet<string>? leaveOut = null, string? savedFile = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== GhostDeck - power test report ===");
        sb.AppendLine($"Generated: {r.Started:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"App version: {r.AppVersion}");
        sb.AppendLine($"EC firmware: {(string.IsNullOrEmpty(r.Firmware) ? "(unknown)" : r.Firmware)}");
        sb.AppendLine($"Model: {r.Model}  ({r.Tier})");
        sb.AppendLine($"Power source: {(r.OnAc ? "AC" : "battery")}");
        if (r.WinPower.Length > 0) sb.AppendLine($"Windows power (unchanged by the run): {r.WinPower}");
        sb.AppendLine($"Fan Boost (max fans) at the start: {(r.FanBoost ? "ON - fan and temperature columns are flattened by it" : "off")}");
        string startExtra = dev.FourthMode is { } sfm && r.StartShift == sfm.ShiftValue ? $" + {sfm.Name}" : "";
        sb.AppendLine($"State when the run started (restored afterwards): {r.StartProfile}{startExtra}" +
                      $"  (0x{dev.ShiftMode:X2} = 0x{r.StartShift:X2})");
        bool ext = r.Options.Extended;
        int loadSecs = ext ? ExtendedLoadSeconds : LoadSeconds;
        sb.AppendLine(ext
            ? $"Run: EXTENDED - {WarmUpSeconds} s of warm-up on Balanced first (shown, not scored), then Balanced measured before and after every profile"
            : "Run: standard - Silent, Balanced, Extreme, then Balanced again");
        sb.AppendLine($"Load: {Math.Max(1, r.Threads - LoadThreadHeadroom)} threads on {r.Threads} logical processors " +
                      $"({LoadThreadHeadroom} left free so the controller can still be read), {loadSecs} s per phase " +
                      $"after {SettleSeconds} s of settling; the figures below average the last {SteadySeconds} s");
        sb.AppendLine("Graphics load: " + (r.GpuLoaded ? $"ON, {r.GpuAdapter}"
            : r.Options.CpuOnly ? "OFF, processor only by choice - a profile that only lifts a graphics or shared budget would not show here"
            : "OFF - the graphics load could not be started, so processor only: a profile that only lifts a graphics or shared budget would not show here"));
        if (r.Aborted != null) sb.AppendLine($"RUN DID NOT COMPLETE: {r.Aborted}");
        // What the run itself did about the starting profile. No readback: "written back without
        // error" is what is known, and the app re-applies the profile through its normal path
        // after this report is built, so that second attempt is not described here.
        if (r.Wrote)
            sb.AppendLine(r.RestoreError == null
                ? "Restore inside the run: the starting profile's recipe was written back without error"
                : $"RESTORE INSIDE THE RUN FAILED: {r.RestoreError} - check the profile tile after the run");
        sb.AppendLine();

        // ---- the comparison this whole thing exists for ----
        sb.AppendLine("--- Steady state ---");
        sb.AppendLine("Profile        shift fan  CPU C  GPU C  CPU%  GPU%  CPU rpm  GPU rpm  CPU MHz  MHz range  CPU W    work  own    n  gpu");
        string baseName = BaselineName(ext);
        double baseWork = PhaseWork(r, baseName);

        // What a row's work column is a percentage of. Standard: the first Balanced, always.
        // Extended: a profile is read against the average of the Balanced phases either side of
        // it, so a machine that changed speed smoothly over the run cancels out of its figure; the
        // Balanced phases and the warm-up are read against the first Balanced, which shows that
        // trend itself.
        double Reference(string name)
        {
            if (!ext || r.Steps == null) return baseWork;
            int k = Array.FindIndex(r.Steps, s => s.Name == name);
            if (k < 0 || r.Steps[k].Kind is StepKind.Baseline or StepKind.WarmUp) return baseWork;
            var around = Neighbours(r, k).Where(w => w > 0).ToArray();
            return around.Length == 0 ? baseWork : around.Average();
        }

        void Row(string name, Sample[] samples, byte[] dump)
        {
            var st = Steady(samples);
            if (st.Length == 0) { sb.AppendLine($"{name,-14} (not measured)"); return; }
            // A discrete GPU can power down under a CPU-only load, and the controller then reports
            // its temperature, duty and tachometer as zeros. Averaging those in would invent a
            // 34 C graphics chip, so the GPU columns only count the seconds it was awake.
            var gpu = st.Where(x => x.GpuTemp > 0).ToArray();
            string G(Func<Sample, int> pick) => gpu.Length == 0 ? "--" : Avg(gpu.Select(pick)).ToString("F0");
            // A tachometer reading the app rejected as implausible comes back as 0, the same value
            // as a stopped fan. Averaging those in would report a fan slower than it ever ran.
            string R(Sample[] src, Func<Sample, int> pick)
            {
                var v = src.Where(x => pick(x) > 0).Select(pick).ToArray();
                return v.Length == 0 ? "--" : Avg(v).ToString("F0");
            }

            string shift = dump.Length == 256 ? dump[dev.ShiftMode].ToString("X2") : "--";
            string fan = dump.Length == 256 ? dump[dev.FanMode].ToString("X2") : "--";
            double work = AvgRate(st, s => s.Work), refWork = Reference(name);
            string idx = refWork > 0 ? (work / refWork * 100).ToString("F0") : "--";
            string range = $"{st.Min(x => x.ClockMhz)}-{st.Max(x => x.ClockMhz)}";
            // package power: the samples that carried it (none on a processor without the counters)
            var pw = st.Where(x => x.CpuW >= 0).Select(x => x.CpuW).ToArray();
            string watts = pw.Length == 0 ? "--" : pw.Average().ToString("F0");
            sb.AppendLine($"{name,-14} {shift,-5} {fan,-4} " +
                          $"{Avg(st.Select(s => s.CpuTemp)),5:F0}  {G(s => s.GpuTemp),5}  " +
                          $"{Avg(st.Select(s => s.CpuFan)),4:F0}  {G(s => s.GpuFan),4}  " +
                          $"{R(st, s => s.CpuRpm),7}  {R(gpu, s => s.GpuRpm),7}  " +
                          $"{Avg(st.Select(s => s.ClockMhz)),7:F0}  {range,-11}  {watts,5}  {idx,4}  {AvgRate(st, s => s.Own),3:F0}  {st.Length,3}  {gpu.Length,3}");
        }

        // The repeated baseline belongs at the bottom, after the probe: it is the last thing measured
        // and it describes the whole run above it, not the profile next to it.
        var repeat = r.Phases.FirstOrDefault(p => p.Name.EndsWith(RepeatSuffix));
        if (r.Steps is { } order)
        {
            // In the order they ran, the fourth-mode probe in its place among them.
            foreach (var st in order)
            {
                if (st.Kind == StepKind.Restore) continue;
                if (st.Kind == StepKind.Fourth) { if (r.Fourth is { Accepted: true } fp) Row(fp.Name, fp.Samples, fp.DumpLoaded); continue; }
                if (r.Phases.FirstOrDefault(p => p.Name == st.Name) is { } ph) Row(ph.Name, ph.Samples, ph.Dump);
            }
        }
        else
        {
            foreach (var p in r.Phases.Where(p => !p.Name.EndsWith(RepeatSuffix))) Row(p.Name, p.Samples, p.Dump);
            if (r.Fourth is { Accepted: true } f4) Row(f4.Name, f4.Samples, f4.DumpLoaded);
            if (repeat != null) Row(repeat.Name, repeat.Samples, repeat.Dump);
        }
        sb.AppendLine();
        if (ext)
        {
            sb.AppendLine("work = CPU work completed per second in the steady window. A profile's figure is relative to");
            sb.AppendLine("the average of the Balanced phases before and after it (= 100); the Balanced phases and the");
            sb.AppendLine("warm-up are relative to Balanced (1), so they show how the machine itself ran over the run.");
        }
        else
            sb.AppendLine("work = CPU work completed per second in the steady window, Balanced = 100.");
        sb.AppendLine($"n = samples inside that {SteadySeconds} s window. Fewer than {SteadySeconds} of them means the");
        sb.AppendLine("controller was answering slowly or the phase was cut short (cancelled, unplugged, too hot);");
        sb.AppendLine("a handful of samples still describes the window, a couple of them does not.");
        sb.AppendLine("gpu = of those seconds, how many had a readable GPU. A discrete GPU powers down under a");
        sb.AppendLine("CPU-only load and reports zeros, so the GPU columns count only the seconds it was awake;");
        sb.AppendLine("a low gpu count next to a full n is that, not a cool graphics chip.");
        sb.AppendLine("MHz range = lowest and highest clock inside the window. A wide range means the firmware");
        sb.AppendLine("is cycling between two power states, and then the average depends on where the window fell.");
        sb.AppendLine("shift and fan are read back at the END of each phase. A row whose bytes do not match");
        sb.AppendLine("the recipe below was disturbed while it ran (tray menu, hotkey or command line).");
        sb.AppendLine("own = how much of the whole machine's CPU capacity this process had. The load threads run");
        sb.AppendLine("below normal priority, so anything else that wants the CPU takes it first and the work");
        sb.AppendLine($"column then describes the competition, not the profile. A clean run sits a little under");
        sb.AppendLine($"100, because {LoadThreadHeadroom} of the logical processors are deliberately left out of the load.");
        sb.AppendLine("A CPU MHz or work column that does not drop in Silent means the Silent fan value");
        sb.AppendLine("does not cap power on this board, whatever the fan noise does.");

        // ---- did the machine hold still long enough for the table above to mean anything? ----
        if (repeat != null && baseWork > 0)
        {
            double endWork = AvgRate(Steady(repeat.Samples), s => s.Work);
            sb.AppendLine();
            sb.AppendLine("--- Baseline check ---");
            if (endWork <= 0)
            {
                sb.AppendLine("BALANCED was re-run at the end but produced no usable window, so the run cannot say");
                sb.AppendLine("whether it drifted. Read the differences above as approximate.");
            }
            else
            {
                int drift = (int)Math.Round((endWork - baseWork) / baseWork * 100);
                int size = Math.Abs(drift);
                sb.AppendLine("BALANCED is measured twice, once at the start and once at the end, with every other");
                sb.AppendLine("phase in between. The repeat row is normalised to the first one, so its work column is");
                sb.AppendLine("the drift of the whole run: 100 means the machine finished as fast as it started.");
                sb.AppendLine($"Measured: the run ended {size} % {(drift < 0 ? "SLOWER" : "FASTER")} than it started.");
                if (size >= DriftWarnPct)
                {
                    sb.AppendLine($"That is {DriftWarnPct} % or more, so differences between profiles smaller than {size} % are NOT");
                    var firstBase = r.Phases.FirstOrDefault(p => p.Name == baseName);
                    bool uneven = (firstBase != null && Uneven(firstBase.Samples)) || Uneven(repeat.Samples);
                    if (uneven)
                    {
                        // The figure compares two windows; when one of them holds a step or a burst,
                        // it measures that event, and the heat-soak story below would send the
                        // reader after a cause the samples rule out (#170).
                        sb.AppendLine("safe to read as profile differences. Here the two Balanced phases did not run evenly");
                        sb.AppendLine("(see \"Inside the phases\" below), so the figure measures that, not a machine that got");
                        sb.AppendLine("slower or faster over the whole run.");
                    }
                    else
                    {
                        sb.AppendLine("safe to read as profile differences. A machine already at its temperature limit gets");
                        sb.AppendLine("slower as the run goes on, and every phase pays for the ones before it. Ordering here");
                        sb.AppendLine("(Silent, Balanced, Extreme) can then look like a ranking when it is only a running order.");
                    }
                    sb.AppendLine("The EXTENDED run (Report tab -> Power test -> Run length) is built for a machine like this:");
                    sb.AppendLine("it warms the machine up first and measures Balanced before and after every profile, so each");
                    sb.AppendLine("profile is read against its own two neighbours.");
                }
                else
                {
                    sb.AppendLine("That is small, so the comparison above is not being carried by the running order.");
                }
            }
        }

        // ---- the extended run: every profile has a Balanced phase on each side ----
        if (ext && r.Steps is { } plan && baseWork > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- Baseline check ---");
            sb.AppendLine("BALANCED was measured before and after every profile, so each profile above is read against");
            sb.AppendLine("its own two neighbours, and a machine that got slower or faster smoothly over the run cancels");
            sb.AppendLine("out of its figure. What does not cancel out is a change of state between those two");
            sb.AppendLine("neighbours. The Balanced phases themselves, relative to the first:");
            var bases = plan.Where(s => s.Kind == StepKind.Baseline)
                            .Select(s => (s.Name, W: PhaseWork(r, s.Name))).Where(x => x.W > 0).ToArray();
            sb.AppendLine("   " + string.Join("   ", bases.Select(b => $"{b.Name} {b.W / baseWork * 100:F0}")));
            double warm = PhaseWork(r, WarmUpName);
            if (warm > 0)
                sb.AppendLine($"   The warm-up ran at {warm / baseWork * 100:F0} and is not scored: the machine was still cold.");
            for (int k = 0; k < plan.Length; k++)
            {
                if (plan[k].Kind is not (StepKind.Profile or StepKind.Fourth)) continue;
                if (plan[k].Kind == StepKind.Fourth && r.Fourth is not { Accepted: true }) continue;
                var n = Neighbours(r, k);
                if (n[0] <= 0 || n[1] <= 0)
                {
                    sb.AppendLine($"{plan[k].Name,-14} has only one measured Balanced neighbour, so its figure is approximate.");
                    continue;
                }
                int gap = (int)Math.Round(Math.Abs(n[1] - n[0]) / n[0] * 100);
                sb.AppendLine(gap >= DriftWarnPct
                    ? $"{plan[k].Name,-14} sits between two Balanced phases that differ by {gap} %: the machine changed state while it ran, so a difference smaller than {gap} % is NOT safe to read."
                    : $"{plan[k].Name,-14} sits between two Balanced phases that differ by {gap} %: readable to within that.");
            }
        }

        // A phase that changed speed halfway, or spiked inside its window, has an average that
        // depends on where the window fell. Name those phases and what the clock did, so the
        // reader can see it without digging through the samples.
        var shapes = r.Phases.Select(p => Shape(p.Name, p.Samples))
                             .Where(sh => sh != null && (sh.Step || sh.Burst)).Select(sh => sh!).ToArray();
        if (shapes.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- Inside the phases ---");
            sb.AppendLine($"Each phase runs for {loadSecs} s and the table above averages its last {SteadySeconds} s. These");
            sb.AppendLine("phases did not run evenly, so their averages depend on where that window fell:");
            foreach (var sh in shapes)
            {
                // The median, not the average, describes the window a burst sits in: the
                // average is what the burst already moved.
                string line = sh.Step
                    ? $"{sh.Name,-14} about {sh.EarlyMhz} MHz until second {sh.StepSec}, then about {sh.MedianMhz} MHz to the end (the window)."
                    : $"{sh.Name,-14} about {sh.MedianMhz} MHz through the window";
                if (sh.Burst)
                {
                    bool up = (sh.PeakMhz - sh.MedianMhz) >= (sh.MedianMhz - sh.LowMhz);
                    string spike = up ? $"a burst peaking at {sh.PeakMhz} MHz (second {sh.PeakSec})"
                                      : $"a dip to {sh.LowMhz} MHz (second {sh.LowSec})";
                    line += sh.Step ? $" Inside the window: {spike}." : $", with {spike} inside it.";
                }
                else if (!sh.Step) line += ".";
                sb.AppendLine(line);
            }
            sb.AppendLine("A step with the temperature falling alongside is not the machine overheating; the");
            sb.AppendLine("report does not know what caused it, only that the phase was not one steady state.");
        }

        // A run on a busy machine produces confident numbers that are simply wrong, which is the
        // one failure this whole feature exists to avoid. Say so at the top of the file, loudly.
        if (WasBusy(r))
        {
            var loads = Loads(r);
            sb.AppendLine();
            sb.AppendLine("!! THE MACHINE WAS NOT IDLE. Treat the work column as unreliable and re-run !!");
            foreach (var l in loads)
                sb.AppendLine($"   {l.Name,-14} had {l.Own,5:F1} % of the CPU");
            sb.AppendLine($"   A clean run on this processor sits near {ExpectedOwn(r):F0} % " +
                          $"({LoadThreadHeadroom} of the {r.Threads} logical processors are deliberately left free).");

            // An equal shortfall cancels out of the ratio; an uneven one does not. Name the phases
            // whose share differed from the baseline's, and which way it pushed their work column,
            // rather than quietly "correcting" a number nobody could then check.
            foreach (var l in loads)
            {
                if (l.Name == baseName) continue;
                double skew = Skew(loads, l, baseName);
                if (Math.Abs(skew - 1) <= MaxShareSkew) continue;
                int off = (int)Math.Round(Math.Abs(1 - skew) * 100);
                sb.AppendLine($"   {l.Name} did not get the same share as {baseName} ({l.Own:F1} % against " +
                              $"{loads.First(x => x.Name == baseName).Own:F1} %), so its work column reads about " +
                              $"{off} % {(skew < 1 ? "LOWER" : "HIGHER")} than an even run would give.");
            }

            sb.AppendLine("   Something outside GhostDeck was using the processor. Working on the machine while");
            sb.AppendLine("   the test runs is the usual cause and a browser is enough on its own; a virus scan of");
            sb.AppendLine("   a freshly downloaded file is the other, and it keeps going for minutes afterwards.");
            sb.AppendLine($"   Run it again and do not touch the machine while it runs, about {(ext ? "twelve" : "five")} minutes.");
        }

        // Separate from the block above on purpose. A slow controller answer is not other software
        // competing for the machine, it is this test's own all-core load leaving the WMI provider
        // nothing to answer on, so calling it "not idle" would send the reader looking for a
        // culprit that is not there. It costs samples, never accuracy: every figure is a rate over
        // the interval it was actually measured across.
        var slow = Loads(r).Where(l => l.SlowestMs > SlowSampleMs).ToArray();
        if (slow.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Note: the controller was slow to answer while the load ran.");
            foreach (var l in slow)
                sb.AppendLine($"   {l.Name,-14} waited up to {l.SlowestMs / 1000.0:F1} s for one reading");
            sb.AppendLine("   That is this test starving the service it reads through, not other software.");
            sb.AppendLine("   It costs samples (see the n column), not accuracy.");
        }
        sb.AppendLine();
        sb.AppendLine("--- Bytes written for each profile ---");
        foreach (var p in r.Phases)
            sb.AppendLine($"{p.Name,-14} {string.Join("  ", p.Written.Select(w => $"0x{w.addr:X2}=0x{w.val:X2}"))}");
        sb.AppendLine();

        // ---- fourth mode ----
        if (r.Fourth is { } f)
        {
            sb.AppendLine($"--- Fourth shift mode: \"{f.Name}\" (0x{f.Addr:X2} = 0x{f.Requested:X2}) ---");
            sb.AppendLine($"Shift before the write:  0x{f.ShiftBefore:X2}");
            sb.AppendLine($"Shift after the write:   0x{f.ShiftAfterWrite:X2}   -> {(f.Accepted ? "ACCEPTED" : "REFUSED")}");
            sb.AppendLine($"Shift after the revert:  0x{f.ShiftAfterRevert:X2}   -> {(f.Cleared ? "CLEARED" : "STILL SET")}");
            sb.AppendLine($"Drifting on their own (two idle dumps {ProbeGapSeconds} s apart, no write between): " +
                          (f.Drift.Length == 0 ? "none" : string.Join(" ", f.Drift.Select(a => $"0x{a:X2}"))));
            sb.AppendLine("Moved with the write (drift excluded): " +
                          (f.Moved.Length == 0 ? "nothing besides the shift register"
                           : string.Join("  ", f.Moved.Select(m => $"0x{m.addr:X2} {m.before:X2}->{m.after:X2}"))));
            sb.AppendLine();
        }

        // ---- raw material ----
        sb.AppendLine("--- Per-second samples (sec, ms since the previous one, own% of the machine,");
        sb.AppendLine("    CPU C, GPU C, CPU fan%, GPU fan%, CPU rpm, GPU rpm, MHz, GPU load%, work per second, CPU W) ---");
        var omitted = leaveOut == null ? new List<string>()
            : r.Phases.Select(p => p.Name).Concat(r.Fourth is { Samples.Length: > 0 } f0 ? new[] { f0.Name } : Array.Empty<string>())
                .Where(leaveOut.Contains).ToList();
        string where = savedFile != null ? $"the saved file {savedFile}" : "the full report, which could not be saved to a file";
        if (omitted.Count > 0)
        {
            sb.AppendLine($"This copy is shortened to fit GitHub's issue form ({FormBudget:N0} characters at most): the samples of");
            sb.AppendLine($"{string.Join(", ", omitted)} are only in {where}. Their figures are in the tables above.");
        }
        foreach (var p in r.Phases) Samples(p.Name, p.Samples);
        if (r.Fourth is { } fs && fs.Samples.Length > 0) Samples(fs.Name, fs.Samples);

        void Samples(string name, Sample[] samples)
        {
            sb.AppendLine();
            sb.AppendLine($"[{name}]");
            if (omitted.Contains(name)) { sb.AppendLine("(left out of this copy, see above)"); return; }
            foreach (var s in samples)
                sb.AppendLine($"{s.Sec,3}  {s.Ms,5}  {s.Own,3}  {s.CpuTemp,3}  {s.GpuTemp,3}  {s.CpuFan,3}  {s.GpuFan,3}  " +
                              $"{s.CpuRpm,5}  {s.GpuRpm,5}  {s.ClockMhz,5}  {s.GpuUsage,3}  {s.Work,12}  {(s.CpuW >= 0 ? s.CpuW.ToString("F0") : "--"),5}");
        }

        sb.AppendLine();
        sb.AppendLine("--- EC dumps (256 bytes each) ---");
        Dump("BEFORE THE RUN", r.DumpBefore);
        foreach (var p in r.Phases) Dump(p.Name + " (loaded)", p.Dump);
        if (r.Fourth is { } fd)
        {
            Dump(fd.Name + " - before the write", fd.DumpBefore);
            Dump(fd.Name + " - after the write", fd.DumpAfterWrite);
            Dump(fd.Name + " - loaded", fd.DumpLoaded);
            Dump(fd.Name + " - after the revert", fd.DumpAfterRevert);
        }

        void Dump(string name, byte[] d)
        {
            sb.AppendLine();
            sb.AppendLine($"[{name}]");
            if (d.Length != 256) { sb.AppendLine("(not captured)"); return; }
            for (int row = 0; row < 256; row += 16)
            {
                sb.Append($"{row:X2}: ");
                for (int c = 0; c < 16; c++) sb.Append($"{d[row + c]:X2} ");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Whether something outside the app was taking the processor while the run measured it.
    /// The numbers still describe something, just not the profile, so this has to reach the page
    /// and not only the bottom of a text file nobody opens before pasting it.
    /// </summary>
    public static bool WasBusy(Result r)
    {
        var loads = Loads(r);
        double floor = ExpectedOwn(r) - OwnShareSlack;
        string baseName = BaselineName(r.Options.Extended);
        return loads.Any(l => l.Own < floor || Math.Abs(Skew(loads, l, baseName) - 1) > MaxShareSkew);
    }

    /// <summary>Steady-window work of the named phase, 0 when it was not measured.</summary>
    private static double PhaseWork(Result r, string name) =>
        r.Phases.FirstOrDefault(p => p.Name == name) is { } p ? AvgRate(Steady(p.Samples), s => s.Work) : 0;

    /// <summary>
    /// Steady work of the Balanced phases just before and just after step k of the plan
    /// (0 = not measured). The extended run reads every profile against these two.
    /// </summary>
    private static double[] Neighbours(Result r, int k)
    {
        var steps = r.Steps!;
        int before = k > 0 ? Array.FindLastIndex(steps, k - 1, s => s.Kind == StepKind.Baseline) : -1;
        int after = Array.FindIndex(steps, k + 1, s => s.Kind == StepKind.Baseline);
        return new[] { before < 0 ? 0 : PhaseWork(r, steps[before].Name), after < 0 ? 0 : PhaseWork(r, steps[after].Name) };
    }

    /// <summary>
    /// The standard run's drift in percent: the repeated Balanced against the first, signed
    /// (negative = the run ended slower). Null when either was not measured.
    /// </summary>
    public static int? Drift(Result r)
    {
        if (r.Options.Extended) return null;
        double a = PhaseWork(r, BaselineName(false));
        var repeat = r.Phases.FirstOrDefault(p => p.Name.EndsWith(RepeatSuffix));
        double b = repeat == null ? 0 : AvgRate(Steady(repeat.Samples), s => s.Work);
        return a <= 0 || b <= 0 ? null : (int)Math.Round((b - a) / a * 100);
    }

    /// <summary>A standard run whose drift is past the warning bar: the extended run is the answer, not a repeat.</summary>
    public static bool Drifted(Result r) => Drift(r) is { } d && Math.Abs(d) >= DriftWarnPct;

    /// <summary>The share of the machine a clean run's load gets: every logical processor
    /// except the reserved headroom. The busy bar is this minus <see cref="OwnShareSlack"/>.</summary>
    private static double ExpectedOwn(Result r) =>
        Math.Max(1, r.Threads - LoadThreadHeadroom) * 100.0 / Math.Max(1, r.Threads);

    /// <summary>How much of the machine each phase actually got, and its worst sampling gap.</summary>
    private sealed record PhaseLoad(string Name, double Own, int SlowestMs);

    private static PhaseLoad[] Loads(Result r) =>
        r.Phases.Select(p => (p.Name, St: Steady(p.Samples)))
                .Concat(r.Fourth is { Accepted: true } f
                            ? new[] { (f.Name, St: Steady(f.Samples)) }
                            : Array.Empty<(string Name, Sample[] St)>())
                .Where(x => x.St.Length > 0)
                .Select(x => new PhaseLoad(x.Name, AvgRate(x.St, s => s.Own), x.St.Max(s => s.Ms)))
                .ToArray();

    /// <summary>A phase's share against the baseline phase's: 1 = they competed on equal terms.</summary>
    private static double Skew(PhaseLoad[] loads, PhaseLoad p, string baseName)
    {
        var baseline = loads.FirstOrDefault(x => x.Name == baseName);
        return baseline == null || baseline.Own <= 0 ? 1 : p.Own / baseline.Own;
    }

    /// <summary>One-line verdict for the page and the issue title.</summary>
    public static string Summary(Result r)
    {
        if (r.PreBusyPct > 0) return string.Format(Lang.T("pt_res_prebusy"), r.PreBusyPct);
        if (r.Aborted != null) return string.Format(Lang.T("pt_res_aborted"), r.Aborted);
        string busy = WasBusy(r) ? Lang.T("pt_res_busy") + "  " : "";
        // A standard run that drifted past the bar: say so here, where the reader is, and point at
        // the run that is built for it. The page pre-selects it for the next start.
        string drift = Drifted(r) ? "  " + string.Format(Lang.T("pt_res_drift"), Math.Abs(Drift(r)!.Value)) : "";
        if (r.Fourth is not { } f) return busy + Lang.T("pt_res_done") + drift;
        if (!f.Accepted) return busy + string.Format(Lang.T("pt_res_refused"), f.Name) + drift;
        return busy + string.Format(Lang.T(f.Cleared ? "pt_res_accepted" : "pt_res_stuck"), f.Name) + drift;
    }
}
