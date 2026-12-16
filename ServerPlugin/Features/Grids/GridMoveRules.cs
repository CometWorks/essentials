using System.Collections.Generic;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

/// <summary>Which grids a move or a power command acts on.</summary>
internal enum GridMoveScope
{
    /// <summary>The grid and what is attached to it by rotors, hinges and pistons.</summary>
    Mechanical,

    /// <summary>The mechanical group and every grid docked to it by connectors.</summary>
    Physical,

    /// <summary>The grid is docked by connectors and the caller did not ask to move the dock too.</summary>
    RefusedDocked,
}

/// <summary>
/// The decisions of the commands that act on a grid together with what is attached to it, over
/// plain numbers and ids, so the unit tests cover them without a game.
/// </summary>
internal static class GridMoveRules
{
    /// <summary>
    /// Which grids a teleport moves. The game moves the whole physical group, connector docks
    /// included, so a grid docked by connectors is refused unless the caller asked for the dock
    /// to move with it.
    /// </summary>
    /// <param name="mechanicalCount">How many grids the mechanical group holds.</param>
    /// <param name="physicalCount">How many grids the physical group holds.</param>
    /// <param name="includeConnectorDocked">True when the caller asked to move the docked grids too.</param>
    internal static GridMoveScope TeleportScope(
        int mechanicalCount,
        int physicalCount,
        bool includeConnectorDocked
    )
    {
        if (includeConnectorDocked)
            return GridMoveScope.Physical;

        return physicalCount > mechanicalCount
            ? GridMoveScope.RefusedDocked
            : GridMoveScope.Mechanical;
    }

    /// <summary>
    /// The group a power command switches: connector-docked grids only when asked for.
    /// </summary>
    /// <param name="includeConnectorDocked">True when the caller asked to include the docked grids.</param>
    internal static GridMoveScope PowerScope(bool includeConnectorDocked) =>
        includeConnectorDocked ? GridMoveScope.Physical : GridMoveScope.Mechanical;

    /// <summary>
    /// True when the destination is one of the grids being moved: a grid cannot be moved next to
    /// itself, or next to something that moves with it.
    /// </summary>
    /// <param name="destinationId">The entity id of the destination, or of the grid it is a part of.</param>
    /// <param name="movedIds">The entity ids of the grids being moved.</param>
    internal static bool DestinationIsMoved(long destinationId, IEnumerable<long> movedIds)
    {
        if (movedIds == null)
            return false;

        foreach (long id in movedIds)
        {
            if (id == destinationId)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The prompt of a grid delete that waits for a second run: it names how many grids go, since
    /// the ship's rotor, hinge and piston subgrids are deleted with it.
    /// </summary>
    /// <param name="name">The name of the grid the command was given.</param>
    /// <param name="entityId">The entity id of that grid.</param>
    /// <param name="gridCount">How many grids the ship holds.</param>
    internal static string DeletePrompt(string name, long entityId, int gridCount)
    {
        const string confirm = " Run the same command again within 30 seconds to confirm.";
        return gridCount > 1
            ? Inv($"This will delete {gridCount:#,##0} grid(s): '{name}' ({entityId}) and everything attached to it by rotors, hinges and pistons.")
                + confirm
            : Inv($"This will delete {gridCount:#,##0} grid(s): '{name}' ({entityId}).") + confirm;
    }

    /// <summary>The reply of a grid delete.</summary>
    /// <param name="name">The name of the grid the command was given.</param>
    /// <param name="gridCount">How many grids were deleted.</param>
    internal static string DeleteReply(string name, int gridCount) =>
        Inv($"Entity '{name}' deleted ({gridCount:#,##0} grid(s)).");

    /// <summary>
    /// The reply of a change of owner: how many grids of the ship changed hands.
    /// </summary>
    /// <param name="name">The name of the grid the command was given.</param>
    /// <param name="gridCount">How many grids changed owner.</param>
    /// <param name="identityId">The identity that owns them now; 0 for nobody.</param>
    internal static string SetOwnerReply(string name, int gridCount, long identityId) =>
        Inv($"Transferred ownership of {name} ({gridCount:#,##0} grid(s)) to {identityId}");

    /// <summary>
    /// The reply of a conversion to stations. Only grids that ended up as stations count; the
    /// others were refused by the game (still moving, a safe zone that forbids it, and the like)
    /// and are named as such, never counted as converted.
    /// </summary>
    /// <param name="converted">How many grids are stations after the command.</param>
    /// <param name="attempted">How many grids the command tried to convert.</param>
    internal static string ConversionReply(int converted, int attempted)
    {
        string text = Inv($"Converted {converted:#,##0} large grid(s) to stations.");
        return converted < attempted
            ? text + Inv($" {attempted - converted:#,##0} grid(s) could not be converted.")
            : text;
    }
}
