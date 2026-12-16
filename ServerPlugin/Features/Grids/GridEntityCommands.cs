using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PluginSdk.Clustering;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using ServerPlugin;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Groups;
using VRage.ModAPI;
using VRageMath;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class GridEntityCommands : EssentialsCommandModule
{
    [Command("admin entities find", "Find entities with matching text in their name.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public string EntitiesFind(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Usage: !ess admin entities find <name>";

        List<KeyValuePair<string, long>> matches = MyEntities
            .GetEntities()
            .Cast<IMyEntity>()
            .Select(entity => new KeyValuePair<string, long>(MatchingName(entity, name), entity.EntityId))
            .Where(match => match.Key != null)
            .OrderBy(match => match.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (matches.Count == 0)
            return $"Found 0 entities matching '{name}'.";

        StringBuilder sb = new StringBuilder();
        sb.AppendLine(Inv($"Found {matches.Count:#,##0} entities:"));
        foreach (KeyValuePair<string, long> match in matches)
            sb.AppendLine(Inv($"{match.Key} ({match.Value})"));

        return sb.ToString();
    }

    [Command("admin entities stop", "Stop an entity from moving.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void EntitiesStop(string entityName)
    {
        if (!TryResolveEntity(entityName, out IMyEntity entity))
            return;

        if (entity.Physics == null)
        {
            Context.Respond($"Entity '{EntityDisplayName(entity)}' has no physics to stop.");
            return;
        }

        entity.Physics.ClearSpeed();
        Context.Respond($"Entity '{EntityDisplayName(entity)}' stopped.");
    }

    [Command("admin entities delete", "Delete an entity after confirmation.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void EntitiesDelete(string entityName)
    {
        if (!TryResolveEntity(entityName, out IMyEntity entity))
            return;

        if (entity is IMyCharacter)
        {
            Context.Respond("You cannot delete characters.");
            return;
        }

        if (entity is MyCubeBlock || entity is MyVoxelBase)
        {
            Context.Respond(
                "Use !ess admin blocks remove for blocks and !ess admin voxels for planets and asteroids."
            );
            return;
        }

        string name = EntityDisplayName(entity);
        string operation =
            "entities delete:" + entity.EntityId.ToString(CultureInfo.InvariantCulture);

        if (entity is MyCubeGrid grid)
        {
            DeleteShip(grid, name, operation);
            return;
        }

        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will delete entity '{name}' ({entity.EntityId}). Run the same command again within 30 seconds to confirm.")
            )
        )
            return;

        entity.Close();
        Context.Respond($"Entity '{name}' deleted.");
        Plugin.Instance?.Log.Info("Deleted entity {0}: {1}", entity.EntityId, name);
    }

    // The ship is deleted whole: the grid and everything attached to it by rotors, hinges and
    // pistons, so no subgrid is left floating. Grids docked by connectors are separate ships.
    private void DeleteShip(MyCubeGrid grid, string name, string operation)
    {
        List<MyCubeGrid> ship = GridGroupMembers.MechanicalGroupOf(grid);
        string refusal =
            RankProtection.IdentitiesRefusal(
                Context.Caller,
                RankProtectionTargets.OwnersOf(ship),
                "delete a grid owned by"
            )
            ?? RankProtection.IdentitiesRefusal(
                Context.Caller,
                RankProtectionTargets.PeopleAboard(ship),
                "delete a grid occupied by"
            );
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        if (!ConfirmMaintenance(operation, GridMoveRules.DeletePrompt(name, grid.EntityId, ship.Count)))
            return;

        // The pilots leave first, so their characters are not deleted with the grid
        foreach (MyCubeGrid member in ship)
        {
            EjectPilots(member);
            member.Close();
        }

        Context.Respond(GridMoveRules.DeleteReply(name, ship.Count));
        Plugin.Instance?.Log.Info("Deleted grid {0}: {1} ({2} grid(s))", grid.EntityId, name, ship.Count);
    }

    [Command("admin entities poweroff", "Power off generators on a grid.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void EntitiesPowerOff(string name, bool includeConnectorDocked = false) =>
        SetGridPower(name, enabled: false, includeConnectorDocked);

    [Command("admin entities poweron", "Power on generators on a grid.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void EntitiesPowerOn(string name, bool includeConnectorDocked = false) =>
        SetGridPower(name, enabled: true, includeConnectorDocked);

    [Command("admin entities eject", "Eject one player from a seat, or all seated players with 'all'.")]
    [Permission(MyPromoteLevel.Admin)]
    public void EntitiesEject(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            Context.Respond("Usage: !ess admin entities eject <playerName|all>");
            return;
        }

        if (string.Equals(playerName, "all", StringComparison.OrdinalIgnoreCase))
        {
            int count = EjectAllSeatedPlayers(out int skipped);
            Context.Respond(
                Inv($"Ejected {count:#,##0} player(s) from their seats.")
                    + RankProtection.SkippedText(skipped, "player(s)")
            );
            return;
        }

        if (!TryFindSeat(playerName, out MyShipController seat, out long identityId))
        {
            Context.Respond(
                $"Player '{playerName}' is not online/seated, or could not be found seated offline."
            );
            return;
        }

        string refusal = RankProtection.IdentityRefusal(Context.Caller, identityId, "eject");
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        seat.Use();
        Context.Respond($"Player '{playerName}' ejected.");
    }

    [Command("grids list", "List grids owned by the caller.")]
    [Permission(MyPromoteLevel.None)]
    public void GridsList()
    {
        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
        {
            Context.Respond("Console cannot list player-owned grids.");
            return;
        }

        // The cluster plugin replaces this command on a node; a package too old to do that gets here,
        // and this node's grids alone would be a partial list that removes the others' GPS markers
        if (PluginCluster.IsClusterProcess)
        {
            Context.Respond(
                "This command needs a newer cluster. Ask the server admin to update it."
            );
            return;
        }

        long identityId = Context.Caller.IdentityId;
        Context.Respond(
            FormatGrids(
                identityId,
                MyEntities
                    .GetEntities()
                    .OfType<MyCubeGrid>()
                    .Where(grid => IsActiveRealGrid(grid) && grid.BigOwners.Contains(identityId))
                    .ToList()
            )
        );
    }

    private static string FormatGrids(long identityId, List<MyCubeGrid> grids)
    {
        UpdateGridGps(identityId, grids);

        if (grids.Count == 0)
            return "You own no grids.";

        StringBuilder sb = new StringBuilder();
        sb.AppendLine(Inv($"Ships/stations owned by {Utilities.GetPlayerNameById(identityId)}:"));
        foreach (MyCubeGrid grid in grids.OrderBy(grid => grid.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            string position =
                Plugin.Instance?.Config?.UtilityShowPosition == true
                    ? CoordinateText.Vector(grid.PositionComp.GetPosition())
                    : "Unknown";
            sb.AppendLine(
                Inv($"{grid.DisplayName} - {grid.GridSizeEnum} - {grid.BlocksCount:#,##0} block(s) - Position {position}")
            );
        }

        return sb.ToString();
    }

    [Command("admin grids ejectall", "Eject all pilots from a named or targeted mechanical grid group.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void GridsEjectAll(string gridName = null)
    {
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group> groups;

        if (string.IsNullOrWhiteSpace(gridName))
        {
            MyCharacter character = GetCallerCharacter(
                "Console has no Character so cannot use this command. Use !ess admin grids ejectall <gridname> instead!"
            );
            if (character == null)
                return;

            groups = GridGroupFinder.FindLookAtMechanicalGridGroup(character);
            if (groups.IsEmpty)
            {
                Context.Respond(
                    "No grid in your line of sight found. Remember to not use spectator."
                );
                return;
            }
        }
        else
        {
            groups = GridGroupFinder.FindMechanicalGridGroup(gridName);
            if (groups.IsEmpty)
            {
                Context.Respond($"Grid with name '{gridName}' was not found.");
                return;
            }

            if (groups.Count > 1)
            {
                Context.Respond($"Found multiple grids with name '{gridName}'. Rename one first.");
                return;
            }
        }

        int count = EjectGridGroupPilots(groups.First(), out int skipped);
        Context.Respond(
            Inv($"Ejected {count:#,##0} player(s) from their seats.")
                + RankProtection.SkippedText(skipped, "player(s)")
        );
    }

    [Command("admin grids stopall", "Stop all non-projected grids from moving.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public string GridsStopAll()
    {
        int count = 0;
        foreach (
            MyCubeGrid grid in MyEntities.GetEntities().OfType<MyCubeGrid>().Where(IsActiveRealGrid)
        )
        {
            if (grid.Physics == null)
                continue;

            grid.Physics.ClearSpeed();
            count++;
        }

        return Inv($"Stopped {count:#,##0} grid(s).");
    }

    [Command("admin grids static large", "Convert all large ship grids to stations after confirmation.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void GridsStaticLarge()
    {
        List<MyCubeGrid> grids = MyEntities
            .GetEntities()
            .OfType<MyCubeGrid>()
            .Where(grid =>
                IsActiveRealGrid(grid) && grid.GridSizeEnum == MyCubeSize.Large && !grid.IsStatic
            )
            .ToList();

        // A grid whose owner or occupant, or one linked to it, is of the same or a higher rank than
        // the caller stays a ship and is counted in skipped; the console skips none
        grids = RankProtectionTargets.WithoutProtectedGrids(Context.Caller, grids, out int skipped);
        string skippedText = RankProtection.SkippedText(skipped, "grid(s)");

        if (grids.Count == 0)
        {
            Context.Respond("No large ship grids found." + skippedText);
            return;
        }

        if (
            !ConfirmMaintenance(
                "grids static large",
                Inv($"This will convert {grids.Count:#,##0} large ship grid(s) to stations. Run the same command again within 30 seconds to confirm.")
                    + skippedText
            )
        )
            return;

        int count = 0;
        foreach (MyCubeGrid grid in grids)
        {
            // The game leaves a grid that is still moving alone, so it is stopped first
            grid.Physics?.ClearSpeed();
            GridConversion.ToStation(grid, Context.Caller.SteamId);

            // Only a grid that is a station now counts
            if (grid.IsStatic)
                count++;
        }

        Context.Respond(GridMoveRules.ConversionReply(count, grids.Count) + skippedText);
        Plugin.Instance?.Log.Info("Converted {0} large grids to stations", count);
    }

    private void SetGridPower(string name, bool enabled, bool includeConnectorDocked)
    {
        if (!TryResolveGrid(name, out MyCubeGrid grid))
            return;

        // The grid and what is attached to it by rotors, hinges and pistons, and the grids docked
        // by connectors only when asked for
        List<MyCubeGrid> group = GridGroupMembers.Of(
            grid,
            GridGroupMembers.LinkTypeOf(GridMoveRules.PowerScope(includeConnectorDocked))
        );
        if (!group.Contains(grid))
            group.Add(grid);

        // Powering a grid on undoes harm; powering it off can strand the people who own it
        if (!enabled)
        {
            string refusal = RankProtection.IdentitiesRefusal(
                Context.Caller,
                RankProtectionTargets.OwnersOf(group),
                "power off a grid owned by"
            );
            if (refusal != null)
            {
                Context.Respond(refusal);
                return;
            }
        }

        // Any block with an electricity source, so modded and newer power blocks count too
        List<MyFunctionalBlock> blocks = group
            .SelectMany(member => member.GetFatBlocks().OfType<MyFunctionalBlock>())
            .Where(GridGroupMembers.ProducesPower)
            .ToList();

        int changed = 0;
        foreach (MyFunctionalBlock block in blocks)
        {
            if (block.Enabled == enabled)
                continue;

            block.Enabled = enabled;
            changed++;
        }

        string state = enabled ? "Enabled" : "Disabled";
        Context.Respond(
            Inv($"{state} {changed:#,##0} of {blocks.Count:#,##0} power block(s) on {group.Count:#,##0} grid(s) of '{grid.DisplayName}'.")
        );
    }

    // Seated players of the same or a higher rank than the caller stay seated and are counted in skipped
    private int EjectAllSeatedPlayers(out int skipped)
    {
        List<MyShipController> seats = AllShipControllers()
            .Where(controller => controller.Pilot != null)
            .ToList();
        return EjectUnprotected(seats, out skipped);
    }

    // The seat of the player the text names, and that player's identity. False when there is none.
    private static bool TryFindSeat(
        string playerName,
        out MyShipController seat,
        out long identityId
    )
    {
        seat = null;
        identityId = 0;
        if (Utilities.GetPlayerByNameOrId(playerName) is MyPlayer player)
        {
            if (player.Controller?.ControlledEntity is MyShipController controller)
            {
                seat = controller;
                identityId = player.Identity?.IdentityId ?? 0;
                return true;
            }

            return false;
        }

        foreach (MyShipController controller in AllShipControllers())
        {
            MyCharacter pilot = controller.Pilot;
            if (
                pilot == null
                || !string.Equals(
                    pilot.DisplayName,
                    playerName,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                continue;

            seat = controller;
            identityId = pilot.GetPlayerIdentityId();
            return true;
        }

        return false;
    }

    private int EjectGridGroupPilots(
        MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group,
        out int skipped
    )
    {
        List<MyShipController> seats = new List<MyShipController>();
        foreach (MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Node node in group.Nodes)
        {
            seats.AddRange(
                node.NodeData
                    .GetFatBlocks()
                    .OfType<MyShipController>()
                    .Where(controller => controller.Pilot != null)
            );
        }

        return EjectUnprotected(seats, out skipped);
    }

    // Ejects the pilot of each seat the caller outranks and counts the ones left seated in skipped
    private int EjectUnprotected(List<MyShipController> seats, out int skipped)
    {
        HashSet<long> protectedIds = RankProtection.ProtectedIdentities(
            Context.Caller,
            seats.Select(controller => controller.Pilot.GetPlayerIdentityId())
        );
        int count = 0;
        skipped = 0;
        foreach (MyShipController controller in seats)
        {
            if (protectedIds.Contains(controller.Pilot.GetPlayerIdentityId()))
            {
                skipped++;
                continue;
            }

            controller.Use();
            count++;
        }

        return count;
    }

    private static IEnumerable<MyShipController> AllShipControllers() =>
        MyEntities
            .GetEntities()
            .OfType<MyCubeGrid>()
            .Where(IsActiveRealGrid)
            .SelectMany(grid => grid.GetFatBlocks().OfType<MyShipController>());

    private static bool IsActiveRealGrid(MyCubeGrid grid) =>
        grid != null
        && grid.Projector == null
        && !grid.MarkedForClose
        && !grid.MarkedAsTrash
        && grid.InScene;

    // The name the text matches, or null. A voxel is found by its storage name first and by its
    // display name when the storage name does not match.
    private static string MatchingName(IMyEntity entity, string text)
    {
        if (
            entity is IMyVoxelBase voxel
            && !string.IsNullOrWhiteSpace(voxel.StorageName)
            && voxel.StorageName.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
        )
            return voxel.StorageName;

        string name = EntityDisplayName(entity);
        return name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ? name : null;
    }

    private static void UpdateGridGps(long identityId, List<MyCubeGrid> grids)
    {
        if (
            Plugin.Instance?.Config?.MarkerShowPosition != true
            || MyAPIGateway.Session?.GPS is not IMyGpsCollection gpsCollection
        )
            return;

        SyncGridMarkers(gpsCollection, identityId, grids);
    }

    // Every marker of an earlier list goes first, then one is added for each grid, so a grid that
    // did not move never ends up with a second marker
    private static void SyncGridMarkers(
        IMyGpsCollection gpsCollection,
        long identityId,
        List<MyCubeGrid> grids
    )
    {
        RemoveGridMarkers(gpsCollection, identityId);
        AddGridMarkers(gpsCollection, identityId, grids);
    }

    private static void RemoveGridMarkers(IMyGpsCollection gpsCollection, long identityId)
    {
        foreach (IMyGps marker in gpsCollection.GetGpsList(identityId).Where(IsGridMarker).ToList())
            gpsCollection.RemoveGps(identityId, marker);
    }

    private static void AddGridMarkers(
        IMyGpsCollection gpsCollection,
        long identityId,
        List<MyCubeGrid> grids
    )
    {
        foreach (MyCubeGrid grid in grids)
            gpsCollection.AddGps(
                identityId,
                gpsCollection.Create(
                    grid.DisplayName,
                    GridListMarkers.Describe(
                        grid.DisplayName,
                        grid.GridSizeEnum.ToString(),
                        grid.BlocksCount
                    ),
                    grid.PositionComp.GetPosition(),
                    true
                )
            );
    }

    private static bool IsGridMarker(IMyGps gps) =>
        GridListMarkers.IsMarker(gps.Name, gps.Description);
}
