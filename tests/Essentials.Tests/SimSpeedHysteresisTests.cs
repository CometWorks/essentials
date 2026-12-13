using System;
using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Core;
using Xunit;

namespace Essentials.Tests;

public class SimSpeedRecoveryMathTests
{
    [Theory]
    [InlineData(0f, 0.7f)]
    [InlineData(-0.5f, 0.7f)]
    [InlineData(float.NaN, 0.7f)]
    [InlineData(0.4f, 0.4f)]
    [InlineData(1f, 1f)]
    public void The_recovery_ratio_defaults_to_seventy_percent_when_unset_or_not_above_zero(
        float configured,
        float expected
    )
    {
        Assert.Equal(expected, TriggerMath.RecoveryRatio(configured));
    }

    [Theory]
    [InlineData(0.71, 0.7, TriggerCompare.LessThan, true)]
    [InlineData(0.69, 0.7, TriggerCompare.LessThan, false)]
    [InlineData(0.7, 0.7, TriggerCompare.LessThan, false)]
    [InlineData(0.59, 0.6, TriggerCompare.GreaterThan, true)]
    [InlineData(0.61, 0.6, TriggerCompare.GreaterThan, false)]
    [InlineData(0.6, 0.6, TriggerCompare.GreaterThan, false)]
    [InlineData(0.0, 0.7, TriggerCompare.Equal, true)]
    public void Recovery_is_the_opposite_direction_of_the_comparison(
        double value,
        double recovery,
        TriggerCompare compare,
        bool expected
    )
    {
        Assert.Equal(expected, TriggerMath.IsRecovered(value, recovery, compare));
    }
}

/// <summary>
/// Sim speed hysteresis, ported from Sens Essentials: after a run the event arms again only when sim speed
/// has recovered past the recovery ratio, in the opposite direction of the comparison. A recovery during the
/// cooldown, and the cooldown only delays the next run. Runtimes run on a fake clock, sampled once a
/// second like the real scheduler; every config here holds for 2 seconds and has a 10 second cooldown.
/// As in Sens Essentials, the hold timer starts only once the cooldown has passed, so after a run at 2
/// seconds the next one is at 12 + 2 = 14 seconds at the earliest.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class SimSpeedHysteresisTests : IDisposable
{
    private static readonly List<string> Executed = new();
    private static DateTime now;

    private readonly List<AutoCommandRuntime> runtimes = new();

    public SimSpeedHysteresisTests()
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

    private static AutoCommand Sim(
        TriggerCompare compare,
        float ratio,
        bool hysteresis,
        float recovery = 0.7f
    ) =>
        new AutoCommand
        {
            Id = "test-id",
            Name = "Test",
            Trigger = AutoTrigger.SimSpeed,
            Compare = compare,
            TriggerRatio = ratio,
            TriggerCount = 2,
            Interval = "00:00:10",
            HysteresisEnabled = hysteresis,
            HysteresisRatio = recovery,
            Steps = [Step("!sim")],
        };

    private static CommandStep Step(string command, string delay = "00:00:00") =>
        new CommandStep { Action = StepAction.Command, Command = command, Delay = delay };

    private static int Count(string command)
    {
        lock (Executed)
            return Executed.Count(text => text == command);
    }

    /// <summary>
    /// Samples at the current time, without advancing the clock. The step director runs twice, as it
    /// does many times between two real seconds: once to run the step and once to end the run, so a
    /// finished run is gone when the next second is sampled.
    /// </summary>
    private static void Sample(AutoCommandRuntime runtime, double simSpeed)
    {
        runtime.Update(new TriggerFacts(0, 0, simSpeed));
        StepDirector.Update();
        StepDirector.Update();
    }

    /// <summary>Advances the clock one second at a time, sampling after each second.</summary>
    private static void Advance(AutoCommandRuntime runtime, double simSpeed, int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            now = now.AddSeconds(1);
            Sample(runtime, simSpeed);
        }
    }

    /// <summary>Starts the clock with low sim speed and returns once the command has run, 2 seconds in.</summary>
    private static void RunOnceWithLowSimSpeed(AutoCommandRuntime runtime)
    {
        Sample(runtime, 0.3);
        Advance(runtime, 0.3, 1);
        Assert.Equal(0, Count("!sim"));
        Advance(runtime, 0.3, 1);
        Assert.Equal(1, Count("!sim"));
    }

    // ----- Off: nothing changes ---------------------------------------------

    [Fact]
    public void Without_hysteresis_the_command_runs_again_when_the_cooldown_has_passed_and_the_hold_time_has_elapsed()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: false));
        RunOnceWithLowSimSpeed(runtime);

        // The cooldown ends at 12 seconds. Nothing was counted before that, so the hold starts there.
        Advance(runtime, 0.3, 10);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.3, 1);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.3, 1);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void Without_hysteresis_a_recovery_ratio_changes_nothing()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: false, recovery: 0.95f));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.3, 12);

        Assert.Equal(2, Count("!sim"));
    }

    // ----- Arming -----------------------------------------------------------

    [Fact]
    public void With_hysteresis_the_first_run_needs_no_recovery()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));

        RunOnceWithLowSimSpeed(runtime);
    }

    [Fact]
    public void With_hysteresis_sim_speed_that_stays_low_does_not_run_again_after_the_cooldown()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.3, 60);

        Assert.Equal(1, Count("!sim"));
    }

    [Fact]
    public void With_hysteresis_sim_speed_hovering_around_the_ratio_does_not_run_again()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        for (int i = 0; i < 15; i++)
        {
            Advance(runtime, 0.3, 2);
            Advance(runtime, 0.5, 1);
        }

        Assert.Equal(1, Count("!sim"));
    }

    [Fact]
    public void With_hysteresis_sim_speed_between_the_ratio_and_the_recovery_ratio_does_not_recover()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.6, 3);
        Advance(runtime, 0.3, 15);

        Assert.Equal(1, Count("!sim"));
    }

    // ----- Re-arming --------------------------------------------------------

    [Fact]
    public void After_a_recovery_the_command_can_run_again()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.6, 3);
        Advance(runtime, 0.3, 15);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.8, 1);
        Advance(runtime, 0.3, 2);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.3, 1);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_recovery_during_the_cooldown_counts()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        // Recovered 1 second after the run, 9 seconds before the cooldown ends.
        Advance(runtime, 0.8, 1);
        Advance(runtime, 0.3, 8);
        Assert.Equal(1, Count("!sim"));

        // The cooldown ends at 12 seconds and the 2 second hold starts then: the run comes at 14,
        // with no further recovery needed.
        Advance(runtime, 0.3, 2);
        Assert.Equal(1, Count("!sim"));
        Advance(runtime, 0.3, 2);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_recovery_does_not_cut_the_cooldown_short()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        // Recovered at 3 seconds and low again from 4 seconds, so it has held for 2 seconds at 6.
        Advance(runtime, 0.8, 1);
        Advance(runtime, 0.3, 7);

        Assert.Equal(1, Count("!sim"));
    }

    [Fact]
    public void A_recovery_after_the_cooldown_arms_the_command_again()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.3, 30);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.9, 1);
        Advance(runtime, 0.3, 3);

        Assert.Equal(2, Count("!sim"));
    }

    // ----- Recovery ratio ---------------------------------------------------

    [Fact]
    public void An_unset_recovery_ratio_means_seventy_percent()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true, recovery: 0f));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.69, 1);
        Advance(runtime, 0.3, 15);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.71, 1);
        Advance(runtime, 0.3, 3);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_configured_recovery_ratio_is_used()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true, recovery: 0.5f));
        RunOnceWithLowSimSpeed(runtime);

        Advance(runtime, 0.45, 1);
        Advance(runtime, 0.3, 15);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.55, 1);
        Advance(runtime, 0.3, 3);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void Greater_than_recovers_below_the_recovery_ratio()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.GreaterThan, 0.9f, hysteresis: true, recovery: 0.6f));
        Sample(runtime, 0.95);
        Advance(runtime, 0.95, 2);
        Assert.Equal(1, Count("!sim"));

        // Below the ratio, but not below the recovery ratio, and then high again.
        Advance(runtime, 0.8, 1);
        Advance(runtime, 0.95, 20);
        Assert.Equal(1, Count("!sim"));

        Advance(runtime, 0.5, 1);
        Advance(runtime, 0.95, 3);
        Assert.Equal(2, Count("!sim"));
    }

    // ----- Runs that did not start, config edits and world changes -------------

    [Fact]
    public void A_run_that_could_not_start_does_not_wait_for_a_recovery()
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true) with
        {
            Steps = [Step("!sim", "01:00:00"), Step("!never")],
        };
        AutoCommandRuntime runtime = Runtime(command);

        // A manual run is going, so the trigger cannot start one.
        Assert.True(runtime.Start("manual"));
        StepDirector.Update();
        Assert.Equal(1, Count("!sim"));

        Sample(runtime, 0.3);
        Advance(runtime, 0.3, 2);
        Assert.Equal(1, Count("!sim"));

        // Once the manual run is gone the hold timer starts over, because it was reset while that run
        // went. The trigger then runs after the 2 second hold, although sim speed never recovered.
        runtime.Cancel();
        Advance(runtime, 0.3, 1);
        Assert.Equal(1, Count("!sim"));
        Advance(runtime, 0.3, 2);

        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void Enabling_hysteresis_after_a_run_without_it_does_not_block_the_next_run()
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: false);
        AutoCommandRuntime runtime = Runtime(command);
        RunOnceWithLowSimSpeed(runtime);

        runtime.UpdateConfig(command with { HysteresisEnabled = true });
        Advance(runtime, 0.3, 12);
        Assert.Equal(2, Count("!sim"));

        // That second run was made with hysteresis on, so now it waits for a recovery.
        Advance(runtime, 0.3, 40);
        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void Disabling_hysteresis_releases_a_command_that_waits_for_a_recovery()
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true);
        AutoCommandRuntime runtime = Runtime(command);
        RunOnceWithLowSimSpeed(runtime);

        runtime.UpdateConfig(command with { HysteresisEnabled = false });
        Advance(runtime, 0.3, 12);

        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void Editing_the_cooldown_keeps_the_wait_for_a_recovery()
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true);
        AutoCommandRuntime runtime = Runtime(command);
        RunOnceWithLowSimSpeed(runtime);

        runtime.UpdateConfig(command with { Interval = "00:00:05" });
        Advance(runtime, 0.3, 30);

        Assert.Equal(1, Count("!sim"));
    }

    [Fact]
    public void Changing_the_trigger_forgets_the_wait_for_a_recovery()
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true);
        AutoCommandRuntime runtime = Runtime(command);
        RunOnceWithLowSimSpeed(runtime);

        runtime.UpdateConfig(command with { Trigger = AutoTrigger.Disabled });
        runtime.UpdateConfig(command);
        Advance(runtime, 0.3, 3);

        Assert.Equal(2, Count("!sim"));
    }

    [Fact]
    public void A_new_world_forgets_the_wait_for_a_recovery_and_the_cooldown()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true));
        RunOnceWithLowSimSpeed(runtime);

        runtime.ResetWorld();
        Advance(runtime, 0.3, 3);

        Assert.Equal(2, Count("!sim"));
    }

    // ----- Problems ---------------------------------------------------------

    [Theory]
    [InlineData(float.NaN, false)]
    [InlineData(float.PositiveInfinity, false)]
    [InlineData(-0.1f, false)]
    [InlineData(1.5f, false)]
    [InlineData(0f, true)]
    [InlineData(0.7f, true)]
    [InlineData(1f, true)]
    public void A_hysteresis_ratio_is_a_problem_unless_it_is_a_number_from_zero_to_one(float ratio, bool fine)
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true, recovery: ratio);

        string? problem = Runtime(command).Problem;

        Assert.Equal(fine, problem == null);
        if (!fine)
            Assert.Equal("hysteresis ratio must be a number from 0 to 1", problem);
    }

    [Fact]
    public void A_hysteresis_ratio_only_matters_for_the_sim_speed_trigger()
    {
        AutoCommand command = Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true, recovery: 1.5f) with
        {
            Trigger = AutoTrigger.Timed,
            Interval = "00:00:10",
        };

        Assert.Null(Runtime(command).Problem);
    }

    [Fact]
    public void A_command_with_a_bad_hysteresis_ratio_does_not_run()
    {
        AutoCommandRuntime runtime = Runtime(Sim(TriggerCompare.LessThan, 0.4f, hysteresis: true, recovery: 1.5f));

        Sample(runtime, 0.3);
        Advance(runtime, 0.3, 30);

        Assert.Equal(0, Count("!sim"));
    }
}
