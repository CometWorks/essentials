using System.Collections.Generic;
using ServerPlugin.Features.Grids;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The decisions behind the cleanup conditions hasownertype and ownedby, over plain inputs: who
/// owns a group of grids (the identity with the most functional blocks, the lowest id on a tie),
/// what kind of owner that is, and which blocks ownedby accepts. The game walking that feeds them
/// (GridOwnership) needs a running game and is not covered here.
/// </summary>
public sealed class OwnerRulesTests
{
    private const long Npc = 1;
    private const long PlayerA = 2;
    private const long Deleted = 3;
    private const long PirateIdentity = 4;
    private const long PlayerB = 5;

    // 1 and 4 are NPCs (no Steam id), 2 and 5 are players, 3 no longer exists (its Steam id reads 0 too), 4 is a pirate.
    private static readonly IdentityFacts Facts = new IdentityFacts(
        identityId => identityId == Npc || identityId == PlayerA || identityId == PirateIdentity || identityId == PlayerB,
        identityId => identityId == PlayerA ? 76561198000000002UL
            : identityId == PlayerB ? 76561198000000005UL
            : 0UL,
        identityId => identityId == PirateIdentity
    );

    [Theory]
    [InlineData("npc", "npc")]
    [InlineData("NPC", "npc")]
    [InlineData("Npcs", "npc")]
    [InlineData(" player ", "player")]
    [InlineData("PLAYERS", "player")]
    [InlineData("Nobody", "nobody")]
    [InlineData("pirates", "pirates")]
    [InlineData("Pirates", "pirates")]
    public void Keyword_AcceptsEveryTypeInAnyCase(string typed, string expected) =>
        Assert.Equal(expected, OwnerRules.Keyword(typed));

    [Theory]
    [InlineData("")]
    [InlineData("pirate")]
    [InlineData("Bob")]
    [InlineData("12345")]
    public void Keyword_IsNullForAnythingElse(string typed) =>
        Assert.Null(OwnerRules.Keyword(typed));

    [Fact]
    public void Keyword_IsNullForNull() => Assert.Null(OwnerRules.Keyword(null));

    [Fact]
    public void HasOwnerType_UnknownValueIsAnErrorThatStopsTheCommand()
    {
        Assert.False(OwnerRules.TryParseOwnerType("alien", out string? keyword, out string? error));
        Assert.Null(keyword);
        Assert.Equal("Unknown owner type 'alien'. Use npc, nobody, player or pirates.", error);
    }

    [Fact]
    public void HasOwnerType_KnownValueIsNormalised()
    {
        Assert.True(OwnerRules.TryParseOwnerType("NPCs", out string? keyword, out string? error));
        Assert.Equal("npc", keyword);
        Assert.Null(error);
    }

    [Fact]
    public void OwnedBy_KeywordWinsOverAPlayerNamedLikeIt()
    {
        bool parsed = OwnerRules.TryParseOwnedBy(
            "Npc",
            text => text == "Npc" ? 42L : (long?)null,
            out OwnerFilter? filter,
            out string? error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(filter);
        Assert.Equal("npc", filter.Keyword);
    }

    [Fact]
    public void OwnedBy_NameOrSteamIdFoundByTheLookupBecomesAnIdentity()
    {
        bool parsed = OwnerRules.TryParseOwnedBy(
            "Bob",
            text => text == "Bob" ? 42L : (long?)null,
            out OwnerFilter? filter,
            out string? error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(filter);
        Assert.Null(filter.Keyword);
        Assert.Equal(42L, filter.IdentityId);
    }

    [Fact]
    public void OwnedBy_APlainIdentityIdIsAcceptedEvenWhenTheIdentityIsGone()
    {
        bool parsed = OwnerRules.TryParseOwnedBy(
            "123456789",
            _ => null,
            out OwnerFilter? filter,
            out string? error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(filter);
        Assert.Null(filter.Keyword);
        Assert.Equal(123456789L, filter.IdentityId);
    }

    [Fact]
    public void OwnedBy_ANameThatMatchesNobodyStopsTheCommand()
    {
        bool parsed = OwnerRules.TryParseOwnedBy(
            "Nobodyhome",
            _ => null,
            out OwnerFilter? filter,
            out string? error
        );

        Assert.False(parsed);
        Assert.Null(filter);
        Assert.Equal("No player or identity called 'Nobodyhome'.", error);
    }

    [Fact]
    public void OwnedBy_ABlankValueStopsTheCommand()
    {
        Assert.False(OwnerRules.TryParseOwnedBy("  ", _ => null, out OwnerFilter? filter, out string? error));
        Assert.Null(filter);
        Assert.NotNull(error);
    }

    [Fact]
    public void MajorityOwner_IsZeroWhenNoBlockIsOwned()
    {
        Assert.Equal(0L, OwnerRules.MajorityOwner(new long[0]));
        Assert.Equal(0L, OwnerRules.MajorityOwner(new long[] { 0, 0, 0 }));
        Assert.Equal(0L, OwnerRules.MajorityOwner(null));
    }

    [Fact]
    public void MajorityOwner_IsTheIdentityWithTheMostBlocksNotTheFirstListed()
    {
        // 2 is listed first, but 1 owns more blocks.
        Assert.Equal(1L, OwnerRules.MajorityOwner(new long[] { 2, 1, 1, 0, 0, 0, 0 }));
    }

    [Fact]
    public void MajorityOwner_UnownedBlocksDoNotOutvoteAnOwner()
    {
        Assert.Equal(PlayerA, OwnerRules.MajorityOwner(new long[] { 0, 0, 0, 0, PlayerA }));
    }

    [Theory]
    [InlineData(new long[] { 1, 2 })]
    [InlineData(new long[] { 2, 1 })]
    [InlineData(new long[] { 2, 2, 1, 1 })]
    [InlineData(new long[] { 1, 2, 1, 2 })]
    [InlineData(new long[] { 2, 1, 0 })]
    public void MajorityOwner_ATieGoesToTheLowestIdentityIdWhateverTheOrder(long[] owners) =>
        Assert.Equal(1L, OwnerRules.MajorityOwner(owners));

    [Fact]
    public void MajorityOwner_ATieDoesNotBeatARealMajority()
    {
        Assert.Equal(PlayerB, OwnerRules.MajorityOwner(new long[] { 1, 2, 5, 5 }));
    }

    [Fact]
    public void HasOwnerType_NobodyCoversNoOwnerAndAnOwnerWhoseIdentityWasDeleted()
    {
        Assert.True(OwnerRules.IdentityIsOfType("nobody", 0, Facts));
        Assert.True(OwnerRules.IdentityIsOfType("nobody", Deleted, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("nobody", Npc, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("nobody", PlayerA, Facts));
    }

    [Fact]
    public void HasOwnerType_NpcIsAnExistingIdentityWithoutASteamId()
    {
        Assert.True(OwnerRules.IdentityIsOfType("npc", Npc, Facts));
        Assert.True(OwnerRules.IdentityIsOfType("npc", PirateIdentity, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("npc", PlayerA, Facts));
        // A deleted identity also has Steam id 0, but it is not an NPC.
        Assert.False(OwnerRules.IdentityIsOfType("npc", Deleted, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("npc", 0, Facts));
    }

    [Fact]
    public void HasOwnerType_PlayerIsAnExistingIdentityWithASteamId()
    {
        Assert.True(OwnerRules.IdentityIsOfType("player", PlayerA, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("player", Npc, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("player", Deleted, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("player", 0, Facts));
    }

    [Fact]
    public void HasOwnerType_PiratesIsThePirateIdentityOrItsFaction()
    {
        Assert.True(OwnerRules.IdentityIsOfType("pirates", PirateIdentity, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("pirates", Npc, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("pirates", 0, Facts));
    }

    [Fact]
    public void HasOwnerType_AnUnknownKeywordMatchesNothing()
    {
        Assert.False(OwnerRules.IdentityIsOfType("alien", Npc, Facts));
    }

    [Fact]
    public void HasOwnerType_GoesByTheMajorityOwnerOnly()
    {
        // A player's ship with one NPC block: the majority owner is the player.
        long majority = OwnerRules.MajorityOwner(new long[] { PlayerA, PlayerA, PlayerA, Npc });

        Assert.True(OwnerRules.IdentityIsOfType("player", majority, Facts));
        Assert.False(OwnerRules.IdentityIsOfType("npc", majority, Facts));
    }

    [Fact]
    public void OwnedBy_AnyBlockOfTheTypeIsEnough()
    {
        // The same ship: ownedby npc matches because one block is an NPC's.
        HashSet<long> owners = new HashSet<long> { PlayerA, Npc };

        Assert.True(OwnerRules.AnyOwnerMatches(new OwnerFilter("npc", 0), owners, Facts));
        Assert.True(OwnerRules.AnyOwnerMatches(new OwnerFilter("player", 0), owners, Facts));
        Assert.False(OwnerRules.AnyOwnerMatches(new OwnerFilter("pirates", 0), owners, Facts));
    }

    [Fact]
    public void OwnedBy_APlayersNameMatchesWhenTheyOwnAnyBlock()
    {
        HashSet<long> owners = new HashSet<long> { PlayerA, Npc };

        Assert.True(OwnerRules.AnyOwnerMatches(new OwnerFilter(null, PlayerA), owners, Facts));
        Assert.False(OwnerRules.AnyOwnerMatches(new OwnerFilter(null, PlayerB), owners, Facts));
    }

    [Fact]
    public void OwnedBy_NobodyMeansNoBlockHasAnOwner()
    {
        Assert.True(OwnerRules.AnyOwnerMatches(new OwnerFilter("nobody", 0), new HashSet<long>(), Facts));
        Assert.False(
            OwnerRules.AnyOwnerMatches(new OwnerFilter("nobody", 0), new HashSet<long> { Deleted }, Facts)
        );
        Assert.False(
            OwnerRules.AnyOwnerMatches(new OwnerFilter("nobody", 0), new HashSet<long> { PlayerA }, Facts)
        );
    }

    [Fact]
    public void OwnedBy_NpcIgnoresAnOwnerWhoseIdentityWasDeleted()
    {
        Assert.False(
            OwnerRules.AnyOwnerMatches(new OwnerFilter("npc", 0), new HashSet<long> { Deleted }, Facts)
        );
    }
}
