using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Shared.Core;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Essentials.Tests;

/// <summary>
/// The scheduler core behind auto commands: order, delays, cancellation, world
/// changes, re-entrant steps, run limits, shell waits and record reuse. The tests
/// pump Update the way the game frame does.
/// </summary>
public sealed class StepDirectorTests : IDisposable
{
    private static readonly List<(string Command, DateTime At)> Ran = new();
    private static readonly List<string> Errors = new();
    private static readonly object Sync = new();

    private sealed class Owner : IStepOwner
    {
        private int generation;

        public int RunGeneration => Volatile.Read(ref generation);

        public void Cancel() => Interlocked.Increment(ref generation);
    }

    public StepDirectorTests() => Reset();

    public void Dispose() => Reset();

    private static void Reset()
    {
        StepDirector.Clear();
        WorldSession.End();
        WorldSession.Begin();
        lock (Sync)
        {
            Ran.Clear();
            Errors.Clear();
        }
        StepDirector.ErrorHandler = (error, message) =>
        {
            lock (Sync)
                Errors.Add(message + ": " + error.Message);
        };
        StepDirector.UtcNow = () => DateTime.UtcNow;
        StepDirector.StepExecutor = step =>
        {
            lock (Sync)
                Ran.Add((step.Command, DateTime.UtcNow));
        };
    }

    private static AutoStep Step(string command, double seconds = 0) =>
        new AutoStep(command, TimeSpan.FromSeconds(seconds));

    private static AutoStep[] Steps(params AutoStep[] steps) => steps;

    private static List<(string Command, DateTime At)> RanWith(string prefix)
    {
        lock (Sync)
            return Ran.Where(entry => entry.Command.StartsWith(prefix, StringComparison.Ordinal)).ToList();
    }

    private static int Gap((string, DateTime) first, (string, DateTime) second) =>
        (int)(second.Item2 - first.Item2).TotalMilliseconds;

    private static async Task Pump(Func<bool> done, int timeoutMs)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!done() && DateTime.UtcNow < end)
        {
            StepDirector.Update();
            await Task.Delay(10);
        }
    }

    private static async Task Pump(int milliseconds)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end)
        {
            StepDirector.Update();
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Dropping_other_worlds_keeps_a_run_started_in_the_current_world()
    {
        StepDirector.StartPreset("old", Steps(Step("!old-a", 5), Step("!old-b")));
        WorldSession.End();
        WorldSession.Begin();
        StepDirector.StartPreset("new", Steps(Step("!new-a", 0.1), Step("!new-b")));

        StepDirector.DropOtherWorlds();
        await Pump(() => RanWith("!new").Count == 2, 3000);

        Assert.Empty(RanWith("!old"));
        Assert.Equal(2, RanWith("!new").Count);
    }

    [Fact]
    public async Task Steps_run_in_order_with_their_delays()
    {
        StepDirector.StartPreset("preset", Steps(Step("!a", 0.2), Step("!b")));

        await Pump(() => RanWith("!a").Count + RanWith("!b").Count == 2, 3000);

        lock (Sync)
        {
            Assert.Equal(["!a", "!b"], Ran.Select(entry => entry.Command), StringComparer.Ordinal);
            Assert.True(Gap(Ran[0], Ran[1]) >= 180, "delay was " + Gap(Ran[0], Ran[1]).ToString(CultureInfo.InvariantCulture) + " ms");
        }
    }

    [Fact]
    public async Task Delay_counts_from_when_the_step_ran()
    {
        StepDirector.StartPreset("preset", Steps(Step("!a", 0.25), Step("!b")));

        // No Update calls for longer than the delay, like a busy game thread.
        await Task.Delay(500);
        await Pump(() => RanWith("!a").Count + RanWith("!b").Count == 2, 3000);

        lock (Sync)
            Assert.True(Gap(Ran[0], Ran[1]) >= 230, "delay was " + Gap(Ran[0], Ran[1]).ToString(CultureInfo.InvariantCulture) + " ms");
    }

    [Fact]
    public async Task Cancel_before_a_queued_step_stops_it()
    {
        Owner owner = new Owner();
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!cancel")), false, 8, out _);
        owner.Cancel();
        StepDirector.Drop(owner);

        await Pump(250);

        Assert.Empty(RanWith("!cancel"));
        Assert.False(StepDirector.HasRuns(owner));
    }

    [Fact]
    public async Task Queued_steps_do_not_run_in_the_next_world()
    {
        StepDirector.StartPreset("preset", Steps(Step("!world")));
        WorldSession.End();
        WorldSession.Begin();

        await Pump(250);

        Assert.Empty(RanWith("!world"));
    }

    [Fact]
    public async Task Clear_drops_every_queued_step()
    {
        StepDirector.StartPreset("preset", Steps(Step("!unload")));
        StepDirector.Clear();

        await Pump(250);

        Assert.Empty(RanWith("!unload"));
    }

    [Fact]
    public async Task Cancel_stops_later_steps()
    {
        Owner owner = new Owner();
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!stop-a", 0.1), Step("!stop-b")), false, 8, out _);
        await Pump(() => RanWith("!stop-a").Count == 1, 2000);

        owner.Cancel();
        StepDirector.Drop(owner);
        await Pump(400);

        Assert.Empty(RanWith("!stop-b"));
        Assert.False(StepDirector.HasRuns(owner));
    }

    [Fact]
    public async Task Cancel_with_two_runs_in_their_delay()
    {
        Owner owner = new Owner();
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!twice-a", 0.15), Step("!twice-b")), false, 8, out _);
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!twice-a", 0.15), Step("!twice-b")), false, 8, out _);
        await Pump(() => RanWith("!twice-a").Count == 2, 2000);

        Exception? error = Record.Exception(() =>
        {
            owner.Cancel();
            StepDirector.Drop(owner);
        });
        await Pump(400);

        Assert.Null(error);
        Assert.Empty(RanWith("!twice-b"));
        Assert.False(StepDirector.HasRuns(owner));
        Assert.Empty(Errors);
    }

    [Fact]
    public async Task Cancel_from_another_thread_while_steps_run()
    {
        Owner owner = new Owner();
        Exception? error = null;
        for (int i = 0; i < 30 && error == null; i++)
        {
            StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!race")), false, 8, out _);
            StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!race")), false, 8, out _);
            Task cancel = Task.Run(() =>
            {
                try
                {
                    owner.Cancel();
                    StepDirector.Drop(owner);
                }
                catch (Exception e)
                {
                    error = e;
                }
            });

            StepDirector.Update();
            await cancel;
            StepDirector.Update();
        }

        owner.Cancel();
        StepDirector.Drop(owner);
        await Pump(200);

        Assert.Null(error);
        Assert.False(StepDirector.HasRuns(owner));
        Assert.Empty(Errors);
    }

    [Fact]
    public async Task A_step_that_cancels_its_own_run_stops_it()
    {
        Owner owner = new Owner();
        StepDirector.StepExecutor = step =>
        {
            lock (Sync)
                Ran.Add((step.Command, DateTime.UtcNow));
            if (step.Command == "!own-cancel")
            {
                owner.Cancel();
                StepDirector.Drop(owner);
            }
        };

        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!own-cancel"), Step("!own-b")), false, 8, out _);
        await Pump(300);

        Assert.Single(RanWith("!own-cancel"));
        Assert.Empty(RanWith("!own-b"));
        Assert.False(StepDirector.HasRuns(owner));
    }

    [Fact]
    public async Task A_failing_step_does_not_stop_other_runs()
    {
        StepDirector.StepExecutor = step =>
        {
            lock (Sync)
                Ran.Add((step.Command, DateTime.UtcNow));
            if (step.Command == "!boom")
                throw new InvalidOperationException("step failed");
        };

        StepDirector.StartPreset("first", Steps(Step("!boom"), Step("!after-boom")));
        StepDirector.StartPreset("second", Steps(Step("!other")));
        await Pump(300);

        Assert.Single(RanWith("!other"));
        Assert.Single(RanWith("!after-boom"));
        Assert.Single(Errors);
    }

    [Fact]
    public async Task OnlyIfIdle_starts_one_run_at_a_time()
    {
        Owner owner = new Owner();
        Assert.Equal(
            StepDirector.StartResult.Started,
            StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!idle-a", 0.1), Step("!idle-b")), true, 8, out _)
        );
        Assert.Equal(
            StepDirector.StartResult.AlreadyRunning,
            StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!idle-a")), true, 8, out _)
        );

        await Pump(() => !StepDirector.HasRuns(owner), 3000);
        Assert.Single(RanWith("!idle-a"));
        Assert.Single(RanWith("!idle-b"));

        Assert.Equal(
            StepDirector.StartResult.Started,
            StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!idle-a")), true, 8, out _)
        );
        await Pump(() => RanWith("!idle-a").Count == 2, 2000);
        Assert.Equal(2, RanWith("!idle-a").Count);
    }

    [Fact]
    public async Task Runs_are_capped_at_eight()
    {
        Owner owner = new Owner();
        int started = 0;
        for (int i = 0; i < 9; i++)
        {
            if (
                StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!cap", 0.1)), false, 8, out _)
                == StepDirector.StartResult.Started
            )
                started++;
        }

        await Pump(400);

        Assert.Equal(8, started);
        Assert.Equal(8, RanWith("!cap").Count);
    }

    [Fact]
    public void A_run_with_no_steps_does_not_start()
    {
        Owner owner = new Owner();
        Assert.Equal(
            StepDirector.StartResult.NoSteps,
            StepDirector.Start(owner, owner.RunGeneration, "owner", Array.Empty<AutoStep>(), false, 8, out _)
        );
        Assert.False(StepDirector.HasRuns(owner));
    }

    [Fact]
    public async Task A_run_counts_as_running_until_its_last_delay_ends()
    {
        Owner owner = new Owner();
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!tail", 0.6)), false, 8, out _);

        await Pump(300);
        Assert.True(StepDirector.HasRuns(owner));

        await Pump(() => !StepDirector.HasRuns(owner), 3000);
        Assert.False(StepDirector.HasRuns(owner));
    }

    [Fact]
    public async Task A_run_dropped_by_a_world_change_does_not_block_the_next_run()
    {
        Owner owner = new Owner();
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!dropped")), true, 8, out _);
        WorldSession.End();
        WorldSession.Begin();

        Assert.False(StepDirector.HasRuns(owner));
        Assert.Equal(
            StepDirector.StartResult.Started,
            StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!dropped")), true, 8, out _)
        );
        await Pump(() => RanWith("!dropped").Count == 1, 2000);
        Assert.Single(RanWith("!dropped"));
    }

    [Fact]
    public async Task Snapshot_lists_runs_and_stop_removes_one()
    {
        Owner first = new Owner();
        Owner second = new Owner();
        StepDirector.Start(first, first.RunGeneration, "first", Steps(Step("!one", 0.3)), false, 8, out _);
        StepDirector.Start(second, second.RunGeneration, "second", Steps(Step("!two", 0.3)), false, 8, out _);

        List<(StepDirector.RunHandle Handle, string Source)> runs = StepDirector.Snapshot();
        Assert.Equal(2, runs.Count);

        StepDirector.Stop(runs[0].Handle);
        Assert.Single(StepDirector.Snapshot());

        await Pump(400);
        Assert.Empty(StepDirector.Snapshot());
    }

    [Fact]
    public async Task A_shell_runs_before_its_command()
    {
        string shell = Environment.OSVersion.Platform == PlatformID.Win32NT ? "exit 0" : "true";
        AutoStep step = new AutoStep("!after-shell", TimeSpan.Zero, shell, 5);
        StepDirector.StartPreset("preset", Steps(step));

        await Pump(() => RanWith("!after-shell").Count == 1, 3000);

        Assert.Single(RanWith("!after-shell"));
    }

    [Fact]
    public async Task A_missing_shell_still_runs_the_command()
    {
        AutoStep step = new AutoStep("!after-bad-shell", TimeSpan.Zero, "this-command-does-not-exist-12345", 2);
        StepDirector.StartPreset("preset", Steps(step));

        await Pump(() => RanWith("!after-bad-shell").Count == 1, 3000);

        Assert.Single(RanWith("!after-bad-shell"));
    }

    [Fact]
    public async Task LastStepOf_survives_the_end_of_the_run()
    {
        Owner owner = new Owner();
        StepDirector.Start(owner, owner.RunGeneration, "owner", Steps(Step("!last")), false, 8, out StepDirector.RunHandle handle);
        await Pump(() => !StepDirector.IsGoing(handle), 2000);

        DateTime? last = StepDirector.LastStepOf(handle);
        Assert.True(last.HasValue);
        Assert.True((DateTime.UtcNow - last.Value).TotalSeconds < 5);
    }
}
