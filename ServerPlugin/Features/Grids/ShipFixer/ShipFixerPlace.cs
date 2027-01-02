using System;
using System.Collections.Generic;
using System.Linq;
using Havok;
using Sandbox.Engine.Physics;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.GameSystems;
using SpaceEngineers.Game.Entities.Blocks;
using VRage;
using VRage.Game.Entity;
using VRageMath;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// Whether a ship is stuck in another grid or the terrain, and the nearest free place outside of it (SE-3526).
/// </summary>
internal sealed class ShipFixerPlace
{
    // Ships at rest reach up to 0.1 m into what they stand on
    private const double TouchM = 0.2;
    private const double StepM = 1;
    private const float MarginM = 0.25f;

    // From the free place the way on has to be free this far at least
    private const double OpenM = 100;

    private readonly List<MyCubeGrid> grids;
    private readonly BoundingBoxD worldBox = BoundingBoxD.CreateInvalid();
    private readonly BoundingBoxD localBox = BoundingBoxD.CreateInvalid();
    private readonly MatrixD frame;
    private readonly List<MyPhysics.HitInfo> hits = new();
    private readonly List<HkBodyCollision> bodies = new();

    internal ShipFixerPlace(List<MyCubeGrid> grids)
    {
        this.grids = grids;
        frame = grids[0].WorldMatrix;
        MatrixD toFrame = MatrixD.Invert(frame);
        foreach (MyCubeGrid grid in grids)
        {
            worldBox.Include(grid.PositionComp.WorldAABB);
            localBox.Include(
                ((BoundingBoxD)grid.PositionComp.LocalAABB).TransformFast(
                    grid.WorldMatrix * toFrame
                )
            );
        }
    }

    /// <summary>
    /// Something goes through the ship: a ray along a row of its blocks, from the middle of the first cell to the middle
    /// of the last one, meets another grid or the terrain. This finds a thin pane between two blocks as well, and leaves
    /// out what the ship only touches. Landing gear counts down to its foot. The terrain has to get past the first and
    /// the last block: it is uneven, and fills the gaps of the gear a ship stands on. A small grid in a hollow block of
    /// the ship, such as a cart in a passage, is on board.
    /// </summary>
    internal bool IsStuck()
    {
        List<MyVoxelBase> voxels = VoxelsIn(worldBox);
        var others = EntitiesIn(worldBox)
            .Where(IsOtherGrid)
            .Where(other => !IsOnBoard((MyCubeGrid)other))
            .ToHashSet();
        if (voxels.Count == 0 && others.Count == 0)
            return false;

        // Deep in the ground there is no surface to meet
        var middle = new BoundingBoxD(new Vector3D(-0.5), new Vector3D(0.5));
        MatrixD there = MatrixD.CreateTranslation(worldBox.Center);
        if (voxels.Exists(voxel => ContentIn(voxel, middle, there).Item2 > 0.4f))
            return true;

        foreach (MyCubeGrid grid in grids)
        {
            var cells = new Dictionary<Vector3I, MySlimBlock>();
            foreach (MySlimBlock block in grid.GetBlocks())
                for (int x = block.Min.X; x <= block.Max.X; x++)
                for (int y = block.Min.Y; y <= block.Max.Y; y++)
                for (int z = block.Min.Z; z <= block.Max.Z; z++)
                    cells[new Vector3I(x, y, z)] = block;

            foreach (Vector3I axis in new[] { Vector3I.UnitX, Vector3I.UnitY, Vector3I.UnitZ })
            foreach (Vector3I first in cells.Keys)
            {
                if (cells.ContainsKey(first - axis))
                    continue;
                Vector3I last = first;
                while (cells.ContainsKey(last + axis))
                    last += axis;
                if (first == last)
                    continue;

                Vector3D along = Vector3D.TransformNormal((Vector3D)axis, grid.WorldMatrix);
                Vector3D from = grid.GridIntegerToWorld(first) - along * ToFoot(cells[first]);
                Vector3D to = grid.GridIntegerToWorld(last) + along * ToFoot(cells[last]);
                if (Meets(from, to, others.Contains) || Meets(to, from, others.Contains))
                    return true;

                Vector3I inner = first;
                while (inner != last && cells[inner] == cells[first])
                    inner += axis;
                Vector3I outer = last;
                while (outer != first && cells[outer] == cells[last])
                    outer -= axis;
                if (Vector3I.Dot(outer - inner, axis) < 0 || voxels.Count == 0)
                    continue;
                double half = grid.GridSize / 2;
                from = grid.GridIntegerToWorld(inner) - along * half;
                to = grid.GridIntegerToWorld(outer) + along * half;
                if (
                    Meets(from, to, top => top is MyVoxelBase)
                    || Meets(to, from, top => top is MyVoxelBase)
                )
                    return true;
            }
        }
        return false;
    }

    // Each of its blocks is in a cell of the ship
    private bool IsOnBoard(MyCubeGrid other) =>
        other
            .GetBlocks()
            .All(block =>
            {
                block.ComputeWorldCenter(out Vector3D middle);
                return grids.Exists(grid =>
                    grid.GetCubeBlock(grid.WorldToGridInteger(middle)) != null
                );
            });

    private static double ToFoot(MySlimBlock block) =>
        block.FatBlock is MyLandingGear ? block.CubeGrid.GridSize / 2 - TouchM : 0;

    private bool Meets(Vector3D from, Vector3D to, Func<MyEntity, bool> wanted)
    {
        hits.Clear();
        MyPhysics.CastRay(from, to, hits, MyPhysics.CollisionLayers.DefaultCollisionLayer);
        return hits.Any(hit =>
            hit.HkHitInfo.GetHitEntity() is MyEntity entity
            && entity.GetTopMostParent() is var top
            && wanted(top)
        );
    }

    /// <summary>
    /// How far to move the ship, or null when there is no free place within the radius.
    ///
    /// The ship must not get into a closed base this way. So a place counts only if the ship could fly on from it in a
    /// straight line, away from where it is now, and out of every grid around it: that is never a room, a courtyard with a
    /// roof or a cave. Each direction is searched from the far end, and the last free place before something is in the way
    /// is the nearest one.
    /// </summary>
    internal Vector3D? FindFree(double radius)
    {
        Vector3 gravity = MyGravityProviderSystem.CalculateNaturalGravityInPoint(worldBox.Center);
        bool falls = gravity.LengthSquared() > 0.01f;
        MatrixD axes = frame;
        if (falls)
        {
            Vector3D up = -Vector3D.Normalize(gravity);
            axes = MatrixD.CreateWorld(
                Vector3D.Zero,
                Vector3D.CalculatePerpendicularVector(up),
                up
            );
        }

        Vector3D? best = null;
        double nearest = radius + StepM / 2;
        for (int x = -1; x <= 1; x++)
        for (int y = falls ? 0 : -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            if (x == 0 && y == 0 && z == 0)
                continue;
            Vector3D direction = Vector3D.Normalize(
                Vector3D.TransformNormal(new Vector3D(x, y, z), axes)
            );
            double end = OpenM;
            bool open;
            while (
                !(open = !EntitiesIn(worldBox.Translate(direction * end)).Any(IsOtherGrid))
                && end < radius + OpenM
            )
                end += StepM;
            if (!open)
                continue;

            double free = end + StepM;
            while (free > StepM && IsFree(direction * (free - StepM)))
                free -= StepM;
            for (; free <= end && free < nearest; free += StepM)
            {
                if (!IsAllowed(direction * free))
                    continue;
                best = direction * free;
                nearest = free;
            }
        }
        return best;
    }

    // The box around the whole ship, with a margin, meets nothing
    private bool IsFree(Vector3D offset)
    {
        var box = new MyOrientedBoundingBoxD(localBox.GetInflated(MarginM), frame);
        box.Center += offset;
        Vector3 half = box.HalfExtent;
        bodies.Clear();
        MyPhysics.GetPenetrationsBox(
            ref half,
            ref box.Center,
            ref box.Orientation,
            bodies,
            MyPhysics.CollisionLayers.BlockPlacementTestCollisionLayer
        );
        if (
            bodies.Any(hit =>
                hit.Body.GetEntity(0u) is MyEntity entity
                && entity.GetTopMostParent() is var top
                && top is not MySafeZone
                && !grids.Contains(top as MyCubeGrid)
            )
        )
            return false;

        // A copy of another node's grid has no body
        return !EntitiesIn(box.GetAABB())
            .Any(entity =>
            {
                BoundingBoxD other = entity.PositionComp.WorldAABB;
                return entity.Physics == null && IsOtherGrid(entity) && box.Intersects(ref other);
            });
    }

    private bool IsAllowed(Vector3D offset)
    {
        BoundingBoxD there = worldBox.Translate(offset);
        MatrixD world = frame;
        world.Translation += offset;
        // Nothing has a surface deep in the ground
        if (VoxelsIn(there).Exists(voxel => ContentIn(voxel, localBox, world).Item1 > 0))
            return false;

        // A ship stays in the safe zones it is in, gets into no other, and no deeper into one it is partly in
        foreach (MySafeZone zone in MySessionComponentSafeZones.SafeZones)
        {
            if (!zone.Enabled)
                continue;
            if (
                zone.SafeZoneBlockId != 0
                && MyEntities.TryGetEntityById(zone.SafeZoneBlockId, out MyCubeBlock block)
                && grids.Contains(block.CubeGrid)
            )
                continue;
            BoundingBoxD here = worldBox;
            ContainmentType before = zone.Containment(ref here);
            ContainmentType after = zone.Containment(ref there);
            bool allowed = before switch
            {
                ContainmentType.Contains => after == ContainmentType.Contains,
                ContainmentType.Disjoint => after == ContainmentType.Disjoint,
                _ => after == ContainmentType.Disjoint
                    || after == ContainmentType.Intersects
                        && Vector3D.DistanceSquared(there.Center, zone.PositionComp.GetPosition())
                            >= Vector3D.DistanceSquared(
                                here.Center,
                                zone.PositionComp.GetPosition()
                            ),
            };
            if (!allowed)
                return false;
        }
        return true;
    }

    private static MyTuple<float, float> ContentIn(
        MyVoxelBase voxel,
        BoundingBoxD box,
        MatrixD world
    ) => voxel.Storage == null ? default : voxel.GetVoxelContentInBoundingBox_Fast(box, world);

    private bool IsOtherGrid(MyEntity entity) =>
        entity is MyCubeGrid { MarkedForClose: false, IsPreview: false } grid
        && !grids.Contains(grid);

    private static List<MyEntity> EntitiesIn(BoundingBoxD box)
    {
        var found = new List<MyEntity>();
        MyEntities.GetTopMostEntitiesInBox(ref box, found);
        return found;
    }

    private static List<MyVoxelBase> VoxelsIn(BoundingBoxD box)
    {
        var found = new List<MyVoxelBase>();
        MyGamePruningStructure.GetAllVoxelMapsInBox(ref box, found);
        return found;
    }
}
