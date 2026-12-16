using System;
using Shared.Core;
using Xunit;

namespace Essentials.Tests;

public class WorldSessionTests
{
    [Fact]
    public void Begin_and_end_change_the_generation()
    {
        WorldSession.End();
        int before = WorldSession.Current;

        WorldSession.Begin();
        Assert.True(WorldSession.IsLoaded);
        Assert.NotEqual(before, WorldSession.Current);

        int loaded = WorldSession.Current;
        WorldSession.End();
        Assert.False(WorldSession.IsLoaded);
        Assert.NotEqual(loaded, WorldSession.Current);
    }
}

public class LocalClockTests
{
    [Fact]
    public void A_local_time_round_trips_through_utc()
    {
        DateTime local = new DateTime(2026, 6, 15, 12, 30, 0, DateTimeKind.Unspecified);
        DateTime utc = LocalClock.ToUtc(local);
        DateTime back = LocalClock.FromUtc(utc);

        Assert.Equal(local, DateTime.SpecifyKind(back, DateTimeKind.Unspecified));
    }

    // A scheduled time inside the hour the clock skips used to throw, which stopped every auto command.
    [Fact]
    public void A_time_skipped_by_daylight_saving_becomes_the_first_time_after_the_jump()
    {
        // Clocks go from 02:00 to 03:00 on the last Sunday of March, as in much of Europe.
        TimeZoneInfo.TransitionTime springForward = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
            new DateTime(1, 1, 1, 2, 0, 0, DateTimeKind.Unspecified),
            3,
            5,
            DayOfWeek.Sunday
        );
        TimeZoneInfo.TransitionTime fallBack = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
            new DateTime(1, 1, 1, 3, 0, 0, DateTimeKind.Unspecified),
            10,
            5,
            DayOfWeek.Sunday
        );
        TimeZoneInfo.AdjustmentRule rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(1),
            springForward,
            fallBack
        );
        TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone(
            "test-dst",
            TimeSpan.FromHours(1),
            "test",
            "test",
            "test",
            new[] { rule }
        );
        DateTime skipped = new DateTime(2026, 3, 29, 2, 30, 0, DateTimeKind.Unspecified);
        Assert.True(zone.IsInvalidTime(skipped));

        DateTime utc = LocalClock.ToUtc(skipped, zone);

        Assert.Equal(new DateTime(2026, 3, 29, 1, 0, 0, DateTimeKind.Utc), utc);
        Assert.Equal(
            new DateTime(2026, 3, 29, 12, 0, 0, DateTimeKind.Utc),
            LocalClock.ToUtc(new DateTime(2026, 3, 29, 14, 0, 0, DateTimeKind.Unspecified), zone)
        );
    }

    [Fact]
    public void UtcAfter_saturates_instead_of_overflowing()
    {
        DateTime now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(DateTime.MaxValue, LocalClock.UtcAfter(TimeSpan.MaxValue, now));
        Assert.Equal(now.AddMinutes(5), LocalClock.UtcAfter(TimeSpan.FromMinutes(5), now));
    }
}
