using System;
using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Grids;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What identity clean, clear and purge, the faction cleanup and the sandbox clean decide, over
/// plain data: who owns a group of grids, what happens to each group when an identity is reset,
/// which identities are old enough and may be touched, which are removed by the sandbox clean, and
/// which factions are emptied. The game parts that carry the decisions out are not tested.
/// </summary>
public sealed class IdentityMaintenanceRulesTests
{
    private const long Alice = 10;
    private const long Bob = 20;
    private const long Carol = 30;
    private const long Deleted = 999;

    private static OwnerTally Group(int grids, params long[] ownerPerBlock)
    {
        OwnerTally tally = new OwnerTally(grids);
        foreach (long owner in ownerPerBlock)
            tally.Add(owner);

        return tally;
    }

    private static long[] Blocks(long owner, int count) => Enumerable.Repeat(owner, count).ToArray();

    // who owns a group

    [Fact]
    public void The_owner_of_a_group_is_the_identity_with_the_most_blocks()
    {
        OwnerTally group = Group(2, Alice, Bob, Bob, Carol, Bob, Alice);

        Assert.Equal(Bob, group.Majority());
    }

    [Fact]
    public void Blocks_nobody_owns_are_not_counted()
    {
        OwnerTally group = Group(1, 0, 0, 0, Alice);

        Assert.Equal(new[] { Alice }, group.Owners);
        Assert.Equal(Alice, group.Majority());
        Assert.False(group.Owns(0));
    }

    [Fact]
    public void A_group_without_owned_blocks_has_no_owner()
    {
        OwnerTally group = Group(1, 0, 0);

        Assert.Empty(group.Owners);
        Assert.Equal(0, group.Majority());
    }

    [Fact]
    public void A_tie_goes_to_the_lowest_identity_id_whatever_the_order_of_the_blocks()
    {
        Assert.Equal(Alice, Group(1, Bob, Alice, Bob, Alice).Majority());
        Assert.Equal(Alice, Group(1, Alice, Bob, Alice, Bob).Majority());
        Assert.Equal(Alice, Group(1, Carol, Bob, Alice).Majority());
    }

    [Fact]
    public void The_owner_is_the_same_one_the_cleanup_conditions_find()
    {
        long[][] samples =
        {
            new[] { Alice, Bob, Bob, Carol },
            new[] { Carol, Carol, Bob, Bob, Alice },
            new[] { Bob, Alice },
            new long[] { 0, 0, Carol },
            Array.Empty<long>(),
        };

        foreach (long[] sample in samples)
            Assert.Equal(OwnerRules.MajorityOwner(sample), Group(1, sample).Majority());
    }

    [Fact]
    public void An_owner_can_be_ruled_out_so_only_identities_that_exist_may_win()
    {
        OwnerTally group = Group(1, Deleted, Deleted, Deleted, Alice, Bob, Bob);

        Assert.Equal(Deleted, group.Majority());
        Assert.Equal(Bob, group.Majority(id => id != Deleted));
        Assert.Equal(0, group.Majority(id => false));
    }

    [Fact]
    public void The_sandbox_clean_gives_removed_identities_blocks_to_the_owner_that_still_exists()
    {
        OwnerTally group = Group(1, Deleted, Deleted, Deleted, Alice, Bob, Bob);

        Assert.Equal(Bob, SandboxRules.NewOwnerOf(group, id => id != Deleted));
    }

    [Fact]
    public void The_sandbox_clean_leaves_the_blocks_to_nobody_when_no_owner_exists_any_more()
    {
        OwnerTally group = Group(1, Deleted, Deleted);

        Assert.Equal(0, SandboxRules.NewOwnerOf(group, id => false));
    }

    // what a reset does to each group

    [Fact]
    public void A_group_the_identity_mostly_owns_is_deleted()
    {
        OwnerTally[] groups = { Group(3, Alice, Alice, Alice, Bob) };

        List<GroupStep> plan = IdentityResetPlanner.Plan(new[] { Alice }, groups, null);

        GroupStep step = Assert.Single(plan);
        Assert.Equal(GroupFate.Delete, step.Fate);
        Assert.Equal(Alice, step.IdentityId);
        Assert.Equal(0, step.GroupIndex);
        Assert.Equal(3, IdentityResetPlanner.GridsDeleted(plan, groups));
    }

    [Fact]
    public void An_identity_on_a_group_somebody_else_mostly_owns_hands_its_blocks_to_that_owner()
    {
        OwnerTally[] groups = { Group(2, Bob, Bob, Bob, Alice) };

        List<GroupStep> plan = IdentityResetPlanner.Plan(new[] { Alice }, groups, null);

        GroupStep step = Assert.Single(plan);
        Assert.Equal(GroupFate.HandOver, step.Fate);
        Assert.Equal(Bob, step.NewOwner);
        Assert.Equal(0, IdentityResetPlanner.GridsDeleted(plan, groups));
    }

    [Fact]
    public void A_group_the_identity_owns_nothing_on_is_left_alone()
    {
        OwnerTally[] groups = { Group(1, Bob, Bob), Group(1) };

        List<GroupStep> plan = IdentityResetPlanner.Plan(new[] { Alice }, groups, null);

        Assert.Empty(plan);
    }

    [Fact]
    public void A_tie_between_the_identity_and_another_owner_is_decided_by_the_lowest_identity_id()
    {
        OwnerTally[] groups = { Group(1, Alice, Bob) };

        GroupStep asAlice = Assert.Single(IdentityResetPlanner.Plan(new[] { Alice }, groups, null));
        GroupStep asBob = Assert.Single(IdentityResetPlanner.Plan(new[] { Bob }, groups, null));

        Assert.Equal(GroupFate.Delete, asAlice.Fate);
        Assert.Equal(GroupFate.HandOver, asBob.Fate);
        Assert.Equal(Alice, asBob.NewOwner);
    }

    [Fact]
    public void A_group_an_earlier_identity_deleted_is_not_touched_again()
    {
        OwnerTally[] groups = { Group(2, Alice, Alice, Alice, Bob) };

        List<GroupStep> plan = IdentityResetPlanner.Plan(new[] { Alice, Bob }, groups, null);

        GroupStep step = Assert.Single(plan);
        Assert.Equal(Alice, step.IdentityId);
        Assert.Equal(GroupFate.Delete, step.Fate);
    }

    [Fact]
    public void Several_identities_each_get_their_own_decision_for_every_group()
    {
        OwnerTally[] groups =
        {
            Group(1, Blocks(Alice, 5)),
            Group(4, Blocks(Bob, 3).Concat(Blocks(Alice, 1)).ToArray()),
            Group(2, Blocks(Carol, 2)),
        };

        List<GroupStep> plan = IdentityResetPlanner.Plan(new[] { Alice, Carol }, groups, null);

        Assert.Equal(
            new[]
            {
                (Alice, 0, GroupFate.Delete),
                (Alice, 1, GroupFate.HandOver),
                (Carol, 2, GroupFate.Delete),
            },
            plan.Select(step => (step.IdentityId, step.GroupIndex, step.Fate)).ToArray()
        );
        Assert.Equal(3, IdentityResetPlanner.GridsDeleted(plan, groups));
    }

    [Fact]
    public void A_group_a_protected_player_owns_blocks_on_is_kept_instead_of_deleted()
    {
        OwnerTally[] groups = { Group(2, Alice, Alice, Alice, Bob) };

        List<GroupStep> plan = IdentityResetPlanner.Plan(
            new[] { Alice },
            groups,
            new HashSet<long> { Bob }
        );

        GroupStep step = Assert.Single(plan);
        Assert.Equal(GroupFate.KeptForProtectedOwner, step.Fate);
        Assert.Equal(0, IdentityResetPlanner.GridsDeleted(plan, groups));
        Assert.Equal(1, IdentityResetPlanner.GroupsKept(plan));
    }

    [Fact]
    public void Protected_players_who_own_nothing_on_a_group_do_not_keep_it_from_being_deleted()
    {
        OwnerTally[] groups = { Group(2, Alice, Alice, Alice) };

        List<GroupStep> plan = IdentityResetPlanner.Plan(
            new[] { Alice },
            groups,
            new HashSet<long> { Bob, Carol }
        );

        Assert.Equal(GroupFate.Delete, Assert.Single(plan).Fate);
    }

    [Fact]
    public void A_kept_group_is_counted_once_and_the_other_identities_still_hand_their_blocks_over()
    {
        OwnerTally[] groups = { Group(2, Alice, Alice, Alice, Carol, Bob) };

        // Alice owns the group and a protected player is on it; Bob only hands his block over
        List<GroupStep> plan = IdentityResetPlanner.Plan(
            new[] { Alice, Bob },
            groups,
            new HashSet<long> { Carol }
        );

        Assert.Equal(
            new[] { GroupFate.KeptForProtectedOwner, GroupFate.HandOver },
            plan.Select(step => step.Fate).ToArray()
        );
        Assert.Equal(1, IdentityResetPlanner.GroupsKept(plan));
    }

    // which identities are old enough

    private static readonly DateTime Now = new DateTime(2026, 11, 27, 12, 0, 0);

    private static IdentityRow Row(long id, ulong steamId, int daysAgo, bool online = false) =>
        new IdentityRow(id, steamId, Now.AddDays(-daysAgo), online);

    private static List<long> Old(
        IEnumerable<IdentityRow> rows,
        int days,
        bool includeNpcs = false,
        ISet<long>? protectedIds = null
    ) =>
        IdentitySelection.Inactive(
            rows,
            IdentitySelection.Cutoff(Now, days),
            includeNpcs,
            protectedIds!,
            out _
        );

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(36500)]
    public void A_number_of_days_from_one_to_36500_is_accepted(int days)
    {
        Assert.Null(IdentitySelection.DaysRefusal(days));
    }

    [Theory]
    [InlineData(36501)]
    [InlineData(100_000)]
    [InlineData(int.MaxValue)]
    public void More_than_36500_days_is_refused(int days)
    {
        Assert.Equal("Days must be at most 36500.", IdentitySelection.DaysRefusal(days));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Fewer_than_one_day_is_refused_because_every_offline_player_would_match(int days)
    {
        Assert.Equal(
            "Days must be at least 1, or every offline player would match.",
            IdentitySelection.DaysRefusal(days)
        );
    }

    [Fact]
    public void The_cutoff_goes_back_by_the_days_and_a_huge_number_of_days_does_not_fail()
    {
        Assert.Equal(Now.AddDays(-30), IdentitySelection.Cutoff(Now, 30));
        DateTime far = IdentitySelection.Cutoff(Now, int.MaxValue);
        Assert.True(far < Now.AddYears(-200));
        Assert.True(far > DateTime.MinValue);
    }

    [Fact]
    public void Only_identities_that_last_logged_in_before_the_cutoff_are_old()
    {
        IdentityRow[] rows =
        {
            Row(1, 100, daysAgo: 45),
            Row(2, 101, daysAgo: 31),
            Row(3, 102, daysAgo: 30),
            Row(4, 103, daysAgo: 5),
        };

        Assert.Equal(new long[] { 1, 2 }, Old(rows, 30));
    }

    [Fact]
    public void Players_who_are_online_are_never_old_however_long_ago_they_logged_in()
    {
        IdentityRow[] rows = { Row(1, 100, daysAgo: 400, online: true), Row(2, 101, daysAgo: 400) };

        Assert.Equal(new long[] { 2 }, Old(rows, 30));
    }

    [Fact]
    public void Identities_without_a_steam_id_are_left_out_unless_asked_for()
    {
        IdentityRow[] rows = { Row(1, 100, daysAgo: 400), Row(2, 0, daysAgo: 400) };

        Assert.Equal(new long[] { 1 }, Old(rows, 30));
        Assert.Equal(new long[] { 1, 2 }, Old(rows, 30, includeNpcs: true));
    }

    [Fact]
    public void An_online_non_player_is_still_left_out_when_non_players_are_asked_for()
    {
        IdentityRow[] rows = { Row(2, 0, daysAgo: 400, online: true) };

        Assert.Empty(Old(rows, 30, includeNpcs: true));
    }

    [Fact]
    public void Old_identities_the_caller_must_not_harm_are_skipped_and_counted()
    {
        IdentityRow[] rows =
        {
            Row(1, 100, daysAgo: 400),
            Row(2, 101, daysAgo: 400),
            Row(3, 102, daysAgo: 400),
            Row(4, 103, daysAgo: 2),
        };

        List<long> found = IdentitySelection.Inactive(
            rows,
            IdentitySelection.Cutoff(Now, 30),
            false,
            new HashSet<long> { 2, 4 },
            out int skipped
        );

        Assert.Equal(new long[] { 1, 3 }, found);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void Nothing_is_skipped_when_nobody_is_protected()
    {
        IdentityRow[] rows = { Row(1, 100, daysAgo: 400) };

        List<long> found = IdentitySelection.Inactive(
            rows,
            IdentitySelection.Cutoff(Now, 30),
            false,
            null!,
            out int skipped
        );

        Assert.Equal(new long[] { 1 }, found);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void An_identity_with_no_steam_id_is_a_non_player()
    {
        Assert.True(Row(1, 0, 1).IsNpc);
        Assert.False(Row(1, 76561198000000001UL, 1).IsNpc);
    }

    // the sandbox clean

    [Fact]
    public void The_sandbox_clean_removes_only_identities_that_own_nothing_and_are_not_in_use()
    {
        SandboxIdentity[] identities =
        {
            new SandboxIdentity(1, 100, "Owner"),
            new SandboxIdentity(2, 101, "Idle"),
            new SandboxIdentity(3, 102, "Online"),
            new SandboxIdentity(4, 0, "Trader"),
            new SandboxIdentity(5, 103, ""),
            new SandboxIdentity(6, 104, null!),
            new SandboxIdentity(7, 105, "Gone"),
        };
        HashSet<long> valid = new HashSet<long> { 1, 3 };

        List<long> remove = SandboxRules.IdentitiesToRemove(identities, valid, null!, out int skipped);

        Assert.Equal(new long[] { 2, 7 }, remove);
        Assert.Equal(0, skipped);
        Assert.Equal(new long[] { 1, 3, 4, 5, 6 }, valid.OrderBy(id => id).ToArray());
    }

    [Fact]
    public void The_sandbox_clean_keeps_identities_the_caller_must_not_harm_and_counts_them()
    {
        SandboxIdentity[] identities =
        {
            new SandboxIdentity(2, 101, "Idle"),
            new SandboxIdentity(7, 105, "Higher"),
        };
        HashSet<long> valid = new HashSet<long>();

        List<long> remove = SandboxRules.IdentitiesToRemove(
            identities,
            valid,
            new HashSet<long> { 7 },
            out int skipped
        );

        Assert.Equal(new long[] { 2 }, remove);
        Assert.Equal(1, skipped);
        Assert.Contains(7L, valid);
        Assert.DoesNotContain(2L, valid);
    }

    [Fact]
    public void The_sandbox_clean_reads_a_grid_without_physics_so_its_owner_counts_as_in_use()
    {
        Assert.True(SandboxRules.ReadsGrid(hasPhysics: false, markedForClose: false, closed: false, everyOpenGrid: true));
        Assert.False(SandboxRules.ReadsGrid(hasPhysics: false, markedForClose: false, closed: false, everyOpenGrid: false));
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void A_closing_or_closed_grid_is_never_read(bool hasPhysics, bool markedForClose, bool closed)
    {
        Assert.False(SandboxRules.ReadsGrid(hasPhysics, markedForClose, closed, everyOpenGrid: true));
        Assert.False(SandboxRules.ReadsGrid(hasPhysics, markedForClose, closed, everyOpenGrid: false));
    }

    // factions

    private static bool NeedsCleaning(
        bool everyoneIsNpc,
        bool acceptsHumans,
        long[] members,
        ISet<long> existing,
        int memberCount = 1
    ) => FactionCleanupRules.NeedsCleaning(everyoneIsNpc, acceptsHumans, members, existing.Contains, memberCount);

    [Fact]
    public void A_faction_with_a_member_whose_identity_exists_stays()
    {
        Assert.False(NeedsCleaning(false, true, new long[] { 1, 2 }, new HashSet<long> { 2 }));
    }

    [Fact]
    public void A_faction_whose_members_have_all_lost_their_identity_is_cleaned()
    {
        Assert.True(NeedsCleaning(false, true, new long[] { 1, 2 }, new HashSet<long>()));
    }

    [Fact]
    public void A_faction_without_members_is_cleaned_even_when_it_is_not_for_players()
    {
        Assert.True(NeedsCleaning(false, true, Array.Empty<long>(), new HashSet<long>()));
        Assert.True(NeedsCleaning(true, false, Array.Empty<long>(), new HashSet<long>()));
    }

    [Fact]
    public void A_faction_of_non_players_or_one_players_cannot_join_is_left_alone_while_it_has_members()
    {
        Assert.False(NeedsCleaning(true, true, new long[] { 1 }, new HashSet<long>()));
        Assert.False(NeedsCleaning(false, false, new long[] { 1 }, new HashSet<long>()));
    }

    [Fact]
    public void A_faction_needs_as_many_valid_members_as_asked_for()
    {
        HashSet<long> existing = new HashSet<long> { 1, 2, 4 };
        long[] members = { 1, 2, 3, 4 };

        Assert.False(NeedsCleaning(false, true, members, existing, memberCount: 3));
        Assert.True(NeedsCleaning(false, true, members, existing, memberCount: 4));
    }

    [Fact]
    public void A_member_count_below_one_never_cleans_a_faction()
    {
        Assert.False(NeedsCleaning(false, true, new long[] { 1 }, new HashSet<long>(), memberCount: 0));
        Assert.False(NeedsCleaning(false, true, Array.Empty<long>(), new HashSet<long>(), memberCount: 0));
    }

    [Fact]
    public void A_faction_is_emptied_with_the_founder_last()
    {
        List<long> order = FactionCleanupRules.KickOrder(new long[] { 5, 1, 9, 3 }, founderId: 1);

        Assert.Equal(new long[] { 5, 9, 3, 1 }, order);
    }

    [Fact]
    public void A_faction_whose_founder_is_no_member_is_emptied_in_member_order()
    {
        List<long> order = FactionCleanupRules.KickOrder(new long[] { 5, 9 }, founderId: 1);

        Assert.Equal(new long[] { 5, 9 }, order);
    }

    [Fact]
    public void The_founder_alone_is_kicked_and_an_empty_faction_has_nobody_to_kick()
    {
        Assert.Equal(new long[] { 1 }, FactionCleanupRules.KickOrder(new long[] { 1 }, 1));
        Assert.Empty(FactionCleanupRules.KickOrder(Array.Empty<long>(), 1));
    }
}
