using System;
using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Core;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The time rules of auto commands and presets: a time that cannot be read is refused and reported
/// by the validator and by the runtime instead of becoming 00:00:00; count triggers need an
/// Interval; the sim speed event counts only after its cooldown. Runtimes run on a fake clock.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class TimeRulesAndTriggersTests : IDisposable
{
    private static readonly List<string> Executed = new();
    private static DateTime now;

    private readonly List<AutoCommandRuntime> runtimes = new();

    public TimeRulesAndTriggersTests()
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

    private AutoCommandRuntime Runtime(AutoCommand command, List<string> logged)
    {
        AutoCommandRuntime runtime = new AutoCommandRuntime("test-id", command, () => now, logged.Add);
        runtimes.Add(runtime);
        return runtime;
    }

    private static CommandStep Step(string command, string? delay = "00:00:00") =>
        new CommandStep { Action = StepAction.Command, Command = command, Delay = delay! };

    private static AutoCommand Command(AutoTrigger trigger, string? interval, params CommandStep[] steps) =>
        new AutoCommand
        {
            Id = "test-id",
            Name = "Test",
            Trigger = trigger,
            Interval = interval!,
            Steps = steps.ToList(),
        };

    private static readonly TriggerFacts Idle = new TriggerFacts(0, 0, 1);

    private static void Tick(AutoCommandRuntime runtime, TriggerFacts facts)
    {
        runtime.Update(facts);
        StepDirector.Update();
        StepDirector.Update();
    }

    private static int Count(string command)
    {
        lock (Executed)
            return Executed.Count(text => text == command);
    }

    private static List<string> Problems(AutoCommand command) =>
        ConfigValidator
            .Validate(new PluginConfig { AutoCommands = [command] })
            .Where(problem => problem.StartsWith("Auto command", StringComparison.Ordinal))
            .ToList();

    // ----- Step delays that are not a time -----------------------------------------------------

    [Theory]
    [InlineData("00:5:00x")]
    [InlineData("5 minutes")]
    [InlineData("00:00:00.5")]
    [InlineData("-00:01:00")]
    [InlineData("00:60:00")]
    [InlineData("1:2")]
    public void A_step_delay_that_is_not_a_time_is_a_problem_and_the_command_does_not_run(string delay)
    {
        AutoCommand command = Command(
            AutoTrigger.OnStart,
            "",
            Step("!say Restart in five minutes", delay),
            Step("!say Restart now")
        );
        List<string> logged = new();
        AutoCommandRuntime runtime = Runtime(command, logged);

        Assert.Equal("step 1 has a delay that is not a time", runtime.Problem);
        runtime.Update(Idle);
        StepDirector.Update();
        StepDirector.Update();

        Assert.Empty(Executed);
        Assert.Equal(0, runtime.RunningCount);
        Assert.Contains(
            "Auto command 'Test' will not run: step 1 has a delay that is not a time",
            logged
        );
    }

    [Fact]
    public void A_bad_delay_stops_a_manual_run_too_so_a_countdown_never_runs_back_to_back()
    {
        AutoCommand command = Command(
            AutoTrigger.Disabled,
            "",
            Step("!say 5 minutes", "00:05:00"),
            Step("!say 1 minute", "00:1:00x"),
            Step("!restart")
        );
        AutoCommandRuntime runtime = Runtime(command);

        Assert.False(runtime.Start("manual"));
        Assert.Equal(RunOutcome.BadTime, runtime.StartManual("manual"));
        StepDirector.Update();

        Assert.Empty(Executed);
    }

    [Fact]
    public void The_problem_names_the_first_step_with_a_bad_delay()
    {
        AutoCommand command = Command(
            AutoTrigger.Timed,
            "01:00:00",
            Step("!a", "00:00:05"),
            Step("!b", ""),
            Step("!c", "soon"),
            Step("!d", "later")
        );

        Assert.Equal("step 3 has a delay that is not a time", Runtime(command).Problem);
        Assert.Equal(3, AutoCommandRules.BadDelayStep(command));
    }

    [Fact]
    public void A_blank_delay_is_no_wait_and_a_day_long_delay_is_read_as_a_day()
    {
        AutoCommand command = Command(
            AutoTrigger.Disabled,
            "",
            Step("!first", null),
            Step("!second", "   "),
            Step("!third", "24:00:00"),
            Step("!fourth")
        );
        AutoCommandRuntime runtime = Runtime(command);

        Assert.Null(runtime.Problem);
        Assert.True(runtime.Start("manual"));
        for (int pass = 0; pass < 6; pass++)
            StepDirector.Update();

        // The third step waits 24 hours before the fourth, not 24 days and not nothing.
        Assert.Equal(new[] { "!first", "!second", "!third" }, Executed);
        Assert.Equal(1, runtime.RunningCount);
        Assert.Equal(TimeSpan.FromHours(24), PresetBuilder.ParseDelay("24:00:00"));
    }

    // ----- The validator -----------------------------------------------------------------------

    [Fact]
    public void The_validator_reports_a_step_delay_that_is_not_a_time()
    {
        AutoCommand command = Command(
            AutoTrigger.Disabled,
            "",
            Step("!a", "00:00:05"),
            Step("!b", "five seconds")
        );

        string problem = Assert.Single(Problems(command));

        Assert.Contains("'Test'", problem, StringComparison.Ordinal);
        Assert.Contains("step 2 has the delay 'five seconds'", problem, StringComparison.Ordinal);
        Assert.Contains("D:HH:MM:SS", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AutoTrigger.Timed, "soon", "the interval 'soon' is not a time")]
    [InlineData(AutoTrigger.Timed, "00:00:00.5", "the interval '00:00:00.5' is not a time")]
    [InlineData(AutoTrigger.Disabled, "yesterday", "the interval 'yesterday' is not a time")]
    [InlineData(AutoTrigger.SimSpeed, "later", "the interval 'later' is not a time")]
    [InlineData(AutoTrigger.Vote, "a while", "the interval 'a while' is not a time")]
    [InlineData(AutoTrigger.Timed, "", "interval is not a time.")]
    [InlineData(AutoTrigger.GridCount, "", "interval is not a time.")]
    [InlineData(AutoTrigger.PlayerCount, null, "interval is not a time.")]
    [InlineData(AutoTrigger.Timed, "00:00:00", "interval must be at least 1 second.")]
    [InlineData(AutoTrigger.GridCount, "00:00:00", "interval must be at least 1 second.")]
    [InlineData(AutoTrigger.Vote, "00:00:00", "interval must be at least 1 second.")]
    [InlineData(AutoTrigger.Scheduled, "24:00:00", "time of day must be below 24:00:00.")]
    [InlineData(AutoTrigger.Scheduled, "1:00:00:00", "time of day must be below 24:00:00.")]
    public void The_validator_reports_an_interval_the_trigger_cannot_use(
        AutoTrigger trigger,
        string? interval,
        string expected
    )
    {
        AutoCommand command = Command(trigger, interval, Step("!a"));

        string problem = Assert.Single(Problems(command));

        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AutoTrigger.Timed, "24:00:00")]
    [InlineData(AutoTrigger.Timed, "1:00:00:00")]
    [InlineData(AutoTrigger.Timed, "00:00:01")]
    [InlineData(AutoTrigger.GridCount, "00:00:30")]
    [InlineData(AutoTrigger.PlayerCount, "00:01:00")]
    [InlineData(AutoTrigger.Scheduled, "23:59:59")]
    [InlineData(AutoTrigger.Scheduled, "00:00:00")]
    [InlineData(AutoTrigger.SimSpeed, "")]
    [InlineData(AutoTrigger.SimSpeed, "00:00:30")]
    [InlineData(AutoTrigger.Vote, "")]
    [InlineData(AutoTrigger.Vote, "00:03:00")]
    [InlineData(AutoTrigger.Disabled, "")]
    [InlineData(AutoTrigger.OnStart, "")]
    public void The_validator_accepts_an_interval_the_trigger_can_use(AutoTrigger trigger, string interval)
    {
        AutoCommand command = Command(trigger, interval, Step("!a"));

        Assert.Empty(Problems(command));
        Assert.Null(Runtime(command).Problem);
    }

    [Fact]
    public void A_timed_interval_of_24_00_00_waits_24_hours_not_24_days()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Timed, "24:00:00", Step("!daily")));
        DateTime start = now;

        runtime.Update(Idle);
        now = start.AddHours(23);
        runtime.Update(Idle);
        StepDirector.Update();
        Assert.Equal(0, Count("!daily"));

        now = start.AddHours(24);
        runtime.Update(Idle);
        StepDirector.Update();
        Assert.Equal(1, Count("!daily"));
    }

    // ----- Count triggers ----------------------------------------------------------------------

    [Theory]
    [InlineData(AutoTrigger.PlayerCount)]
    [InlineData(AutoTrigger.GridCount)]
    public void A_count_trigger_with_a_blank_interval_is_blocked_and_never_starts(AutoTrigger trigger)
    {
        AutoCommand command = Command(trigger, "", Step("!count"));
        command.Compare = TriggerCompare.GreaterThan;
        command.TriggerCount = 0;
        AutoCommandRuntime runtime = Runtime(command);

        Assert.Equal("interval is not a time", runtime.Problem);
        for (int second = 0; second < 5; second++)
        {
            now = now.AddSeconds(second);
            Tick(runtime, new TriggerFacts(9, 9, 1));
        }

        Assert.Empty(Executed);
    }

    [Theory]
    [InlineData(AutoTrigger.PlayerCount)]
    [InlineData(AutoTrigger.GridCount)]
    public void A_count_trigger_with_an_interval_below_a_second_is_blocked(AutoTrigger trigger)
    {
        AutoCommandRuntime runtime = Runtime(Command(trigger, "00:00:00", Step("!count")));

        Assert.Equal("interval must be at least 1 second", runtime.Problem);
    }

    private AutoCommandRuntime PlayerCount(string interval, params CommandStep[] steps)
    {
        AutoCommand command = Command(AutoTrigger.PlayerCount, interval, steps);
        command.Compare = TriggerCompare.GreaterThan;
        command.TriggerCount = 1;
        return Runtime(command);
    }

    [Fact]
    public void A_count_trigger_checks_the_count_once_per_interval_not_every_second()
    {
        AutoCommandRuntime runtime = PlayerCount("00:00:05", Step("!count"));
        DateTime start = now;

        // The first check finds too few players. The count is not looked at again for five seconds,
        // so the players who arrive in between do not start it until the next check.
        Tick(runtime, new TriggerFacts(0, 0, 1));
        for (int second = 1; second <= 4; second++)
        {
            now = start.AddSeconds(second);
            Tick(runtime, new TriggerFacts(5, 0, 1));
        }

        Assert.Equal(0, Count("!count"));

        now = start.AddSeconds(5);
        Tick(runtime, new TriggerFacts(5, 0, 1));
        Assert.Equal(1, Count("!count"));
    }

    [Fact]
    public void A_count_that_matched_only_between_two_checks_starts_nothing()
    {
        AutoCommandRuntime runtime = PlayerCount("00:00:10", Step("!count"));
        DateTime start = now;

        Tick(runtime, new TriggerFacts(0, 0, 1));
        now = start.AddSeconds(3);
        Tick(runtime, new TriggerFacts(5, 0, 1));
        now = start.AddSeconds(10);
        Tick(runtime, new TriggerFacts(0, 0, 1));

        Assert.Equal(0, Count("!count"));
    }

    [Fact]
    public void A_count_trigger_does_not_start_again_while_its_last_run_is_still_going()
    {
        AutoCommandRuntime runtime = PlayerCount("00:00:02", Step("!count", "01:00:00"), Step("!never"));
        DateTime start = now;
        Tick(runtime, new TriggerFacts(5, 0, 1));
        Assert.Equal(1, Count("!count"));

        for (int second = 2; second <= 20; second += 2)
        {
            now = start.AddSeconds(second);
            Tick(runtime, new TriggerFacts(5, 0, 1));
        }

        Assert.Equal(1, Count("!count"));
        Assert.Equal(1, runtime.RunningCount);
    }

    [Fact]
    public void Cancelling_a_count_run_does_not_start_it_again_before_the_next_check_is_due()
    {
        AutoCommandRuntime runtime = PlayerCount("00:00:30", Step("!count", "01:00:00"), Step("!never"));
        DateTime start = now;
        Tick(runtime, new TriggerFacts(5, 0, 1));
        Assert.Equal(1, Count("!count"));

        now = start.AddSeconds(5);
        runtime.Cancel();
        Tick(runtime, new TriggerFacts(5, 0, 1));
        now = start.AddSeconds(29);
        Tick(runtime, new TriggerFacts(5, 0, 1));
        Assert.Equal(1, Count("!count"));

        now = start.AddSeconds(35);
        Tick(runtime, new TriggerFacts(5, 0, 1));
        Assert.Equal(2, Count("!count"));
    }

    [Fact]
    public void Editing_the_interval_of_a_count_trigger_checks_again_at_once()
    {
        AutoCommandRuntime runtime = PlayerCount("00:10:00", Step("!count", "01:00:00"), Step("!never"));
        Tick(runtime, new TriggerFacts(0, 0, 1));
        Tick(runtime, new TriggerFacts(5, 0, 1));
        Assert.Equal(0, Count("!count"));

        AutoCommand edited = runtime.Config;
        edited.Interval = "00:05:00";
        runtime.UpdateConfig(edited);
        Tick(runtime, new TriggerFacts(5, 0, 1));

        Assert.Equal(1, Count("!count"));
    }

    // ----- Sim speed timing ----------------------------------------------------------------------

    private static AutoCommand Sim(string cooldown, double holdSeconds, params CommandStep[] steps)
    {
        AutoCommand command = Command(AutoTrigger.SimSpeed, cooldown, steps);
        command.Compare = TriggerCompare.LessThan;
        command.TriggerRatio = 0.4f;
        command.TriggerCount = holdSeconds;
        return command;
    }

    private static void Seconds(AutoCommandRuntime runtime, double simSpeed, int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            now = now.AddSeconds(1);
            Tick(runtime, new TriggerFacts(0, 0, simSpeed));
        }
    }

    [Fact]
    public void A_sim_speed_event_counts_the_hold_time_only_after_its_cooldown()
    {
        AutoCommandRuntime runtime = Runtime(Sim("00:00:20", 3, Step("!sim")));
        Tick(runtime, new TriggerFacts(0, 0, 0.1));
        Seconds(runtime, 0.1, 3);
        Assert.Equal(1, Count("!sim"));

        // Low for the whole cooldown: nothing is counted until it has passed at 23 seconds.
        Seconds(runtime, 0.1, 19);
        Assert.Equal(1, Count("!sim"));
        Seconds(runtime, 0.1, 1);
        Assert.Equal(1, Count("!sim"));
        Seconds(runtime, 0.1, 2);
        Assert.Equal(1, Count("!sim"));
        Seconds(runtime, 0.1, 1);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_dip_after_the_cooldown_starts_the_hold_over()
    {
        AutoCommandRuntime runtime = Runtime(Sim("00:00:10", 3, Step("!sim")));
        Tick(runtime, new TriggerFacts(0, 0, 0.1));
        Seconds(runtime, 0.1, 3);
        Assert.Equal(1, Count("!sim"));

        // Without the dip the hold would be over at 27 seconds. The dip at 26 starts it again.
        Seconds(runtime, 0.9, 20);
        Seconds(runtime, 0.1, 2);
        Seconds(runtime, 0.9, 1);
        Seconds(runtime, 0.1, 3);
        Assert.Equal(1, Count("!sim"));

        Seconds(runtime, 0.1, 1);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_run_that_is_going_resets_the_hold_timer()
    {
        AutoCommandRuntime runtime = Runtime(Sim("00:00:05", 3, Step("!sim", "00:00:20"), Step("!end")));
        Tick(runtime, new TriggerFacts(0, 0, 0.1));
        Seconds(runtime, 0.1, 3);
        Assert.Equal(1, Count("!sim"));

        // A manual run of the same command is going while the cooldown ends and sim speed stays low.
        Assert.True(runtime.Start("manual"));
        Seconds(runtime, 0.1, 30);
        Assert.Equal(2, Count("!sim"));
        runtime.Cancel();
        Tick(runtime, new TriggerFacts(0, 0, 0.1));

        // The hold starts over once nothing runs: three more seconds are needed.
        Seconds(runtime, 0.1, 2);
        Assert.Equal(2, Count("!sim"));
        Seconds(runtime, 0.1, 1);
        Assert.Equal(3, Count("!sim"));
    }

    [Fact]
    public void A_hold_time_of_zero_fires_on_the_first_check()
    {
        AutoCommandRuntime runtime = Runtime(Sim("00:00:30", 0, Step("!sim")));

        Tick(runtime, new TriggerFacts(0, 0, 0.1));

        Assert.Equal(1, Count("!sim"));
    }

    [Fact]
    public void Cancelling_the_run_of_a_sim_speed_event_does_not_end_its_cooldown()
    {
        AutoCommandRuntime runtime = Runtime(Sim("00:00:30", 1, Step("!sim", "01:00:00"), Step("!never")));
        Tick(runtime, new TriggerFacts(0, 0, 0.1));
        Seconds(runtime, 0.1, 1);
        Assert.Equal(1, Count("!sim"));

        runtime.Cancel();
        Seconds(runtime, 0.1, 20);

        Assert.Equal(1, Count("!sim"));
    }

    [Fact]
    public void A_sim_speed_cooldown_that_is_not_a_time_blocks_the_event()
    {
        AutoCommandRuntime runtime = Runtime(Sim("half a minute", 1, Step("!sim")));

        Assert.Equal("interval is not a time", runtime.Problem);
        Seconds(runtime, 0.1, 5);
        Assert.Empty(Executed);
    }

    [Fact]
    public void A_saved_sim_speed_event_with_a_blank_cooldown_keeps_the_sixty_second_fallback()
    {
        AutoCommandRuntime runtime = Runtime(Sim("", 1, Step("!sim")));
        Tick(runtime, new TriggerFacts(0, 0, 0.1));
        Seconds(runtime, 0.1, 1);
        Assert.Equal(1, Count("!sim"));
        Assert.Null(runtime.Problem);

        Seconds(runtime, 0.1, 60);
        Assert.Equal(1, Count("!sim"));
        Seconds(runtime, 0.1, 1);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_new_sim_speed_event_starts_with_five_seconds_and_a_thirty_second_cooldown()
    {
        AutoCommand created = AutoCommandDefaults.NewSimSpeedEvent();

        Assert.Equal(AutoTrigger.SimSpeed, created.Trigger);
        Assert.Equal(5d, created.TriggerCount);
        Assert.Equal("00:00:30", created.Interval);
        Assert.Equal(5d, AutoCommandDefaults.SimSpeedDurationSeconds);
        Assert.Equal("00:00:30", AutoCommandDefaults.SimSpeedCooldown);
        Assert.Equal(TimeSpan.FromSeconds(30), TriggerMath.Cooldown(created.Interval));
        Assert.Empty(created.Steps);

        // Nothing else changed: a command nobody gave a cooldown still waits a minute.
        Assert.Equal(TimeSpan.FromSeconds(60), TriggerMath.Cooldown(new AutoCommand().Interval));
        Assert.Equal(0d, new AutoCommand().TriggerCount);
    }

    // ----- Timed intervals and runs in the validator of a whole config ------------------------------

    [Fact]
    public void A_restart_countdown_with_a_typo_is_reported_by_the_validator_with_its_step()
    {
        AutoCommand countdown = Command(
            AutoTrigger.Disabled,
            "",
            Step("!ess admin say 5 minutes", "00:04:00"),
            Step("!ess admin say 1 minute", "00:01:0O"),
            Step("!ess admin restart now")
        );

        List<string> problems = Problems(countdown);

        Assert.Contains(problems, problem => SharedText.ContainsOrdinal(problem, "step 2 has the delay '00:01:0O'"));
    }
}
