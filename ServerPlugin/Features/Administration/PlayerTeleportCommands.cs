using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using ServerPlugin.Features.Grids;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class PlayerTeleportCommands : EssentialsCommandModule
{
    [Command(
        "admin tp",
        "Teleport one entity to another. A grid moves with everything attached by rotors, hinges and pistons; add true to move connector-docked grids too."
    )]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void Teleport(
        string entityToMove = null,
        string destination = null,
        bool includeConnectorDocked = false
    ) => TeleportEntity(entityToMove, destination, includeConnectorDocked);

    [Command("admin tpto", "Teleport yourself or another entity to an entity.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TeleportTo(
        string destination,
        string entityToMove = null,
        bool includeConnectorDocked = false
    ) => TeleportEntity(entityToMove, destination, includeConnectorDocked);

    [Command("admin tphere", "Teleport an entity to you.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TeleportHere(
        string entityToMove,
        string destination = null,
        bool includeConnectorDocked = false
    ) => TeleportEntity(entityToMove, destination, includeConnectorDocked);

    private void TeleportEntity(string entityToMove, string destination, bool includeConnectorDocked)
    {
        if (
            !TryResolveTeleportEntity(
                destination,
                "Destination entity not found.",
                out IMyEntity destinationEntity
            )
        )
            return;

        if (
            !TryResolveTeleportEntity(
                entityToMove,
                "Target entity not found.",
                out IMyEntity targetEntity
            )
        )
            return;

        if (targetEntity is MyCubeGrid grid)
        {
            TeleportGrid(grid, destinationEntity, includeConnectorDocked);
            return;
        }

        string refusal = RankProtection.IdentitiesRefusal(
            Context.Caller,
            RankProtectionTargets.PeopleOn(targetEntity),
            "teleport"
        );
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        double radius = Math.Max(1.0, targetEntity.WorldAABB.Extents.Max());
        Vector3D? targetPosition = FindFreePlaceNear(
            destinationEntity.GetPosition(),
            (float)radius
        );
        if (targetPosition == null)
        {
            Context.Respond("No free place to teleport.");
            return;
        }

        MatrixD matrix = targetEntity.WorldMatrix;
        matrix.Translation = targetPosition.Value;
        targetEntity.Teleport(matrix);
        targetEntity.Physics?.ClearSpeed();
        Context.Respond(
            $"Teleported '{EntityDisplayName(targetEntity)}' to '{EntityDisplayName(destinationEntity)}'."
        );
    }

    // A grid moves with its mechanical group, and the pilots stay seated: a seated character moves
    // with the ship it sits in. The game moves the whole physical group, connector docks included,
    // so a grid docked by connectors is refused unless the caller asked for the docks to move too.
    private void TeleportGrid(MyCubeGrid grid, IMyEntity destinationEntity, bool includeConnectorDocked)
    {
        if (grid.Physics == null)
        {
            Context.Respond($"'{EntityDisplayName(grid)}' has no physics and cannot be moved.");
            return;
        }

        List<MyCubeGrid> mechanical = GridGroupMembers.Of(grid, GridLinkTypeEnum.Mechanical);
        List<MyCubeGrid> physical = GridGroupMembers.Of(grid, GridLinkTypeEnum.Physical);
        GridMoveScope scope = GridMoveRules.TeleportScope(
            mechanical.Count,
            physical.Count,
            includeConnectorDocked
        );
        if (scope == GridMoveScope.RefusedDocked)
        {
            Context.Respond(
                $"'{EntityDisplayName(grid)}' is docked to other grids by connectors. Undock it first, or add true to move everything docked to it."
            );
            return;
        }

        List<MyCubeGrid> moving = scope == GridMoveScope.Physical ? physical : mechanical;
        if (!moving.Contains(grid))
            moving.Add(grid);

        if (
            GridMoveRules.DestinationIsMoved(
                destinationEntity.EntityId,
                moving.Select(member => member.EntityId)
            )
        )
        {
            Context.Respond("The destination is part of the grids being moved.");
            return;
        }

        // Everyone sitting in any grid that moves is moved with it
        string refusal = RankProtection.IdentitiesRefusal(
            Context.Caller,
            RankProtectionTargets.PeopleAboard(moving),
            "teleport"
        );
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        BoundingBoxD bounds = BoundingBoxD.CreateInvalid();
        foreach (MyCubeGrid member in moving)
            bounds.Include(member.PositionComp.WorldAABB);

        double radius = Math.Max(1.0, bounds.HalfExtents.Max());
        Vector3D? targetPosition = FindFreePlaceNear(
            destinationEntity.GetPosition(),
            (float)radius
        );
        if (targetPosition == null)
        {
            Context.Respond("No free place to teleport.");
            return;
        }

        MatrixD matrix = grid.WorldMatrix;
        matrix.Translation += targetPosition.Value - bounds.Center;
        grid.Teleport(matrix);
        foreach (MyCubeGrid member in moving)
            member.Physics?.ClearSpeed();

        Context.Respond(
            Inv($"Teleported '{EntityDisplayName(grid)}' ({moving.Count:#,##0} grid(s)) to '{EntityDisplayName(destinationEntity)}'.")
        );
    }

    private bool TryResolveTeleportEntity(string nameOrId, string error, out IMyEntity entity)
    {
        if (string.IsNullOrWhiteSpace(nameOrId))
        {
            if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
            {
                entity = null;
                Context.Respond("Console must specify both source and destination entities.");
                return false;
            }

            MyPlayer caller = Utilities.GetPlayerByIdentityId(Context.Caller.IdentityId);
            MyEntity controlled = caller?.Controller?.ControlledEntity?.Entity;
            if (controlled == null || caller.Character == null || caller.Character.IsDead)
            {
                entity = null;
                Context.Respond("You must be alive in the world to use this command.");
                return false;
            }

            entity = GridOfBlock(controlled);
            return true;
        }

        // A player's name means their ship while they are seated, and their character otherwise
        IMyEntity playerEntity = Utilities
            .GetPlayerByNameOrId(nameOrId)
            ?.Controller?.ControlledEntity?.Entity;
        if (playerEntity != null)
        {
            entity = GridOfBlock(playerEntity);
            return true;
        }

        if (Utilities.TryGetEntityByNameOrId(nameOrId, out IMyEntity found))
        {
            entity = GridOfBlock(found);
            return true;
        }

        entity = null;
        Context.Respond(error);
        return false;
    }

    // A block is moved with the grid it belongs to
    private static IMyEntity GridOfBlock(IMyEntity entity) =>
        entity is MyCubeBlock block ? block.CubeGrid : entity;
}
