using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Logging;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What the relay does at shutdown: it stops taking entries and gives the bot a short grace to poll
/// what is buffered, but only when the bot has been polling, and it never drops what is left. It runs
/// on net10 only, because the server's JSON writer is not part of the net48 test output.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class DiscordLogRelayShutdownTests : IDisposable
{
    private static readonly DateTime Start = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private readonly PluginConfig config = new PluginConfig
    {
        DiscordLoggingEnabled = true,
        DiscordLogHandlers =
        [
            new DiscordLogHandlerConfig
            {
                Name = "Warnings",
                ChannelId = "111",
                Enabled = true,
                MinLevel = DiscordLogLevel.Warning,
                MaxLevel = DiscordLogLevel.Fatal,
                LoggerNames = "",
                IgnoredLoggerNames = "",
                RolePings = "",
                UserPings = "",
            },
        ],
    };

    public DiscordLogRelayShutdownTests()
    {
        EssentialsPorts.Reset();
        EssentialsPorts.Config = () => config;
        EssentialsPorts.UtcNow = () => Start;
        DiscordLogRelay.WorldReady = () => true;
        DiscordLogRelay.ServerNameSource = () => "Test Server";
        DiscordLogRelay.Clear();
    }

    public void Dispose()
    {
        DiscordLogRelay.Shutdown();
        DiscordLogRelay.Clear();
        DiscordLogRelay.UseGameSources();
        EssentialsPorts.Reset();
    }

    private static void Submit(string message = "a message") =>
        DiscordLogRelay.Submit(new PluginLogEntry(Start, LogEntryLevel.Error, "Essentials", message, null!));

    private static TimeSpan Shutdown()
    {
        DiscordLogRelay.Init();
        Stopwatch watch = Stopwatch.StartNew();
        DiscordLogRelay.Shutdown();
        return watch.Elapsed;
    }

    [Fact]
    public void Nothing_buffered_returns_at_once()
    {
        DiscordLogRelay.DrainJson(100);
        DiscordLogRelay.ShutdownGrace = TimeSpan.FromSeconds(5);

        Assert.True(Shutdown() < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void A_bot_that_has_not_polled_lately_is_not_waited_for_and_the_entries_stay()
    {
        Submit();
        DiscordLogRelay.ShutdownGrace = TimeSpan.FromSeconds(5);

        Assert.True(Shutdown() < TimeSpan.FromSeconds(2));
        Assert.Equal(1, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public async Task It_waits_for_a_poll_and_returns_as_soon_as_the_buffer_is_collected()
    {
        DiscordLogRelay.DrainJson(100);
        Submit();
        DiscordLogRelay.ShutdownGrace = TimeSpan.FromSeconds(10);
        Task poll = Task.Run(() =>
        {
            Thread.Sleep(150);
            DiscordLogRelay.DrainJson(100);
        });

        TimeSpan elapsed = Shutdown();
        await poll;

        Assert.True(elapsed < TimeSpan.FromSeconds(8));
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void It_gives_up_after_the_grace_and_leaves_the_entries_for_a_later_poll()
    {
        DiscordLogRelay.DrainJson(100);
        Submit("last words");
        DiscordLogRelay.ShutdownGrace = TimeSpan.FromMilliseconds(200);

        Assert.True(Shutdown() >= TimeSpan.FromMilliseconds(150));

        Assert.Equal(1, DiscordLogRelay.PendingCount);
        Assert.Contains("last words", DiscordLogRelay.DrainJson(100), StringComparison.Ordinal);
    }
}
