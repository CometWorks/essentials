using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The one place that asks the game who owns a group of grids and what kind of owner that is. The
/// cleanup conditions hasownertype and ownedby, and any other cleanup or blocks code that needs to
/// know whether an owner is an NPC, go through here. The decisions themselves are in
/// <see cref="OwnerRules"/>, which the unit tests cover; this class only reads the game, so it
/// has no tests.
/// <para>
/// The owner of a group is the identity that owns the most functional blocks across all its grids,
/// the lowest identity id among equals. That is not the first entry of the grid's BigOwners:
/// BigOwners lists every identity that ties for the most blocks in no useful order, and is empty
/// when no functional block is owned. An NPC is an identity that exists and has no Steam id: NPC identities have no
/// player mapping, so their Steam id is 0, while a deleted identity also reads 0 and is therefore
/// checked for existence first.
/// </para>
/// </summary>
internal static class GridOwnership
{
    /// <summary>What the owner rules ask about an identity, answered by the running game.</summary>
    public static readonly IdentityFacts Facts = new IdentityFacts(
        identityId => MySession.Static.Players.HasIdentity(identityId),
        identityId => MySession.Static.Players.TryGetSteamId(identityId),
        IsPirate
    );

    /// <summary>The pirate identity, or a member of the pirate faction, however many members it has.</summary>
    public static bool IsPirate(long identityId)
    {
        long pirates = MyPirateAntennas.GetPiratesId();
        if (identityId == pirates)
            return true;

        IMyFaction faction = MySession.Static.Factions.GetPlayerFaction(pirates);
        return faction != null && faction.Members.ContainsKey(identityId);
    }

    /// <summary>An identity that exists and has no Steam id. An identity that was deleted is not an NPC.</summary>
    public static bool IsNpcIdentity(long identityId) => Facts.IsNpc(identityId);

    /// <summary>The owner of every functional block of the grids, one entry per block; unowned blocks are left out.</summary>
    public static IEnumerable<long> BlockOwners(IEnumerable<MyCubeGrid> grids)
    {
        List<long> owners = new List<long>();
        foreach (MyCubeGrid grid in grids)
        {
            foreach (MyCubeBlock block in grid.GetFatBlocks())
            {
                if (block.IDModule == null)
                    continue;

                long owner = block.IDModule.Owner;
                if (owner != 0)
                    owners.Add(owner);
            }
        }

        return owners;
    }

    /// <summary>The identity owning the most functional blocks across the grids, 0 when none is owned.</summary>
    public static long MajorityOwner(IEnumerable<MyCubeGrid> grids) =>
        OwnerRules.MajorityOwner(BlockOwners(grids));

    /// <summary>Every identity that owns a functional block of the grids.</summary>
    public static HashSet<long> AllOwners(IEnumerable<MyCubeGrid> grids) =>
        new HashSet<long>(BlockOwners(grids));

    /// <summary>hasownertype: whether the majority owner of the grids is of the type (npc, nobody, player or pirates).</summary>
    public static bool MajorityOwnerIs(IEnumerable<MyCubeGrid> grids, string keyword) =>
        OwnerRules.IdentityIsOfType(keyword, MajorityOwner(grids), Facts);

    /// <summary>ownedby: whether any block of the grids belongs to the owner the filter names.</summary>
    public static bool AnyBlockOwnedBy(IEnumerable<MyCubeGrid> grids, OwnerFilter filter) =>
        OwnerRules.AnyOwnerMatches(filter, AllOwners(grids), Facts);
}
