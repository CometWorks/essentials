using System;
using System.Collections.Generic;
using System.Threading;
using Shared.Config;
using Shared.Core;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// One configured auto command at runtime. It owns the trigger schedule and the
/// stable run generation; <see cref="StepDirector"/> owns the runs themselves.
/// The trigger decision logic is deliberately kept here, with the game facts
/// passed in, so it can be driven by a fake clock and fake facts in tests.
/// </summary>
internal sealed class AutoCommandRuntime : IStepOwner
{
    /// <summary>The most runs one command may have going at once, whatever started them.</summary>
    internal const int MaxRuns = 8;

    /// <summary>The <see cref="Problem"/> of a command with no steps.</summary>
    internal const string NoStepsProblem = "it has no steps";

    /// <summary>The <see cref="Problem"/> of a sim speed command whose threshold ratio is not from 0 to 1.</summary>
    internal const string SimSpeedRatioProblem = "sim speed ratio must be a number from 0 to 1";

    private readonly object sync = new object();
    private readonly Func<DateTime> clock;
    private readonly Action<string> log;

    private AutoCommand config;
    private int generation;
    private StepDirector.RunHandle? timedRun;
    private StepDirector.RunHandle? scheduledRun;
    private DateTime nextRun = DateTime.MinValue;
    private bool startPending;
    private DateTime retryFor = DateTime.MaxValue;
    private DateTime retryDay;
    private DateTime simDwellSince = DateTime.MinValue;
    private bool simAwaitingRecovery;
    private DateTime lastRunUtc = DateTime.MinValue;
    private bool warnedFull;
    private string loggedProblem;

    /// <param name="sessionStarted">
    /// True when the world's first tick has passed already: an OnStart command that appears later
    /// waits for the next world, as in Sens Essentials.
    /// </param>
    public AutoCommandRuntime(
        string id,
        AutoCommand config,
        Func<DateTime> clock,
        Action<string> log,
        bool sessionStarted = false
    )
    {
        Id = id;
        this.config = config;
        this.clock = clock;
        this.log = log;
        startPending = !sessionStarted;
        FailureName = FailureNameOf(config.Name);
    }

    public string Id { get; }

    public string Name => config.Name ?? "";

    /// <summary>How a failed update of this command is named in the log. Built when the name changes, not each second.</summary>
    internal string FailureName { get; private set; }

    private static string FailureNameOf(string name) => Inv($"Auto command '{name}'");

    public AutoCommand Config => config;

    public int RunGeneration => Volatile.Read(ref generation);

    public int RunningCount => StepDirector.HasRuns(this) ? CountRuns() : 0;

    public DateTime? LastRunUtc =>
        lastRunUtc == DateTime.MinValue ? null : lastRunUtc;

    public DateTime? NextRunUtc =>
        nextRun == DateTime.MinValue || nextRun == DateTime.MaxValue ? null : nextRun;

    /// <summary>Why this command cannot run on its own, or null when it can.</summary>
    public string Problem
    {
        get
        {
            // A sim speed event without steps is still a valid heuristic: the
            // steps are edited on the automation entry, not in the sim speed tab.
            if (!HasSteps && config.Trigger != AutoTrigger.SimSpeed)
                return NoStepsProblem;

            string time = AutoCommandRules.TimeProblem(config);
            if (time != null)
                return time;

            if (config.Trigger == AutoTrigger.SimSpeed && config.Compare == TriggerCompare.Equal)
                return "Sim speed needs LessThan or GreaterThan";

            // Sim speed is sampled at most 1, so a ratio outside 0 to 1 would fire at every check or never.
            if (config.Trigger == AutoTrigger.SimSpeed && !TriggerMath.IsRatio(config.TriggerRatio))
                return SimSpeedRatioProblem;

            if (config.Trigger == AutoTrigger.SimSpeed && !TriggerMath.IsRatio(config.HysteresisRatio))
                return "hysteresis ratio must be a number from 0 to 1";

            if (config.Trigger == AutoTrigger.Vote && !TriggerMath.IsRatio(config.TriggerRatio))
                return "vote ratio must be a number from 0 to 1";

            return null;
        }
    }

    /// <summary>
    /// Called once per second while a world is loaded. The first call after a world loads is the
    /// session start, the only one on which an OnStart command runs, whatever it was edited to since.
    /// </summary>
    public void Update(TriggerFacts facts)
    {
        lock (sync)
        {
            bool sessionStart = startPending;
            startPending = false;

            if (config.Trigger is AutoTrigger.Disabled or AutoTrigger.Vote)
                return;

            DateTime now = clock();
            string problem = Problem;
            if (!string.Equals(problem, loggedProblem, StringComparison.Ordinal))
            {
                // Checked every second, so it is said once, when it appears.
                loggedProblem = problem;
                if (problem != null)
                    log?.Invoke(Inv($"Auto command '{Name}' will not run: {problem}"));
            }

            if (problem != null)
            {
                UpdateBlocked(now, problem);
                return;
            }

            switch (config.Trigger)
            {
                case AutoTrigger.OnStart:
                    if (sessionStart)
                        StartRun("OnStart", onlyIfIdle: false, timed: false, out _);
                    return;

                case AutoTrigger.Timed:
                    UpdateTimed(now);
                    return;

                case AutoTrigger.Scheduled:
                    UpdateScheduled(now);
                    return;

                case AutoTrigger.PlayerCount:
                    UpdateCount(now, facts.OnlinePlayers, "PlayerCount");
                    return;

                case AutoTrigger.GridCount:
                    UpdateCount(now, facts.Grids, "GridCount");
                    return;

                case AutoTrigger.SimSpeed:
                    UpdateSimSpeed(now, facts.SimSpeed);
                    return;
            }
        }
    }

    /// <summary>
    /// A blocked Timed or Scheduled command with no steps keeps its schedule, so it runs as soon as it
    /// has steps. One blocked for another reason forgets its schedule, which starts again from the
    /// moment it can run, so a time that passed while it was blocked is not run late.
    /// </summary>
    private void UpdateBlocked(DateTime now, string problem)
    {
        if (config.Trigger is not (AutoTrigger.Timed or AutoTrigger.Scheduled))
            return;

        if (!string.Equals(problem, NoStepsProblem, StringComparison.Ordinal))
        {
            nextRun = DateTime.MinValue;
            return;
        }

        if (config.Trigger == AutoTrigger.Timed)
            UpdateTimed(now);
        else
            UpdateScheduled(now);
    }

    /// <summary>Starts a manual run, or a run requested by another command.</summary>
    public bool Start(string reason, bool onlyIfIdle = false) =>
        StartManual(reason, onlyIfIdle) == RunOutcome.Started;

    /// <summary>
    /// Starts a manual run and says why it did not start. Manual runs are allowed even when the
    /// trigger's interval is not usable automatically; a command with no steps cannot run, and
    /// neither can one with a step delay that is not a time, since it would run every step back
    /// to back. Several runs may go at once, up to <see cref="MaxRuns"/>.
    /// </summary>
    internal RunOutcome StartManual(string reason, bool onlyIfIdle = false)
    {
        lock (sync)
        {
            if (!HasSteps)
                return RunOutcome.NoSteps;

            if (AutoCommandRules.BadDelayStep(config) > 0)
                return RunOutcome.BadTime;

            return OutcomeOf(StartRun(reason, onlyIfIdle, timed: false, out _));
        }
    }

    /// <summary>
    /// Starts the run a vote that passed asked for. <paramref name="generation"/> is the run generation
    /// read when the vote started: a command cancelled since then does not start. Nothing starts either
    /// when the command is no longer a vote command, or cannot run.
    /// </summary>
    /// <param name="generation">The <see cref="RunGeneration"/> when the vote started.</param>
    internal RunOutcome StartVoted(int generation)
    {
        lock (sync)
        {
            if (config.Trigger != AutoTrigger.Vote || Problem != null)
                return RunOutcome.NotStarted;

            return OutcomeOf(StartRun("vote", false, false, generation, out _));
        }
    }

    private static RunOutcome OutcomeOf(StepDirector.StartResult result)
    {
        switch (result)
        {
            case StepDirector.StartResult.Started:
                return RunOutcome.Started;
            case StepDirector.StartResult.TooManyRuns:
                return RunOutcome.TooManyRuns;
            case StepDirector.StartResult.NoSteps:
                return RunOutcome.NoSteps;
            case StepDirector.StartResult.NoWorld:
                return RunOutcome.NoWorld;
            default:
                return RunOutcome.NotStarted;
        }
    }

    /// <summary>Stops every run of this command, including one executing now.</summary>
    public void Cancel()
    {
        lock (sync)
        {
            Interlocked.Increment(ref generation);
            timedRun = null;
            scheduledRun = null;
            nextRun = ScheduleFromNow(clock());
        }

        StepDirector.Drop(this);
    }

    /// <summary>A new world: runs were dropped by <see cref="StepDirector.Clear"/>; reset the schedule.</summary>
    public void ResetWorld()
    {
        lock (sync)
        {
            startPending = true;
            timedRun = null;
            scheduledRun = null;
            retryFor = DateTime.MaxValue;
            simDwellSince = DateTime.MinValue;
            simAwaitingRecovery = false;
            nextRun = DateTime.MinValue;
        }
    }

    /// <summary>Applies an edited config. Runs already going keep their step array.</summary>
    public void UpdateConfig(AutoCommand updated)
    {
        lock (sync)
        {
            bool scheduleChanged =
                config.Trigger != updated.Trigger
                || !string.Equals(config.Interval, updated.Interval, StringComparison.Ordinal)
                || config.DayOfWeek != updated.DayOfWeek;

            // The recovery state belongs to the SimSpeed trigger; editing the cooldown keeps it.
            if (config.Trigger != updated.Trigger)
                simAwaitingRecovery = false;

            if (!string.Equals(config.Name, updated.Name, StringComparison.Ordinal))
                FailureName = FailureNameOf(updated.Name);

            config = updated;
            if (!scheduleChanged)
                return;

            StopTriggerRun(timedRun);
            StopTriggerRun(scheduledRun);
            timedRun = null;
            scheduledRun = null;
            retryFor = DateTime.MaxValue;
            simDwellSince = DateTime.MinValue;
            nextRun = DateTime.MinValue;
        }
    }

    private void UpdateTimed(DateTime now)
    {
        if (!TriggerMath.TryParseSpan(config.Interval, out TimeSpan interval) || interval <= TimeSpan.Zero)
            return;

        if (timedRun is { } handle)
        {
            if (StepDirector.IsGoing(handle))
                return;

            timedRun = null;
            nextRun =
                StepDirector.LastStepOf(handle) is { } lastStep
                    ? TriggerMath.SafeAdd(lastStep, interval)
                    : TriggerMath.SafeAdd(now, interval);
        }

        if (nextRun == DateTime.MinValue)
            nextRun = TriggerMath.SafeAdd(now, interval);

        if (now < nextRun)
            return;

        StepDirector.StartResult result = StartRun("Timed", false, timed: true, out var started);
        if (result == StepDirector.StartResult.Started)
        {
            timedRun = started;
            nextRun = DateTime.MaxValue;
        }
        else if (result != StepDirector.StartResult.NoSteps)
        {
            // With no steps it stays due, so it runs as soon as it has steps.
            nextRun = TriggerMath.SafeAdd(now, TimeSpan.FromSeconds(1));
        }
    }

    private void UpdateScheduled(DateTime now)
    {
        if (!TriggerMath.TryParseSpan(config.Interval, out TimeSpan timeOfDay) || timeOfDay >= TimeSpan.FromDays(1))
            return;

        if (nextRun == DateTime.MinValue)
            nextRun = NextScheduledRun(now);

        if (scheduledRun is { } previous && StepDirector.IsGoing(previous))
        {
            nextRun = NextScheduledRun(now);
            return;
        }

        if (retryFor == nextRun && retryDay != LocalClock.FromUtc(now).Date)
        {
            nextRun = NextScheduledRun(now);
            return;
        }

        if (now < nextRun)
            return;

        DateTime due = nextRun == DateTime.MinValue ? now : nextRun;
        DateTime dueLocal = LocalClock.FromUtc(due);
        if (!TriggerMath.DayMatches(config.DayOfWeek, dueLocal.DayOfWeek))
        {
            nextRun = NextScheduledRun(now);
            return;
        }

        StepDirector.StartResult result = StartRun("Scheduled", false, timed: false, out var started);
        if (result == StepDirector.StartResult.Started)
        {
            scheduledRun = started;
            nextRun = NextScheduledRun(now);
        }
        else if (retryFor != nextRun)
        {
            retryFor = nextRun;
            retryDay = LocalClock.FromUtc(now).Date;
        }
    }

    /// <summary>
    /// A count trigger looks at the count once per Interval, whatever the answer, and starts the
    /// command when the count matches and no run of it is going.
    /// </summary>
    private void UpdateCount(DateTime now, double value, string reason)
    {
        if (now < nextRun)
            return;

        if (!TriggerMath.TryParseSpan(config.Interval, out TimeSpan interval) || interval <= TimeSpan.Zero)
            return;

        nextRun = TriggerMath.SafeAdd(now, interval);

        if (!TriggerMath.Compare(value, config.TriggerCount, config.Compare))
            return;

        StartRun(reason, onlyIfIdle: true, timed: false, out _);
    }

    /// <summary>
    /// A sim speed event counts only once its cooldown has passed, and starts its hold timer over
    /// while a run of it is going. After the cooldown the condition must hold for TriggerCount
    /// seconds in a row; a hysteresis, when on, must also have recovered since the last run.
    /// </summary>
    private void UpdateSimSpeed(DateTime now, double ratio)
    {
        bool hysteresis = config.HysteresisEnabled;

        if (!TriggerMath.Compare(ratio, config.TriggerRatio, config.Compare))
        {
            simDwellSince = DateTime.MinValue;

            // A recovery counts at any time after a run, including during the cooldown.
            // The cooldown only delays the next run.
            if (
                hysteresis
                && simAwaitingRecovery
                && TriggerMath.IsRecovered(
                    ratio,
                    TriggerMath.RecoveryRatio(config.HysteresisRatio),
                    config.Compare
                )
            )
                simAwaitingRecovery = false;

            return;
        }

        if (StepDirector.HasRuns(this))
        {
            // A run is going, so the hold timer starts over once it has ended.
            simDwellSince = DateTime.MinValue;
            return;
        }

        if (hysteresis && simAwaitingRecovery)
        {
            // Still waiting for sim speed to recover, so no dwell time builds up.
            simDwellSince = DateTime.MinValue;
            return;
        }

        // Nothing is counted during the cooldown: the hold timer starts when it ends.
        if (now < nextRun)
            return;

        if (simDwellSince == DateTime.MinValue)
            simDwellSince = now;

        if ((now - simDwellSince).TotalSeconds < config.TriggerCount)
            return;

        StepDirector.StartResult result = StartRun("SimSpeed", onlyIfIdle: true, timed: false, out _);
        if (result != StepDirector.StartResult.Started)
            return;

        simDwellSince = DateTime.MinValue;
        simAwaitingRecovery = hysteresis;
        nextRun = TriggerMath.SafeAdd(now, TriggerMath.Cooldown(config.Interval));
    }

    private bool HasSteps => config.Steps != null && config.Steps.Count > 0;

    private StepDirector.StartResult StartRun(
        string reason,
        bool onlyIfIdle,
        bool timed,
        out StepDirector.RunHandle handle
    ) => StartRun(reason, onlyIfIdle, timed, RunGeneration, out handle);

    private StepDirector.StartResult StartRun(
        string reason,
        bool onlyIfIdle,
        bool timed,
        int generation,
        out StepDirector.RunHandle handle
    )
    {
        if (!HasSteps)
        {
            handle = default;
            return StepDirector.StartResult.NoSteps;
        }

        AutoStep[] steps = BuildSteps(timed);
        StepDirector.StartResult result = StepDirector.Start(
            this,
            generation,
            string.IsNullOrWhiteSpace(Name) ? "(unnamed)" : Name,
            steps,
            onlyIfIdle,
            MaxRuns,
            out handle
        );

        if (result == StepDirector.StartResult.Started)
        {
            lastRunUtc = clock();
            warnedFull = false;
            log?.Invoke($"Auto command '{Name}' started ({reason})");
        }
        else if (result == StepDirector.StartResult.TooManyRuns && !warnedFull)
        {
            warnedFull = true;
            log?.Invoke(TooManyRunsText());
        }

        return result;
    }

    private string TooManyRunsText() =>
        Inv($"Auto command '{Name}' already has {MaxRuns} runs going, so another was not started.");

    private AutoStep[] BuildSteps(bool timed)
    {
        List<CommandStep> configured = config.Steps ?? new List<CommandStep>();
        AutoStep[] steps = new AutoStep[configured.Count];
        for (int i = 0; i < configured.Count; i++)
        {
            CommandStep step = configured[i];
            // A blank delay is no wait. One that is not a time never gets here: the command is
            // refused first, since read as zero it would run every step back to back.
            if (!TriggerMath.TryParseSpan(step.Delay, out TimeSpan delay))
                delay = TimeSpan.Zero;

            steps[i] = new AutoStep(
                step.Command,
                delay,
                step.ShellScript,
                step.ShellTimeoutSeconds,
                step
            );
        }

        if (timed && steps.Length > 0)
        {
            AutoStep last = steps[steps.Length - 1];
            steps[steps.Length - 1] = new AutoStep(
                last.Command,
                TimeSpan.Zero,
                last.ShellScript,
                last.ShellTimeoutSeconds,
                last.Tag
            );
        }

        return steps;
    }

    private DateTime NextScheduledRun(DateTime now)
    {
        // A time of a day or more never runs, and would overflow the date below.
        if (!TriggerMath.TryParseSpan(config.Interval, out TimeSpan timeOfDay) || timeOfDay >= TimeSpan.FromDays(1))
            return DateTime.MaxValue;

        DateTime localNow = LocalClock.FromUtc(now);
        DateTime candidate = localNow.Date + timeOfDay;
        if (candidate <= localNow)
            candidate = candidate.AddDays(1);
        return LocalClock.ToUtc(candidate);
    }

    private DateTime ScheduleFromNow(DateTime now)
    {
        // Timed starts over, and a count trigger looks again one Interval from now: cancelling a
        // run must not make the same count start it again at once.
        if (
            config.Trigger is AutoTrigger.Timed or AutoTrigger.PlayerCount or AutoTrigger.GridCount
            && TriggerMath.TryParseSpan(config.Interval, out TimeSpan interval)
        )
            return TriggerMath.SafeAdd(now, interval);
        if (config.Trigger == AutoTrigger.Scheduled)
            return NextScheduledRun(now);

        // A sim speed cooldown is not ended by cancelling the run it started.
        return config.Trigger == AutoTrigger.SimSpeed ? nextRun : DateTime.MinValue;
    }

    private int CountRuns()
    {
        int count = 0;
        foreach (var run in StepDirector.SnapshotDetails())
        {
            if (ReferenceEquals(run.Owner, this))
                count++;
        }
        return count;
    }

    private static void StopTriggerRun(StepDirector.RunHandle? handle)
    {
        if (handle is { } value)
            StepDirector.Stop(value);
    }
}

/// <summary>What happened when a run was asked for by name or by a vote.</summary>
internal enum RunOutcome
{
    /// <summary>A run was started.</summary>
    Started,

    /// <summary>No auto command has that name.</summary>
    NotFound,

    /// <summary>The command has no steps.</summary>
    NoSteps,

    /// <summary>No world is loaded.</summary>
    NoWorld,

    /// <summary>Nothing started for another reason, for example the command was cancelled meanwhile or is no longer a vote command.</summary>
    NotStarted,

    /// <summary>A step delay is not a time, so starting would run every step back to back.</summary>
    BadTime,

    /// <summary>The command already has the most runs it may have going.</summary>
    TooManyRuns,
}
