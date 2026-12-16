using System;
using System.Collections.Generic;
using Shared.Logging;

namespace ServerPlugin;

/// <summary>
/// Runs each per-frame feature on its own, so one that throws neither stops the others nor its own
/// next frame. The first failure of a feature is logged at once; while it keeps failing, one line
/// per repeat interval says how many more frames failed since the last line, so a feature that
/// throws every frame does not flood the log.
/// </summary>
internal sealed class FeatureGuard
{
    internal static readonly TimeSpan DefaultRepeat = TimeSpan.FromSeconds(60);

    private readonly IPluginLogger log;
    private readonly Func<DateTime> clock;
    private readonly TimeSpan repeat;

    private readonly Dictionary<string, Failure> failures = new Dictionary<string, Failure>(
        StringComparer.Ordinal
    );

    /// <param name="log">Where the failures are logged.</param>
    /// <param name="clock">The current time, or null for the system clock.</param>
    /// <param name="repeat">How long after a logged failure the next one is logged, or null for a minute.</param>
    public FeatureGuard(IPluginLogger log, Func<DateTime> clock = null, TimeSpan? repeat = null)
    {
        this.log = log;
        this.clock = clock ?? (() => DateTime.UtcNow);
        this.repeat = repeat ?? DefaultRepeat;
    }

    /// <summary>Runs the feature's frame and reports an exception under the feature's name.</summary>
    /// <param name="feature">The feature name, as it appears in the log.</param>
    /// <param name="action">One frame of the feature.</param>
    public void Run(string feature, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Report(feature, ex);
        }
    }

    /// <summary>
    /// Runs the feature's frame with an argument, so a static method or lambda can be passed and
    /// no delegate is allocated per frame.
    /// </summary>
    /// <param name="feature">The feature name, as it appears in the log.</param>
    /// <param name="action">One frame of the feature.</param>
    /// <param name="argument">What the frame needs.</param>
    public void Run<T>(string feature, Action<T> action, T argument)
    {
        try
        {
            action(argument);
        }
        catch (Exception ex)
        {
            Report(feature, ex);
        }
    }

    private void Report(string feature, Exception ex)
    {
        DateTime now = clock();
        if (!failures.TryGetValue(feature, out Failure failure))
        {
            failures[feature] = new Failure { LastLogged = now };
            log.Error(ex, "{0} failed; the other features carry on", feature);
            return;
        }

        if (now - failure.LastLogged < repeat)
        {
            failure.Suppressed++;
            return;
        }

        int suppressed = failure.Suppressed;
        failure.Suppressed = 0;
        failure.LastLogged = now;
        log.Error(ex, "{0} failed again ({1} more failed frames since the last report)", feature, suppressed);
    }

    private sealed class Failure
    {
        public DateTime LastLogged;
        public int Suppressed;
    }
}
