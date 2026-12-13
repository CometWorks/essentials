#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ServerPlugin;
using Shared.Config;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The server side of central homes sync: Quasar's homes merged into player records, each player
/// held to their own limit, with what a limit kept off the server reported.
/// </summary>
public class HomeMergeTests
{
    private static readonly DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly Dictionary<ulong, HomePlayerRecord> players = new();

    private HomePlayerRecord Player(ulong steamId)
    {
        if (!players.TryGetValue(steamId, out HomePlayerRecord? record))
            players[steamId] = record = new HomePlayerRecord { SteamId = steamId };
        return record;
    }

    private static HomeExportItem Item(ulong steamId, string name, int minutes = 0, double x = 0) =>
        new HomeExportItem
        {
            SteamId = steamId,
            Name = name,
            X = x,
            UpdatedUtc = T0.AddMinutes(minutes),
        };

    private HomeMergeResult Merge(
        IEnumerable<HomeExportItem> homes,
        IEnumerable<HomeTombstone>? deleted = null,
        Func<ulong, int>? limitFor = null
    ) => HomeMerge.Apply(Player, homes, deleted, limitFor ?? (_ => 10));

    [Fact]
    public void A_home_that_fits_is_added_and_nothing_is_dropped()
    {
        HomeMergeResult result = Merge(new[] { Item(1, "base"), Item(1, "mine") });

        Assert.Equal(2, result.Changed);
        Assert.Empty(result.Dropped);
        Assert.Equal(["base", "mine"], Player(1).Homes.Select(home => home.Name).OrderBy(n => n, StringComparer.Ordinal).ToList());
        Assert.Single(result.Touched);
    }

    [Fact]
    public void A_player_over_their_limit_loses_the_extra_homes_and_it_is_reported()
    {
        HomeMergeResult result = Merge(
            new[] { Item(1, "a"), Item(1, "b"), Item(1, "c") },
            limitFor: _ => 2
        );

        Assert.Equal(2, Player(1).Homes.Count);
        DroppedHome dropped = Assert.Single(result.Dropped);
        Assert.Equal(1UL, dropped.SteamId);
        Assert.Equal("c", dropped.Name);
        Assert.Equal(2, dropped.Limit);
    }

    [Fact]
    public void Each_player_is_held_to_their_own_limit()
    {
        HomeMergeResult result = Merge(
            new[] { Item(1, "a"), Item(1, "b"), Item(2, "a"), Item(2, "b"), Item(2, "c") },
            limitFor: steamId => steamId == 1 ? 1 : 5
        );

        Assert.Single(Player(1).Homes);
        Assert.Equal(3, Player(2).Homes.Count);
        DroppedHome dropped = Assert.Single(result.Dropped);
        Assert.Equal(1UL, dropped.SteamId);
    }

    [Fact]
    public void A_negative_limit_is_unlimited()
    {
        HomeMergeResult result = Merge(
            Enumerable.Range(0, 50).Select(i => Item(1, "home" + i.ToString(CultureInfo.InvariantCulture))),
            limitFor: _ => -1
        );

        Assert.Equal(50, Player(1).Homes.Count);
        Assert.Empty(result.Dropped);
    }

    [Fact]
    public void A_lowered_limit_removes_the_oldest_homes_and_reports_them()
    {
        Player(1).Homes.AddRange(
            new[]
            {
                new HomeLocation { Name = "old", UpdatedUtc = T0 },
                new HomeLocation { Name = "middle", UpdatedUtc = T0.AddMinutes(1) },
                new HomeLocation { Name = "new", UpdatedUtc = T0.AddMinutes(2) },
            }
        );

        HomeMergeResult result = Merge(new[] { Item(1, "new", minutes: 5) }, limitFor: _ => 1);

        Assert.Equal("new", Assert.Single(Player(1).Homes).Name);
        Assert.Equal(["middle", "old"], result.Dropped.Select(home => home.Name).OrderBy(n => n, StringComparer.Ordinal).ToList());
        Assert.All(result.Dropped, home => Assert.Equal(1, home.Limit));
    }

    [Fact]
    public void A_newer_home_replaces_the_position_and_an_older_one_does_not()
    {
        Merge(new[] { Item(1, "base", minutes: 10, x: 5) });

        Merge(new[] { Item(1, "BASE", minutes: 5, x: 1) });
        Assert.Equal(5, Player(1).Homes.Single().X);

        HomeMergeResult result = Merge(new[] { Item(1, "base", minutes: 20, x: 9) });
        Assert.Equal(9, Player(1).Homes.Single().X);
        Assert.Equal(1, result.Changed);
    }

    [Fact]
    public void A_newer_tombstone_removes_a_home_and_an_older_one_does_not()
    {
        Merge(new[] { Item(1, "base", minutes: 10) });

        Merge(
            Array.Empty<HomeExportItem>(),
            new[] { new HomeTombstone { SteamId = 1, Name = "base", RemovedUtc = T0.AddMinutes(5) } }
        );
        Assert.Single(Player(1).Homes);

        HomeMergeResult result = Merge(
            Array.Empty<HomeExportItem>(),
            new[] { new HomeTombstone { SteamId = 1, Name = "base", RemovedUtc = T0.AddMinutes(15) } }
        );
        Assert.Empty(Player(1).Homes);
        Assert.Equal(1, result.Changed);
        Assert.Contains(Player(1).Deleted, deleted => deleted.Name == "base");
    }

    [Fact]
    public void A_home_deleted_after_it_was_saved_is_not_brought_back()
    {
        Merge(
            Array.Empty<HomeExportItem>(),
            new[] { new HomeTombstone { SteamId = 1, Name = "gone", RemovedUtc = T0.AddMinutes(10) } }
        );
        Player(1).Deleted.Add(new DeletedHome { Name = "gone", RemovedUtc = T0.AddMinutes(10) });

        HomeMergeResult result = Merge(new[] { Item(1, "gone", minutes: 5) });

        Assert.Empty(Player(1).Homes);
        Assert.Equal(0, result.Changed);
    }

    [Theory]
    [InlineData(HomeRank.None, 2)]
    [InlineData(HomeRank.Moderator, 10)]
    [InlineData(HomeRank.Owner, -1)]
    [InlineData(HomeRank.Admin, 3)]
    public void A_rank_limit_replaces_the_server_default(HomeRank rank, int expected)
    {
        PluginConfig config = new PluginConfig
        {
            MaxHomesPerPlayer = 3,
            HomeRankLimits = new List<HomeRankLimit>
            {
                new HomeRankLimit { Rank = HomeRank.None, MaxHomes = 2 },
                new HomeRankLimit { Rank = HomeRank.Moderator, MaxHomes = 10 },
                new HomeRankLimit { Rank = HomeRank.Owner, MaxHomes = -1 },
            },
        };

        Assert.Equal(expected, HomeLimits.ForRank(config, rank));
    }

    [Fact]
    public void Without_a_config_the_limit_is_three()
    {
        Assert.Equal(3, HomeLimits.ForRank(null, HomeRank.Admin));
    }
}
