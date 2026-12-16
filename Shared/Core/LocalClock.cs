using System;

namespace Shared.Core;

/// <summary>
/// The server's local time, for the few things that are set or stored in local
/// time on purpose: schedules (a time of day and a day of the week) and file names
/// an admin reads. Durations and next-run times use UTC or a stopwatch instead,
/// since local time jumps at daylight saving changes.
/// </summary>
public static class LocalClock
{
    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.Local);

    /// <summary>A UTC time as the server's local time.</summary>
    public static DateTime FromUtc(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local);

    /// <summary>
    /// A local time as UTC. A time the clock skips when daylight saving starts
    /// becomes the first time after the jump, where ConvertTimeToUtc would throw.
    /// </summary>
    public static DateTime ToUtc(DateTime local) => ToUtc(local, TimeZoneInfo.Local);

    /// <inheritdoc cref="ToUtc(DateTime)"/>
    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // Clock jumps start and end on a quarter hour, so stepping to the next
        // quarter hour reaches the end of the jump within a few steps.
        long quarter = TimeSpan.FromMinutes(15).Ticks;
        for (int i = 0; i < 24 && zone.IsInvalidTime(local); i++)
            local = new DateTime(local.Ticks - (local.Ticks % quarter) + quarter, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>Now plus the span, or DateTime.MaxValue when that is past the end of time.</summary>
    public static DateTime UtcAfter(TimeSpan span) => UtcAfter(span, DateTime.UtcNow);

    /// <summary>The given UTC time plus the span, or DateTime.MaxValue when that is past the end of time.</summary>
    public static DateTime UtcAfter(TimeSpan span, DateTime now) =>
        span >= DateTime.MaxValue - now ? DateTime.MaxValue : now + span;
}
