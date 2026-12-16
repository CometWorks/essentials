using System;
using ServerPlugin.Features.Automation;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The one time format of the auto command and preset settings, ported from Sens Essentials:
/// HH:MM:SS or D:HH:MM:SS, where 24:00:00 is 24 hours and anything else is refused.
/// </summary>
public class TimeTextTests
{
    private static TimeSpan Parse(string text)
    {
        Assert.True(TimeText.TryParse(text, out TimeSpan time), "should read '" + text + "'");
        return time;
    }

    [Theory]
    [InlineData("00:00:00", 0)]
    [InlineData("00:00:01", 1)]
    [InlineData("0:0:0", 0)]
    [InlineData("0:0:7", 7)]
    [InlineData("00:05:00", 300)]
    [InlineData("01:00:00", 3600)]
    [InlineData("23:59:59", 86399)]
    [InlineData("00:59:59", 3599)]
    [InlineData("  00:01:30  ", 90)]
    [InlineData("\t00:01:30\r\n", 90)]
    public void A_time_of_hours_minutes_and_seconds_is_read(string text, long seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), Parse(text));
    }

    [Theory]
    [InlineData("24:00:00", 24)]
    [InlineData("25:00:00", 25)]
    [InlineData("48:00:00", 48)]
    [InlineData("100:00:00", 100)]
    public void Hours_may_pass_23_so_24_00_00_is_24_hours(string text, int hours)
    {
        TimeSpan time = Parse(text);

        Assert.Equal(TimeSpan.FromHours(hours), time);
        Assert.Equal(TimeSpan.FromDays(1), Parse("24:00:00"));
        Assert.NotEqual(TimeSpan.FromDays(24), Parse("24:00:00"));
    }

    [Theory]
    [InlineData("1:00:00:00", 1, 0, 0, 0)]
    [InlineData("2:03:04:05", 2, 3, 4, 5)]
    [InlineData("0:00:00:30", 0, 0, 0, 30)]
    [InlineData("10:23:59:59", 10, 23, 59, 59)]
    public void Days_in_front_make_the_four_part_form(string text, int days, int hours, int minutes, int seconds)
    {
        Assert.Equal(new TimeSpan(days, hours, minutes, seconds), Parse(text));
    }

    [Theory]
    [InlineData("1.00:00:00", 1, 0, 0, 0)]
    [InlineData("2.03:04:05", 2, 3, 4, 5)]
    public void Days_written_the_old_way_with_a_dot_are_still_read(string text, int days, int hours, int minutes, int seconds)
    {
        Assert.Equal(new TimeSpan(days, hours, minutes, seconds), Parse(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("soon")]
    [InlineData("5")]
    [InlineData("1:00")]
    [InlineData("00:00:00.5")]
    [InlineData("00:00:00,5")]
    [InlineData("00:00:01.5000000")]
    [InlineData("00:60:00")]
    [InlineData("00:00:60")]
    [InlineData("1:24:00:00")]
    [InlineData("1:00:60:00")]
    [InlineData("1:00:00:60")]
    [InlineData("-00:01:00")]
    [InlineData("+00:01:00")]
    [InlineData("00:-1:00")]
    [InlineData("1:2:3:4:5")]
    [InlineData(":00:00")]
    [InlineData("00::00")]
    [InlineData("00:00:")]
    [InlineData("00:00:00:")]
    [InlineData("1.2.00:00:00")]
    [InlineData(".00:00:00")]
    [InlineData("00:00:0 1")]
    [InlineData("0 0:00:00")]
    [InlineData("00:00:0x")]
    [InlineData("12:30 PM")]
    [InlineData("٠٠:٠٠:٠١")]
    public void Anything_that_is_not_a_time_is_refused(string? text)
    {
        Assert.False(TimeText.TryParse(text!, out TimeSpan time));
        Assert.Equal(TimeSpan.Zero, time);
    }

    [Theory]
    [InlineData("2147483648:00:00")]
    [InlineData("99999999999:00:00")]
    [InlineData("2147483647:00:00")]
    [InlineData("99999999:00:00:00")]
    [InlineData("2147483647:23:59:59")]
    [InlineData("256204779:00:00")]
    public void A_time_too_long_for_a_time_span_is_refused_instead_of_throwing(string text)
    {
        Assert.False(TimeText.TryParse(text, out TimeSpan time));
        Assert.Equal(TimeSpan.Zero, time);
    }

    [Fact]
    public void The_longest_time_a_time_span_can_hold_is_still_read()
    {
        Assert.Equal(TimeSpan.FromHours(256204778), Parse("256204778:00:00"));
        Assert.Equal(TimeSpan.FromDays(10675199), Parse("10675199:00:00:00"));
    }

    [Fact]
    public void A_blank_text_is_accepted_only_by_the_blank_or_time_check()
    {
        Assert.True(TimeText.IsBlankOrTime(null!));
        Assert.True(TimeText.IsBlankOrTime(""));
        Assert.True(TimeText.IsBlankOrTime("   "));
        Assert.True(TimeText.IsBlankOrTime("00:00:05"));
        Assert.False(TimeText.IsBlankOrTime("5 seconds"));
        Assert.False(TimeText.TryParse("", out _));
    }

    [Fact]
    public void The_trigger_math_reads_times_the_same_way()
    {
        Assert.True(TriggerMath.TryParseSpan("24:00:00", out TimeSpan span));
        Assert.Equal(TimeSpan.FromHours(24), span);
        Assert.False(TriggerMath.TryParseSpan("00:00:00.5", out _));
        Assert.Equal(TimeSpan.FromSeconds(30), TriggerMath.Cooldown("00:00:30"));
        Assert.Equal(TimeSpan.FromHours(24), TriggerMath.Cooldown("24:00:00"));
        Assert.Equal(TimeSpan.FromSeconds(60), TriggerMath.Cooldown("00:00:00.5"));
    }

    [Theory]
    [InlineData(double.NaN, 0d)]
    [InlineData(-5d, 0d)]
    [InlineData(0d, 0d)]
    [InlineData(2.5d, 2.5d)]
    [InlineData(double.PositiveInfinity, TriggerMath.MaxSafeSeconds)]
    [InlineData(1e300, TriggerMath.MaxSafeSeconds)]
    public void Safe_seconds_never_overflows_and_never_goes_below_zero(double seconds, double expected)
    {
        Assert.Equal(TimeSpan.FromSeconds(expected), TriggerMath.SafeSeconds(seconds));
    }
}
