using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using VRage.Groups;
using VRage.ModAPI;

namespace ServerPlugin.Features.Support;

/// <summary>
/// Reads the game for the identities a command acts on without being given them by name: who owns
/// a grid and who sits in it. The identities go to <see cref="RankProtection"/>, which holds the
/// rule. Everything here needs a running game, so it is not covered by the unit tests.
/// </summary>
internal static class RankProtectionTargets
{
    /// <summary>Every identity that owns a block on any of the grids, the main owner first.</summary>
    internal static IEnumerable<long> OwnersOf(IEnumerable<MyCubeGrid> grids)
    {
        foreach (MyCubeGrid grid in grids)
        {
            if (grid == null)
                continue;

            if (grid.BigOwners != null)
            {
                foreach (long owner in grid.BigOwners)
                    yield return owner;
            }

            if (grid.SmallOwners != null)
            {
                foreach (long owner in grid.SmallOwners)
                    yield return owner;
            }
        }
    }

    /// <summary>The identity of every character who sits in a seat of any of the grids.</summary>
    internal static IEnumerable<long> PeopleAboard(IEnumerable<MyCubeGrid> grids)
    {
        foreach (MyCubeGrid grid in grids)
        {
            if (grid == null)
                continue;

            foreach (MyShipController controller in grid.GetFatBlocks().OfType<MyShipController>())
            {
                MyCharacter pilot = controller.Pilot;
                if (pilot != null)
                    yield return pilot.GetPlayerIdentityId();
            }
        }
    }

    /// <summary>
    /// The grids of the list that the caller may act on. A grid is left out, and counted in
    /// <paramref name="skipped"/>, when an owner or an occupant of it, or of a grid linked to it,
    /// is a player whose rank is the same as or higher than the caller's: deleting, cutting or
    /// converting one part of a linked group harms whoever owns the rest. The console is never
    /// held back, and neither is a caller acting on their own grids.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="grids">The grids the command would act on.</param>
    /// <param name="skipped">How many of them were left out.</param>
    internal static List<MyCubeGrid> WithoutProtectedGrids(
        CommandCaller caller,
        IEnumerable<MyCubeGrid> grids,
        out int skipped
    )
    {
        List<MyCubeGrid> wanted = grids.Where(grid => grid != null).ToList();
        skipped = 0;
        if (caller.IsConsole || wanted.Count == 0)
            return wanted;

        Dictionary<long, List<MyCubeGrid>> linked = new Dictionary<long, List<MyCubeGrid>>();
        Dictionary<long, HashSet<long>> identitiesOfGrid = new Dictionary<long, HashSet<long>>();
        foreach (MyCubeGrid grid in wanted)
        {
            List<MyCubeGrid> members = new List<MyCubeGrid> { grid };
            MyGroups<MyCubeGrid, MyGridLogicalGroupData>.Group group =
                MyCubeGridGroups.Static.Logical.GetGroup(grid);
            if (group != null)
            {
                members.AddRange(
                    group
                        .Nodes.Select(node => node.NodeData)
                        .Where(member => member != null && member != grid)
                );
            }

            linked[grid.EntityId] = members;
            foreach (MyCubeGrid member in members)
            {
                if (identitiesOfGrid.ContainsKey(member.EntityId))
                    continue;

                MyCubeGrid[] single = { member };
                identitiesOfGrid[member.EntityId] = new HashSet<long>(
                    OwnersOf(single).Concat(PeopleAboard(single))
                );
            }
        }

        HashSet<long> protectedIds = RankProtection.ProtectedIdentities(
            caller,
            identitiesOfGrid.Values.SelectMany(identities => identities)
        );
        if (protectedIds.Count == 0)
            return wanted;

        List<MyCubeGrid> allowed = new List<MyCubeGrid>();
        foreach (MyCubeGrid grid in wanted)
        {
            if (linked[grid.EntityId].Exists(member => identitiesOfGrid[member.EntityId].Overlaps(protectedIds)))
                skipped++;
            else
                allowed.Add(grid);
        }

        return allowed;
    }

    /// <summary>
    /// The identities a move or a kill of the entity lands on: a character is its own player, a
    /// seat is its pilot, a grid is everyone sitting in it; any other entity holds nobody.
    /// </summary>
    internal static IEnumerable<long> PeopleOn(IMyEntity entity)
    {
        switch (entity)
        {
            case MyCharacter character:
                return new[] { character.GetPlayerIdentityId() };
            case MyShipController controller:
                return controller.Pilot == null
                    ? Array.Empty<long>()
                    : new[] { controller.Pilot.GetPlayerIdentityId() };
            case MyCubeGrid grid:
                return PeopleAboard(new[] { grid });
            default:
                return Array.Empty<long>();
        }
    }
}
