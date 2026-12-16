using System;
using System.Collections.Generic;
using System.Linq;
using EssentialsQuasar.Services;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Essentials.Tests;

/// <summary>A logger that keeps what it was given, with the level and the formatted text.</summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Lines { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    ) => Lines.Add((logLevel, formatter(state, exception), exception));

    public List<(LogLevel Level, string Message, Exception? Exception)> At(LogLevel level) =>
        Lines.Where(line => line.Level == level).ToList();
}

/// <summary>
/// How a failure that comes back on every poll is logged: in full the first time, then one counted line
/// per period, then one line when it works again. It runs on net10 only, like the Quasar services it serves.
/// </summary>
public sealed class EssentialsOutageLogTests
{
    private static readonly DateTime Start = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private DateTime now = Start;
    private readonly RecordingLogger<EssentialsOutageLog> logger = new();

    private EssentialsOutageLog Create() => new(logger, () => now);

    [Fact]
    public void The_first_failure_is_logged_in_full_with_its_exception()
    {
        InvalidOperationException error = new("bot is down");

        Create().Failed("channel:1", "Posting to channel 1", "bot is down", error);

        var line = Assert.Single(logger.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains("Posting to channel 1 failed: bot is down", line.Message, StringComparison.Ordinal);
        Assert.Contains("every 5 minutes", line.Message, StringComparison.Ordinal);
        Assert.Same(error, line.Exception);
    }

    [Fact]
    public void Failures_inside_the_period_are_counted_and_not_logged()
    {
        EssentialsOutageLog outages = Create();
        outages.Failed("channel:1", "Posting to channel 1", "down");

        for (int i = 0; i < 10; i++)
        {
            now += TimeSpan.FromSeconds(2);
            outages.Failed("channel:1", "Posting to channel 1", "down");
        }

        Assert.Single(logger.Lines);
    }

    [Fact]
    public void After_the_period_one_line_gives_the_count()
    {
        EssentialsOutageLog outages = Create();
        outages.Failed("channel:1", "Posting to channel 1", "down");
        for (int i = 0; i < 4; i++)
        {
            now += TimeSpan.FromSeconds(30);
            outages.Failed("channel:1", "Posting to channel 1", "down");
        }

        now = Start + EssentialsOutageLog.ReportPeriod;
        outages.Failed("channel:1", "Posting to channel 1", "still down");

        Assert.Equal(2, logger.Lines.Count);
        string summary = logger.Lines[1].Message;
        Assert.Contains("is still failing: 5 more failures", summary, StringComparison.Ordinal);
        Assert.Contains("6 since it started", summary, StringComparison.Ordinal);
        Assert.Contains("still down", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_says_when_it_works_again_with_the_total()
    {
        EssentialsOutageLog outages = Create();
        outages.Failed("channel:1", "Posting to channel 1", "down");
        outages.Failed("channel:1", "Posting to channel 1", "down");
        outages.Failed("channel:1", "Posting to channel 1", "down");

        outages.Worked("channel:1", "Posting to channel 1");

        var recovered = Assert.Single(logger.At(LogLevel.Information));
        Assert.Equal("Posting to channel 1 works again after 3 failures.", recovered.Message);
    }

    [Fact]
    public void Working_without_a_failure_logs_nothing()
    {
        Create().Worked("channel:1", "Posting to channel 1");

        Assert.Empty(logger.Lines);
    }

    [Fact]
    public void Each_key_has_its_own_outage()
    {
        EssentialsOutageLog outages = Create();
        outages.Failed("channel:1", "Posting to channel 1", "down");
        outages.Failed("channel:2", "Posting to channel 2", "down");

        Assert.Equal(2, logger.At(LogLevel.Warning).Count);

        outages.Worked("channel:1", "Posting to channel 1");
        outages.Failed("channel:2", "Posting to channel 2", "down");

        Assert.Equal(2, logger.At(LogLevel.Warning).Count);
        Assert.Single(logger.At(LogLevel.Information));
    }

    [Fact]
    public void A_new_outage_after_recovery_is_logged_in_full_again()
    {
        EssentialsOutageLog outages = Create();
        outages.Failed("tick", "The relay", "one");
        outages.Worked("tick", "The relay");

        outages.Failed("tick", "The relay", "two");

        Assert.Equal(2, logger.At(LogLevel.Warning).Count);
        Assert.Contains("The relay failed: two", logger.At(LogLevel.Warning)[1].Message, StringComparison.Ordinal);
    }
}
