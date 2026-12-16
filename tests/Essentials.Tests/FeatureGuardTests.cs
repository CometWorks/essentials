using System;
using Essentials.Tests.Fakes;
using ServerPlugin;
using Xunit;

namespace Essentials.Tests;

public sealed class FeatureGuardTests
{
    private readonly CapturingLogger log = new CapturingLogger();
    private DateTime now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private FeatureGuard Guard() => new FeatureGuard(log, () => now, TimeSpan.FromSeconds(60));

    [Fact]
    public void A_feature_that_throws_does_not_stop_the_next_one()
    {
        FeatureGuard guard = Guard();
        bool laterRan = false;

        guard.Run("First", () => throw new InvalidOperationException("boom"));
        guard.Run("Second", () => laterRan = true);

        Assert.True(laterRan);
        CapturingLogger.Entry entry = Assert.Single(log.Entries);
        Assert.Equal(CapturingLogger.ErrorLevel, entry.Level);
        Assert.Equal("boom", entry.Exception?.Message);
        Assert.Equal("First", entry.Data[0]);
    }

    [Fact]
    public void A_feature_that_threw_runs_again_on_the_next_frame()
    {
        FeatureGuard guard = Guard();
        int frames = 0;

        for (int frame = 0; frame < 3; frame++)
        {
            guard.Run(
                "Flaky",
                () =>
                {
                    frames++;
                    if (frames == 1)
                        throw new InvalidOperationException("first frame");
                }
            );
        }

        Assert.Equal(3, frames);
        Assert.Single(log.Entries);
    }

    [Fact]
    public void A_feature_that_throws_every_frame_is_logged_once_a_minute_with_the_count()
    {
        FeatureGuard guard = Guard();

        for (int frame = 0; frame < 100; frame++)
        {
            guard.Run("Broken", () => throw new InvalidOperationException("again"));
            now = now.AddMilliseconds(100);
        }

        Assert.Single(log.Entries);

        now = now.AddSeconds(60);
        guard.Run("Broken", () => throw new InvalidOperationException("again"));

        Assert.Equal(2, log.Entries.Count);
        Assert.Equal(99, log.Entries[1].Data[1]);

        guard.Run("Broken", () => throw new InvalidOperationException("again"));
        Assert.Equal(2, log.Entries.Count);
    }

    [Fact]
    public void Each_feature_is_rate_limited_on_its_own()
    {
        FeatureGuard guard = Guard();

        guard.Run("One", () => throw new InvalidOperationException("one"));
        guard.Run("Two", () => throw new InvalidOperationException("two"));
        guard.Run("One", () => throw new InvalidOperationException("one"));

        Assert.Equal(2, log.Entries.Count);
    }

    [Fact]
    public void The_argument_is_handed_to_the_frame()
    {
        FeatureGuard guard = Guard();
        long seen = 0;

        guard.Run("Tick", tick => seen = tick, 42L);
        guard.Run<long>("Broken tick", _ => throw new InvalidOperationException("tick"), 1L);

        Assert.Equal(42L, seen);
        Assert.Single(log.Entries);
    }
}
