using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.GameSystems;
using Sandbox.Game.World;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Groups;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class GridConversionAdminCommands : EssentialsCommandModule
{
    [Command("admin makeship", "Convert a station grid group to ships.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminMakeShip(string gridName = null)
    {
        if (
            !TryResolveConversionGroup(
                gridName,
                out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                out string error
            )
        )
            return error;

        // A station turned into a ship can drift, be rammed and be stolen: harm to its owners
        List<MyCubeGrid> stations = GetConversionGrids(group).Where(grid => grid.IsStatic).ToList();
        string refusal = RankProtection.IdentitiesRefusal(
            Context.Caller,
            RankProtectionTargets.OwnersOf(stations),
            "make a ship of a station owned by"
        );
        if (refusal != null)
            return refusal;

        int converted = 0;
        int refused = 0;
        foreach (MyCubeGrid grid in stations)
        {
            if (GridConversion.ToShip(grid))
                converted++;
            else
                refused++;
        }

        return converted + refused == 0
            ? "No station grids found in the target group."
            : ShipConversionReply(converted, refused);
    }

    private static string ShipConversionReply(int converted, int refused)
    {
        string reply = converted > 0 ? Inv($"Converting {converted:#,##0} grid(s) to ships.") : "";
        if (refused > 0)
            reply +=
                Inv($" The game refused to convert {refused:#,##0} grid(s) to ships, for example stations in voxels.");
        return reply.TrimStart();
    }

    [Command("admin makestation", "Convert a ship grid group to stations.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminMakeStation(string gridName = null)
    {
        if (
            !TryResolveConversionGroup(
                gridName,
                out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                out string error
            )
        )
            return error;

        // A ship turned into a station stops dead and can never move again: harm to its owners
        List<MyCubeGrid> ships = GetConversionGrids(group).Where(grid => !grid.IsStatic).ToList();
        string refusal = RankProtection.IdentitiesRefusal(
            Context.Caller,
            RankProtectionTargets.OwnersOf(ships),
            "make a station of a ship owned by"
        );
        if (refusal != null)
            return refusal;

        int converted = 0;
        foreach (MyCubeGrid grid in ships)
        {
            grid.Physics?.ClearSpeed();
            GridConversion.ToStation(grid, Context.Caller.SteamId);
            converted++;
        }

        return converted == 0
            ? "No ship grids found in the target group."
            : Inv($"Converting {converted:#,##0} grid(s) to stations.");
    }

    [Command("convert", "Toggle the looked-at grid group between ship and station.")]
    [Permission(MyPromoteLevel.None)]
    public string ConvertGridGroup()
    {
        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
            return "Only players can use this command.";

        MyCharacter character = GetCallerCharacter("Only players can use this command.");
        if (character == null)
            return null;

        if (
            MyGravityProviderSystem.IsPositionInNaturalGravity(character.PositionComp.GetPosition())
        )
            return "You cannot use this command in natural gravity.";

        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups =
            GridGroupFinder.FindLookAtGridGroup(character);
        if (
            !TryGetSingleGroup(
                groups,
                out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                out string error
            )
        )
            return error;

        List<MyCubeGrid> grids = GetConversionGrids(group).ToList();
        if (grids.Count == 0)
            return "Could not find usable grids in the target group.";

        if (!TryValidateGridAccess(Context.Caller.IdentityId, grids, out _, out _, out error))
            return error;

        bool hasStatic = grids.Exists(grid => grid.IsStatic);
        bool hasDynamic = grids.Exists(grid => !grid.IsStatic);
        if (hasStatic && hasDynamic)
            return "Target grid group has mixed ship/station state. Use admin makeship or admin makestation to force it.";

        if (hasStatic)
        {
            int converted = grids.Count(GridConversion.ToShip);
            return ShipConversionReply(converted, grids.Count - converted);
        }

        if (grids.Exists(grid => grid.GridSizeEnum == MyCubeSize.Small))
            return "Small grids cannot be converted to stations.";

        MyCubeGrid fastGrid = grids.Find(grid =>
            grid.Physics != null && grid.Physics.Speed > 10f
        );
        if (fastGrid != null)
            return $"{fastGrid.DisplayName} is moving too fast to convert.";

        foreach (MyCubeGrid grid in grids)
        {
            grid.Physics?.Clear();
            grid.Physics?.ClearSpeed();
            GridConversion.ToStation(grid, Context.Caller.SteamId);
        }

        return Inv($"Converting {grids.Count:#,##0} grid(s) to stations.");
    }

    [Command("admin rename", "Rename a grid without ownership checks.")]
    [Permission(MyPromoteLevel.Admin)]
    public void AdminRenameGrid(string gridName, params string[] newNameWords)
    {
        string newName = JoinWith(' ', newNameWords ?? Array.Empty<string>()).Trim();
        if (string.IsNullOrWhiteSpace(gridName) || string.IsNullOrWhiteSpace(newName))
        {
            Context.Respond("Usage: !ess admin rename <gridName> <newName>");
            return;
        }

        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups =
            GridGroupFinder.FindGridGroup(gridName);
        if (
            !TryGetSingleGroup(
                groups,
                out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                out string error
            )
        )
        {
            Context.Respond(error);
            return;
        }

        MyCubeGrid grid = GetConversionGrids(group).FirstOrDefault();
        if (grid == null)
        {
            Context.Respond("Could not find a usable grid.");
            return;
        }

        string oldName = grid.DisplayName;
        grid.ChangeDisplayNameRequest(newName);
        Context.Respond($"Renaming {oldName} to {newName}. You may need to relog to see changes.");
    }

    [Command("gridtype", "Report whether the target grid group is ships or stations.")]
    [Permission(MyPromoteLevel.None)]
    public string GridType(string gridName = null)
    {
        if (
            !TryResolveConversionGroup(
                gridName,
                out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                out string error
            )
        )
            return error;

        StringBuilder sb = new StringBuilder();
        foreach (MyCubeGrid grid in GetConversionGrids(group).OrderBy(grid => grid.DisplayName, StringComparer.OrdinalIgnoreCase))
            sb.AppendLine(Inv($"{grid.DisplayName}: {(grid.IsStatic ? "STATION" : "SHIP")}"));

        return sb.Length == 0 ? "Could not find usable grids in the target group." : sb.ToString();
    }

    private bool TryResolveConversionGroup(
        string gridName,
        out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
        out string error
    )
    {
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups;
        if (string.IsNullOrWhiteSpace(gridName))
        {
            MyCharacter character = GetCallerCharacter("Console has to input a grid name.");
            if (character == null)
            {
                group = null;
                error = null;
                return false;
            }

            groups = GridGroupFinder.FindLookAtGridGroup(character);
        }
        else
        {
            groups = GridGroupFinder.FindGridGroup(gridName);
        }

        return TryGetSingleGroup(groups, out group, out error);
    }

}
