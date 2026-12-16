using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Support;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The rank rule for commands that reach a player through an identity (the owner of a grid, a
/// seated pilot, a faction member, an old identity) or through a Steam id: the same or a higher
/// rank is refused, the console, the caller's own player and identities with no Steam id are not.
/// The game reads that find those identities are not covered here; the commands that use them
/// need a running game.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class RankProtectionIdentityTests : IDisposable
{
    private const long NpcIdentity = 300;
    private const long OfflineIdentity = 400;
    private const ulong OfflineSteamId = 76561198000000060UL;
    private const long UnknownIdentity = 999;

    // The identity of Callers.Admin, which is not in the player directory
    private const long CallerIdentityId = 101;

    private static readonly MyPromoteLevel[] AllLevels =
    [
        MyPromoteLevel.None,
        MyPromoteLevel.Scripter,
        MyPromoteLevel.Moderator,
        MyPromoteLevel.SpaceMaster,
        MyPromoteLevel.Admin,
        MyPromoteLevel.Owner,
    ];

    private readonly CommandHarness harness = new CommandHarness(typeof(HomeInfoCommands));

    public RankProtectionIdentityTests()
    {
        harness
            .Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester")
            .AddNpc(NpcIdentity, "Trader")
            .AddOffline(OfflineSteamId, OfflineIdentity, "Sleeper");
    }

    public void Dispose() => harness.Dispose();

    public static IEnumerable<object[]> LevelPairs()
    {
        foreach (MyPromoteLevel caller in AllLevels)
        {
            foreach (MyPromoteLevel target in AllLevels)
                yield return new object[] { caller, target };
        }
    }

    [Theory]
    [MemberData(nameof(LevelPairs))]
    public void An_identity_is_refused_when_its_rank_is_the_same_or_higher(
        MyPromoteLevel callerLevel,
        MyPromoteLevel targetLevel
    )
    {
        harness.Admin.Levels[Callers.BobSteamId] = targetLevel;

        string? refusal = RankProtection.IdentityRefusal(
            Callers.At(callerLevel),
            Callers.BobIdentityId,
            "eject"
        );

        if (targetLevel < callerLevel)
            Assert.Null(refusal);
        else
            Assert.Equal(Refused("eject", "Bob", targetLevel, callerLevel), refusal);
    }

    [Theory]
    [MemberData(nameof(LevelPairs))]
    public void A_steam_id_is_refused_when_its_rank_is_the_same_or_higher(
        MyPromoteLevel callerLevel,
        MyPromoteLevel targetLevel
    )
    {
        harness.Admin.Levels[Callers.BobSteamId] = targetLevel;

        string? refusal = RankProtection.SteamIdRefusal(
            Callers.At(callerLevel),
            Callers.BobSteamId,
            "delete the homes of",
            "Bob"
        );

        if (targetLevel < callerLevel)
            Assert.Null(refusal);
        else
            Assert.Equal(Refused("delete the homes of", "Bob", targetLevel, callerLevel), refusal);
    }

    [Fact]
    public void The_console_is_never_refused()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Owner;

        Assert.Null(RankProtection.IdentityRefusal(Callers.Console, Callers.BobIdentityId, "kill"));
        Assert.Null(
            RankProtection.SteamIdRefusal(Callers.Console, Callers.BobSteamId, "kill", "Bob")
        );
        Assert.Empty(RankProtection.ProtectedIdentities(Callers.Console));
    }

    [Fact]
    public void A_caller_is_never_refused_for_their_own_player()
    {
        CommandCaller bob = new CommandCaller(
            Callers.BobSteamId,
            Callers.BobIdentityId,
            "Bob",
            MyPromoteLevel.Admin
        );
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Admin;

        Assert.Null(RankProtection.IdentityRefusal(bob, Callers.BobIdentityId, "teleport"));
        Assert.Null(RankProtection.SteamIdRefusal(bob, Callers.BobSteamId, "teleport", "Bob"));
        Assert.DoesNotContain(Callers.BobIdentityId, RankProtection.ProtectedIdentities(bob));
    }

    [Fact]
    public void An_identity_without_a_steam_id_has_the_rank_None()
    {
        Assert.Equal(MyPromoteLevel.None, RankProtection.LevelOfIdentity(NpcIdentity));
        Assert.Equal(MyPromoteLevel.None, RankProtection.LevelOfIdentity(UnknownIdentity));
        Assert.Equal(MyPromoteLevel.None, RankProtection.LevelOfIdentity(0));
        Assert.Null(RankProtection.IdentityRefusal(Callers.Moderator, NpcIdentity, "kill"));
        Assert.Null(RankProtection.IdentityRefusal(Callers.Moderator, UnknownIdentity, "kill"));
        Assert.Null(RankProtection.IdentityRefusal(Callers.Moderator, 0, "kill"));
    }

    [Fact]
    public void The_rank_of_an_identity_that_is_offline_is_still_checked()
    {
        harness.Admin.Levels[OfflineSteamId] = MyPromoteLevel.Admin;

        Assert.Equal(MyPromoteLevel.Admin, RankProtection.LevelOfIdentity(OfflineIdentity));
        Assert.Equal(
            Refused("purge", "Sleeper", MyPromoteLevel.Admin, MyPromoteLevel.Admin),
            RankProtection.IdentityRefusal(Callers.Admin, OfflineIdentity, "purge")
        );
    }

    [Fact]
    public void A_list_of_identities_is_refused_at_the_first_one_the_caller_does_not_outrank()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Moderator;
        harness.Admin.Levels[Callers.TesterSteamId] = MyPromoteLevel.Admin;

        string? refusal = RankProtection.IdentitiesRefusal(
            Callers.Admin,
            new long[] { NpcIdentity, 0, Callers.BobIdentityId, Callers.TesterIdentityId, Callers.BobIdentityId },
            "delete a grid owned by"
        );

        Assert.Equal(
            Refused("delete a grid owned by", "Tester", MyPromoteLevel.Admin, MyPromoteLevel.Admin),
            refusal
        );
    }

    [Fact]
    public void A_list_of_identities_the_caller_outranks_is_not_refused()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Moderator;

        Assert.Null(
            RankProtection.IdentitiesRefusal(
                Callers.Admin,
                new long[] { NpcIdentity, Callers.BobIdentityId, CallerIdentityId },
                "power off a grid owned by"
            )
        );
        Assert.Null(RankProtection.IdentitiesRefusal(Callers.Admin, Array.Empty<long>(), "x"));
    }

    [Fact]
    public void The_protected_identities_are_the_ones_the_caller_does_not_outrank()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Admin;
        harness.Admin.Levels[Callers.TesterSteamId] = MyPromoteLevel.Moderator;
        harness.Admin.Levels[OfflineSteamId] = MyPromoteLevel.Owner;

        HashSet<long> all = RankProtection.ProtectedIdentities(Callers.Admin);
        HashSet<long> listed = RankProtection.ProtectedIdentities(
            Callers.Admin,
            new long[] { Callers.TesterIdentityId, NpcIdentity, OfflineIdentity }
        );

        Assert.Equal(
            new long[] { Callers.BobIdentityId, OfflineIdentity }.OrderBy(id => id),
            all.OrderBy(id => id)
        );
        Assert.Equal(new long[] { OfflineIdentity }, listed.ToArray());
    }

    [Fact]
    public void The_skipped_text_is_empty_when_nothing_was_skipped()
    {
        Assert.Equal(string.Empty, RankProtection.SkippedText(0, "player(s)"));
        Assert.Equal(
            " Skipped 1,234 player(s) whose rank is the same as or higher than yours.",
            RankProtection.SkippedText(1234, "player(s)")
        );
    }

    [Theory]
    [InlineData("!ess admin homes delete Bob base", "delete a home of")]
    [InlineData("!ess admin homes clear Bob", "delete the homes of")]
    public void Admin_homes_commands_refuse_a_player_of_the_same_or_a_higher_rank(
        string line,
        string action
    )
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Admin;

        string? text = Assert.Single(harness.Run(Callers.Admin, line)).Text;

        Assert.Equal(Refused(action, "Bob", MyPromoteLevel.Admin, MyPromoteLevel.Admin), text);
    }

    private static string Refused(
        string action,
        string name,
        MyPromoteLevel target,
        MyPromoteLevel caller
    ) =>
        "You cannot "
        + action
        + " "
        + name
        + ": their rank ("
        + target.ToString()
        + ") is the same as or higher than yours ("
        + caller.ToString()
        + ").";
}
