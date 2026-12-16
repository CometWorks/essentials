using System.Collections.Generic;
using Essentials.Tests.Fakes;
using ServerPlugin.Ports;
using Xunit;
using Xunit.Sdk;

namespace Essentials.Tests;

/// <summary>
/// The rules for matching typed text to a player. The real directory and the test fake both run
/// them, so these tests pin what the commands have always done.
/// </summary>
public sealed class PlayerLookupsTests
{
    private const ulong BobSteam = 76561198000000002UL;
    private const ulong TesterSteam = 76561198000000003UL;

    private static PlayerRecord Found(PlayerRecord? record)
    {
        if (record is PlayerRecord found)
            return found;

        throw new XunitException("Expected the lookup to find a player.");
    }

    private static FakePlayerDirectory Sample() =>
        new FakePlayerDirectory()
            .AddOnline(BobSteam, 202, "Bob")
            .AddOnline(TesterSteam, 203, "Tester")
            .AddOffline(76561198000000004UL, 204, "Sleeper")
            .AddNpc(900, "Trader");

    [Theory]
    [InlineData("Bob", 202L)]
    [InlineData("bOB", 202L)]
    [InlineData("203", 203L)]
    [InlineData("76561198000000003", 203L)]
    [InlineData("Sleeper", 204L)]
    [InlineData("900", 900L)]
    [InlineData("Trader", 900L)]
    public void FindIdentity_matches_name_identity_id_or_steam_id(string text, long expected)
    {
        PlayerRecord? found = Sample().FindIdentity(text);

        Assert.Equal(expected, Found(found).IdentityId);
    }

    [Theory]
    [InlineData("Ghost")]
    [InlineData("")]
    [InlineData("999")]
    [InlineData("76561198000000099")]
    public void FindIdentity_returns_nothing_for_an_unknown_text(string text)
    {
        Assert.Null(Sample().FindIdentity(text));
    }

    [Fact]
    public void FindIdentity_returns_the_first_identity_that_matches_in_any_way()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory()
            .AddOnline(1, 5, "202")
            .AddOnline(BobSteam, 202, "Bob");

        PlayerRecord? found = directory.FindIdentity("202");

        Assert.Equal(5L, Found(found).IdentityId);
    }

    [Fact]
    public void FindIdentity_never_matches_steam_id_zero()
    {
        Assert.Null(Sample().FindIdentity("0"));
    }

    [Fact]
    public void A_numeric_player_name_resolves_by_name_before_an_identity_id_for_an_online_lookup()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory()
            .AddOnline(1, 5, "202")
            .AddOnline(BobSteam, 202, "Bob");

        Assert.Equal(5L, directory.ResolveOnlineIdentityId("202"));
        Assert.Equal(5L, directory.FindOnline("202")?.IdentityId);
    }

    [Fact]
    public void Numeric_text_that_is_no_online_name_is_an_identity_id_for_an_online_lookup()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory()
            .AddOnline(1, 5, "Alice")
            .AddOnline(BobSteam, 202, "Bob");

        Assert.Equal(202L, directory.ResolveOnlineIdentityId("202"));
        Assert.Equal(202L, directory.FindOnline("202")?.IdentityId);
    }

    [Fact]
    public void The_first_online_name_match_wins_for_an_online_lookup()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory()
            .AddOnline(1, 5, "Dup")
            .AddOnline(2, 6, "dup");

        Assert.Equal(5L, directory.ResolveOnlineIdentityId("DUP"));
        Assert.Equal(5L, directory.FindOnline("Dup")?.IdentityId);
    }

    [Fact]
    public void An_offline_identity_with_the_same_name_as_an_online_player_is_passed_over()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory()
            .AddOffline(1, 5, "Dup")
            .AddOnline(2, 6, "dup");

        Assert.Equal(6L, directory.ResolveOnlineIdentityId("Dup"));
        Assert.Equal(6L, directory.FindOnline("DUP")?.IdentityId);
    }

    [Fact]
    public void An_offline_name_match_alone_resolves_to_nothing_online()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory().AddOffline(1, 5, "Dup");

        Assert.Equal(0L, directory.ResolveOnlineIdentityId("Dup"));
        Assert.Null(directory.FindOnline("Dup"));
    }

    [Fact]
    public void An_unknown_name_resolves_to_identity_zero()
    {
        Assert.Equal(0L, Sample().ResolveOnlineIdentityId("Ghost"));
        Assert.Null(Sample().FindOnline("Ghost"));
    }

    [Theory]
    [InlineData("Sleeper")]
    [InlineData("204")]
    [InlineData("Trader")]
    public void FindOnline_does_not_return_a_player_who_is_not_online(string text)
    {
        Assert.Null(Sample().FindOnline(text));
    }

    [Fact]
    public void FindOnline_matches_the_steam_id_of_an_online_player()
    {
        PlayerRecord? found = Sample().FindOnline("76561198000000002");

        Assert.Equal(202L, Found(found).IdentityId);
        Assert.Equal(202L, Sample().ResolveOnlineIdentityId("76561198000000002"));
    }

    [Theory]
    [InlineData("76561198000000004")]
    [InlineData("76561198000000099")]
    [InlineData("0")]
    public void FindOnline_does_not_match_the_steam_id_of_an_offline_player_an_unknown_one_or_zero(
        string text
    )
    {
        Assert.Null(Sample().FindOnline(text));
    }

    [Fact]
    public void A_numeric_name_is_found_before_a_steam_id_that_is_the_same_text()
    {
        FakePlayerDirectory directory = new FakePlayerDirectory()
            .AddOnline(1, 5, "76561198000000002")
            .AddOnline(BobSteam, 202, "Bob");

        Assert.Equal(5L, directory.FindOnline("76561198000000002")?.IdentityId);
    }

    [Fact]
    public void FindCluster_is_empty_on_a_plain_server_or_for_blank_text()
    {
        FakePlayerDirectory directory = Sample();

        Assert.Null(directory.FindCluster("Bob"));

        directory.SetCluster([new PlayerRecord(BobSteam, 202, "Bob", true, false)]);
        Assert.Null(directory.FindCluster("  "));
        Assert.Null(directory.FindCluster(""));
    }

    [Theory]
    [InlineData("bob")]
    [InlineData("202")]
    [InlineData("76561198000000002")]
    public void FindCluster_matches_name_ignoring_case_or_exact_ids(string text)
    {
        FakePlayerDirectory directory = Sample();
        directory.SetCluster(
            new List<PlayerRecord>
            {
                new PlayerRecord(76561198000000009UL, 209, "Remote", true, false),
                new PlayerRecord(BobSteam, 202, "Bob", true, false),
            }
        );

        PlayerRecord? found = directory.FindCluster(text);

        Assert.Equal(202L, Found(found).IdentityId);
    }

    [Fact]
    public void FindCluster_does_not_match_a_padded_id()
    {
        FakePlayerDirectory directory = Sample();
        directory.SetCluster([new PlayerRecord(BobSteam, 202, "Bob", true, false)]);

        Assert.Null(directory.FindCluster(" 202"));
    }

    [Fact]
    public void NameOf_gives_the_name_or_the_id_as_text()
    {
        FakePlayerDirectory directory = Sample().Add(new PlayerRecord(0, 77, null, false, false));

        Assert.Equal("Bob", directory.NameOf(202));
        Assert.Equal("77", directory.NameOf(77));
        Assert.Equal("12345", directory.NameOf(12345));
    }

    [Fact]
    public void OnlinePlayers_of_the_fake_are_the_real_named_players_online()
    {
        IReadOnlyList<PlayerRecord> online = Sample().OnlinePlayers();

        Assert.Equal(2, online.Count);
        Assert.Equal("Bob", online[0].Name);
        Assert.Equal("Tester", online[1].Name);
    }

    [Fact]
    public void A_record_with_the_same_values_is_equal()
    {
        PlayerRecord first = new PlayerRecord(BobSteam, 202, "Bob", true, false);
        PlayerRecord second = new PlayerRecord(BobSteam, 202, "Bob", true, false);
        PlayerRecord other = new PlayerRecord(BobSteam, 202, "Bob", false, false);

        Assert.True(first == second);
        Assert.True(first != other);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.False(first.Equals((object)"Bob"));
    }
}
