using System;
using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Core;
using Xunit;

namespace Essentials.Tests;

public class TriggerMathTests
{
    [Theory]
    [InlineData(1.0, 2.0, TriggerCompare.LessThan, true)]
    [InlineData(3.0, 2.0, TriggerCompare.GreaterThan, true)]
    [InlineData(2.0, 2.0, TriggerCompare.Equal, true)]
    [InlineData(2.5, 2.0, TriggerCompare.Equal, false)]
    public void Compare_uses_the_configured_operator(
        double value,
        double target,
        TriggerCompare compare,
        bool expected
    )
    {
        Assert.Equal(expected, TriggerMath.Compare(value, target, compare));
    }

    [Fact]
    public void Cooldown_defaults_to_a_minute()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), TriggerMath.Cooldown(""));
        Assert.Equal(TimeSpan.FromSeconds(30), TriggerMath.Cooldown("00:00:30"));
        Assert.Equal(TimeSpan.FromSeconds(60), TriggerMath.Cooldown("00:00:00"));
    }

    [Fact]
    public void SafeAdd_saturates()
    {
        DateTime now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(DateTime.MaxValue, TriggerMath.SafeAdd(now, TimeSpan.MaxValue));
        Assert.Equal(now.AddMinutes(1), TriggerMath.SafeAdd(now, TimeSpan.FromMinutes(1)));
    }

    [Theory]
    [InlineData(AutoDayOfWeek.All, DayOfWeek.Sunday, true)]
    [InlineData(AutoDayOfWeek.Monday, DayOfWeek.Monday, true)]
    [InlineData(AutoDayOfWeek.Monday, DayOfWeek.Tuesday, false)]
    [InlineData(AutoDayOfWeek.Tuesday | AutoDayOfWeek.Wednesday, DayOfWeek.Tuesday, true)]
    [InlineData(AutoDayOfWeek.Tuesday | AutoDayOfWeek.Wednesday, DayOfWeek.Wednesday, true)]
    [InlineData(AutoDayOfWeek.Tuesday | AutoDayOfWeek.Wednesday, DayOfWeek.Monday, false)]
    [InlineData(AutoDayOfWeek.Sunday | AutoDayOfWeek.Saturday, DayOfWeek.Sunday, true)]
    [InlineData(AutoDayOfWeek.Sunday | AutoDayOfWeek.Saturday, DayOfWeek.Saturday, true)]
    public void DayMatches_maps_the_config_enum(
        AutoDayOfWeek day,
        DayOfWeek date,
        bool expected
    )
    {
        Assert.Equal(expected, TriggerMath.DayMatches(day, date));
    }
}

[Collection(EssentialsStaticsCollection.Name)]
public class AutoCommandRuntimeTests
{
    private static readonly List<string> Executed = new();
    private static DateTime now = new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Utc);

    public AutoCommandRuntimeTests()
    {
        now = new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        StepDirector.Clear();
        WorldSession.End();
        WorldSession.Begin();
        Executed.Clear();
        StepDirector.StepExecutor = step =>
        {
            lock (Executed)
                Executed.Add(step.Command);
        };
        StepDirector.ErrorHandler = (_, _) => { };
        StepDirector.UtcNow = () => now;
    }

    private static AutoCommandRuntime Runtime(AutoCommand command) =>
        new AutoCommandRuntime("test-id", command, () => now, _ => { });

    private static void Pump() => StepDirector.Update();

    private static AutoCommand Command(
        AutoTrigger trigger,
        string name = "Test",
        string interval = "",
        params CommandStep[] steps
    ) =>
        new AutoCommand
        {
            Id = "test-id",
            Name = name,
            Trigger = trigger,
            Interval = interval,
            Steps = steps.ToList(),
        };

    private static CommandStep Step(string command, string delay = "00:00:00") =>
        new CommandStep { Action = StepAction.Command, Command = command, Delay = delay };

    [Fact]
    public void OnStart_runs_once()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.OnStart, steps: Step("!start")));

        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();

        Assert.Single(Executed, text => text == "!start");
    }

    [Fact]
    public void Editing_an_OnStart_command_in_a_running_world_does_not_run_it_again()
    {
        AutoCommand command = Command(AutoTrigger.OnStart, steps: Step("!start"));
        AutoCommandRuntime runtime = Runtime(command);
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();

        AutoCommand edited = Command(AutoTrigger.OnStart, interval: "00:05:00", steps: Step("!start"));
        edited.DayOfWeek = AutoDayOfWeek.Monday;
        runtime.UpdateConfig(edited);
        now = now.AddSeconds(5);
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();

        Assert.Single(Executed, text => text == "!start");
    }

    [Fact]
    public void Changing_a_running_command_to_OnStart_does_not_run_it()
    {
        AutoCommandRuntime runtime = Runtime(
            Command(AutoTrigger.Timed, interval: "01:00:00", steps: Step("!start"))
        );
        runtime.Update(new TriggerFacts(0, 0, 1));

        runtime.UpdateConfig(Command(AutoTrigger.OnStart, steps: Step("!start")));
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();

        Assert.Empty(Executed);
    }

    [Fact]
    public void An_OnStart_command_added_after_the_session_started_waits_for_the_next_world()
    {
        AutoCommandRuntime added = new AutoCommandRuntime(
            "test-id",
            Command(AutoTrigger.OnStart, steps: Step("!start")),
            () => now,
            _ => { },
            sessionStarted: true
        );

        added.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Empty(Executed);

        added.ResetWorld();
        added.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Single(Executed, text => text == "!start");
    }

    [Fact]
    public void Timed_runs_are_measured_from_the_last_step()
    {
        AutoCommandRuntime runtime = Runtime(
            Command(AutoTrigger.Timed, interval: "00:00:02", steps: Step("!timed"))
        );
        DateTime start = now;

        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Empty(Executed);

        now = start.AddSeconds(2);
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Pump();
        Assert.Single(Executed);

        // The run ended; the next one is due two seconds after its last step.
        runtime.Update(new TriggerFacts(0, 0, 1));
        Assert.Equal(start.AddSeconds(2), runtime.LastRunUtc);
        Assert.Equal(start.AddSeconds(4), runtime.NextRunUtc);
    }

    [Fact]
    public void Scheduled_runs_on_the_configured_day_and_time()
    {
        DateTime localTen = new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Unspecified); // Monday
        now = LocalClock.ToUtc(localTen);

        AutoCommand command = Command(
            AutoTrigger.Scheduled,
            interval: "12:00:00",
            steps: Step("!scheduled")
        );
        command.DayOfWeek = AutoDayOfWeek.Monday;
        AutoCommandRuntime runtime = Runtime(command);

        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Empty(Executed);

        now = LocalClock.ToUtc(localTen.AddHours(2).AddSeconds(1));
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Single(Executed);
    }

    [Fact]
    public void Scheduled_runs_on_each_selected_day()
    {
        DateTime localMonday = new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Unspecified);
        now = LocalClock.ToUtc(localMonday);

        AutoCommand command = Command(
            AutoTrigger.Scheduled,
            interval: "12:00:00",
            steps: Step("!scheduled")
        );
        command.DayOfWeek = AutoDayOfWeek.Tuesday | AutoDayOfWeek.Wednesday;
        AutoCommandRuntime runtime = Runtime(command);

        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Empty(Executed);

        now = LocalClock.ToUtc(localMonday.AddHours(2).AddSeconds(1));
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Assert.Empty(Executed);

        now = LocalClock.ToUtc(localMonday.AddDays(1).AddHours(2).AddSeconds(1));
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Pump();
        Assert.Single(Executed);

        now = LocalClock.ToUtc(localMonday.AddDays(2).AddHours(2).AddSeconds(1));
        runtime.Update(new TriggerFacts(0, 0, 1));
        Pump();
        Pump();
        Assert.Equal(2, Executed.Count);
    }

    [Fact]
    public void Player_count_starts_and_respects_the_cooldown()
    {
        AutoCommandRuntime runtime = Runtime(
            Command(
                AutoTrigger.PlayerCount,
                interval: "00:00:10",
                steps: Step("!count")
            )
        );
        AutoCommand command = runtime.Config;
        command.Compare = TriggerCompare.GreaterThan;
        command.TriggerCount = 1;
        runtime.UpdateConfig(command);

        runtime.Update(new TriggerFacts(2, 0, 1));
        Pump();
        Assert.Single(Executed);

        now = now.AddSeconds(1);
        runtime.Update(new TriggerFacts(2, 0, 1));
        Pump();
        Assert.Single(Executed);
    }

    [Fact]
    public void Sim_speed_waits_for_the_dwell_time()
    {
        AutoCommand command = Command(
            AutoTrigger.SimSpeed,
            interval: "00:00:10",
            steps: Step("!sim")
        );
        command.Compare = TriggerCompare.LessThan;
        command.TriggerRatio = 0.5f;
        command.TriggerCount = 2;
        AutoCommandRuntime runtime = Runtime(command);

        runtime.Update(new TriggerFacts(0, 0, 0.3));
        Pump();
        Assert.Empty(Executed);

        now = now.AddSeconds(1);
        runtime.Update(new TriggerFacts(0, 0, 0.3));
        Pump();
        Assert.Empty(Executed);

        now = now.AddSeconds(1);
        runtime.Update(new TriggerFacts(0, 0, 0.3));
        Pump();
        Assert.Single(Executed);
    }

    [Fact]
    public void Cancelling_stops_later_steps()
    {
        AutoCommandRuntime runtime = Runtime(
            Command(
                AutoTrigger.Disabled,
                "Test",
                "",
                Step("!first"),
                Step("!second", "00:05:00")
            )
        );
        Assert.True(runtime.Start("test"));
        Pump();
        Assert.Single(Executed);

        runtime.Cancel();
        StepDirector.Update();

        Assert.False(StepDirector.HasRuns(runtime));
        Assert.Equal(0, runtime.RunningCount);
    }

    [Fact]
    public void A_command_without_steps_reports_a_problem()
    {
        AutoCommandRuntime runtime = Runtime(Command(AutoTrigger.Timed, interval: "00:00:10"));
        Assert.Equal("it has no steps", runtime.Problem);
        Assert.False(runtime.Start("test"));
    }
}

public class AutoCommandExecutorSnapshotTests
{
    [Fact]
    public void Snapshot_assigns_stable_ids_and_describes_commands()
    {
        PluginConfig config = new PluginConfig
        {
            AutoCommands =
            [
                new AutoCommand
                {
                    Name = "Morning",
                    Trigger = AutoTrigger.Disabled,
                    Steps =
                    [
                        new CommandStep { Action = StepAction.None, Command = "" },
                    ],
                },
            ],
        };

        using AutoCommandExecutor executor = new AutoCommandExecutor(config, new TestLogger());
        SchedulerSnapshot first = executor.Snapshot();
        SchedulerSnapshot second = executor.Snapshot();

        Assert.Single(first.Commands);
        Assert.False(string.IsNullOrWhiteSpace(first.Commands[0].Id));
        Assert.Equal(first.Commands[0].Id, second.Commands[0].Id);
        Assert.Contains(executor.Describe(), line => line.Contains("Morning", StringComparison.Ordinal));
        Assert.Equal(0, executor.CancelByName("Morning"));
    }
}
