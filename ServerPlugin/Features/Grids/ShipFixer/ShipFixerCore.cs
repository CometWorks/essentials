using System;
using System.Collections.Generic;
using System.Linq;
using ParallelTasks;
using PluginSdk.Commands;
using ObjectBuilders.SafeZone;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using ServerPlugin;
using ServerPlugin.Features.Grids;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Groups;
using VRage.ModAPI;
using VRageMath;
using IMyShipController = Sandbox.ModAPI.IMyShipController;
using IMyTerminalBlock = Sandbox.ModAPI.Ingame.IMyTerminalBlock;

namespace ServerPlugin.Features.Grids;

public sealed class ShipFixerCore
{
    public ShipFixerResult FixShip(
        IMyCharacter character,
        long playerId,
        string userName,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        List<MyCubeGrid> groups = FindLookAtGridGroup(character, playerId, out ShipFixerResult found);
        return found == ShipFixerResult.OK
            ? FixGroups(groups, playerId, userName, transferToIdentityId, force)
            : found;
    }

    public ShipFixerResult FixShip(
        long playerId,
        string gridName,
        string userName,
        long gridId = 0,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        List<MyCubeGrid> groups = FindGridGroupsForPlayer(
            gridName,
            playerId,
            out ShipFixerResult found,
            gridId
        );
        return found == ShipFixerResult.OK
            ? FixGroups(groups, playerId, userName, transferToIdentityId, force)
            : found;
    }

    public static ShipFixerResult CheckGroups(
        List<MyCubeGrid> groups,
        out List<MyCubeGrid> group,
        long playerId,
        bool ejectPlayers = true
    )
    {
        group = groups;

        if (groups == null || groups.Count == 0)
            return ShipFixerResult.GridNotFound;

        ShipFixerResult residence = ShipFixerCluster.CheckResidence(groups);
        if (residence != ShipFixerResult.OK)
            return residence;

        if (playerId != 0)
        {
            MyCubeGrid referenceGrid = null;
            foreach (MyCubeGrid grid in groups)
            {
                if (grid.Physics == null)
                    continue;

                if (!OwnershipCorrect(grid, playerId))
                    continue;

                referenceGrid = grid;
                break;
            }

            if (referenceGrid == null)
                return ShipFixerResult.OwnedByDifferentPlayer;

            foreach (MyCubeGrid grid in groups)
            {
                if (
                    grid.Physics == null
                    || grid == referenceGrid
                    || grid.IsSameConstructAs(referenceGrid)
                )
                    continue;

                if (!OwnershipCorrect(grid, playerId))
                    return ShipFixerResult.OwnedByDifferentPlayer;
            }
        }

        long ownerId = groups[0].BigOwners?.FirstOrDefault() ?? 0;
        MyFaction gridOwnerFaction =
            MySession.Static.Factions.TryGetPlayerFaction(ownerId) as MyFaction;

        foreach (MyCubeGrid grid in groups)
        {
            List<IMyTerminalBlock> blocks = new List<IMyTerminalBlock>();
            IMyGridTerminalSystem terminalSystem =
                MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
            terminalSystem.GetBlocksOfType<Sandbox.ModAPI.IMyTerminalBlock>(blocks);

            foreach (IMyTerminalBlock block in blocks)
            {
                if (block is not IMyShipController controller || !controller.IsUnderControl)
                    continue;

                if (playerId == 0)
                {
                    if (
                        ejectPlayers
                        && controller.Pilot != null
                        && controller is MyShipController shipController
                    )
                        shipController.Use();

                    continue;
                }

                long? controllingIdentityId = controller.ControllerInfo?.ControllingIdentityId;
                MyFaction controllingPlayerFaction = controllingIdentityId.HasValue
                    ? MySession.Static.Factions.TryGetPlayerFaction(controllingIdentityId.Value)
                        as MyFaction
                    : null;

                if (gridOwnerFaction != null && controllingPlayerFaction != null)
                {
                    Tuple<MyRelationsBetweenFactions, int> relation =
                        MySession.Static.Factions.GetRelationBetweenFactions(
                            gridOwnerFaction.FactionId,
                            controllingPlayerFaction.FactionId
                        );

                    if (
                        gridOwnerFaction.FactionId != controllingPlayerFaction.FactionId
                        && relation.Item1 == MyRelationsBetweenFactions.Enemies
                    )
                        return ShipFixerResult.GridOccupied;
                }

                if (
                    ejectPlayers
                    && controller.Pilot != null
                    && controller is MyShipController controlledBlock
                )
                    controlledBlock.Use();
            }
        }

        // Pilots were ejected above; the fix always goes ahead.
        return ShipFixerResult.OK;
    }

    public static List<MyCubeGrid> FindLookAtGridGroup(
        IMyCharacter controlledEntity,
        long playerId,
        out ShipFixerResult result
    )
    {
        const float range = 5000;
        List<MyCubeGrid> gridsGroup = new List<MyCubeGrid>();
        Vector3D charLocation = controlledEntity.PositionComp.GetPosition();
        BoundingSphereD sphere = new BoundingSphereD(charLocation, range);
        List<IMyEntity> entities = MyAPIGateway.Entities.GetTopMostEntitiesInSphere(ref sphere);

        if (entities == null || entities.Count == 0)
        {
            result = ShipFixerResult.GridNotFound;
            return gridsGroup;
        }

        Matrix worldMatrix = controlledEntity.GetHeadMatrix(true, true, false);
        Vector3D startPosition = worldMatrix.Translation + worldMatrix.Forward * 0.5f;
        Vector3D endPosition = worldMatrix.Translation + worldMatrix.Forward * (range + 0.5f);
        RayD ray = new RayD(startPosition, worldMatrix.Forward);
        Dictionary<MyCubeGrid, double> matches = new Dictionary<MyCubeGrid, double>();
        bool foundWrongOwner = false;

        foreach (IMyEntity entity in entities)
        {
            if (entity is not MyCubeGrid cubeGrid || cubeGrid.Physics == null)
                continue;

            if (!ray.Intersects(cubeGrid.PositionComp.WorldAABB).HasValue)
                continue;

            Vector3I? hit = cubeGrid.RayCastBlocks(startPosition, endPosition);
            if (!hit.HasValue)
                continue;

            if (playerId != 0 && !OwnershipCorrect(cubeGrid, playerId))
            {
                foundWrongOwner = true;
                continue;
            }

            double distance = (startPosition - cubeGrid.GridIntegerToWorld(hit.Value)).Length();
            if (!matches.TryGetValue(cubeGrid, out double oldDistance) || distance < oldDistance)
                matches[cubeGrid] = distance;
        }

        if (matches.Count > 0)
        {
            MyCubeGrid grid = matches.OrderBy(match => match.Value).First().Key;
            AddGroup(grid, gridsGroup);
            result = ShipFixerResult.OK;
            return gridsGroup;
        }

        result = foundWrongOwner
            ? ShipFixerResult.OwnedByDifferentPlayer
            : ShipFixerResult.GridNotFound;
        return gridsGroup;
    }

    public static List<MyCubeGrid> FindGridGroupsForPlayer(
        string gridName,
        long playerId,
        out ShipFixerResult result,
        long id = 0
    )
    {
        List<MyCubeGrid> gridsGroup = new List<MyCubeGrid>();
        List<MyCubeGrid> matches = new List<MyCubeGrid>();
        bool wrongOwner = false;

        foreach (MyCubeGrid grid in MyEntities.GetEntities().OfType<MyCubeGrid>())
        {
            bool match =
                id != 0
                    ? grid.EntityId == id
                    : string.Equals(grid.DisplayName, gridName, StringComparison.Ordinal);
            if (
                !match
                || grid.MarkedForClose
                || grid.Physics == null
                || ShipFixerCluster.IsCopy(grid)
            )
                continue;

            if (id == 0 && playerId != 0 && !OwnershipCorrect(grid, playerId))
                wrongOwner = true;
            else
                matches.Add(grid);
        }

        if (matches.Count == 0)
        {
            result = wrongOwner
                ? ShipFixerResult.OwnedByDifferentPlayer
                : ShipFixerResult.GridNotFound;
            return gridsGroup;
        }

        AddGroup(matches[0], gridsGroup);

        // Subgrids of one ship may share a name; the same name on another ship is ambiguous
        if (!matches.TrueForAll(gridsGroup.Contains))
        {
            gridsGroup.Clear();
            result = ShipFixerResult.TooManyGrids;
            return gridsGroup;
        }

        result = ShipFixerResult.OK;
        return gridsGroup;
    }

    public static bool OwnershipCorrect(MyCubeGrid grid, long playerId)
    {
        long gridOwner = grid.BigOwners?.FirstOrDefault() ?? 0;
        if (gridOwner == playerId || gridOwner == 0L)
            return true;

        if (!Plugin.Instance.Config.ShipFixerFactionEnabled)
            return false;

        IMyFaction playerFaction = MySession.Static.Factions.TryGetPlayerFaction(playerId);
        IMyFaction ownerFaction = MySession.Static.Factions.TryGetPlayerFaction(gridOwner);
        return playerFaction != null
            && ownerFaction != null
            && playerFaction.FactionId == ownerFaction.FactionId;
    }

    /// <summary>
    /// Cluster request on this node: may the named grid (or the one with the id) be fixed here,
    /// and if so, fix it when asked to
    /// </summary>
    internal static ShipFixerCluster.Answer AnswerHere(
        CommandCaller caller,
        long playerId,
        string gridName,
        long gridId,
        bool fix
    )
    {
        List<MyCubeGrid> groups = FindGridGroupsForPlayer(
            gridName,
            playerId,
            out ShipFixerResult result,
            gridId
        );
        if (groups.Count == 0)
            return new ShipFixerCluster.Answer { Result = result };

        var answer = new ShipFixerCluster.Answer
        {
            GridId = groups[0].EntityId,
            GridName = groups[0].DisplayName,
            Refusal = ShipFixerCommands.AdminRefusal(caller, groups, playerId, 0),
        };
        if (answer.Refusal != null)
            answer.Result = ShipFixerResult.Refused;
        else if (fix)
            answer.Result = FixGroups(groups, playerId, ShipFixerCommands.UserName(caller));
        else
            answer.Result = CheckGroups(groups, out _, playerId, ejectPlayers: false);
        return answer;
    }

    private static ShipFixerResult FixGroups(
        List<MyCubeGrid> groups,
        long playerId,
        string userName,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        ShipFixerResult result = CheckGroups(
            groups,
            out List<MyCubeGrid> group,
            playerId,
            ejectPlayers: true
        );
        if (result != ShipFixerResult.OK)
            return result;

        return FixGroup(group, userName, transferToIdentityId, force);
    }

    private static ShipFixerResult FixGroup(
        List<MyCubeGrid> grids,
        string userName,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        if (
            transferToIdentityId != 0
            && !force
            && Plugin.Instance.PluginConfig.ShipFixerTransferRequiresPcu
        )
        {
            MyIdentity target = MySession.Static.Players.TryGetIdentity(transferToIdentityId);
            if (target == null)
                return ShipFixerResult.GridNotFound;

            List<MySlimBlock> blocks = new List<MySlimBlock>();
            foreach (MyCubeGrid grid in grids)
                blocks.AddRange(grid.GetBlocks());

            LimitCheckResponse limits = new VanillaLimitsChecker().CheckLimits(blocks, target);
            if (!limits.PcuFine || !limits.BlockLimitFine || !limits.TypeLimitsFine)
                return ShipFixerResult.TransferLimitsExceeded;
        }

        // Held by something that stays, the ship keeps its place and moves along with it
        var links = new ShipFixerLinks(grids);
        var objectBuilders = new List<MyObjectBuilder_CubeGrid>();
        var safeZones = new ShipFixerSafeZones();
        double speedThreshold = Plugin.Instance.PluginConfig.ShipFixerSpeedThresholdMps;
        bool moving = false;

        foreach (MyCubeGrid grid in grids)
        {
            if (
                !grid.IsStatic
                && speedThreshold > 0
                && (grid.Physics?.LinearVelocity.Length() ?? 0) > speedThreshold
            )
                moving = true;

            if (!links.Anchored)
                grid.Physics?.ClearSpeed();

            var gridBuilder = (MyObjectBuilder_CubeGrid)grid.GetObjectBuilder(true);
            foreach (MyObjectBuilder_CubeBlock cubeBlock in gridBuilder.CubeBlocks)
            {
                if (cubeBlock is MyObjectBuilder_ProjectorBase projector)
                {
                    projector.Enabled = false;
                    if (Plugin.Instance.Config.ShipFixerRemoveBlueprintsFromProjectors)
                        projector.ProjectedGrids = null;
                }

                if (cubeBlock is MyObjectBuilder_SafeZoneBlock zoneBlock)
                    safeZones.Capture(grid, zoneBlock);

                if (cubeBlock is MyObjectBuilder_OxygenTank oxygenTank)
                    oxygenTank.AutoRefill = false;
            }

            objectBuilders.Add(gridBuilder);
        }

        var done = ShipFixerResult.ShipFixed;
        if (!Plugin.Instance.PluginConfig.ShipFixerAlwaysRespawnInPlace)
        {
            var place = new ShipFixerPlace(grids);
            if (!grids.Exists(grid => grid.IsStatic) && place.IsStuck())
                done = MoveOut(place, links.Anchored, objectBuilders, safeZones);
            else if (moving && !links.Anchored)
                ShiftForSafeSpawn(grids, objectBuilders, safeZones);
        }

        if (transferToIdentityId != 0)
            TransferOwnership(objectBuilders, transferToIdentityId);

        // The old ship stays when a grid of the new one can't be built
        safeZones.Remap(objectBuilders);
        MyEntities.InitEntityData[] built = BuildGrids(
            objectBuilders,
            Plugin.Instance.Config.ShipFixerInParallel,
            out MyEntity[] newGrids
        );
        if (built == null)
            return ShipFixerResult.UnknownProblem;

        foreach (MyCubeGrid grid in grids)
        {
            Plugin.Instance.Log.Warning(
                $"Player {userName} used ShipFixer on Grid {grid.DisplayName} for cut & paste."
            );
            grid.Close();
        }

        // The swap is over before the next physics step: the old grids leave the world now, not at
        // the end of the tick, all new ones enter it together, and every link is attached again
        MyEntities.DeleteRememberedEntities();
        var pasted = new Dictionary<MyCubeGrid, MyCubeGrid>();
        for (int i = 0; i < grids.Count; i++)
        {
            built[i].OnEntityInitialized();
            if (newGrids[i] is MyCubeGrid { InScene: true } grid)
                pasted.Add(grids[i], grid);
        }

        links.Restore(pasted);
        for (int i = 0; i < grids.Count; i++)
        {
            if (!pasted.TryGetValue(grids[i], out MyCubeGrid grid))
                continue;

            safeZones.Restore(objectBuilders[i], grid);
            grid.DetectDisconnectsAfterFrame();
        }

        return done;
    }

    // Builds the grids without adding them to the world; null when one of them failed
    private static MyEntities.InitEntityData[] BuildGrids(
        List<MyObjectBuilder_CubeGrid> objectBuilders,
        bool parallel,
        out MyEntity[] newGrids
    )
    {
        var built = new MyEntities.InitEntityData[objectBuilders.Count];
        var grids = newGrids = new MyEntity[objectBuilders.Count];
        void Build(int i)
        {
            MyObjectBuilder_CubeGrid builder = objectBuilders[i];
            built[i] = new MyEntities.InitEntityData(
                builder,
                addToScene: true,
                completionCallback: null,
                MyEntities.CreateFromObjectBuilderNoinit(builder),
                fadeIn: false
            );
            grids[i] = built[i].CallInitEntity().Entity;
        }

        // Building a grid switches its thread to an entity list of its own, for good. The game thread
        // builds too, so it gets its list back, or it and the workers would see different entities.
        MyEntityIdentifier.PrepareSwapData();
        MyEntityIdentifier.SwapPerThreadData();
        try
        {
            // The game thread waits for the workers, as it does each frame for grids built in parallel
            if (parallel)
                Parallel.For(0, grids.Length, Build);
            else
                for (int i = 0; i < grids.Length; i++)
                    Build(i);
        }
        finally
        {
            MyEntityIdentifier.ClearSwapDataAndRestore();
        }

        if (grids.All(grid => grid != null))
            return built;

        foreach (MyEntity grid in grids)
            grid?.Close();
        return null;
    }

    private static void TransferOwnership(
        List<MyObjectBuilder_CubeGrid> objectBuilders,
        long identityId
    )
    {
        foreach (MyObjectBuilder_CubeGrid grid in objectBuilders)
        {
            foreach (MyObjectBuilder_CubeBlock block in grid.CubeBlocks)
            {
                block.Owner = identityId;
                block.BuiltBy = identityId;
            }
        }
    }

    /// <summary>A ship inside another grid or the terrain would be stuck there again.</summary>
    private static ShipFixerResult MoveOut(
        ShipFixerPlace place,
        bool anchored,
        List<MyObjectBuilder_CubeGrid> objectBuilders,
        ShipFixerSafeZones safeZones
    )
    {
        if (anchored)
            return ShipFixerResult.ShipFixedLocked;
        if (
            place.FindFree(Plugin.Instance.PluginConfig.ShipFixerSafeSearchRadius) is not { } offset
        )
            return ShipFixerResult.ShipFixedStuck;

        ShiftBuilders(objectBuilders, offset);
        safeZones.Shift(offset);
        Plugin.Instance.Log.Info(
            "Ship fixer moved a stuck grid group {0:F0} m to a free spot.",
            offset.Length()
        );
        return ShipFixerResult.ShipFixedMoved;
    }

    /// <summary>
    /// A ship that was moving when it was fixed can overlap whatever it was
    /// moving into. Keep its position when that spot is free; otherwise move the
    /// whole group to the first free ring around it. The whole group moves by one
    /// offset, so its grids keep their relative positions.
    /// </summary>
    private static void ShiftForSafeSpawn(
        List<MyCubeGrid> grids,
        List<MyObjectBuilder_CubeGrid> objectBuilders,
        ShipFixerSafeZones safeZones
    )
    {
        if (grids.Count == 0)
            return;

        try
        {
            Vector3D anchor = grids[0].PositionComp.GetPosition();
            double radius = 0;
            foreach (MyCubeGrid grid in grids)
                radius = Math.Max(radius, grid.PositionComp.WorldVolume.Radius);

            if (IsAreaFree(anchor, radius, grids))
                return;

            double search = Math.Max(100, Plugin.Instance.PluginConfig.ShipFixerSafeSearchRadius);
            Vector3D[] directions =
            {
                Vector3D.UnitX,
                -Vector3D.UnitX,
                Vector3D.UnitY,
                -Vector3D.UnitY,
                Vector3D.UnitZ,
                -Vector3D.UnitZ,
            };

            for (int ring = 1; ring <= 4; ring++)
            {
                double distance = search * ring / 4.0;
                foreach (Vector3D direction in directions)
                {
                    Vector3D candidate = anchor + direction * distance;
                    if (!IsAreaFree(candidate, radius, grids))
                        continue;

                    ShiftBuilders(objectBuilders, candidate - anchor);
                    safeZones.Shift(candidate - anchor);
                    Plugin.Instance.Log.Info(
                        "Ship fixer moved a moving grid group {0:F0} m to a free spot.",
                        distance
                    );
                    return;
                }
            }

            Plugin.Instance.Log.Warning(
                "Ship fixer found no free spot within {0:F0} m; the grid group keeps its position.",
                search
            );
        }
        catch (Exception e)
        {
            Plugin.Instance.Log.Warning(e, "Ship fixer safe spawn search failed");
        }
    }

    private static bool IsAreaFree(
        Vector3D position,
        double radius,
        List<MyCubeGrid> closing
    )
    {
        foreach (VRage.Game.Entity.MyEntity entity in MyEntities.GetEntities())
        {
            if (entity is not MyCubeGrid other || other.MarkedForClose || closing.Contains(other))
                continue;

            double distance = Vector3D.Distance(position, other.PositionComp.GetPosition());
            if (distance < radius + other.PositionComp.WorldVolume.Radius)
                return false;
        }

        return true;
    }

    private static void ShiftBuilders(
        List<MyObjectBuilder_CubeGrid> objectBuilders,
        Vector3D offset
    )
    {
        foreach (MyObjectBuilder_CubeGrid grid in objectBuilders)
        {
            if (grid.PositionAndOrientation is not { } position)
                continue;

            grid.PositionAndOrientation = new VRage.MyPositionAndOrientation(
                position.Position + offset,
                position.Forward,
                position.Up
            );
        }
    }

    private static void AddGroup(MyCubeGrid grid, List<MyCubeGrid> output)
    {
        List<IMyCubeGrid> grids = new List<IMyCubeGrid>();
        // Mechanical: the ship with its subgrids. Logical: also what is docked to its connectors.
        // Physical would take in everything its landing gear holds as well.
        GridLinkTypeEnum link = Plugin.Instance.PluginConfig.ShipFixerIncludeConnectorDocked
            ? GridLinkTypeEnum.Logical
            : GridLinkTypeEnum.Mechanical;
        MyAPIGateway.GridGroups.GetGroup(grid, link, grids);

        foreach (IMyCubeGrid item in grids)
        {
            if (item is MyCubeGrid cubeGrid)
                output.Add(cubeGrid);
        }

        output.Sort((left, right) => right.BlocksCount.CompareTo(left.BlocksCount));
        output.Sort((left, right) => left.GridSizeEnum.CompareTo(right.GridSizeEnum));
    }
}
