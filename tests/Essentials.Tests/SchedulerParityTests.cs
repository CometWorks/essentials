#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Core;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Scheduler behaviour that Sens Essentials' own AutoCommandTests pinned down, ported to the merged
/// scheduler: <see cref="AutoCommandRuntime"/> (triggers, schedule, trigger/config changes) and
/// <see cref="StepDirector"/> (generations, drops, record reuse). Runtimes run on a fake clock; steps
/// that must stay going use an hour-long delay, so no test waits for real time.
/// </summary>
public sealed class SchedulerParityTests : IDisposable
{
    private static readonly List<string> Executed = new();
    private static readonly string[] NewConfigSteps = ["!new-a", "!new-b"];
    private static readonly string[] KeptAndReplacementSteps = ["!first", "!replacement"];
    private static readonly string[] SwitchSteps = ["!switch-a"];
    private static readonly string[] SelfCancelSteps = ["!self-cancel"];
    private static readonly string[] ScheduleOffSteps = ["!sched-off-a"];
    private static readonly TriggerFacts Facts = new TriggerFacts(0, 0, 1);
    private static DateTime now;

    private readonly List<AutoCommandRuntime> runtimes = new();

    public SchedulerParityTests()
    {
        Reset();
    }

    public void Dispose()
    {
        foreach (AutoCommandRuntime runtime in runtimes)
            runtime.Cancel();
        Reset();
    }

    private static void Reset()
    {
        now = new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        StepDirector.Clear();
        WorldSession.End();
        WorldSession.Begin();
        lock (Executed)
            Executed.Clear();
        StepDirector.StepExecutor = step =>
        {
            lock (Executed)
                Executed.Add(step.Command);
        };
        StepDirector.ErrorHandler = (_, _) => { };
        StepDirector.UtcNow = () => now;
    }

    private AutoCommandRuntime Runtime(AutoCommand command)
    {
        AutoCommandRuntime runtime = new AutoCommandRuntime("test-id", command, () => now, _ => { });
        runtimes.Add(runtime);
        return runtime;
    }

    private static AutoCommand Command(
        AutoTrigger trigger,
        string interval = "",
        params CommandStep[] steps
    ) =>
        new AutoCommand
        {
            Id = "test-id",
            Name = "Test",
            Trigger = trigger,
            Interval = interval,
            Steps = steps.ToList(),
        };

    private static CommandStep Step(string command, string delay = "00:00:00") =>
        new CommandStep { Action = StepAction.Command, Command = command, Delay = delay };

    /// <summary>The first step runs at once and the run then waits an hour, so it stays going.</summary>
    private static CommandStep[] LongRun(string first, string second = "!never") =>
        new[] { Step(first, "01:00:00"), Step(second) };

    private static void Pump() => StepDirector.Update();

    private static int Count(string command)
    {
        lock (Executed)
            return Executed.Count(text => text == command);
    }

    private static DateTime Local(int year, int month, int day, int hour, int minute, int second) =>
        LocalClock.ToUtc(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified));

    // ----- Runs and the world ---------------------------------------------

    [Fact]
    public void Nothing_starts_while_no_world_is_loaded()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Disabled, "", Step("!noworld")));
        WorldSession.End();

        bool started = runtime.Start("manual");
        bool preset = StepDirector.StartPreset("preset", new[] { new AutoStep("!noworld-preset", TimeSpan.Zero) });
        WorldSession.Begin();
        Pump();

        Assert.False(started);
        Assert.False(preset);
        Assert.Empty(Executed);
    }

    [Fact]
    public void A_run_started_after_a_cancel_works_and_a_stale_generation_starts_nothing()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Disabled, "", Step("!stale")));
        int stale = runtime.RunGeneration;
        runtime.Cancel();

        StepDirector.StartResult result = StepDirector.Start(
            runtime,
            stale,
            "stale",
            new[] { new AutoStep("!stale", TimeSpan.Zero) },
            false,
            8,
            out _
        );
        Pump();

        Assert.Equal(StepDirector.StartResult.Cancelled, result);
        Assert.Empty(Executed);
        Assert.True(runtime.Start("manual"));
        Pump();
        Assert.Equal(1, Count("!stale"));
    }

    [Fact]
    public void Drop_keeps_a_run_started_after_the_cancel()
    {
        Owner owner = new Owner();
        StepDirector.Start(
            owner,
            owner.RunGeneration,
            "before",
            new[] { new AutoStep("!kept-before", TimeSpan.Zero) },
            false,
            8,
            out _
        );

        // Cancel raises the generation, then drops; a run started in between carries the new generation.
        owner.Cancel();
        Assert.Equal(
            StepDirector.StartResult.Started,
            StepDirector.Start(
                owner,
                owner.RunGeneration,
                "after",
                new[] { new AutoStep("!kept-after", TimeSpan.Zero) },
                false,
                8,
                out _
            )
        );

        StepDirector.Drop(owner);
        Pump();

        Assert.Equal(0, Count("!kept-before"));
        Assert.Equal(1, Count("!kept-after"));
    }

    private sealed class Owner : IStepOwner
    {
        private int generation;

        public int RunGeneration => Volatile.Read(ref generation);

        public void Cancel() => Interlocked.Increment(ref generation);
    }

    [Fact]
    public void An_old_handle_does_not_match_a_run_that_reuses_its_record()
    {
        Owner first = new Owner();
        StepDirector.Start(
            first,
            first.RunGeneration,
            "first",
            new[] { new AutoStep("!reuse-a", TimeSpan.Zero) },
            false,
            8,
            out StepDirector.RunHandle old
        );
        Pump();
        Pump();
        Assert.False(StepDirector.IsGoing(old));

        // Spare records are reused oldest first: start runs until one gets the first run's record.
        List<Owner> owners = new List<Owner>();
        StepDirector.RunHandle? fresh = null;
        for (int i = 0; i < 80 && fresh == null; i++)
        {
            Owner owner = new Owner();
            owners.Add(owner);
            StepDirector.Start(
                owner,
                owner.RunGeneration,
                "second",
                new[] { new AutoStep("!reuse-b", TimeSpan.FromSeconds(60)) },
                false,
                8,
                out StepDirector.RunHandle handle
            );
            if (ReferenceEquals(handle.Run, old.Run))
                fresh = handle;
        }

        // Only the version tells the two runs of one record apart.
        Assert.NotNull(fresh);
        Assert.False(StepDirector.IsGoing(old));
        Assert.True(StepDirector.IsGoing(fresh.Value));
        foreach (Owner owner in owners)
        {
            owner.Cancel();
            StepDirector.Drop(owner);
        }
        Assert.False(StepDirector.IsGoing(fresh.Value));
    }

    [Fact]
    public async Task Cancelling_from_another_thread_while_runs_start_does_not_throw()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Disabled, "", Step("!race-a"), Step("!race-b")));
        Exception? error = null;

        for (int i = 0; i < 100 && error == null; i++)
        {
            runtime.Start("a");
            runtime.Start("b");
            Task cancel = Task.Run(() =>
            {
                try
                {
                    runtime.Cancel();
                }
                catch (Exception e)
                {
                    error = e;
                }
            });
            Pump();
            await cancel;
            Pump();
        }

        runtime.Cancel();
        Pump();

        Assert.Null(error);
        Assert.Equal(0, runtime.RunningCount);
    }

    // ----- Steps and config edits -----------------------------------------

    [Fact]
    public void An_edited_config_supplies_the_steps_of_the_next_run()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Disabled, "", Step("!old")));
        runtime.UpdateConfig(Command(AutoTrigger.Disabled, "", Step("!new-a"), Step("!new-b")));

        Assert.True(runtime.Start("manual"));
        Pump();
        Pump();

        Assert.Equal(NewConfigSteps, Executed, StringComparer.Ordinal);
    }

    [Fact]
    public void A_run_going_keeps_its_steps_when_the_config_is_edited()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Disabled, "", LongRun("!first", "!second")));
        Assert.True(runtime.Start("first run"));
        Pump();

        runtime.UpdateConfig(Command(AutoTrigger.Disabled, "", Step("!replacement")));

        Assert.Equal(1, runtime.RunningCount);
        Assert.True(runtime.Start("second run"));
        Pump();
        Assert.Equal(KeptAndReplacementSteps, Executed, StringComparer.Ordinal);
    }

    [Fact]
    public void A_blank_command_step_does_nothing_and_does_not_throw()
    {
        using AutoCommandExecutor executor = new AutoCommandExecutor(new PluginConfig(), new TestLogger());
        try
        {
            Exception error = Record.Exception(() =>
            {
                executor.RunStepAction(
                    new CommandStep { Action = StepAction.Command, Command = "   ", Delay = "00:00:00" }
                );
                executor.RunStepAction(new CommandStep { Action = StepAction.None });
            });

            Assert.Null(error);
        }
        finally
        {
            Reset();
        }
    }

    // ----- Problems ---------------------------------------------------------

    [Theory]
    [InlineData(AutoTrigger.Timed, "00:00:00", "interval must be at least 1 second")]
    [InlineData(AutoTrigger.Timed, "00:00:00.5", "interval is not a time")]
    [InlineData(AutoTrigger.Timed, "soon", "interval is not a time")]
    [InlineData(AutoTrigger.Scheduled, "24:00:00", "time of day must be below 24:00:00")]
    [InlineData(AutoTrigger.Scheduled, "1.00:00:00", "time of day must be below 24:00:00")]
    public void A_bad_interval_is_a_problem(AutoTrigger trigger, string interval, string expected)
    {
        AutoCommandRuntime runtime = Runtime(Command(trigger, interval, Step("!bad")));

        Assert.Equal(expected, runtime.Problem);
    }

    [Fact]
    public void A_scheduled_time_of_a_day_or_more_never_runs()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Scheduled, "24:00:00", Step("!never")));

        for (int hour = 0; hour < 48; hour++)
        {
            now = now.AddHours(1);
            runtime.Update(Facts);
            Pump();
        }

        Assert.NotNull(runtime.Problem);
        Assert.Empty(Executed);
        Assert.Equal(0, runtime.RunningCount);
    }

    [Fact]
    public void Sim_speed_needs_less_than_or_greater_than()
    {
        AutoCommand command = Command(AutoTrigger.SimSpeed, "00:00:10", Step("!sim"));
        command.Compare = TriggerCompare.Equal;

        Assert.Equal("Sim speed needs LessThan or GreaterThan", Runtime(command).Problem);
    }

    [Theory]
    [InlineData(float.NaN, false)]
    [InlineData(float.PositiveInfinity, false)]
    [InlineData(-0.1f, false)]
    [InlineData(1.5f, false)]
    [InlineData(0f, true)]
    [InlineData(0.5f, true)]
    [InlineData(1f, true)]
    public void A_vote_ratio_is_a_problem_unless_it_is_a_number_from_zero_to_one(float ratio, bool fine)
    {
        AutoCommand command = Command(AutoTrigger.Vote, "00:01:00", Step("!vote"));
        command.TriggerRatio = ratio;

        Assert.Equal(fine, Runtime(command).Problem == null);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-0.1f)]
    [InlineData(1.5f)]
    public void A_sim_speed_ratio_that_is_not_a_number_from_zero_to_one_is_a_problem(float ratio)
    {
        AutoCommand command = Command(AutoTrigger.SimSpeed, "00:00:10", Step("!sim"));
        command.TriggerRatio = ratio;

        Assert.Equal(AutoCommandRuntime.SimSpeedRatioProblem, Runtime(command).Problem);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void A_sim_speed_ratio_from_zero_to_one_is_fine(float ratio)
    {
        AutoCommand command = Command(AutoTrigger.SimSpeed, "00:00:10", Step("!sim"));
        command.TriggerRatio = ratio;

        Assert.Null(Runtime(command).Problem);
    }

    [Fact]
    public void A_sim_speed_ratio_that_is_not_a_number_is_said_once_and_the_command_never_runs()
    {
        List<string> logged = new();
        AutoCommand command = Command(AutoTrigger.SimSpeed, "00:00:10", Step("!sim"));
        command.TriggerRatio = float.NaN;
        command.TriggerCount = 0;
        AutoCommandRuntime runtime = new AutoCommandRuntime("test-id", command, () => now, logged.Add);
        runtimes.Add(runtime);

        for (int second = 0; second < 5; second++)
        {
            runtime.Update(new TriggerFacts(0, 0, 0.1));
            now = now.AddSeconds(1);
            Pump();
        }

        Assert.Equal(
            "Auto command 'Test' will not run: sim speed ratio must be a number from 0 to 1",
            Assert.Single(logged)
        );
        Assert.Empty(Executed);
    }

    // ----- Timed -----------------------------------------------------------

    [Fact]
    public void A_manual_run_does_not_hold_back_the_timed_run()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Timed, "00:00:01", LongRun("!m")));
        runtime.Update(Facts);

        Assert.True(runtime.Start("manual"));
        Pump();
        Assert.Equal(1, Count("!m"));

        now = now.AddSeconds(1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(2, Count("!m"));
        Assert.Equal(2, runtime.RunningCount);
    }

    [Fact]
    public void Editing_the_interval_stops_the_old_timed_run_instead_of_overlapping_it()
    {
        AutoCommand original = Command(AutoTrigger.Timed, "00:00:01", LongRun("!e"));
        AutoCommandRuntime runtime = Runtime(original);
        DateTime start = now;
        runtime.Update(Facts);
        now = start.AddSeconds(1);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, runtime.RunningCount);

        runtime.UpdateConfig(original with { Interval = "00:00:02" });
        Assert.Equal(0, runtime.RunningCount);

        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, Count("!e"));

        now = start.AddSeconds(2);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, Count("!e"));
        Assert.Equal(0, runtime.RunningCount);

        now = start.AddSeconds(3);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(2, Count("!e"));
        Assert.Equal(1, runtime.RunningCount);
    }

    [Fact]
    public void Switching_to_scheduled_during_a_timed_run_ends_the_run()
    {
        AutoCommand original = Command(AutoTrigger.Timed, "00:00:01", LongRun("!switch-a", "!switch-b"));
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);
        now = now.AddSeconds(1);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, runtime.RunningCount);

        runtime.UpdateConfig(original with { Trigger = AutoTrigger.Scheduled, Interval = "23:00:00" });

        Assert.Equal(0, runtime.RunningCount);
        Pump();
        Assert.Equal(SwitchSteps, Executed, StringComparer.Ordinal);
    }

    [Fact]
    public void Disabling_a_timed_command_stops_its_run_but_not_a_manual_one()
    {
        AutoCommand original = Command(AutoTrigger.Timed, "00:00:01", LongRun("!off-a", "!off-b"));
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);
        now = now.AddSeconds(1);
        runtime.Update(Facts);
        Assert.True(runtime.Start("manual"));
        Pump();
        Assert.Equal(2, runtime.RunningCount);

        runtime.UpdateConfig(original with { Trigger = AutoTrigger.Disabled });

        Assert.Equal(1, runtime.RunningCount);
    }

    [Fact]
    public void A_timed_command_that_loses_its_steps_runs_once_it_has_steps_again()
    {
        AutoCommand original = Command(AutoTrigger.Timed, "00:00:01", Step("!late"));
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);

        runtime.UpdateConfig(original with { Steps = new List<CommandStep>() });
        now = now.AddSeconds(3);
        runtime.Update(Facts);
        Pump();
        Assert.Equal("it has no steps", runtime.Problem);
        Assert.Empty(Executed);

        // Its due time was kept, so it runs as soon as it has steps.
        runtime.UpdateConfig(original);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!late"));
    }

    [Fact]
    public void A_timed_command_created_without_steps_runs_as_soon_as_it_has_steps()
    {
        AutoCommand original = Command(AutoTrigger.Timed, "00:00:01");
        AutoCommandRuntime runtime = Runtime(original);
        DateTime start = now;
        runtime.Update(Facts);
        Assert.Equal(start.AddSeconds(1), runtime.NextRunUtc);

        now = start.AddSeconds(3);
        runtime.Update(Facts);
        Pump();
        Assert.Empty(Executed);
        Assert.Equal(start.AddSeconds(1), runtime.NextRunUtc);

        runtime.UpdateConfig(original with { Steps = new List<CommandStep> { Step("!given") } });
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!given"));
    }

    [Fact]
    public void A_timed_command_blocked_by_another_problem_starts_its_interval_again_when_it_can_run()
    {
        AutoCommand good = Command(AutoTrigger.Timed, "01:00:00", Step("!blocked"));
        AutoCommandRuntime runtime = Runtime(good);
        DateTime start = now;
        runtime.Update(Facts);

        runtime.UpdateConfig(good with { Steps = new List<CommandStep> { Step("!blocked", "soon") } });
        now = start.AddHours(5);
        runtime.Update(Facts);
        Assert.Null(runtime.NextRunUtc);

        runtime.UpdateConfig(good);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(0, Count("!blocked"));
        Assert.Equal(start.AddHours(6), runtime.NextRunUtc);
    }

    [Fact]
    public void A_step_that_cancels_its_own_timed_command_stops_the_run_and_restarts_the_interval()
    {
        AutoCommandRuntime runtime = Runtime(
            Command(AutoTrigger.Timed, "00:00:05", Step("!self-cancel"), Step("!self-b"))
        );
        StepDirector.StepExecutor = step =>
        {
            lock (Executed)
                Executed.Add(step.Command);
            if (step.Command == "!self-cancel")
                runtime.Cancel();
        };
        runtime.Update(Facts);
        now = now.AddSeconds(5);
        runtime.Update(Facts);

        Pump();
        Pump();

        Assert.Equal(SelfCancelSteps, Executed, StringComparer.Ordinal);
        Assert.Equal(0, runtime.RunningCount);
        Assert.Equal(now.AddSeconds(5), runtime.NextRunUtc);
    }

    [Fact]
    public void A_timed_command_counts_as_running_during_its_last_step_and_not_after()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Timed, "00:00:01", Step("!last-a"), Step("!last-b")));
        bool? runningInLastStep = null;
        StepDirector.StepExecutor = step =>
        {
            lock (Executed)
                Executed.Add(step.Command);
            if (step.Command == "!last-b")
                runningInLastStep = runtime.RunningCount > 0;
        };
        runtime.Update(Facts);
        now = now.AddSeconds(1);
        runtime.Update(Facts);

        Pump();
        Pump();
        Assert.True(runningInLastStep);
        Pump();

        Assert.Equal(0, runtime.RunningCount);
    }

    // ----- Scheduled -------------------------------------------------------

    [Fact]
    public void A_scheduled_run_due_before_midnight_and_checked_after_it_still_runs()
    {
        now = Local(2026, 6, 10, 23, 59, 58);
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Scheduled, "23:59:59", Step("!midnight")));
        runtime.Update(Facts);

        // The first check after the due time lands after midnight, as a late tick or a save can make it.
        now = Local(2026, 6, 11, 0, 0, 1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!midnight"));
    }

    [Fact]
    public void A_scheduled_run_due_before_midnight_follows_the_day_it_was_due()
    {
        // 2026-06-08 is a Monday. The run is due Monday 23:59:59 and checked on Tuesday.
        now = Local(2026, 6, 8, 23, 59, 58);
        AutoCommand command = Command(AutoTrigger.Scheduled, "23:59:59", Step("!monday"));
        command.DayOfWeek = AutoDayOfWeek.Monday;
        AutoCommandRuntime runtime = Runtime(command);
        runtime.Update(Facts);

        now = Local(2026, 6, 9, 0, 0, 1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!monday"));
    }

    [Fact]
    public void A_scheduled_run_that_cannot_start_is_retried_the_same_day()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Scheduled, "10:00:00", LongRun("!retry")));
        runtime.Update(Facts);
        FillRunCap(runtime);

        // Due, but eight runs are going, so nothing starts and it is tried again.
        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);
        Assert.Equal(8, runtime.RunningCount);

        FreeEveryRun();
        now = Local(2026, 6, 10, 15, 0, 0);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!retry"));
    }

    [Fact]
    public void A_scheduled_run_that_cannot_start_is_retried_only_until_the_end_of_that_day()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Scheduled, "10:00:00", LongRun("!retry-day")));
        runtime.Update(Facts);
        FillRunCap(runtime);

        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);

        // The runs end the next day: that day's retry is over, so nothing runs until the next time of day.
        FreeEveryRun();
        now = Local(2026, 6, 11, 0, 0, 1);
        runtime.Update(Facts);
        now = Local(2026, 6, 11, 9, 59, 59);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(0, Count("!retry-day"));

        now = Local(2026, 6, 11, 10, 0, 1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!retry-day"));
    }

    [Fact]
    public void A_scheduled_command_created_without_steps_runs_that_day_once_it_has_steps()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommand original = Command(AutoTrigger.Scheduled, "10:00:00");
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);

        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);
        Pump();
        Assert.Empty(Executed);

        runtime.UpdateConfig(original with { Steps = new List<CommandStep> { Step("!given-today") } });
        now = Local(2026, 6, 10, 15, 0, 0);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!given-today"));
    }

    [Fact]
    public void A_scheduled_command_without_steps_does_not_run_late_when_it_gets_steps_on_a_later_day()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommand original = Command(AutoTrigger.Scheduled, "10:00:00");
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);
        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);
        now = Local(2026, 6, 11, 0, 0, 1);
        runtime.Update(Facts);

        runtime.UpdateConfig(original with { Steps = new List<CommandStep> { Step("!given-late") } });
        runtime.Update(Facts);
        now = Local(2026, 6, 11, 9, 59, 59);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(0, Count("!given-late"));

        now = Local(2026, 6, 11, 10, 0, 1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(1, Count("!given-late"));
    }

    [Fact]
    public void A_scheduled_command_emptied_for_days_waits_for_its_next_time_when_it_has_steps_again()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommand original = Command(AutoTrigger.Scheduled, "10:00:00", Step("!emptied"));
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);
        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);
        Pump();
        Pump();
        Assert.Equal(1, Count("!emptied"));

        runtime.UpdateConfig(original with { Steps = new List<CommandStep>() });
        for (int day = 11; day <= 14; day++)
        {
            now = Local(2026, 6, day, 12, 0, 0);
            runtime.Update(Facts);
        }

        runtime.UpdateConfig(original);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, Count("!emptied"));

        now = Local(2026, 6, 15, 10, 0, 1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(2, Count("!emptied"));
    }

    [Fact]
    public void Cancelling_a_scheduled_command_with_an_absurd_time_of_day_does_not_throw_and_stops_its_runs()
    {
        AutoCommandRuntime runtime = Runtime(
            Command(AutoTrigger.Scheduled, "9999999:00:00:00", Step("!absurd", "01:00:00"), Step("!never"))
        );
        Assert.True(runtime.Start("manual"));
        Pump();
        Assert.Equal(1, runtime.RunningCount);

        Exception? error = Record.Exception(runtime.Cancel);

        Assert.Null(error);
        Assert.Equal(0, runtime.RunningCount);
        Assert.Null(runtime.NextRunUtc);
    }

    [Fact]
    public void A_voted_run_is_refused_for_a_command_cancelled_since_the_vote_started()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Vote, "00:01:00", Step("!voted")));
        int generation = runtime.RunGeneration;
        runtime.Cancel();

        Assert.Equal(RunOutcome.NotStarted, runtime.StartVoted(generation));
        Pump();
        Assert.Empty(Executed);

        Assert.Equal(RunOutcome.Started, runtime.StartVoted(runtime.RunGeneration));
        Pump();
        Assert.Equal(1, Count("!voted"));
    }

    [Fact]
    public void A_voted_run_does_not_start_once_the_command_is_no_longer_a_vote_command_or_has_a_problem()
    {
        AutoCommand vote = Command(AutoTrigger.Vote, "00:01:00", Step("!voted-edited"));
        AutoCommandRuntime runtime = Runtime(vote);
        int generation = runtime.RunGeneration;

        runtime.UpdateConfig(vote with { Trigger = AutoTrigger.Disabled });
        Assert.Equal(RunOutcome.NotStarted, runtime.StartVoted(generation));

        runtime.UpdateConfig(vote with { Steps = new List<CommandStep>() });
        Assert.Equal(RunOutcome.NotStarted, runtime.StartVoted(generation));

        runtime.UpdateConfig(vote with { TriggerRatio = float.NaN });
        Assert.Equal(RunOutcome.NotStarted, runtime.StartVoted(generation));

        Pump();
        Assert.Empty(Executed);
    }

    [Fact]
    public void A_manual_start_says_why_nothing_started()
    {
        AutoCommandRuntime empty = Runtime(Command(AutoTrigger.Disabled));
        Assert.Equal(RunOutcome.NoSteps, empty.StartManual("manual"));

        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Disabled, "", Step("!why")));
        WorldSession.End();
        Assert.Equal(RunOutcome.NoWorld, runtime.StartManual("manual"));

        WorldSession.Begin();
        Assert.Equal(RunOutcome.Started, runtime.StartManual("manual"));
    }

    [Fact]
    public void A_scheduled_run_still_going_at_its_next_time_skips_that_day()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Scheduled, "10:00:00", LongRun("!long-first", "!long-last")));
        runtime.Update(Facts);

        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, Count("!long-first"));

        // A day later the first run is still waiting on its hour-long step: that day's run is skipped.
        now = Local(2026, 6, 11, 10, 0, 1);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, Count("!long-first"));

        // Once the run has ended, the next run is the day after, not the skipped one.
        runtime.Cancel();
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, Count("!long-first"));

        now = Local(2026, 6, 12, 10, 0, 1);
        runtime.Update(Facts);
        Pump();

        Assert.Equal(2, Count("!long-first"));
    }

    [Fact]
    public void Disabling_a_scheduled_command_stops_its_run()
    {
        now = Local(2026, 6, 10, 9, 59, 58);
        AutoCommand original = Command(AutoTrigger.Scheduled, "10:00:00", LongRun("!sched-off-a", "!sched-off-b"));
        AutoCommandRuntime runtime = Runtime(original);
        runtime.Update(Facts);
        now = Local(2026, 6, 10, 10, 0, 1);
        runtime.Update(Facts);
        Pump();
        Assert.Equal(1, runtime.RunningCount);

        runtime.UpdateConfig(original with { Trigger = AutoTrigger.Disabled });
        Pump();

        Assert.Equal(0, runtime.RunningCount);
        Assert.Equal(ScheduleOffSteps, Executed, StringComparer.Ordinal);
    }

    // ----- Helpers ---------------------------------------------------------

    /// <summary>Queues eight manual runs, the most one command may have. None has executed a step yet.</summary>
    private static void FillRunCap(AutoCommandRuntime runtime)
    {
        for (int i = 0; i < 8; i++)
            Assert.True(runtime.Start("fill"));
        Assert.False(runtime.Start("ninth"));
    }

    private static void FreeEveryRun()
    {
        foreach (var run in StepDirector.Snapshot())
            StepDirector.Stop(run.Handle);
        lock (Executed)
            Executed.Clear();
    }
}
