using System;
using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Logging;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The Discord log relay on the server: which handler takes which entry, the loop guard, the rate
/// limit gate and its drop counting, the handler problems, the handler defaults and the test message
/// selection. The clock, the world and the configuration are replaced, so no game is needed.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class DiscordLogRelayTests : IDisposable
{
    private static readonly DateTime Start = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private DateTime now = Start;
    private bool worldReady = true;
    private PluginConfig? config;

    public DiscordLogRelayTests()
    {
        EssentialsPorts.Reset();
        EssentialsPorts.Config = () => config!;
        EssentialsPorts.UtcNow = () => now;
        DiscordLogRelay.WorldReady = () => worldReady;
        DiscordLogRelay.ServerNameSource = () => "Test Server";
        DiscordLogRelay.Clear();
    }

    public void Dispose()
    {
        DiscordLogRelay.Clear();
        DiscordLogRelay.UseGameSources();
        EssentialsPorts.Reset();
    }

    private static DiscordLogHandlerConfig Handler(
        string name,
        string? channel,
        DiscordLogLevel min = DiscordLogLevel.Warning,
        DiscordLogLevel max = DiscordLogLevel.Fatal
    ) =>
        new DiscordLogHandlerConfig
        {
            Name = name,
            ChannelId = channel!,
            Enabled = true,
            MinLevel = min,
            MaxLevel = max,
            LoggerNames = "",
            IgnoredLoggerNames = "",
            RolePings = "",
            UserPings = "",
        };

    private void Use(int rateLimitSeconds, params DiscordLogHandlerConfig[] handlers) =>
        config = new PluginConfig
        {
            DiscordLoggingEnabled = true,
            DiscordLogRateLimitSeconds = rateLimitSeconds,
            DiscordLogHandlers = handlers.ToList(),
        };

    private void Submit(
        LogEntryLevel level,
        string logger = "Essentials",
        string message = "a message",
        Exception? exception = null
    ) => DiscordLogRelay.Submit(new PluginLogEntry(now, level, logger, message, exception!));

    [Theory]
    [InlineData(LogEntryLevel.Trace, false)]
    [InlineData(LogEntryLevel.Debug, false)]
    [InlineData(LogEntryLevel.Info, false)]
    [InlineData(LogEntryLevel.Warning, true)]
    [InlineData(LogEntryLevel.Error, true)]
    [InlineData(LogEntryLevel.Critical, true)]
    public void A_handler_takes_the_entries_between_its_levels(LogEntryLevel level, bool taken)
    {
        Use(0, Handler("Warnings", "111"));

        Submit(level);

        Assert.Equal(taken ? 1 : 0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_handler_with_a_single_level_takes_only_that_level()
    {
        Use(0, Handler("Errors", "111", DiscordLogLevel.Error, DiscordLogLevel.Error));

        Submit(LogEntryLevel.Warning);
        Submit(LogEntryLevel.Critical);
        Assert.Equal(0, DiscordLogRelay.PendingCount);

        Submit(LogEntryLevel.Error);
        Assert.Equal(1, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Nothing_is_buffered_while_logging_is_off_or_there_are_no_handlers()
    {
        Use(0, Handler("Warnings", "111"));
        config!.DiscordLoggingEnabled = false;
        Submit(LogEntryLevel.Error);

        config = new PluginConfig { DiscordLoggingEnabled = true };
        Submit(LogEntryLevel.Error);

        config = new PluginConfig { DiscordLoggingEnabled = true, DiscordLogHandlers = null! };
        Submit(LogEntryLevel.Error);

        config = null;
        Submit(LogEntryLevel.Error);

        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_handler_posts_only_when_it_is_on_and_has_a_numeric_channel()
    {
        DiscordLogHandlerConfig off = Handler("Off", "111");
        off.Enabled = false;
        Use(
            0,
            DiscordLogHandlerConfig.EditorDefault(),
            off,
            Handler("Words", "general"),
            Handler("Blank", "   "),
            Handler("Zero", "0")
        );

        Submit(LogEntryLevel.Critical);

        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Theory]
    [InlineData("Essentials", true)]
    [InlineData("essentials", true)]
    [InlineData("AutoStation", true)]
    [InlineData("AutoStationBeta", true)]
    [InlineData("autostationbeta", true)]
    [InlineData("Essentials Extra", false)]
    [InlineData("Other", false)]
    [InlineData("", false)]
    public void Logger_names_pick_entries_of_any_plugin_by_name_or_prefix(string logger, bool taken)
    {
        DiscordLogHandlerConfig handler = Handler("Chosen", "111");
        handler.LoggerNames = " Essentials , AutoStation* ,,";
        Use(0, handler);

        Submit(LogEntryLevel.Error, logger);

        Assert.Equal(taken ? 1 : 0, DiscordLogRelay.PendingCount);
    }

    [Theory]
    [InlineData("NoisyPlugin", false)]
    [InlineData("Noisy", false)]
    [InlineData("Quiet", true)]
    [InlineData("Essentials", true)]
    public void Ignored_logger_names_are_never_relayed(string logger, bool taken)
    {
        DiscordLogHandlerConfig handler = Handler("Rest", "111");
        handler.IgnoredLoggerNames = "Noisy*";
        Use(0, handler);

        Submit(LogEntryLevel.Error, logger);

        Assert.Equal(taken ? 1 : 0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void An_ignored_name_wins_over_a_chosen_one()
    {
        DiscordLogHandlerConfig handler = Handler("Both", "111");
        handler.LoggerNames = "Plugin*";
        handler.IgnoredLoggerNames = "PluginNoisy";
        Use(0, handler);

        Submit(LogEntryLevel.Error, "PluginNoisy");
        Assert.Equal(0, DiscordLogRelay.PendingCount);

        Submit(LogEntryLevel.Error, "PluginQuiet");
        Assert.Equal(1, DiscordLogRelay.PendingCount);
    }

    [Theory]
    [InlineData("Essentials Discord")]
    [InlineData("Essentials Discord relay")]
    public void The_relays_own_entries_are_never_relayed(string logger)
    {
        Use(0, Handler("Everything", "111", DiscordLogLevel.Trace, DiscordLogLevel.Fatal));

        Submit(LogEntryLevel.Critical, logger);
        Assert.Equal(0, DiscordLogRelay.PendingCount);

        Submit(LogEntryLevel.Critical, "Essentials");
        Assert.Equal(1, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void The_relay_logger_name_is_the_one_the_guard_skips()
    {
        Assert.Equal("Essentials Discord", DiscordLogRelay.LoggerName);
        Assert.True(DiscordLogRules.IsRelayLogger(DiscordLogRelay.LoggerName));
        Assert.False(DiscordLogRules.IsRelayLogger("Essentials"));
        Assert.False(DiscordLogRules.IsRelayLogger(null!));
    }

    [Fact]
    public void A_handler_or_the_config_can_hold_entries_back_until_a_world_is_loaded()
    {
        DiscordLogHandlerConfig handler = Handler("Online only", "111");
        handler.OnlyWhenServerOnline = true;
        Use(0, handler);

        worldReady = false;
        Submit(LogEntryLevel.Error);
        Assert.Equal(0, DiscordLogRelay.PendingCount);

        worldReady = true;
        Submit(LogEntryLevel.Error);
        Assert.Equal(1, DiscordLogRelay.PendingCount);

        DiscordLogRelay.Clear();
        Use(0, Handler("Plain", "111"));
        config!.DiscordLogOnlyWhenServerOnline = true;
        worldReady = false;
        Submit(LogEntryLevel.Error);
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_world_that_cannot_be_read_is_kept_as_the_last_failure_and_buffers_nothing()
    {
        DiscordLogHandlerConfig handler = Handler("Online only", "111");
        handler.OnlyWhenServerOnline = true;
        Use(0, handler);
        DiscordLogRelay.WorldReady = () => throw new InvalidOperationException("no world");

        Submit(LogEntryLevel.Error);

        Assert.Equal(0, DiscordLogRelay.PendingCount);
        Assert.IsType<InvalidOperationException>(DiscordLogRelay.LastFailure);
    }

    [Fact]
    public void The_rate_limit_keeps_one_entry_per_channel_in_each_window()
    {
        Use(5, Handler("Errors", "111"));

        Submit(LogEntryLevel.Error);
        Assert.Equal(1, DiscordLogRelay.PendingCount);

        now = Start.AddSeconds(4);
        Submit(LogEntryLevel.Error);
        Assert.Equal(1, DiscordLogRelay.PendingCount);

        now = Start.AddSeconds(5);
        Submit(LogEntryLevel.Error);
        Assert.Equal(2, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void The_rate_limit_of_one_channel_does_not_hold_back_another()
    {
        Use(5, Handler("One", "111"), Handler("Two", "222"));
        config!.DiscordLogHandlers[1] = Handler("Two", "222", DiscordLogLevel.Fatal, DiscordLogLevel.Fatal);

        Submit(LogEntryLevel.Error);
        Submit(LogEntryLevel.Critical);

        Assert.Equal(2, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Without_a_rate_limit_nothing_is_dropped()
    {
        Use(0, Handler("Errors", "111"));

        for (int i = 0; i < 20; i++)
            Submit(LogEntryLevel.Error);

        Assert.Equal(20, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void The_buffer_keeps_the_newest_thousand_entries()
    {
        Use(0, Handler("Errors", "111"));

        for (int i = 0; i < 1005; i++)
            Submit(LogEntryLevel.Error);

        Assert.Equal(1000, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Clear_empties_the_buffer()
    {
        Use(0, Handler("Errors", "111"));
        Submit(LogEntryLevel.Error);

        DiscordLogRelay.Clear();

        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Theory]
    [InlineData(PluginSdk.Logging.LogLevel.Debug, LogEntryLevel.Debug)]
    [InlineData(PluginSdk.Logging.LogLevel.Info, LogEntryLevel.Info)]
    [InlineData(PluginSdk.Logging.LogLevel.Warning, LogEntryLevel.Warning)]
    [InlineData(PluginSdk.Logging.LogLevel.Error, LogEntryLevel.Error)]
    [InlineData(PluginSdk.Logging.LogLevel.Critical, LogEntryLevel.Critical)]
    public void The_host_levels_map_to_the_relay_levels(
        PluginSdk.Logging.LogLevel host,
        LogEntryLevel expected
    )
    {
        Assert.Equal(expected, DiscordLogRelay.HostLevel(host));
    }

    [Fact]
    public void An_entry_of_another_plugin_goes_through_the_same_filters()
    {
        DiscordLogHandlerConfig handler = Handler("Others", "111", DiscordLogLevel.Error, DiscordLogLevel.Fatal);
        handler.LoggerNames = "OtherPlugin";
        Use(0, handler);

        Submit(LogEntryLevel.Error, "OtherPlugin");
        Submit(LogEntryLevel.Warning, "OtherPlugin");
        Submit(LogEntryLevel.Error, "ThirdPlugin");

        Assert.Equal(1, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Handlers_the_editor_adds_start_on_from_Warning_to_Fatal_with_no_channel()
    {
        DiscordLogHandlerConfig added = DiscordLogHandlerConfig.EditorDefault();

        Assert.True(added.Enabled);
        Assert.Equal(DiscordLogLevel.Warning, added.MinLevel);
        Assert.Equal(DiscordLogLevel.Fatal, added.MaxLevel);
        Assert.Equal("", added.ChannelId);
        Assert.Equal("", added.LoggerNames);
        Assert.Equal("", added.IgnoredLoggerNames);
        Assert.Equal("", added.RolePings);
        Assert.Equal("", added.UserPings);
        Assert.False(added.OnlyWhenServerOnline);
        Assert.False(added.IncludeStackTrace);
        Assert.Equal("Enter the Discord channel ID.", DiscordLogRules.Problem(added));
        Assert.False(DiscordLogRules.CanPost(added));
    }

    [Fact]
    public void Saved_handlers_keep_the_values_a_struct_starts_with()
    {
        DiscordLogHandlerConfig saved = new DiscordLogHandlerConfig();

        Assert.False(saved.Enabled);
        Assert.Equal(DiscordLogLevel.Trace, saved.MinLevel);
        Assert.Equal(DiscordLogLevel.Trace, saved.MaxLevel);
    }

    [Theory]
    [InlineData(null, "Enter the Discord channel ID.")]
    [InlineData("", "Enter the Discord channel ID.")]
    [InlineData("  ", "Enter the Discord channel ID.")]
    [InlineData("general", "The channel ID must be a number.")]
    [InlineData("12 34", "The channel ID must be a number.")]
    [InlineData("-5", "The channel ID must be a number.")]
    [InlineData("0", "The channel ID must be a number.")]
    [InlineData("123456789012345678", null)]
    [InlineData(" 42 ", null)]
    public void A_handler_problem_names_what_the_channel_lacks(string? channel, string? problem)
    {
        Assert.Equal(problem, DiscordLogRules.Problem(Handler("Handler", channel)));
    }

    [Fact]
    public void A_handler_problem_names_wrong_levels_and_ping_ids()
    {
        DiscordLogHandlerConfig levels = Handler("Levels", "1", DiscordLogLevel.Fatal, DiscordLogLevel.Info);
        Assert.Equal("MinLevel is above MaxLevel, so nothing is sent.", DiscordLogRules.Problem(levels));

        DiscordLogHandlerConfig roles = Handler("Roles", "1");
        roles.RolePings = "123, nope";
        Assert.Equal("Role pings must be numeric IDs separated by commas.", DiscordLogRules.Problem(roles));

        DiscordLogHandlerConfig users = Handler("Users", "1");
        users.UserPings = "-1";
        Assert.Equal("User pings must be numeric IDs separated by commas.", DiscordLogRules.Problem(users));

        DiscordLogHandlerConfig fine = Handler("Fine", "1");
        fine.RolePings = "123, 456 789";
        fine.UserPings = "5";
        Assert.Null(DiscordLogRules.Problem(fine));
    }

    [Fact]
    public void Ping_ids_are_read_from_commas_and_spaces_and_lose_leading_zeros()
    {
        Assert.True(DiscordLogRules.TryParseIds("0012, 34 56,,", out string[] ids));
        Assert.Equal(new[] { "12", "34", "56" }, ids);

        Assert.False(DiscordLogRules.TryParseIds("12,x,34", out string[] partial));
        Assert.Equal(new[] { "12", "34" }, partial);

        Assert.True(DiscordLogRules.TryParseIds(null!, out string[] none));
        Assert.Empty(none);
    }

    [Fact]
    public void Notices_say_which_handler_dropped_how_many_entries()
    {
        Assert.Equal(
            "Rate limit reached for handler **Errors**. Dropped 1 log entry.",
            DiscordLogRules.RateLimitNotice("Errors", 1)
        );
        Assert.Equal(
            "Rate limit reached for handler **Err\\*ors\\_x**. Dropped 12 log entries.",
            DiscordLogRules.RateLimitNotice("Err*ors_x", 12)
        );
        Assert.Equal("The log buffer was full. Dropped 3 log entries.", DiscordLogRules.BufferNotice(3));
    }

    [Fact]
    public void The_gate_lets_one_entry_through_per_window_and_counts_the_rest()
    {
        DiscordRateGate gate = new DiscordRateGate();

        Assert.True(gate.TryTake("111", "Errors", Start, 5));
        Assert.False(gate.TryTake("111", "Errors", Start.AddSeconds(1), 5));
        Assert.False(gate.TryTake("111", "Errors", Start.AddSeconds(4.9), 5));
        Assert.True(gate.TryTake("111", "Errors", Start.AddSeconds(5), 5));
        Assert.True(gate.TryTake("222", "Other", Start.AddSeconds(1), 5));
    }

    [Fact]
    public void The_gate_never_refuses_when_the_limit_is_zero_or_negative()
    {
        DiscordRateGate gate = new DiscordRateGate();

        for (int i = 0; i < 5; i++)
        {
            Assert.True(gate.TryTake("111", "Errors", Start, 0));
            Assert.True(gate.TryTake("111", "Errors", Start, -3));
        }

        Assert.Empty(gate.TakeNotices(Start.AddHours(1), 0));
    }

    [Fact]
    public void The_gate_tells_a_channel_about_dropped_entries_once_its_window_has_passed()
    {
        DiscordRateGate gate = new DiscordRateGate();
        gate.TryTake("111", "Errors", Start, 5);
        gate.TryTake("111", "Errors", Start.AddSeconds(1), 5);
        gate.TryTake("111", "Errors", Start.AddSeconds(2), 5);

        Assert.Empty(gate.TakeNotices(Start.AddSeconds(3), 5));
        Assert.Empty(gate.TakeNotices(Start.AddSeconds(4.5), 5));

        List<DiscordRateGate.DropNotice> notices = gate.TakeNotices(Start.AddSeconds(5), 5);
        DiscordRateGate.DropNotice notice = Assert.Single(notices);
        Assert.Equal("111", notice.ChannelId);
        Assert.Equal("Errors", notice.HandlerName);
        Assert.Equal(2, notice.RateDropped);
        Assert.Equal(0, notice.BufferDropped);

        Assert.Empty(gate.TakeNotices(Start.AddSeconds(60), 5));
    }

    [Fact]
    public void The_gate_counts_entries_lost_to_a_full_buffer_and_tells_at_once()
    {
        DiscordRateGate gate = new DiscordRateGate();
        gate.TryTake("111", "Errors", Start, 600);
        gate.CountBufferDrop("111", "Errors");
        gate.CountBufferDrop("111", "Errors");
        gate.CountBufferDrop("222", "Other");

        List<DiscordRateGate.DropNotice> notices = gate.TakeNotices(Start.AddSeconds(1), 600);

        Assert.Equal(2, notices.Count);
        Assert.Equal("111", notices[0].ChannelId);
        Assert.Equal(2, notices[0].BufferDropped);
        Assert.Equal("222", notices[1].ChannelId);
        Assert.Equal(1, notices[1].BufferDropped);
        Assert.Empty(gate.TakeNotices(Start.AddSeconds(2), 600));
    }

    [Fact]
    public void Clearing_the_gate_forgets_every_window()
    {
        DiscordRateGate gate = new DiscordRateGate();
        gate.TryTake("111", "Errors", Start, 600);
        gate.TryTake("111", "Errors", Start.AddSeconds(1), 600);

        gate.Clear();

        Assert.True(gate.TryTake("111", "Errors", Start.AddSeconds(2), 600));
        Assert.Empty(gate.TakeNotices(Start.AddHours(1), 600));
    }

    [Fact]
    public void A_test_ignores_the_levels_the_rate_limit_and_the_switches_of_the_handler()
    {
        DiscordLogHandlerConfig quiet = Handler("Quiet", "111", DiscordLogLevel.Fatal, DiscordLogLevel.Fatal);
        quiet.Enabled = false;
        Use(3600, quiet);
        config!.DiscordLoggingEnabled = false;

        DiscordLogRelay.TestSelection selection = DiscordLogRelay.SelectForTest(config!, "Quiet");
        DiscordLogRelay.QueueTests(selection.Handlers);
        DiscordLogRelay.QueueTests(selection.Handlers);

        Assert.Equal("Quiet", Assert.Single(selection.Handlers).Name);
        Assert.Empty(selection.Problems);
        Assert.Equal(2, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_test_finds_a_handler_by_name_without_regard_to_case_or_by_position_from_one()
    {
        Use(0, Handler("First", "111"), Handler("Second", "222"));

        Assert.Equal("Second", Assert.Single(DiscordLogRelay.SelectForTest(config!, " SECOND ").Handlers).Name);
        Assert.Equal("First", Assert.Single(DiscordLogRelay.SelectForTest(config!, "1").Handlers).Name);
        Assert.Equal("Second", Assert.Single(DiscordLogRelay.SelectForTest(config!, "2").Handlers).Name);
        Assert.Equal(2, DiscordLogRelay.SelectForTest(config!, null).Handlers.Count);

        DiscordLogRelay.TestSelection missing = DiscordLogRelay.SelectForTest(config!, "3");
        Assert.Empty(missing.Handlers);
        Assert.Equal("No handler is named or numbered '3'.", Assert.Single(missing.Problems));
    }

    [Fact]
    public void A_handler_named_like_a_number_is_found_by_its_name_first()
    {
        Use(0, Handler("2", "111"), Handler("Other", "222"));

        DiscordLogHandlerConfig chosen = Assert.Single(DiscordLogRelay.SelectForTest(config!, "2").Handlers);

        Assert.Equal("111", chosen.ChannelId);
    }

    [Fact]
    public void A_test_names_the_handlers_that_have_a_problem_instead_of_posting_for_them()
    {
        Use(0, Handler("Fine", "111"), Handler("No channel", ""), Handler("Words", "abc"));

        DiscordLogRelay.TestSelection selection = DiscordLogRelay.SelectForTest(config!, null);

        Assert.Equal("Fine", Assert.Single(selection.Handlers).Name);
        Assert.Equal(
            new[]
            {
                "No channel: Enter the Discord channel ID.",
                "Words: The channel ID must be a number.",
            },
            selection.Problems.ToArray()
        );
    }
}
