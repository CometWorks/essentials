using System;
using System.Reflection;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The server administration commands (setrank, kick, ban, unban, reserve, unreserve, playercount)
/// run through the host dispatcher against the fake player directory and the fake server.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class AdminServerCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string InvalidRankSuffix = ". Valid ranks: None, Scripter, Moderator, SpaceMaster, Admin.";
    private const string BobSteam = "76561198000000002";
    private const string OfflineSteam = "76561198000000099";

    private readonly CommandHarness harness = new CommandHarness(typeof(AdminServerCommands));

    public AdminServerCommandsTests()
    {
        harness
            .Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester");
    }

    public void Dispose() => harness.Dispose();

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    // setrank

    [Theory]
    [InlineData("Bob", "Moderator")]
    [InlineData("bob", "moderator")]
    [InlineData(BobSteam, "Moderator")]
    [InlineData("202", "MODERATOR")]
    public void Setrank_finds_the_player_by_name_or_ids(string player, string rank)
    {
        string? text = Reply(Callers.Admin, "!ess admin setrank " + player + " " + rank);

        Assert.Equal("Player 'Bob' promoted to 'Moderator'.", text);
        Assert.Equal(MyPromoteLevel.Moderator, harness.Admin.GetPromoteLevel(Callers.BobSteamId));
        Assert.Single(harness.Admin.LevelsSet);
    }

    [Theory]
    [InlineData("None")]
    [InlineData("Scripter")]
    [InlineData("Moderator")]
    [InlineData("SpaceMaster")]
    public void Setrank_accepts_every_level_below_Admin_for_an_Owner(string rank)
    {
        string? text = Reply(Callers.Owner, "!ess admin setrank Bob " + rank);

        Assert.Equal("Player 'Bob' promoted to '" + rank + "'.", text);
    }

    [Fact]
    public void Setrank_lets_an_Owner_grant_Admin()
    {
        string? text = Reply(Callers.Owner, "!ess admin setrank Bob Admin");

        Assert.Equal("Player 'Bob' promoted to 'Admin'.", text);
        Assert.Equal(MyPromoteLevel.Admin, harness.Admin.GetPromoteLevel(Callers.BobSteamId));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("banana")]
    [InlineData("99")]
    [InlineData("-1")]
    [InlineData("Scripter,Moderator")]
    public void Setrank_refuses_a_rank_that_is_not_one_defined_level(string rank)
    {
        string? text = Reply(Callers.Owner, "!ess admin setrank Bob " + rank);

        Assert.Equal("Invalid rank '" + rank + "'" + InvalidRankSuffix, text);
        Assert.Equal(0, harness.Admin.MutationCount);
        Assert.Empty(harness.Admin.Levels);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("0")]
    [InlineData("+2")]
    public void Setrank_refuses_a_rank_given_as_a_number(string rank)
    {
        string? text = Reply(Callers.Owner, "!ess admin setrank Bob " + rank);

        Assert.Equal("Invalid rank '" + rank + "'" + InvalidRankSuffix, text);
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Setrank_never_changes_the_rank_of_an_Owner_whoever_asks(bool console)
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Owner;

        string? text = Reply(console ? Callers.Console : Callers.Owner, "!ess admin setrank Bob None");

        Assert.Equal("The rank of an Owner cannot be changed with this command.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
        Assert.Equal(MyPromoteLevel.Owner, harness.Admin.GetPromoteLevel(Callers.BobSteamId));
    }

    [Fact]
    public void Setrank_still_reports_a_bad_rank_before_the_Owner_rule()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Owner;

        string? text = Reply(Callers.Console, "!ess admin setrank Bob banana");

        Assert.Equal("Invalid rank 'banana'" + InvalidRankSuffix, text);
    }

    [Fact]
    public void Setrank_for_an_unknown_player_changes_nothing()
    {
        string? text = Reply(Callers.Admin, "!ess admin setrank Ghost Moderator");

        Assert.Equal("Player 'Ghost' not found or ID is invalid.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    [Fact]
    public void Setrank_falls_back_to_a_numeric_steam_id_the_server_does_not_know()
    {
        string? text = Reply(Callers.Admin, "!ess admin setrank " + OfflineSteam + " Moderator");

        Assert.Equal("Player '" + OfflineSteam + "' promoted to 'Moderator'.", text);
        Assert.Equal(MyPromoteLevel.Moderator, harness.Admin.GetPromoteLevel(76561198000000099UL));
    }

    [Fact]
    public void Setrank_uses_the_name_the_server_holds_for_a_known_steam_id()
    {
        harness.Players.AddOffline(76561198000000005UL, 205, "Sleeper");

        string? text = Reply(Callers.Admin, "!ess admin setrank 76561198000000005 Scripter");

        Assert.Equal("Player 'Sleeper' promoted to 'Scripter'.", text);
    }

    [Theory]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Admin_only_commands_are_refused_below_Admin(MyPromoteLevel level)
    {
        foreach (
            string line in new[]
            {
                "!ess admin setrank Bob Moderator",
                "!ess admin reserve Bob",
                "!ess admin unreserve Bob",
                "!ess admin playercount",
                "!ess admin playercount 5",
            }
        )
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
            Assert.Equal("Essentials", reply.Author);
        }

        Assert.Equal(0, harness.Admin.MutationCount);
    }

    // kick

    [Theory]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    [InlineData(MyPromoteLevel.Admin)]
    [InlineData(MyPromoteLevel.Owner)]
    public void Kick_works_from_Moderator_up(MyPromoteLevel level)
    {
        string? text = Reply(Callers.At(level), "!ess admin kick Bob");

        Assert.Equal("Player 'Bob' kicked.", text);
        Assert.Equal(new[] { Callers.BobSteamId }, harness.Admin.Kicked);
    }

    [Fact]
    public void Kick_is_refused_for_a_caller_with_no_rank()
    {
        string? text = Reply(Callers.None, "!ess admin kick Bob");

        Assert.Equal(NoPermission, text);
        Assert.Empty(harness.Admin.Kicked);
    }

    [Fact]
    public void Kick_of_an_unknown_player_says_so()
    {
        string? text = Reply(Callers.Admin, "!ess admin kick Ghost");

        Assert.Equal("Player not found.", text);
        Assert.Empty(harness.Admin.Kicked);
    }

    [Fact]
    public void Kick_of_a_player_who_is_not_online_says_not_found_and_kicks_nobody()
    {
        harness.Players.AddOffline(76561198000000005UL, 205, "Sleeper");

        Assert.Equal("Player not found.", Reply(Callers.Admin, "!ess admin kick Sleeper"));
        Assert.Equal("Player not found.", Reply(Callers.Admin, "!ess admin kick 76561198000000005"));
        Assert.Equal("Player not found.", Reply(Callers.Admin, "!ess admin kick " + OfflineSteam));
        Assert.Empty(harness.Admin.Kicked);
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    [Fact]
    public void Kick_finds_an_online_player_by_steam_id_and_identity_id()
    {
        Assert.Equal("Player 'Bob' kicked.", Reply(Callers.Admin, "!ess admin kick " + BobSteam));
        Assert.Equal("Player 'Tester' kicked.", Reply(Callers.Admin, "!ess admin kick 203"));
        Assert.Equal(new[] { Callers.BobSteamId, Callers.TesterSteamId }, harness.Admin.Kicked);
    }

    [Fact]
    public void A_failing_handler_gives_one_failure_reply_and_reaches_the_error_callback()
    {
        InvalidOperationException failure = new InvalidOperationException("the server is gone");
        harness.Admin.KickFailure = failure;

        CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.Admin, "!ess admin kick Bob"));

        Assert.Equal("Command failed: the server is gone", reply.Text);
        Assert.Equal("Red", reply.Font);
        Assert.Equal("Essentials", reply.Author);
        CommandHarness.CommandFailure error = Assert.Single(harness.Failures);
        Assert.Same(failure, error.Exception);
        Assert.Contains("kick", error.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Admin.Kicked);
    }

    // ban and unban

    [Fact]
    public void Ban_and_unban_set_and_clear_the_ban_and_save_the_configuration()
    {
        string? banned = Reply(Callers.Moderator, "!ess admin ban Bob");

        Assert.Equal("Player Bob banned. (" + BobSteam + ")", banned);
        Assert.Contains(Callers.BobSteamId, harness.Admin.Banned);
        Assert.Equal(1, harness.Admin.ConfigSaves);

        string? unbanned = Reply(Callers.Moderator, "!ess admin unban Bob");

        Assert.Equal("Player Bob unbanned. (" + BobSteam + ")", unbanned);
        Assert.DoesNotContain(Callers.BobSteamId, harness.Admin.Banned);
        Assert.Equal(2, harness.Admin.ConfigSaves);
    }

    [Fact]
    public void Ban_takes_a_steam_id_of_a_player_the_server_does_not_know()
    {
        string? text = Reply(Callers.Moderator, "!ess admin ban " + OfflineSteam);

        Assert.Equal("Player " + OfflineSteam + " banned. (" + OfflineSteam + ")", text);
        Assert.Equal(new[] { 76561198000000099UL }, harness.Admin.BanCalls);
    }

    [Theory]
    [InlineData("ban")]
    [InlineData("unban")]
    public void Ban_and_unban_of_an_unknown_name_change_nothing(string verb)
    {
        string? text = Reply(Callers.Moderator, "!ess admin " + verb + " Ghost");

        Assert.Equal("Player 'Ghost' not found.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
        Assert.Equal(0, harness.Admin.ConfigSaves);
    }

    [Theory]
    [InlineData("ban")]
    [InlineData("unban")]
    public void Ban_and_unban_need_Moderator(string verb)
    {
        string? text = Reply(Callers.None, "!ess admin " + verb + " Bob");

        Assert.Equal(NoPermission, text);
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    // reserved slots

    [Fact]
    public void Reserve_adds_once_and_saves_once()
    {
        string? first = Reply(Callers.Admin, "!ess admin reserve Bob");
        string? second = Reply(Callers.Admin, "!ess admin reserve Bob");

        Assert.Equal("ID " + BobSteam + " added to reserved slots.", first);
        Assert.Equal("ID " + BobSteam + " is already reserved.", second);
        Assert.Contains(Callers.BobSteamId, harness.Admin.Reserved);
        Assert.Equal(1, harness.Admin.ConfigSaves);
    }

    [Fact]
    public void Unreserve_removes_once_and_saves_once()
    {
        harness.Admin.Reserved.Add(Callers.BobSteamId);

        string? first = Reply(Callers.Admin, "!ess admin unreserve Bob");
        string? second = Reply(Callers.Admin, "!ess admin unreserve Bob");

        Assert.Equal("ID " + BobSteam + " removed from reserved slots.", first);
        Assert.Equal("ID " + BobSteam + " is already unreserved.", second);
        Assert.Empty(harness.Admin.Reserved);
        Assert.Equal(1, harness.Admin.ConfigSaves);
    }

    [Theory]
    [InlineData("reserve")]
    [InlineData("unreserve")]
    public void Reserve_commands_for_an_unknown_player_change_nothing(string verb)
    {
        string? text = Reply(Callers.Admin, "!ess admin " + verb + " Ghost");

        Assert.Equal("Player 'Ghost' not found or ID is invalid.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    // player count

    [Theory]
    [InlineData("!ess admin playercount")]
    [InlineData("!ess admin playercount 5")]
    public void Playercount_without_multiplayer_says_so_and_changes_nothing(string line)
    {
        harness.Admin.MultiplayerAvailable = false;
        harness.Admin.MaxPlayers = 8;

        string? text = Reply(Callers.Admin, line);

        Assert.Equal("Multiplayer is not available.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
        Assert.Equal(8, harness.Admin.MaxPlayers);
    }

    [Fact]
    public void Playercount_reports_the_limit_and_the_real_players_online()
    {
        harness.Admin.MaxPlayers = 8;
        harness.Players.AddOffline(76561198000000004UL, 204, "Sleeper").AddNpc(900, "Trader");

        string? text = Reply(Callers.Admin, "!ess admin playercount");

        Assert.Equal("Max player count: 8. Current online players: 2.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    [Fact]
    public void Playercount_with_a_number_sets_the_limit_and_reports_it()
    {
        harness.Admin.MaxPlayers = 8;

        string? text = Reply(Callers.Admin, "!ess admin playercount 5");

        Assert.Equal("Max player count: 5. Current online players: 2.", text);
        Assert.Equal(5, harness.Admin.MaxPlayers);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("-2")]
    public void Playercount_below_two_is_refused_and_changes_nothing(string count)
    {
        harness.Admin.MaxPlayers = 8;

        string? text = Reply(Callers.Admin, "!ess admin playercount " + count);

        Assert.Equal("The max player count must be at least 2.", text);
        Assert.Equal(0, harness.Admin.MutationCount);
        Assert.Equal(8, harness.Admin.MaxPlayers);
    }

    [Fact]
    public void Playercount_two_is_the_smallest_accepted_limit()
    {
        harness.Admin.MaxPlayers = 8;

        string? text = Reply(Callers.Admin, "!ess admin playercount 2");

        Assert.Equal("Max player count: 2. Current online players: 2.", text);
        Assert.Equal(2, harness.Admin.MaxPlayers);
    }

    [Fact]
    public void Every_registered_command_of_the_class_needs_a_Permission_attribute()
    {
        foreach (
            MethodInfo method in typeof(AdminServerCommands).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )
        )
        {
            if (!Attribute.IsDefined(method, typeof(CommandAttribute), false))
                continue;

            Assert.True(
                Attribute.IsDefined(method, typeof(PermissionAttribute), false),
                method.Name + " has no Permission attribute and would default to Admin silently."
            );
        }
    }
}
