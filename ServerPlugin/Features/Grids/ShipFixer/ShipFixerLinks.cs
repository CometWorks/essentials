using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Cube;
using SpaceEngineers.Game.Entities.Blocks;
using VRage.Game.Entity;
using VRageMath;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

// The links of the grids being fixed: subgrids on their rotors, hinges and pistons, locked
// connectors and locked landing gear, also those from and to grids that stay. The pasted blocks
// have new entity ids, so a link is remembered by the grid and cell of its two ends. The game
// restores only some of these by itself, and only frames later, when the grids may have moved.
internal sealed class ShipFixerLinks
{
    /// <summary>A block, by its cell when its grid is pasted again.</summary>
    private sealed class End(MyCubeBlock block)
    {
        public readonly MyCubeBlock Block = block;
        public readonly MyCubeGrid Grid = block.CubeGrid;
        public readonly Vector3I Cell = block.Min;

        public override string ToString() => Inv($"{Block.DisplayNameText} on {Grid.DisplayName}");
    }

    private sealed class Joint
    {
        public End Base;
        public End Top;
    }

    private sealed class ConnectorLock
    {
        public End Master;
        public End Slave;
        public int Since;
    }

    private sealed class GearLock
    {
        public End Gear;
        public MyEntity Target;

        /// <summary>The door the gear holds on to, null for anything else.</summary>
        public End Door;
        public Vector3D Pivot;
    }

    private static readonly AccessTools.FieldRef<MyShipConnector, bool> IsMaster =
        AccessTools.FieldRefAccess<MyShipConnector, bool>("m_isMaster");
    private static readonly AccessTools.FieldRef<MyShipConnector, MyShipConnector> Other =
        AccessTools.FieldRefAccess<MyShipConnector, MyShipConnector>("m_other");
    private static readonly Action<MyShipConnector, MatrixD?> Weld = AccessTools.MethodDelegate<
        Action<MyShipConnector, MatrixD?>
    >(AccessTools.Method(typeof(MyShipConnector), "Weld", new[] { typeof(MatrixD?) }));

    private static readonly AccessTools.FieldRef<MyLandingGear, MyCubeBlock> Door =
        AccessTools.FieldRefAccess<MyLandingGear, MyCubeBlock>("m_attachedExactBlock");
    private static readonly AccessTools.FieldRef<MyLandingGear, bool> NeedsToRetryLock =
        AccessTools.FieldRefAccess<MyLandingGear, bool>("m_needsToRetryLock");
    private static readonly Action<MyLandingGear> Detach = AccessTools.MethodDelegate<
        Action<MyLandingGear>
    >(AccessTools.Method(typeof(MyLandingGear), "Detach"));
    private static readonly Action<
        MyLandingGear,
        Vector3D,
        MyEntity,
        bool,
        MyCubeBlock
    > AttachEntity = AccessTools.MethodDelegate<
        Action<MyLandingGear, Vector3D, MyEntity, bool, MyCubeBlock>
    >(AccessTools.Method(typeof(MyLandingGear), "AttachEntity"));

    private readonly HashSet<MyCubeGrid> fixedGrids;
    private readonly List<Joint> joints = new();
    private readonly List<ConnectorLock> connectors = new();
    private readonly List<GearLock> gears = new();

    /// <summary>The grids hold on to something that stays, so they must keep their place and speed.</summary>
    public bool Anchored { get; private set; }

    public ShipFixerLinks(List<MyCubeGrid> grids)
    {
        fixedGrids = new HashSet<MyCubeGrid>(grids);
        foreach (MyCubeBlock block in grids.SelectMany(grid => grid.GetFatBlocks()))
        {
            switch (block)
            {
                case MyMechanicalConnectionBlockBase { TopBlock: not null } joint:
                    joints.Add(new Joint { Base = new End(joint), Top = new End(joint.TopBlock) });
                    break;
                case MyShipConnector { Connected: true, Other: not null } connector:
                    Capture(connector);
                    break;
                case MyLandingGear gear:
                    Capture(gear);
                    break;
            }
        }

        // Landing gear of the grids that stay, locked to one of these
        foreach (
            MyLandingGear gear in grids
                .SelectMany(grid => MyCubeGridGroups.Static.Physical.GetGroupNodes(grid))
                .Distinct()
                .Where(grid => !fixedGrids.Contains(grid))
                .SelectMany(grid => grid.GetFatBlocks<MyLandingGear>())
        )
        {
            if (gear.GetAttachedEntity() is MyCubeGrid target && fixedGrids.Contains(target))
                Capture(gear);
        }
    }

    private void Capture(MyShipConnector connector)
    {
        MyShipConnector other = connector.Other;
        bool otherStays = !fixedGrids.Contains(other.CubeGrid);
        Anchored |= otherStays;

        // A pair inside the group is seen from both ends
        bool isMaster = IsMaster(connector);
        if (!isMaster && !otherStays)
            return;

        connectors.Add(
            new ConnectorLock
            {
                Master = new End(isMaster ? connector : other),
                Slave = new End(isMaster ? other : connector),
                Since = connector.TimeOfConnection,
            }
        );
    }

    private void Capture(MyLandingGear gear)
    {
        if (
            gear.GetAttachedEntity() is not MyEntity target
            || gear.GetObjectBuilderCubeBlock()
                is not MyObjectBuilder_LandingGear { GearPivotPosition: { } pivot }
        )
            return;

        Anchored |=
            !fixedGrids.Contains(gear.CubeGrid)
            || target is not MyCubeGrid grid
            || !fixedGrids.Contains(grid);
        gears.Add(
            new GearLock
            {
                Gear = new End(gear),
                Target = target,
                Door = Door(gear) == null ? null : new End(Door(gear)),
                Pivot = Vector3D.Transform(pivot, gear.CubeGrid.WorldMatrix),
            }
        );
    }

    /// <summary>
    /// Attaches everything again. Call it in the same tick the old grids left the world and the
    /// new ones entered it, so no physics step sees a link missing.
    /// </summary>
    public void Restore(Dictionary<MyCubeGrid, MyCubeGrid> pasted)
    {
        // No constraint to a game type: the unit tests load this class without the game
        T Find<T>(End end)
            where T : class =>
            (
                pasted.TryGetValue(end.Grid, out MyCubeGrid grid)
                    ? grid.GetCubeBlock(end.Cell)?.FatBlock
                    : end.Block
            ) as T;

        foreach (Joint link in joints)
        {
            // The pasted base holds the id of its pasted top, and the game attaches it here
            var joint = Find<MyMechanicalConnectionBlockBase>(link.Base);
            joint?.UpdateOnceBeforeFrame();
            if (
                joint?.TopBlock == null
                || joint.TopBlock != Find<MyAttachableTopBlockBase>(link.Top)
            )
                LogLost("subgrid", link.Base, link.Top);
        }

        foreach (ConnectorLock link in connectors)
        {
            var master = Find<MyShipConnector>(link.Master);
            var slave = Find<MyShipConnector>(link.Slave);
            if (master != null && slave != null)
                Lock(master, slave, link.Since);
            if (master is not { Connected: true } || master.Other != slave)
                LogLost("connector lock", link.Master, link.Slave);
        }

        foreach (GearLock link in gears)
        {
            var gear = Find<MyLandingGear>(link.Gear);
            MyEntity target =
                link.Target is MyCubeGrid grid && pasted.TryGetValue(grid, out MyCubeGrid now)
                    ? now
                    : link.Target;
            MyCubeBlock door = link.Door == null ? null : Find<MyCubeBlock>(link.Door);
            if (gear?.CubeGrid.Physics != null && target.Physics != null)
                Lock(gear, target, door, link.Pivot);
            if (gear?.GetAttachedEntity() != target)
                LogLost("landing gear lock", link.Gear, target.DisplayName ?? target.ToString());
        }
    }

    private static void Lock(MyShipConnector master, MyShipConnector slave, int since)
    {
        IsMaster(master) = true;
        IsMaster(slave) = false;
        Other(master) = slave;
        Weld(master, null);

        // The auto unlock timer goes on where it was
        master.TimeOfConnection.ValidateAndSet(since);
        slave.TimeOfConnection.ValidateAndSet(since);
    }

    private static void Lock(MyLandingGear gear, MyEntity target, MyCubeBlock door, Vector3D pivot)
    {
        Detach(gear);
        AttachEntity(gear, pivot, target, false, door);

        // The game's own retry takes the first body it touches, which may be another one
        NeedsToRetryLock(gear) = false;
    }

    private static void LogLost(string kind, End from, object to) =>
        Plugin.Instance.Log.Warning($"Ship fixer could not restore the {kind} of {from} to {to}.");
}
