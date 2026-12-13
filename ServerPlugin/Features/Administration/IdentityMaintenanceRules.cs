using System;
using System.Collections.Generic;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// The blocks of one group of grids that belong to somebody, counted per owner. The owner of
/// the group is the identity that owns the most blocks across all its grids and, among equals,
/// the one with the lowest identity id: the rule of MajorityOwner of OwnerRules in the grid
/// features, which the cleanup conditions use, so a ship has one owner everywhere. An identity
/// counts as an owner as soon as it owns any block. Built from the game's blocks by
/// <see cref="IdentityMaintenanceCommands"/>; everything decided from it runs without a game.
/// </summary>
internal sealed class OwnerTally
{
    private readonly List<long> owners = new List<long>();
    private readonly Dictionary<long, int> blocks = new Dictionary<long, int>();

    /// <summary>Creates the tally of a group made of this many grids.</summary>
    /// <param name="gridCount">How many grids the group has.</param>
    internal OwnerTally(int gridCount)
    {
        GridCount = gridCount;
    }

    /// <summary>How many grids the group has.</summary>
    internal int GridCount { get; }

    /// <summary>Every identity that owns a block, in the order the blocks were added.</summary>
    internal IReadOnlyList<long> Owners => owners;

    /// <summary>True when the identity owns at least one block of the group.</summary>
    /// <param name="identityId">The identity to look for.</param>
    internal bool Owns(long identityId) => blocks.ContainsKey(identityId);

    /// <summary>Counts one block. A block nobody owns (owner 0) is not counted.</summary>
    /// <param name="ownerId">The identity that owns the block, or 0.</param>
    internal void Add(long ownerId)
    {
        if (ownerId == 0)
            return;

        if (blocks.TryGetValue(ownerId, out int count))
        {
            blocks[ownerId] = count + 1;
            return;
        }

        owners.Add(ownerId);
        blocks[ownerId] = 1;
    }

    /// <summary>
    /// The identity with the most blocks, or 0 when nobody owns a block. A tie goes to the lowest
    /// identity id, so the answer never depends on the order the game lists blocks in.
    /// </summary>
    /// <param name="counts">
    /// Chooses which owners may win, for example only those whose identity still exists; null
    /// lets every owner win.
    /// </param>
    internal long Majority(Func<long, bool> counts = null)
    {
        long best = 0;
        int bestCount = 0;
        foreach (long owner in owners)
        {
            if (counts != null && !counts(owner))
                continue;

            int count = blocks[owner];
            if (count > bestCount || (count == bestCount && owner < best))
            {
                best = owner;
                bestCount = count;
            }
        }

        return best;
    }
}

/// <summary>What happens to one group of grids when an identity is reset.</summary>
internal enum GroupFate
{
    /// <summary>The identity is the owner of the group: every grid of it is deleted.</summary>
    Delete,

    /// <summary>Somebody else owns the group: the identity's blocks go to that owner.</summary>
    HandOver,

    /// <summary>
    /// The identity is the owner of the group, but an identity the caller must not harm owns
    /// blocks on it too, so it is left as it is.
    /// </summary>
    KeptForProtectedOwner,
}

/// <summary>One thing the reset of an identity does to one group of grids.</summary>
internal sealed class GroupStep
{
    internal GroupStep(long identityId, int groupIndex, GroupFate fate, long newOwner)
    {
        IdentityId = identityId;
        GroupIndex = groupIndex;
        Fate = fate;
        NewOwner = newOwner;
    }

    /// <summary>The identity being reset.</summary>
    internal long IdentityId { get; }

    /// <summary>The position of the group in the list the plan was made from.</summary>
    internal int GroupIndex { get; }

    /// <summary>What happens to the group.</summary>
    internal GroupFate Fate { get; }

    /// <summary>The identity that receives the blocks for <see cref="GroupFate.HandOver"/>, else 0.</summary>
    internal long NewOwner { get; }
}

/// <summary>
/// Decides, for the identities a clean, clear or purge returns to a brand-new state, what happens
/// to every group of grids they own blocks on. The groups are tallied once, so a command over
/// many identities does not look at every block again for each of them.
/// </summary>
internal static class IdentityResetPlanner
{
    /// <summary>
    /// The steps, in the order the identities and groups are given. A group an earlier step
    /// deleted is not touched again. Groups an identity owns no block on are not in the plan.
    /// </summary>
    /// <param name="identityIds">The identities being reset.</param>
    /// <param name="groups">The tally of every group of grids in the world.</param>
    /// <param name="protectedIds">
    /// Identities the caller must not harm; a group they co-own is not deleted. May be null.
    /// </param>
    internal static List<GroupStep> Plan(
        IReadOnlyList<long> identityIds,
        IReadOnlyList<OwnerTally> groups,
        ISet<long> protectedIds
    )
    {
        List<GroupStep> steps = new List<GroupStep>();
        HashSet<int> deleted = new HashSet<int>();
        foreach (long identityId in identityIds)
        {
            for (int index = 0; index < groups.Count; index++)
            {
                OwnerTally group = groups[index];
                if (deleted.Contains(index) || !group.Owns(identityId))
                    continue;

                long majority = group.Majority();
                if (majority != identityId)
                {
                    steps.Add(new GroupStep(identityId, index, GroupFate.HandOver, majority));
                    continue;
                }

                if (HasProtectedCoOwner(group, identityId, protectedIds))
                {
                    steps.Add(new GroupStep(identityId, index, GroupFate.KeptForProtectedOwner, 0));
                    continue;
                }

                deleted.Add(index);
                steps.Add(new GroupStep(identityId, index, GroupFate.Delete, 0));
            }
        }

        return steps;
    }

    /// <summary>How many grids the steps delete in all.</summary>
    /// <param name="steps">The steps of a plan.</param>
    /// <param name="groups">The groups the plan was made from.</param>
    internal static int GridsDeleted(IEnumerable<GroupStep> steps, IReadOnlyList<OwnerTally> groups)
    {
        int grids = 0;
        foreach (GroupStep step in steps)
        {
            if (step.Fate == GroupFate.Delete)
                grids += groups[step.GroupIndex].GridCount;
        }

        return grids;
    }

    /// <summary>How many different groups the steps leave alone because of a protected co-owner.</summary>
    /// <param name="steps">The steps of a plan.</param>
    internal static int GroupsKept(IEnumerable<GroupStep> steps)
    {
        HashSet<int> kept = new HashSet<int>();
        foreach (GroupStep step in steps)
        {
            if (step.Fate == GroupFate.KeptForProtectedOwner)
                kept.Add(step.GroupIndex);
        }

        return kept.Count;
    }

    private static bool HasProtectedCoOwner(OwnerTally group, long identityId, ISet<long> protectedIds)
    {
        if (protectedIds == null || protectedIds.Count == 0)
            return false;

        foreach (long owner in group.Owners)
        {
            if (owner != identityId && protectedIds.Contains(owner))
                return true;
        }

        return false;
    }
}

/// <summary>One identity of the server as a clean or purge sees it.</summary>
internal readonly struct IdentityRow
{
    internal IdentityRow(long identityId, ulong steamId, DateTime lastLogin, bool isOnline)
    {
        IdentityId = identityId;
        SteamId = steamId;
        LastLogin = lastLogin;
        IsOnline = isOnline;
    }

    internal long IdentityId { get; }

    /// <summary>The Steam id, 0 for an identity that has none.</summary>
    internal ulong SteamId { get; }

    /// <summary>When the identity last logged in, as local time.</summary>
    internal DateTime LastLogin { get; }

    internal bool IsOnline { get; }

    /// <summary>A non-player identity: one that exists and has no Steam id.</summary>
    internal bool IsNpc => SteamId == 0;
}

/// <summary>Which identities a clean or a purge acts on.</summary>
internal static class IdentitySelection
{
    /// <summary>The fewest days of absence a clean or purge accepts.</summary>
    internal const int MinimumDays = 1;

    /// <summary>The most days of absence a clean or purge accepts: 100 years, older than any identity.</summary>
    internal const int MaximumAcceptedDays = 36_500;

    /// <summary>
    /// The reply that refuses a number of days that would match every offline player or that is
    /// beyond any identity's age, or null when the number is fine.
    /// </summary>
    /// <param name="days">The days typed.</param>
    internal static string DaysRefusal(int days)
    {
        if (days < MinimumDays)
            return "Days must be at least 1, or every offline player would match.";

        return days > MaximumAcceptedDays ? "Days must be at most 36500." : null;
    }

    /// <summary>The most days a cutoff goes back; more would pass the earliest time a date holds.</summary>
    internal const int MaximumDays = 100_000;

    /// <summary>
    /// The time before which an identity counts as old: this many days before now. A number of
    /// days too large for a date is cut to <see cref="MaximumDays"/>, which is older than any
    /// identity.
    /// </summary>
    /// <param name="nowLocal">The current local time.</param>
    /// <param name="days">How many days of absence make an identity old.</param>
    internal static DateTime Cutoff(DateTime nowLocal, int days) =>
        nowLocal - TimeSpan.FromDays(Math.Min(days, MaximumDays));

    /// <summary>
    /// The identities that have not logged in since the cutoff, that are not online, that are not
    /// non-player identities unless asked for, and that the caller may harm.
    /// </summary>
    /// <param name="rows">Every identity of the server.</param>
    /// <param name="cutoff">The identities that last logged in before this time are old.</param>
    /// <param name="includeNpcs">True to include identities that have no Steam id.</param>
    /// <param name="protectedIds">Identities the caller must not harm; they are left out. May be null.</param>
    /// <param name="skippedProtected">How many old identities were left out for that reason.</param>
    internal static List<long> Inactive(
        IEnumerable<IdentityRow> rows,
        DateTime cutoff,
        bool includeNpcs,
        ISet<long> protectedIds,
        out int skippedProtected
    )
    {
        skippedProtected = 0;
        List<long> found = new List<long>();
        foreach (IdentityRow row in rows)
        {
            if (row.LastLogin >= cutoff || row.IsOnline || (row.IsNpc && !includeNpcs))
                continue;

            if (protectedIds != null && protectedIds.Contains(row.IdentityId))
            {
                skippedProtected++;
                continue;
            }

            found.Add(row.IdentityId);
        }

        return found;
    }
}

/// <summary>One identity of the server as the sandbox clean sees it.</summary>
internal readonly struct SandboxIdentity
{
    internal SandboxIdentity(long identityId, ulong steamId, string name)
    {
        IdentityId = identityId;
        SteamId = steamId;
        Name = name;
    }

    internal long IdentityId { get; }

    internal ulong SteamId { get; }

    internal string Name { get; }
}

/// <summary>What the sandbox clean removes and what it leaves to the players.</summary>
internal static class SandboxRules
{
    /// <summary>
    /// The identities that own nothing and are not in use, which the sandbox clean removes. An
    /// identity with no Steam id or no name, one that is online or owns a block, and one the
    /// caller must not harm is kept; those are added to the valid set, which the later cleaning
    /// of reputations and GPS markers keeps.
    /// </summary>
    /// <param name="identities">Every identity of the server.</param>
    /// <param name="validIdentities">
    /// The identities that own a block or are online; this set gets the kept ones added.
    /// </param>
    /// <param name="protectedIds">Identities the caller must not harm. May be null.</param>
    /// <param name="skippedProtected">How many otherwise removable identities were kept for that reason.</param>
    internal static List<long> IdentitiesToRemove(
        IEnumerable<SandboxIdentity> identities,
        HashSet<long> validIdentities,
        ISet<long> protectedIds,
        out int skippedProtected
    )
    {
        skippedProtected = 0;
        List<long> remove = new List<long>();
        foreach (SandboxIdentity identity in identities)
        {
            if (identity.SteamId == 0 || string.IsNullOrEmpty(identity.Name))
            {
                validIdentities.Add(identity.IdentityId);
                continue;
            }

            if (validIdentities.Contains(identity.IdentityId))
                continue;

            if (protectedIds != null && protectedIds.Contains(identity.IdentityId))
            {
                validIdentities.Add(identity.IdentityId);
                skippedProtected++;
                continue;
            }

            remove.Add(identity.IdentityId);
        }

        return remove;
    }

    /// <summary>
    /// Whether a scan of the world's grids reads the grid. A grid that is closing or closed is
    /// never read. A grid without physics (for example a concealed one) is read only when the scan
    /// covers every open grid, as the sandbox clean does so that an identity whose only blocks sit
    /// on it counts as owning something; scans that delete grids keep to grids with physics.
    /// </summary>
    /// <param name="hasPhysics">Whether the grid has physics.</param>
    /// <param name="markedForClose">Whether the grid is about to close.</param>
    /// <param name="closed">Whether the grid is closed.</param>
    /// <param name="everyOpenGrid">True to read grids without physics too.</param>
    internal static bool ReadsGrid(bool hasPhysics, bool markedForClose, bool closed, bool everyOpenGrid) =>
        !markedForClose && !closed && (hasPhysics || everyOpenGrid);

    /// <summary>
    /// The identity that takes over the blocks of removed identities on one group of grids: the
    /// owner with the most functional blocks among the identities that still exist, or 0 when
    /// none does, which leaves the blocks to nobody.
    /// </summary>
    /// <param name="group">The tally of the group.</param>
    /// <param name="hasIdentity">Whether an identity still exists.</param>
    internal static long NewOwnerOf(OwnerTally group, Func<long, bool> hasIdentity) =>
        group.Majority(hasIdentity);
}

/// <summary>Which factions a cleanup removes and in what order a faction is emptied.</summary>
internal static class FactionCleanupRules
{
    /// <summary>
    /// True when a faction has fewer valid members than asked for. A member is valid when its
    /// identity exists. A faction of non-players or one that does not take humans is left alone,
    /// unless it has no members at all.
    /// </summary>
    /// <param name="everyoneIsNpc">True when every member is a non-player.</param>
    /// <param name="acceptsHumans">True when players can join the faction.</param>
    /// <param name="memberIds">The members of the faction.</param>
    /// <param name="hasIdentity">Whether an identity exists.</param>
    /// <param name="memberCount">How many valid members a faction needs to stay.</param>
    internal static bool NeedsCleaning(
        bool everyoneIsNpc,
        bool acceptsHumans,
        IReadOnlyCollection<long> memberIds,
        Func<long, bool> hasIdentity,
        int memberCount
    )
    {
        if ((everyoneIsNpc || !acceptsHumans) && memberIds.Count != 0)
            return false;

        int valid = 0;
        foreach (long member in memberIds)
        {
            if (!hasIdentity(member))
                continue;

            valid++;
            if (valid >= memberCount)
                break;
        }

        return valid < memberCount;
    }

    /// <summary>
    /// The order members are kicked in before a faction is removed: everyone but the founder, then
    /// the founder, so the faction always has a founder while other members remain.
    /// </summary>
    /// <param name="memberIds">The members of the faction.</param>
    /// <param name="founderId">The founder of the faction.</param>
    internal static List<long> KickOrder(IEnumerable<long> memberIds, long founderId)
    {
        List<long> order = new List<long>();
        bool founderIsMember = false;
        foreach (long member in memberIds)
        {
            if (member == founderId)
                founderIsMember = true;
            else
                order.Add(member);
        }

        if (founderIsMember)
            order.Add(founderId);

        return order;
    }
}
