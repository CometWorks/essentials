using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Logging;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What the Discord log relay hands to Quasar: the drained JSON with the server's name, the exception
/// details, the notices for dropped entries and the test messages. It runs on net10 only, because the
/// server's JSON writer is not part of the net48 test output.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class DiscordLogRelayJsonTests : IDisposable
{
    private static readonly DateTime Start = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private DateTime now = Start;
    private PluginConfig? config;

    public DiscordLogRelayJsonTests()
    {
        EssentialsPorts.Reset();
        EssentialsPorts.Config = () => config!;
        EssentialsPorts.UtcNow = () => now;
        DiscordLogRelay.WorldReady = () => true;
        DiscordLogRelay.ServerNameSource = () => "Test Server";
        DiscordLogRelay.Clear();
    }

    public void Dispose()
    {
        DiscordLogRelay.Clear();
        DiscordLogRelay.UseGameSources();
        EssentialsPorts.Reset();
    }

    private static DiscordLogHandlerConfig Handler(string name, string channel) =>
        new DiscordLogHandlerConfig
        {
            Name = name,
            ChannelId = channel,
            Enabled = true,
            MinLevel = DiscordLogLevel.Warning,
            MaxLevel = DiscordLogLevel.Fatal,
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

    private static JsonDocument Drain(int max = 100) => JsonDocument.Parse(DiscordLogRelay.DrainJson(max));

    private static JsonElement[] Entries(JsonDocument document) =>
        document.RootElement.GetProperty("entries").EnumerateArray().ToArray();

    private static string[] ChannelsOf(JsonElement entry) =>
        entry
            .GetProperty("handlers")
            .EnumerateArray()
            .Select(handler => handler.GetProperty("channelId").GetString()!)
            .ToArray();

    private static Exception Thrown()
    {
        try
        {
            throw new InvalidOperationException("outer failure", new ArgumentException("inner failure"));
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    [Fact]
    public void A_drain_carries_the_server_name_the_entry_and_its_handlers()
    {
        DiscordLogHandlerConfig errors = Handler("Errors", " 111 ");
        errors.RolePings = "5, 6";
        errors.UserPings = "7";
        Use(0, errors);
        Submit(LogEntryLevel.Critical, "OtherPlugin", "it broke");

        using JsonDocument document = Drain();

        Assert.True(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Test Server", document.RootElement.GetProperty("serverName").GetString());
        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal("entry", entry.GetProperty("kind").GetString());
        Assert.Equal("Fatal", entry.GetProperty("level").GetString());
        Assert.Equal("OtherPlugin", entry.GetProperty("logger").GetString());
        Assert.Equal("it broke", entry.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("exceptionType").ValueKind);
        Assert.Equal(Start.ToString("o"), entry.GetProperty("timeUtc").GetString());

        JsonElement handler = Assert.Single(entry.GetProperty("handlers").EnumerateArray());
        Assert.Equal("111", handler.GetProperty("channelId").GetString());
        Assert.Equal("Errors", handler.GetProperty("name").GetString());
        Assert.Equal("5, 6", handler.GetProperty("rolePings").GetString());
        Assert.Equal("7", handler.GetProperty("userPings").GetString());
        Assert.False(handler.GetProperty("includeStackTrace").GetBoolean());
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_drain_with_an_unknown_server_name_sends_an_empty_one()
    {
        Use(0, Handler("Errors", "111"));
        DiscordLogRelay.ServerNameSource = () => "  ";
        Submit(LogEntryLevel.Error);

        using JsonDocument blank = Drain();
        Assert.Equal("", blank.RootElement.GetProperty("serverName").GetString());

        DiscordLogRelay.ServerNameSource = () => throw new InvalidOperationException("no config");
        using JsonDocument failed = Drain();
        Assert.Equal("", failed.RootElement.GetProperty("serverName").GetString());
        Assert.IsType<InvalidOperationException>(DiscordLogRelay.LastFailure);
    }

    [Fact]
    public void Every_matching_handler_gets_the_entry_with_its_own_settings()
    {
        DiscordLogHandlerConfig plain = Handler("Plain", "111");
        DiscordLogHandlerConfig pings = Handler("Pings", "222");
        pings.RolePings = "9";
        pings.IncludeStackTrace = true;
        DiscordLogHandlerConfig other = Handler("Other", "333");
        other.LoggerNames = "NotThisOne";
        Use(0, plain, pings, other);
        Submit(LogEntryLevel.Error);

        using JsonDocument document = Drain();

        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal(new[] { "111", "222" }, ChannelsOf(entry));
        JsonElement[] handlers = entry.GetProperty("handlers").EnumerateArray().ToArray();
        Assert.False(handlers[0].GetProperty("includeStackTrace").GetBoolean());
        Assert.True(handlers[1].GetProperty("includeStackTrace").GetBoolean());
        Assert.Equal("9", handlers[1].GetProperty("rolePings").GetString());
    }

    [Fact]
    public void The_config_wide_stack_trace_switch_applies_to_every_handler()
    {
        Use(0, Handler("Plain", "111"));
        config!.DiscordLogIncludeStackTrace = true;
        Submit(LogEntryLevel.Error);

        using JsonDocument document = Drain();

        JsonElement handler = Assert.Single(Entries(document)[0].GetProperty("handlers").EnumerateArray());
        Assert.True(handler.GetProperty("includeStackTrace").GetBoolean());
    }

    [Fact]
    public void An_exception_is_described_without_its_stack_when_no_handler_wants_the_stack()
    {
        Use(0, Handler("Errors", "111"));
        Submit(LogEntryLevel.Error, message: "failed", exception: Thrown());

        using JsonDocument document = Drain();

        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal("System.InvalidOperationException", entry.GetProperty("exceptionType").GetString());
        Assert.Equal("outer failure", entry.GetProperty("exceptionMessage").GetString());
        Assert.Equal("System.ArgumentException", entry.GetProperty("innerType").GetString());
        Assert.Equal("inner failure", entry.GetProperty("innerMessage").GetString());
        Assert.Equal("outer failure", entry.GetProperty("exception").GetString());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("stackTrace").ValueKind);
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("exceptionFull").ValueKind);
    }

    [Fact]
    public void An_exception_carries_its_stack_when_a_handler_wants_it()
    {
        DiscordLogHandlerConfig stacks = Handler("Stacks", "111");
        stacks.IncludeStackTrace = true;
        Use(0, stacks, Handler("Plain", "222"));
        Submit(LogEntryLevel.Error, message: "failed", exception: Thrown());

        using JsonDocument document = Drain();

        JsonElement entry = Assert.Single(Entries(document));
        Assert.Contains("Thrown", entry.GetProperty("stackTrace").GetString());
        string full = entry.GetProperty("exceptionFull").GetString()!;
        Assert.Contains("InvalidOperationException: outer failure", full);
        Assert.Contains("ArgumentException: inner failure", full);
        Assert.Equal(full, entry.GetProperty("exception").GetString());
    }

    [Fact]
    public void An_exception_without_an_inner_exception_has_no_inner_type()
    {
        Use(0, Handler("Errors", "111"));
        Submit(LogEntryLevel.Error, exception: new InvalidOperationException("alone"));

        using JsonDocument document = Drain();

        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("innerType").ValueKind);
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("innerMessage").ValueKind);
    }

    [Fact]
    public void A_drain_takes_at_most_the_asked_for_number_of_entries()
    {
        Use(0, Handler("Errors", "111"));
        for (int i = 0; i < 5; i++)
            Submit(LogEntryLevel.Error, message: "entry " + i);

        using JsonDocument first = Drain(2);
        Assert.Equal(new[] { "entry 0", "entry 1" }, Entries(first).Select(e => e.GetProperty("message").GetString()).ToArray());
        Assert.Equal(3, DiscordLogRelay.PendingCount);

        using JsonDocument rest = Drain(0);
        Assert.Equal(3, Entries(rest).Length);
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_channel_that_was_rate_limited_is_told_how_many_entries_were_dropped()
    {
        Use(5, Handler("Errors", "111"));
        Submit(LogEntryLevel.Error, message: "first");
        now = Start.AddSeconds(1);
        Submit(LogEntryLevel.Error, message: "second");
        now = Start.AddSeconds(2);
        Submit(LogEntryLevel.Error, message: "third");

        now = Start.AddSeconds(3);
        using (JsonDocument early = Drain())
        {
            JsonElement only = Assert.Single(Entries(early));
            Assert.Equal("first", only.GetProperty("message").GetString());
        }

        now = Start.AddSeconds(6);
        using (JsonDocument later = Drain())
        {
            JsonElement notice = Assert.Single(Entries(later));
            Assert.Equal("notice", notice.GetProperty("kind").GetString());
            Assert.Equal("Rate limit reached for handler **Errors**. Dropped 2 log entries.", notice.GetProperty("message").GetString());
            Assert.Equal("Essentials Discord", notice.GetProperty("logger").GetString());
            Assert.Equal(new[] { "111" }, ChannelsOf(notice));
            Assert.Equal(Start.AddSeconds(6).ToString("o"), notice.GetProperty("timeUtc").GetString());
        }

        now = Start.AddSeconds(60);
        using JsonDocument again = Drain();
        Assert.Empty(Entries(again));
    }

    [Fact]
    public void One_entry_for_two_handlers_on_one_channel_is_not_counted_as_a_drop()
    {
        Use(5, Handler("One", "111"), Handler("Two", "111"));
        Submit(LogEntryLevel.Error);

        now = Start.AddSeconds(60);
        using JsonDocument document = Drain();

        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal(new[] { "111", "111" }, ChannelsOf(entry));
    }

    [Fact]
    public void The_notice_names_the_channels_own_handler()
    {
        Use(5, Handler("One", "111"), Handler("Two", "222"));
        config!.DiscordLogHandlers[1] = new DiscordLogHandlerConfig
        {
            Name = "Two",
            ChannelId = "222",
            Enabled = true,
            MinLevel = DiscordLogLevel.Error,
            MaxLevel = DiscordLogLevel.Fatal,
            LoggerNames = "",
            IgnoredLoggerNames = "",
            RolePings = "",
            UserPings = "",
        };
        Submit(LogEntryLevel.Error);
        now = Start.AddSeconds(1);
        Submit(LogEntryLevel.Error);

        now = Start.AddSeconds(10);
        using JsonDocument document = Drain();

        JsonElement[] notices = Entries(document).Where(e => e.GetProperty("kind").GetString() == "notice").ToArray();
        Assert.Equal(2, notices.Length);
        Assert.Contains("**One**", notices[0].GetProperty("message").GetString());
        Assert.Equal(new[] { "111" }, ChannelsOf(notices[0]));
        Assert.Contains("**Two**", notices[1].GetProperty("message").GetString());
        Assert.Equal(new[] { "222" }, ChannelsOf(notices[1]));
    }

    [Fact]
    public void Entries_lost_to_a_full_buffer_are_counted_in_a_notice()
    {
        Use(0, Handler("Errors", "111"));
        for (int i = 0; i < 1003; i++)
            Submit(LogEntryLevel.Error, message: "entry " + i);

        using JsonDocument document = Drain(5000);

        JsonElement[] entries = Entries(document);
        Assert.Equal(1001, entries.Length);
        Assert.Equal("entry 3", entries[0].GetProperty("message").GetString());
        JsonElement notice = entries[^1];
        Assert.Equal("notice", notice.GetProperty("kind").GetString());
        Assert.Equal("The log buffer was full. Dropped 3 log entries.", notice.GetProperty("message").GetString());
        Assert.Equal(new[] { "111" }, ChannelsOf(notice));
    }

    [Fact]
    public void A_drain_with_no_config_still_answers()
    {
        config = null;

        using JsonDocument document = Drain();

        Assert.True(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Empty(Entries(document));
    }

    [Fact]
    public void A_test_message_for_a_handler_is_an_entry_of_its_own_kind_for_its_channel_only()
    {
        DiscordLogHandlerConfig errors = Handler("Errors *1*", "111");
        errors.MinLevel = DiscordLogLevel.Error;
        errors.RolePings = "5";
        errors.UserPings = "6";
        errors.Enabled = false;
        Use(3600, errors, Handler("Other", "222"));
        config!.DiscordLoggingEnabled = false;

        using JsonDocument document = JsonDocument.Parse(DiscordLogRelay.TestJson("Errors *1*"));

        Assert.True(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Test Server", document.RootElement.GetProperty("serverName").GetString());
        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal("test", entry.GetProperty("kind").GetString());
        Assert.Equal("Test message", entry.GetProperty("title").GetString());
        Assert.Equal(
            "Essentials can post to this channel.\nHandler: **Errors \\*1\\***\nLevels: Error to Fatal",
            entry.GetProperty("message").GetString()
        );
        JsonElement handler = Assert.Single(entry.GetProperty("handlers").EnumerateArray());
        Assert.Equal("111", handler.GetProperty("channelId").GetString());
        Assert.Equal("5", handler.GetProperty("rolePings").GetString());
        Assert.Equal("6", handler.GetProperty("userPings").GetString());
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void A_test_for_every_handler_skips_the_ones_with_a_problem_and_lists_them()
    {
        Use(0, Handler("Fine", "111"), Handler("Broken", ""));

        using JsonDocument document = JsonDocument.Parse(DiscordLogRelay.TestJson(null!));

        Assert.True(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(new[] { "111" }, ChannelsOf(Assert.Single(Entries(document))));
        Assert.Equal(
            "Broken: Enter the Discord channel ID.",
            Assert.Single(document.RootElement.GetProperty("problems").EnumerateArray()).GetString()
        );
    }

    [Theory]
    [InlineData("Broken", "Broken: Enter the Discord channel ID.")]
    [InlineData("nobody", "No handler is named or numbered 'nobody'.")]
    public void A_test_that_cannot_post_says_why(string selector, string reason)
    {
        Use(0, Handler("Fine", "111"), Handler("Broken", ""));

        using JsonDocument document = JsonDocument.Parse(DiscordLogRelay.TestJson(selector));

        Assert.False(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(reason, document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void A_test_with_no_handlers_or_no_config_says_so()
    {
        config = new PluginConfig();
        using JsonDocument none = JsonDocument.Parse(DiscordLogRelay.TestJson(null!));
        Assert.False(none.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("No Discord log handler is configured.", none.RootElement.GetProperty("error").GetString());

        config = null;
        using JsonDocument unloaded = JsonDocument.Parse(DiscordLogRelay.TestJson(null!));
        Assert.False(unloaded.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Configuration is not loaded.", unloaded.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void A_queued_test_goes_out_with_the_next_drain_as_a_test_entry()
    {
        Use(3600, Handler("Errors", "111"));
        DiscordLogRelay.QueueTests(DiscordLogRelay.SelectForTest(config!, null).Handlers);

        using JsonDocument document = Drain();

        JsonElement entry = Assert.Single(Entries(document));
        Assert.Equal("test", entry.GetProperty("kind").GetString());
        Assert.Equal(new[] { "111" }, ChannelsOf(entry));
    }
}
