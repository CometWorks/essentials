using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Shared.Config;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The Discord log relay commands (!ess admin discord and !ess admin discord test), run through the
/// host dispatcher against the in-memory configuration and a logger that keeps what it is given.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class DiscordCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string NotLoaded = "Configuration is not loaded.";

    private readonly CommandHarness harness = new CommandHarness(typeof(DiscordCommands));
    private readonly CapturingLogger log = new CapturingLogger();

    public DiscordCommandsTests()
    {
        EssentialsPorts.Log = () => log;
        DiscordLogRelay.Clear();
    }

    public void Dispose()
    {
        DiscordLogRelay.Clear();
        harness.Dispose();
    }

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    /// <summary>The overview the command gives, spelled out from the parts the relay reports.</summary>
    private static string Overview(string state, int channels, string? problems = null)
    {
        string text =
            "Discord logging is "
            + state
            + "; "
            + channels.ToString(CultureInfo.InvariantCulture)
            + " channel(s) ready, "
            + DiscordLogRelay.PendingCount.ToString(CultureInfo.InvariantCulture)
            + " entry(ies) buffered. Quasar posts the buffered entries; there are no webhooks.";
        if (problems != null)
            text += " Handlers that cannot post: " + problems;

        // The relay keeps its last failure for the life of the process, so a failure another test caused still shows.
        Exception? failure = DiscordLogRelay.LastFailure;
        return failure == null
            ? text
            : text + " Last relay failure: " + failure.GetType().Name + ": " + failure.Message;
    }

    private static DiscordLogHandlerConfig Handler(string name, string? channel, bool enabled) =>
        new DiscordLogHandlerConfig
        {
            Name = name,
            ChannelId = channel,
            Enabled = enabled,
        };

    [Fact]
    public void Both_commands_need_Admin()
    {
        List<string> seen = new List<string>();
        foreach (
            MethodInfo method in typeof(DiscordCommands).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )
        )
        {
            CommandAttribute? command = method.GetCustomAttribute<CommandAttribute>();
            if (command == null)
                continue;

            PermissionAttribute? permission = method.GetCustomAttribute<PermissionAttribute>();
            Assert.NotNull(permission);
            Assert.Equal(MyPromoteLevel.Admin, permission.Level);
            seen.Add(command.Command);
        }

        Assert.Equal(
            new[] { "admin discord", "admin discord test" },
            seen.OrderBy(name => name, StringComparer.Ordinal).ToArray()
        );
    }

    [Theory]
    [InlineData(MyPromoteLevel.None)]
    [InlineData(MyPromoteLevel.Scripter)]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Below_Admin_both_commands_are_refused_and_write_nothing(MyPromoteLevel level)
    {
        foreach (string line in new[] { "!ess admin discord", "!ess admin discord test" })
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
            Assert.Equal("Essentials", reply.Author);
        }

        Assert.Empty(log.Entries);
    }

    [Fact]
    public void Overview_with_a_default_configuration_says_logging_is_off_with_no_channels()
    {
        harness.Config = new PluginConfig();

        Assert.Equal(Overview("off", 0), Reply(Callers.Admin, "!ess admin discord"));
    }

    [Fact]
    public void Overview_counts_only_enabled_handlers_that_have_a_channel_and_reports_the_others()
    {
        harness.Config = new PluginConfig
        {
            DiscordLoggingEnabled = true,
            DiscordLogHandlers =
            [
                Handler("Errors", "123456789", enabled: true),
                Handler("Warnings", "987654321", enabled: true),
                Handler("No channel", "", enabled: true),
                Handler("Blank channel", "   ", enabled: true),
                Handler("Null channel", null, enabled: true),
                Handler("Switched off", "555", enabled: false),
                Handler("Off, no channel", "", enabled: false),
                Handler("Words", "general", enabled: true),
            ],
        };

        Assert.Equal(
            Overview(
                "on",
                2,
                "No channel: Enter the Discord channel ID. "
                    + "Blank channel: Enter the Discord channel ID. "
                    + "Null channel: Enter the Discord channel ID. "
                    + "Off, no channel (off): Enter the Discord channel ID. "
                    + "Words: The channel ID must be a number."
            ),
            Reply(Callers.Admin, "!ess admin discord")
        );
    }

    [Fact]
    public void Overview_reports_wrong_levels_and_pings_of_a_handler()
    {
        DiscordLogHandlerConfig wrongLevels = Handler("Levels", "123", enabled: true);
        wrongLevels.MinLevel = DiscordLogLevel.Fatal;
        wrongLevels.MaxLevel = DiscordLogLevel.Warning;
        DiscordLogHandlerConfig wrongPings = Handler("Pings", "456", enabled: true);
        wrongPings.RolePings = "12,abc";
        DiscordLogHandlerConfig wrongUsers = Handler("Users", "789", enabled: true);
        wrongUsers.UserPings = "x";
        harness.Config = new PluginConfig
        {
            DiscordLoggingEnabled = true,
            DiscordLogHandlers = [wrongLevels, wrongPings, wrongUsers],
        };

        Assert.Equal(
            Overview(
                "on",
                3,
                "Levels: MinLevel is above MaxLevel, so nothing is sent. "
                    + "Pings: Role pings must be numeric IDs separated by commas. "
                    + "Users: User pings must be numeric IDs separated by commas."
            ),
            Reply(Callers.Admin, "!ess admin discord")
        );
    }

    [Fact]
    public void Overview_of_a_handler_the_editor_just_added_says_it_needs_a_channel()
    {
        harness.Config = new PluginConfig
        {
            DiscordLoggingEnabled = true,
            DiscordLogHandlers = [DiscordLogHandlerConfig.EditorDefault()],
        };

        Assert.Equal(
            Overview("on", 0, "(unnamed): Enter the Discord channel ID."),
            Reply(Callers.Admin, "!ess admin discord")
        );
    }

    [Fact]
    public void Overview_with_handlers_that_are_null_counts_none()
    {
        harness.Config = new PluginConfig { DiscordLoggingEnabled = true, DiscordLogHandlers = null };

        Assert.Equal(Overview("on", 0), Reply(Callers.Admin, "!ess admin discord"));
    }

    [Fact]
    public void Overview_with_an_unloaded_configuration_says_so()
    {
        harness.Config = null;

        Assert.Equal(NotLoaded, Reply(Callers.Admin, "!ess admin discord"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_and_console_can_read_the_overview(bool console)
    {
        harness.Config = new PluginConfig();

        Assert.Equal(
            Overview("off", 0),
            Reply(console ? Callers.Console : Callers.Owner, "!ess admin discord")
        );
    }

    [Fact]
    public void Test_queues_one_message_for_each_handler_that_can_post_and_writes_no_log_entry()
    {
        harness.Config = new PluginConfig
        {
            DiscordLoggingEnabled = true,
            DiscordLogHandlers =
            [
                Handler("Errors", "111", enabled: true),
                Handler("Warnings", "222", enabled: true),
            ],
        };

        Assert.Equal(
            "Test message queued for 2 handler(s): Errors, Warnings. Quasar posts it with the next entries and ignores the level filters; check the channel.",
            Reply(Callers.Admin, "!ess admin discord test")
        );

        Assert.Equal(2, DiscordLogRelay.PendingCount);
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void Test_goes_to_a_handler_that_is_switched_off_while_logging_is_off()
    {
        harness.Config = new PluginConfig
        {
            DiscordLoggingEnabled = false,
            DiscordLogHandlers = [Handler("Errors", "111", enabled: false)],
        };

        Assert.StartsWith(
            "Test message queued for 1 handler(s): Errors.",
            Reply(Callers.Admin, "!ess admin discord test")
        );
        Assert.Equal(1, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Test_can_name_one_handler_by_name_or_position()
    {
        harness.Config = new PluginConfig
        {
            DiscordLoggingEnabled = true,
            DiscordLogHandlers =
            [
                Handler("Errors", "111", enabled: true),
                Handler("Error pings", "222", enabled: true),
            ],
        };

        Assert.StartsWith(
            "Test message queued for 1 handler(s): Error pings.",
            Reply(Callers.Admin, "!ess admin discord test \"error pings\"")
        );
        Assert.StartsWith(
            "Test message queued for 1 handler(s): Errors.",
            Reply(Callers.Admin, "!ess admin discord test 1")
        );
        Assert.Equal(2, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Test_for_a_handler_without_a_channel_queues_nothing_and_says_why()
    {
        harness.Config = new PluginConfig
        {
            DiscordLogHandlers = [DiscordLogHandlerConfig.EditorDefault()],
        };

        Assert.Equal(
            "No test message was queued. (unnamed): Enter the Discord channel ID.",
            Reply(Callers.Admin, "!ess admin discord test")
        );
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Test_skips_the_handlers_that_cannot_post_and_names_them()
    {
        harness.Config = new PluginConfig
        {
            DiscordLogHandlers =
            [
                Handler("Errors", "111", enabled: true),
                Handler("Broken", "", enabled: true),
            ],
        };

        Assert.Equal(
            "Test message queued for 1 handler(s): Errors. Quasar posts it with the next entries and ignores the level filters; check the channel. Skipped: Broken: Enter the Discord channel ID.",
            Reply(Callers.Admin, "!ess admin discord test")
        );
    }

    [Fact]
    public void Test_with_an_unknown_handler_or_no_handlers_says_so()
    {
        harness.Config = new PluginConfig
        {
            DiscordLogHandlers = [Handler("Errors", "111", enabled: true)],
        };
        Assert.Equal(
            "No test message was queued. No handler is named or numbered 'nope'.",
            Reply(Callers.Admin, "!ess admin discord test nope")
        );

        harness.Config = new PluginConfig();
        Assert.Equal(
            "No test message was queued. No Discord log handler is configured.",
            Reply(Callers.Admin, "!ess admin discord test")
        );
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void Test_with_an_unloaded_configuration_says_so()
    {
        harness.Config = null;

        Assert.Equal(NotLoaded, Reply(Callers.Admin, "!ess admin discord test"));
        Assert.Equal(0, DiscordLogRelay.PendingCount);
    }

    [Fact]
    public void The_overview_never_writes_a_log_entry()
    {
        harness.Config = new PluginConfig { DiscordLoggingEnabled = true };

        Reply(Callers.Admin, "!ess admin discord");

        Assert.Empty(log.Entries);
        Assert.Empty(harness.Failures);
    }
}
