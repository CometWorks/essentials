using System;
using Shared.Config;
using System.Runtime.InteropServices;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// A once-a-second sample of the game facts triggers need. Sampling happens on the
/// game thread; the decision logic that reads it is pure and unit-testable.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly struct TriggerFacts
{
    public TriggerFacts(int onlinePlayers, int grids, double simSpeed)
    {
        OnlinePlayers = onlinePlayers;
        Grids = grids;
        SimSpeed = simSpeed;
    }

    public int OnlinePlayers { get; }
    public int Grids { get; }
    public double SimSpeed { get; }
}

/// <summary>Pure comparison and time helpers shared by the trigger runtime and its tests.</summary>
public static class TriggerMath
{
    public static bool Compare(double value, double target, TriggerCompare compare) =>
        compare switch
        {
            TriggerCompare.LessThan => value < target,
            TriggerCompare.GreaterThan => value > target,
            TriggerCompare.Equal => Math.Abs(value - target) < 0.0001,
            _ => false,
        };

    /// <summary>Reads a time in the one format settings use, HH:MM:SS or D:HH:MM:SS. See <see cref="TimeText"/>.</summary>
    public static bool TryParseSpan(string text, out TimeSpan span) =>
        TimeText.TryParse(text, out span);

    /// <summary>The cooldown of a sim-speed trigger; 60 s when unset or zero.</summary>
    public static TimeSpan Cooldown(string interval) =>
        TryParseSpan(interval, out TimeSpan span) && span > TimeSpan.Zero
            ? span
            : TimeSpan.FromSeconds(60);

    /// <summary>Now plus the span, saturating instead of overflowing.</summary>
    public static DateTime SafeAdd(DateTime now, TimeSpan span) =>
        span >= DateTime.MaxValue - now ? DateTime.MaxValue : now + span;

    /// <summary>The most seconds <see cref="SafeSeconds"/> keeps, about thirty-one years.</summary>
    public const double MaxSafeSeconds = 1000000000d;

    /// <summary>
    /// A number of seconds as a span: zero when it is not above zero or not a number, and never
    /// more than <see cref="MaxSafeSeconds"/>, so a mistyped setting cannot overflow a date.
    /// </summary>
    public static TimeSpan SafeSeconds(double seconds) =>
        double.IsNaN(seconds) || seconds <= 0d
            ? TimeSpan.Zero
            : TimeSpan.FromSeconds(Math.Min(seconds, MaxSafeSeconds));

    /// <summary>Whether a vote ratio is a number from 0 to 1.</summary>
    public static bool IsRatio(float ratio) => ratio >= 0f && ratio <= 1f;

    /// <summary>The recovery ratio a sim-speed hysteresis uses when none is configured.</summary>
    public const float DefaultRecoveryRatio = 0.7f;

    /// <summary>The configured recovery ratio, or <see cref="DefaultRecoveryRatio"/> when it is unset or not above zero.</summary>
    public static float RecoveryRatio(float configured) =>
        configured > 0f ? configured : DefaultRecoveryRatio;

    /// <summary>
    /// Whether sim speed has recovered past the recovery ratio, in the opposite direction of the
    /// trigger comparison: above it for LessThan, below it for GreaterThan.
    /// </summary>
    public static bool IsRecovered(double value, double recovery, TriggerCompare compare) =>
        compare switch
        {
            TriggerCompare.LessThan => value > recovery,
            TriggerCompare.GreaterThan => value < recovery,
            _ => true,
        };

    public static bool DayMatches(AutoDayOfWeek days, DayOfWeek date) =>
        ((int)days & (1 << (int)date)) != 0;
}
