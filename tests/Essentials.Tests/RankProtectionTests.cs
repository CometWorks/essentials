using System;
using System.Collections.Generic;
using PluginSdk.Commands;
using ServerPlugin;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Support;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// A caller cannot kick, ban, mute or change the rank of a player whose rank is the same as or
/// higher than their own, and cannot grant a rank that is not below their own. The console is
/// never refused, and unban and unmute, which undo harm, are not restricted.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class RankProtectionTests : IDisposable
{
    private const string BobSteam = "76561198000000002";
    private const string OfflineSteam = "76561198000000050";
    private const ulong OfflineSteamId = 76561198000000050UL;

    private static readonly MyPromoteLevel[] AllLevels =
    [
        MyPromoteLevel.None,
        MyPromoteLevel.Scripter,
        MyPromoteLevel.Moderator,
        MyPromoteLevel.SpaceMaster,
        MyPromoteLevel.Admin,
        MyPromoteLevel.Owner,
    ];

    private const string OwnerRankRefusal = "The rank of an Owner cannot be changed with this command.";

    private static readonly string[] Verbs = ["kick", "ban", "mute", "setrank"];

    private readonly CommandHarness harness = new CommandHarness(
        typeof(AdminServerCommands),
        typeof(PlayerAdminCommands)
    );

    public RankProtectionTests()
    {
        harness
            .Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester");
    }

    public void Dispose()
    {
        ChatMuteService.Unmute(OfflineSteamId);
        harness.Dispose();
    }

    /// <summary>Every caller who can run the verb, against every target level.</summary>
    public static IEnumerable<object[]> HarmCases()
    {
        foreach (string verb in Verbs)
        {
            MyPromoteLevel minimum = (verb is "kick" or "ban") ? MyPromoteLevel.Moderator : MyPromoteLevel.Admin;
            foreach (MyPromoteLevel caller in AllLevels)
            {
                if (caller < minimum)
                    continue;

                foreach (MyPromoteLevel target in AllLevels)
                    yield return new object[] { verb, caller, false, target };
            }

            foreach (MyPromoteLevel target in AllLevels)
                yield return new object[] { verb, MyPromoteLevel.Owner, true, target };
        }
    }

    /// <summary>The setrank callers against every rank they might grant.</summary>
    public static IEnumerable<object[]> GrantCases()
    {
        foreach (MyPromoteLevel caller in new[] { MyPromoteLevel.Admin, MyPromoteLevel.Owner })
        {
            foreach (MyPromoteLevel granted in AllLevels)
            {
                if (granted <= MyPromoteLevel.Admin)
                    yield return new object[] { caller, false, granted };
            }
        }

        foreach (MyPromoteLevel granted in AllLevels)
        {
            if (granted <= MyPromoteLevel.Admin)
                yield return new object[] { MyPromoteLevel.Owner, true, granted };
        }
    }

    /// <summary>The helper every harmful command asks, for every caller and target level.</summary>
    public static IEnumerable<object[]> HelperCases()
    {
        foreach (MyPromoteLevel caller in AllLevels)
        {
            foreach (MyPromoteLevel target in AllLevels)
            {
                yield return new object[] { caller, false, target };
                yield return new object[] { caller, true, target };
            }
        }
    }

    [Theory]
    [MemberData(nameof(HelperCases))]
    public void The_helper_refuses_the_same_or_a_higher_rank_and_never_the_console(
        MyPromoteLevel callerLevel,
        bool console,
        MyPromoteLevel targetLevel
    )
    {
        CommandCaller caller = Callers.At(callerLevel, console);

        string? refusal = EssentialsCommandModule.HarmRefusal(caller, targetLevel, "kick", "Bob");

        if (console || targetLevel < callerLevel)
            Assert.Null(refusal);
        else
            Assert.Equal(Refused("kick", "Bob", targetLevel, callerLevel), refusal);
    }

    [Theory]
    [MemberData(nameof(HelperCases))]
    public void The_grant_helper_refuses_a_rank_that_is_not_below_the_callers(
        MyPromoteLevel callerLevel,
        bool console,
        MyPromoteLevel granted
    )
    {
        CommandCaller caller = Callers.At(callerLevel, console);

        string? refusal = AdminServerCommands.GrantRefusal(caller, granted);

        if (console || callerLevel == MyPromoteLevel.Owner || granted < callerLevel)
            Assert.Null(refusal);
        else
            Assert.Equal(
                "You cannot grant rank "
                    + granted.ToString()
                    + ": it is the same as or higher than yours ("
                    + callerLevel.ToString()
                    + ").",
                refusal
            );
    }

    [Theory]
    [MemberData(nameof(HarmCases))]
    public void Harm_is_refused_against_the_same_or_a_higher_rank(
        string verb,
        MyPromoteLevel callerLevel,
        bool console,
        MyPromoteLevel targetLevel
    )
    {
        harness.Admin.Levels[Callers.BobSteamId] = targetLevel;
        bool allowed = console || targetLevel < callerLevel;

        string? text = Reply(Callers.At(callerLevel, console), Line(verb, "Bob"));

        if (verb == "setrank" && targetLevel == MyPromoteLevel.Owner)
        {
            Assert.Equal(OwnerRankRefusal, text);
            AssertNothingChanged(Callers.BobSteamId);
            Assert.Equal(MyPromoteLevel.Owner, harness.Admin.GetPromoteLevel(Callers.BobSteamId));
        }
        else if (allowed)
        {
            Assert.Equal(Done(verb, "Bob", BobSteam), text);
            Assert.True(Changed(verb, Callers.BobSteamId));
        }
        else
        {
            Assert.Equal(Refused(ActionWord(verb), "Bob", targetLevel, callerLevel), text);
            AssertNothingChanged(Callers.BobSteamId);
            Assert.Equal(targetLevel, harness.Admin.GetPromoteLevel(Callers.BobSteamId));
        }
    }

    [Theory]
    [MemberData(nameof(GrantCases))]
    public void Setrank_cannot_grant_a_rank_that_is_not_below_the_callers(
        MyPromoteLevel callerLevel,
        bool console,
        MyPromoteLevel granted
    )
    {
        bool allowed = console || callerLevel == MyPromoteLevel.Owner || granted < callerLevel;

        string? text = Reply(
            Callers.At(callerLevel, console),
            "!ess admin setrank Bob " + granted.ToString()
        );

        if (allowed)
        {
            Assert.Equal("Player 'Bob' promoted to '" + granted.ToString() + "'.", text);
            Assert.Equal(granted, harness.Admin.GetPromoteLevel(Callers.BobSteamId));
        }
        else
        {
            Assert.Equal(
                "You cannot grant rank "
                    + granted.ToString()
                    + ": it is the same as or higher than yours ("
                    + callerLevel.ToString()
                    + ").",
                text
            );
            Assert.Equal(0, harness.Admin.MutationCount);
        }
    }

    [Theory]
    [InlineData("ban", MyPromoteLevel.Admin, false)]
    [InlineData("mute", MyPromoteLevel.Admin, false)]
    [InlineData("setrank", MyPromoteLevel.Admin, false)]
    [InlineData("ban", MyPromoteLevel.Moderator, true)]
    [InlineData("mute", MyPromoteLevel.Moderator, true)]
    [InlineData("setrank", MyPromoteLevel.Moderator, true)]
    public void The_rank_of_a_steam_id_the_server_does_not_know_is_still_checked(
        string verb,
        MyPromoteLevel targetLevel,
        bool allowed
    )
    {
        harness.Admin.Levels[OfflineSteamId] = targetLevel;

        string? text = Reply(Callers.Admin, Line(verb, OfflineSteam));

        if (allowed)
        {
            Assert.Equal(Done(verb, OfflineSteam, OfflineSteam), text);
            Assert.True(Changed(verb, OfflineSteamId));
        }
        else
        {
            Assert.Equal(Refused(ActionWord(verb), OfflineSteam, targetLevel, MyPromoteLevel.Admin), text);
            AssertNothingChanged(OfflineSteamId);
        }
    }

    [Theory]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Mute_and_setrank_stay_Admin_commands(MyPromoteLevel level)
    {
        CommandHarness.RecordedReply mute = Assert.Single(
            harness.Run(Callers.At(level), "!ess admin mute Bob")
        );
        CommandHarness.RecordedReply setrank = Assert.Single(
            harness.Run(Callers.At(level), "!ess admin setrank Bob None")
        );

        Assert.Equal("You do not have permission to use that command.", mute.Text);
        Assert.Equal("You do not have permission to use that command.", setrank.Text);
        Assert.False(ChatMuteService.IsMuted(Callers.BobSteamId, out _));
        Assert.Equal(0, harness.Admin.MutationCount);
    }

    [Fact]
    public void Muting_a_player_who_is_already_muted_is_refused_and_keeps_the_first_mute()
    {
        Assert.Equal("Muted user Bob indefinitely.", Reply(Callers.Admin, "!ess admin mute Bob"));

        string? text = Reply(Callers.Admin, "!ess admin mute Bob 5");

        Assert.Equal("Failed to mute user Bob. They are already muted.", text);
        Assert.True(ChatMuteService.IsMuted(Callers.BobSteamId, out ChatMuteRecord record));
        Assert.Null(record.ExpiresAtUtc);
    }

    [Fact]
    public void Unban_is_not_restricted_by_rank()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Owner;
        harness.Admin.Banned.Add(Callers.BobSteamId);

        string? text = Reply(Callers.Moderator, "!ess admin unban Bob");

        Assert.Equal("Player Bob unbanned. (" + BobSteam + ")", text);
        Assert.Equal(new[] { Callers.BobSteamId }, harness.Admin.UnbanCalls);
        Assert.Empty(harness.Admin.Banned);
    }

    [Fact]
    public void Unmute_is_not_restricted_by_rank()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Owner;
        ChatMuteService.Mute(Callers.BobSteamId, Callers.BobIdentityId, "Bob", null);

        string? text = Reply(Callers.Admin, "!ess admin unmute Bob");

        Assert.Equal("Unmuted user Bob.", text);
        Assert.False(ChatMuteService.IsMuted(Callers.BobSteamId, out _));
    }

    [Fact]
    public void A_refusal_names_the_player_and_both_ranks()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Admin;

        string? text = Reply(Callers.Moderator, "!ess admin kick Bob");

        Assert.Equal(
            "You cannot kick Bob: their rank (Admin) is the same as or higher than yours (Moderator).",
            text
        );
        Assert.Empty(harness.Admin.Kicked);
    }

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private static string Line(string verb, string target) =>
        verb == "setrank" ? "!ess admin setrank " + target + " None" : "!ess admin " + verb + " " + target;

    private static string ActionWord(string verb) => verb == "setrank" ? "change the rank of" : verb;

    private static string Refused(string action, string name, MyPromoteLevel target, MyPromoteLevel caller) =>
        "You cannot "
        + action
        + " "
        + name
        + ": their rank ("
        + target.ToString()
        + ") is the same as or higher than yours ("
        + caller.ToString()
        + ").";

    private static string Done(string verb, string name, string steamId) =>
        verb switch
        {
            "kick" => "Player '" + name + "' kicked.",
            "ban" => "Player " + name + " banned. (" + steamId + ")",
            "mute" => "Muted user " + name + " indefinitely.",
            _ => "Player '" + name + "' promoted to 'None'.",
        };

    private bool Changed(string verb, ulong steamId) =>
        verb switch
        {
            "kick" => harness.Admin.Kicked.Contains(steamId),
            "ban" => harness.Admin.Banned.Contains(steamId),
            "mute" => ChatMuteService.IsMuted(steamId, out _),
            _ => harness.Admin.LevelsSet.Count == 1
                && harness.Admin.GetPromoteLevel(steamId) == MyPromoteLevel.None,
        };

    private void AssertNothingChanged(ulong steamId)
    {
        Assert.Equal(0, harness.Admin.MutationCount);
        Assert.Equal(0, harness.Admin.ConfigSaves);
        Assert.False(ChatMuteService.IsMuted(steamId, out _));
    }
}
