using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Havok;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using SpaceEngineers.Game.Entities.Blocks;
using SpaceEngineers.Game.ModAPI.Ingame;
using VRage.FileSystem;
using VRage.Game.ModAPI;
using VRageMath;

namespace EssentialsProbe;

// Runs command lines from a file as a made-up caller or as the console, so a rig can drive the
// server without a game client. ProbeIn.txt holds "id<TAB>steamId<TAB>identityId<TAB>level<TAB>name<TAB>line"
// (steamId 0: the console); every reply goes to ProbeOut.txt as "id<TAB>reply", then "id<TAB>#done ms".
internal static class FileCommands
{
    private static string In => Path.Combine(MyFileSystem.UserDataPath, "ProbeIn.txt");
    private static string Out => Path.Combine(MyFileSystem.UserDataPath, "ProbeOut.txt");

    public static void Update()
    {
        if (!File.Exists(In))
            return;

        string[] lines = File.ReadAllLines(In);
        File.Delete(In);
        foreach (string line in lines)
        {
            string[] parts = line.Split(new[] { '\t' }, 6);
            ulong steamId = ulong.Parse(parts[1], CultureInfo.InvariantCulture);
            var caller = new CommandCaller(
                steamId,
                long.Parse(parts[2], CultureInfo.InvariantCulture),
                parts[4],
                (MyPromoteLevel)Enum.Parse(typeof(MyPromoteLevel), parts[3]),
                isConsole: steamId == 0
            );
            Stopwatch watch = Stopwatch.StartNew();
            ServerCommands.Execute(parts[5], caller, new Responder(parts[0]));
            Write(
                parts[0],
                $"#done {watch.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)}"
            );
        }
    }

    private static void Write(string id, string text) =>
        File.AppendAllText(Out, id + "\t" + text.Replace("\r", "").Replace("\n", "\\n") + "\n");

    private sealed class Responder : ICommandResponder
    {
        private readonly string id;

        public Responder(string id) => this.id = id;

        public void Send(in CommandReply reply, in CommandCaller caller)
        {
            if (reply.HasContent)
                Write(id, reply.Text);
        }
    }
}

// Counts the links of the world after every tick, to show that none is missing for a tick
internal static class LinkWatch
{
    private static readonly List<string> Rows = new();
    private static readonly Dictionary<long, Vector3D> Starts = new();
    private static readonly Stopwatch Clock = new();
    private static int left;
    private static string file;

    public static void Start(int ticks, string path)
    {
        Rows.Clear();
        Starts.Clear();
        Clock.Restart();
        left = ticks;
        file = path;
    }

    public static void Update()
    {
        if (left == 0)
            return;

        int mechanical = 0,
            connectors = 0,
            gears = 0,
            grids = 0;
        double moved = 0;
        foreach (MyCubeGrid grid in MyEntities.GetEntities().OfType<MyCubeGrid>())
        {
            if (grid.MarkedForClose || grid.Physics == null)
                continue;

            grids++;
            Vector3D position = grid.PositionComp.GetPosition();
            if (!Starts.TryGetValue(grid.EntityId, out Vector3D start))
                Starts[grid.EntityId] = start = position;
            moved = Math.Max(moved, Vector3D.Distance(start, position));
            foreach (MyCubeBlock block in grid.GetFatBlocks())
            {
                if (block is MyMechanicalConnectionBlockBase joint && Links.Jointed(joint))
                    mechanical++;
                else if (block is MyShipConnector { Connected: true })
                    connectors++;
                else if (block is MyLandingGear gear && gear.GetAttachedEntity() != null)
                    gears++;
            }
        }

        Rows.Add(
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}\t{1}\t{2}\t{3}\t{4}\t{5:0.0000}\t{6:0.0}",
                MySession.Static.GameplayFrameCounter,
                grids,
                mechanical,
                connectors,
                gears,
                moved,
                Clock.Elapsed.TotalMilliseconds
            )
        );
        if (--left == 0)
            File.WriteAllLines(file, Rows);
    }
}

internal static class Links
{
    private static readonly PropertyInfo Constraint =
        typeof(MyMechanicalConnectionBlockBase).GetProperty(
            "Constraint",
            BindingFlags.Instance | BindingFlags.NonPublic
        );

    /// <summary>Attached to its top, and held there by a constraint that is in the physics world</summary>
    public static bool Jointed(MyMechanicalConnectionBlockBase joint) =>
        joint.TopBlock != null && Constraint.GetValue(joint) is HkConstraint { InWorld: true };

    private static string I(FormattableString text) => FormattableString.Invariant(text);

    private static string Cell(MyCubeBlock block) =>
        I($"{block.Min.X},{block.Min.Y},{block.Min.Z}");

    private static string V(Vector3D v) => I($"{v.X:0.0000},{v.Y:0.0000},{v.Z:0.0000}");

    /// <summary>Every grid, block and link of the world as tab separated lines</summary>
    public static void Dump(string path)
    {
        var text = new StringBuilder();
        foreach (MyCubeGrid grid in MyEntities.GetEntities().OfType<MyCubeGrid>())
        {
            if (grid.MarkedForClose || grid.Physics == null)
                continue;

            long id = grid.EntityId;
            MatrixD matrix = grid.WorldMatrix;
            text.AppendLine(
                I(
                    $"G\t{id}\t{grid.DisplayName}\t{(grid.IsStatic ? 1 : 0)}\t{V(matrix.Translation)}\t{V(matrix.Forward)}\t{V(matrix.Up)}\t{V(grid.Physics?.LinearVelocity ?? Vector3.Zero)}\t{V(grid.Physics?.AngularVelocity ?? Vector3.Zero)}\t{grid.BlocksCount}"
                )
            );
            foreach (MySlimBlock slim in grid.GetBlocks())
            {
                MyCubeBlock fat = slim.FatBlock;
                text.AppendLine(
                    I(
                        $"B\t{id}\t{slim.Min.X},{slim.Min.Y},{slim.Min.Z}\t{slim.BlockDefinition.Id.SubtypeName}\t{fat?.OwnerId ?? 0}\t{fat?.IDModule?.ShareMode.ToString() ?? "-"}\t{slim.BuiltBy}\t{slim.Integrity:0.00}\t{(fat as MyTerminalBlock)?.CustomName}"
                    )
                );
                switch (fat)
                {
                    case MyMechanicalConnectionBlockBase joint:
                        text.AppendLine(
                            I(
                                $"M\t{id}\t{Cell(joint)}\t{(Jointed(joint) ? 1 : 0)}\t{joint.TopGrid?.EntityId ?? 0}\t{(joint.TopBlock == null ? "-" : Cell(joint.TopBlock))}"
                            )
                        );
                        break;
                    case MyShipConnector connector:
                        text.AppendLine(
                            I(
                                $"C\t{id}\t{Cell(connector)}\t{(connector.Connected ? 1 : 0)}\t{(connector.Connected ? connector.Other?.CubeGrid.EntityId ?? 0 : 0)}\t{(connector.Connected && connector.Other != null ? Cell(connector.Other) : "-")}"
                            )
                        );
                        break;
                    case MyLandingGear gear:
                        VRage.ModAPI.IMyEntity target = gear.GetAttachedEntity();
                        text.AppendLine(
                            I(
                                $"L\t{id}\t{Cell(gear)}\t{(gear.LockMode == LandingGearMode.Locked ? 1 : 0)}\t{target?.EntityId ?? 0}\t{(target == null ? "-" : target is MyCubeGrid ? "grid" : "voxel")}"
                            )
                        );
                        break;
                }
            }
        }

        File.WriteAllText(path, text.ToString());
    }
}
