#nullable enable
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace EssentialsQuasar.Services;

/// <summary>
/// Logs a failure that comes back on every poll without flooding the log. The first failure of a thing
/// is logged in full, with its exception. After that one line per <see cref="ReportPeriod"/> gives how
/// many more failed, and one line says when it works again and how many failed in all. Each thing is
/// tracked under its own key, such as one Discord channel or one server.
/// </summary>
public sealed class EssentialsOutageLog
{
    public static readonly TimeSpan ReportPeriod = TimeSpan.FromMinutes(5);

    private readonly ILogger log;
    private readonly Func<DateTime> clock;
    private readonly Dictionary<string, Outage> outages = new(StringComparer.Ordinal);
    private readonly object sync = new();

    public EssentialsOutageLog(ILogger log)
        : this(log, () => DateTime.UtcNow) { }

    /// <summary>For tests: a clock that can be moved.</summary>
    public EssentialsOutageLog(ILogger log, Func<DateTime> clock)
    {
        this.log = log;
        this.clock = clock;
    }

    /// <summary>Notes one failure of <paramref name="what"/>, tracked under <paramref name="key"/>.</summary>
    public void Failed(string key, string what, string detail, Exception? exception = null)
    {
        DateTime now = clock();
        int count;
        int total;
        lock (sync)
        {
            if (!outages.TryGetValue(key, out Outage? outage))
            {
                outages[key] = new Outage { Total = 1, NextReport = now + ReportPeriod };
                count = 0;
                total = 1;
            }
            else
            {
                outage.Total++;
                outage.SinceReport++;
                if (now < outage.NextReport)
                    return;

                outage.NextReport = now + ReportPeriod;
                count = outage.SinceReport;
                total = outage.Total;
                outage.SinceReport = 0;
            }
        }

        string minutes = ReportPeriod.TotalMinutes.ToString("0", CultureInfo.InvariantCulture);
        if (total == 1)
        {
            log.LogWarning(
                exception,
                "{What} failed: {Detail}. Further failures are counted and reported every {Minutes} minutes.",
                what,
                detail,
                minutes
            );
            return;
        }

        log.LogWarning(
            "{What} is still failing: {Count} more failures in the last {Minutes} minutes, {Total} since it started. Last error: {Detail}",
            what,
            count.ToString(CultureInfo.InvariantCulture),
            minutes,
            total.ToString(CultureInfo.InvariantCulture),
            detail
        );
    }

    /// <summary>Notes that <paramref name="what"/> worked; says so when it had been failing.</summary>
    public void Worked(string key, string what)
    {
        Outage? outage;
        lock (sync)
        {
            if (!outages.Remove(key, out outage))
                return;
        }

        log.LogInformation(
            "{What} works again after {Total} failures.",
            what,
            outage.Total.ToString(CultureInfo.InvariantCulture)
        );
    }

    private sealed class Outage
    {
        public int Total;
        public int SinceReport;
        public DateTime NextReport;
    }
}
