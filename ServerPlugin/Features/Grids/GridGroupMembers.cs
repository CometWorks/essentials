using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// Reads the game for the grids that belong together, and for the blocks a power command
/// switches. Needs a running game, so the unit tests do not cover it.
/// </summary>
internal static class GridGroupMembers
{
    /// <summary>
    /// The grids of the group the grid belongs to for the given link type, the grid itself
    /// included. A grid without physics or one that is closing is left out.
    /// </summary>
    /// <param name="grid">A grid of the group.</param>
    /// <param name="linkType">Mechanical: rotors, hinges and pistons. Physical: connectors too.</param>
    internal static List<MyCubeGrid> Of(MyCubeGrid grid, GridLinkTypeEnum linkType)
    {
        List<MyCubeGrid> nodes = new List<MyCubeGrid>();
        MyCubeGridGroups.Static.GetGroups(linkType).GetGroupNodes(grid, nodes);
        return nodes.Where(member => member != null && member.Physics != null && !member.MarkedForClose).ToList();
    }

    /// <summary>
    /// The ship the grid belongs to: the grid itself and everything attached to it by rotors, hinges
    /// and pistons. Grids docked by connectors are separate ships and are not part of it. A grid
    /// that is closing is left out, a grid without physics is kept.
    /// </summary>
    /// <param name="grid">A grid of the ship.</param>
    internal static List<MyCubeGrid> MechanicalGroupOf(MyCubeGrid grid)
    {
        List<MyCubeGrid> nodes = new List<MyCubeGrid>();
        MyCubeGridGroups.Static.GetGroups(GridLinkTypeEnum.Mechanical).GetGroupNodes(grid, nodes);
        List<MyCubeGrid> members = nodes.Where(member => member != null && !member.MarkedForClose).ToList();
        if (!members.Contains(grid))
            members.Add(grid);

        return members;
    }

    /// <summary>The link type that a command with an includeConnectorDocked option acts on.</summary>
    /// <param name="scope">What the decision rules chose.</param>
    internal static GridLinkTypeEnum LinkTypeOf(GridMoveScope scope) =>
        scope == GridMoveScope.Physical ? GridLinkTypeEnum.Physical : GridLinkTypeEnum.Mechanical;

    /// <summary>
    /// True for any block that produces electricity, modded and newer power blocks included: it
    /// has a resource source for electricity.
    /// </summary>
    /// <param name="block">The block to look at.</param>
    internal static bool ProducesPower(MyFunctionalBlock block)
    {
        MyResourceSourceComponent source = block.Components?.Get<MyResourceSourceComponent>();
        return source != null
            && source.ResourceTypes.Contains(MyResourceDistributorComponent.ElectricityId);
    }
}
