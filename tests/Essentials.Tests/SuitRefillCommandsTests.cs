using System;
using System.Globalization;
using System.Reflection;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Shared.Config;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The timed suit refill command (!ess admin refill), run through the host dispatcher against the
/// fake player directory, the in-memory configuration and a fixed clock. The refill itself needs a
/// running world and is not part of these tests.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class SuitRefillCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string OfflineSteam = "76561198000000099";
    private const string Disabled = " Suit Refill is turned off on the Admin Tools tab.";

    private static readonly DateTime Now = new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Utc);

    private readonly CommandHarness harness = new CommandHarness(typeof(SuitRefillCommands));

    public SuitRefillCommandsTests()
    {
        EssentialsPorts.UtcNow = () => Now;
        SuitRefillFeature.Clear();
        harness
            .Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester")
            .AddOffline(76561198000000005UL, 205, "Sleeper");
        harness.Config = new PluginConfig { SuitRefillEnabled = true };
    }

    public void Dispose()
    {
        SuitRefillFeature.Clear();
        harness.Dispose();
    }

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private static string LocalTime(int minutes) =>
        Now.AddMinutes(minutes).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    [Fact]
    public void The_commands_need_Admin()
    {
        string[] expected = ["admin refill", "admin refillsuit"];
        int seen = 0;
        foreach (
            MethodInfo method in typeof(SuitRefillCommands).GetMethods(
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
            Assert.Contains(command.Command, expected);
            seen++;
        }

        Assert.Equal(expected.Length, seen);
    }

    [Theory]
    [InlineData(MyPromoteLevel.None)]
    [InlineData(MyPromoteLevel.Scripter)]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Below_Admin_the_command_is_refused_and_no_refill_is_set(MyPromoteLevel level)
    {
        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.At(level), "!ess admin refill Bob 30")
        );

        Assert.Equal(NoPermission, reply.Text);
        Assert.Equal("Red", reply.Font);
        Assert.Equal("Essentials", reply.Author);

        // Stopping a refill that was never set says so, which shows the refused call set nothing.
        Assert.Equal("Bob has no timed refill.", Reply(Callers.Admin, "!ess admin refill Bob 0"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Admin_Owner_and_console_can_set_a_refill(bool console)
    {
        CommandCaller caller = console ? Callers.Console : Callers.Owner;

        Assert.Equal(
            "Refilling Bob until " + LocalTime(30) + " (30 minutes).",
            Reply(caller, "!ess admin refill Bob 30")
        );
    }

    [Fact]
    public void Refill_without_minutes_lasts_thirty_minutes()
    {
        Assert.Equal(
            "Refilling Bob until " + LocalTime(30) + " (30 minutes).",
            Reply(Callers.Admin, "!ess admin refill Bob")
        );
    }

    [Fact]
    public void Refill_for_one_minute_uses_the_singular()
    {
        Assert.Equal(
            "Refilling Bob until " + LocalTime(1) + " (1 minute).",
            Reply(Callers.Admin, "!ess admin refill Bob 1")
        );
    }

    [Fact]
    public void Refill_ends_at_the_clock_time_plus_the_minutes()
    {
        Assert.Equal(
            "Refilling Tester until " + LocalTime(90) + " (90 minutes).",
            Reply(Callers.Admin, "!ess admin refill Tester 90")
        );
    }

    [Theory]
    [InlineData("Bob")]
    [InlineData("bob")]
    [InlineData("202")]
    public void Refill_finds_an_online_player_by_name_or_identity_id(string player)
    {
        Assert.Equal(
            "Refilling Bob until " + LocalTime(10) + " (10 minutes).",
            Reply(Callers.Admin, "!ess admin refill " + player + " 10")
        );
    }

    [Fact]
    public void Refill_takes_a_steam_id_of_a_player_that_is_not_online()
    {
        Assert.Equal(
            "Refilling " + OfflineSteam + " until " + LocalTime(5) + " (5 minutes).",
            Reply(Callers.Admin, "!ess admin refill " + OfflineSteam + " 5")
        );
    }

    [Theory]
    [InlineData("Ghost")]
    [InlineData("Sleeper")]
    [InlineData("0")]
    public void Refill_of_a_name_that_is_not_online_and_not_a_steam_id_says_so(string player)
    {
        Assert.Equal(
            "Player '" + player + "' not found. Use their name while online, or their Steam ID.",
            Reply(Callers.Admin, "!ess admin refill " + player + " 30")
        );
        Assert.Equal(
            "Player '" + player + "' not found. Use their name while online, or their Steam ID.",
            Reply(Callers.Admin, "!ess admin refill " + player + " 0")
        );
    }

    [Fact]
    public void A_refill_that_is_turned_off_in_the_configuration_says_so()
    {
        harness.Config = new PluginConfig { SuitRefillEnabled = false };

        Assert.Equal(
            "Refilling Bob until " + LocalTime(30) + " (30 minutes)." + Disabled,
            Reply(Callers.Admin, "!ess admin refill Bob 30")
        );
    }

    [Fact]
    public void A_refill_with_no_configuration_loaded_says_it_is_turned_off()
    {
        harness.Config = null;

        Assert.Equal(
            "Refilling Bob until " + LocalTime(30) + " (30 minutes)." + Disabled,
            Reply(Callers.Admin, "!ess admin refill Bob 30")
        );
    }

    [Fact]
    public void The_turned_off_note_is_only_on_a_refill_that_starts_not_on_one_that_stops()
    {
        harness.Config = new PluginConfig { SuitRefillEnabled = false };
        Reply(Callers.Admin, "!ess admin refill Bob 30");

        Assert.Equal("Stopped refilling Bob.", Reply(Callers.Admin, "!ess admin refill Bob 0"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void Zero_or_fewer_minutes_stops_a_timed_refill_once(string minutes)
    {
        Reply(Callers.Admin, "!ess admin refill Bob 30");

        Assert.Equal("Stopped refilling Bob.", Reply(Callers.Admin, "!ess admin refill Bob " + minutes));
        Assert.Equal("Bob has no timed refill.", Reply(Callers.Admin, "!ess admin refill Bob " + minutes));
    }

    [Fact]
    public void Stopping_a_player_that_has_no_timed_refill_says_so()
    {
        Assert.Equal("Tester has no timed refill.", Reply(Callers.Admin, "!ess admin refill Tester 0"));
    }

    [Fact]
    public void A_refill_set_for_one_player_does_not_stop_when_another_is_stopped()
    {
        Reply(Callers.Admin, "!ess admin refill Bob 30");
        Reply(Callers.Admin, "!ess admin refill Tester 30");

        Assert.Equal("Stopped refilling Bob.", Reply(Callers.Admin, "!ess admin refill Bob 0"));
        Assert.Equal("Stopped refilling Tester.", Reply(Callers.Admin, "!ess admin refill Tester 0"));
    }

    [Fact]
    public void Setting_a_refill_again_replaces_it_instead_of_adding_one()
    {
        Reply(Callers.Admin, "!ess admin refill Bob 30");
        Reply(Callers.Admin, "!ess admin refill Bob 60");

        Assert.Equal("Stopped refilling Bob.", Reply(Callers.Admin, "!ess admin refill Bob 0"));
        Assert.Equal("Bob has no timed refill.", Reply(Callers.Admin, "!ess admin refill Bob 0"));
    }

    [Fact]
    public void Clearing_the_state_forgets_every_timed_refill()
    {
        Reply(Callers.Admin, "!ess admin refill Bob 30");

        SuitRefillFeature.Clear();

        Assert.Equal("Bob has no timed refill.", Reply(Callers.Admin, "!ess admin refill Bob 0"));
    }

    [Fact]
    public void No_refill_command_raises_an_error_in_the_host()
    {
        Reply(Callers.Admin, "!ess admin refill Bob 30");
        Reply(Callers.Admin, "!ess admin refill Ghost 30");
        Reply(Callers.Admin, "!ess admin refill Bob 0");

        Assert.Empty(harness.Failures);
    }
}
