using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.ObjectBuilders;
using VRage.ObjectBuilders.Private;
using VRageMath;

namespace E2EHelper;

/// <summary>Spawns grids from the helper's blueprint files and describes the grids of the world.</summary>
internal static class E2EGrids
{
    private const string HelperDirVariable = "E2E_HELPER_DIR";

    // The compiled helper is loaded from Magnetar's cache folder, so its own location says
    // nothing about where the blueprints are. The suite copies the helper to this folder.
    private const string DefaultHelperDir = "/data/dev/e2e-helper";

    private const string TypePrefix = "MyObjectBuilder_";

    /// <summary>The folder with the blueprint files: E2E_HELPER_DIR, else the default dev folder.</summary>
    public static string BlueprintDirectory()
    {
        string root = Environment.GetEnvironmentVariable(HelperDirVariable);
        if (string.IsNullOrEmpty(root))
            root = DefaultHelperDir;
        return Path.Combine(root, "Blueprints");
    }

    /// <summary>Every grid that is in the world and not closing, by entity id.</summary>
    public static List<MyCubeGrid> LiveGrids() =>
        MyEntities
            .GetEntities()
            .OfType<MyCubeGrid>()
            .Where(grid => !grid.MarkedForClose && !grid.Closed)
            .OrderBy(grid => grid.EntityId)
            .ToList();

    public static JsonObject Spawn(
        string blueprint,
        string name,
        long ownerId,
        Vector3D position,
        bool isStatic
    )
    {
        E2EWorld.RequireSession();
        if (string.IsNullOrWhiteSpace(name))
            throw new E2EFailure("the grid needs a name");
        // 0 is the game's "nobody": a grid without an owner is a case the tests cover.
        if (ownerId != 0 && !MySession.Static.Players.HasIdentity(ownerId))
            throw new E2EFailure("no identity " + ArgParse.Inv(ownerId));

        MyObjectBuilder_CubeGrid[] builders = LoadBlueprint(blueprint);
        MyEntities.RemapObjectBuilderCollection(builders);
        PrepareBuilders(builders, name, ownerId, position, isStatic);
        List<MyCubeGrid> created = CreateGrids(builders);
        return JsonObject
            .Ok()
            .Str("name", name)
            .Longs("entityIds", created.Select(grid => grid.EntityId))
            .Int("gridCount", created.Count)
            .Int("blocks", created.Sum(grid => grid.BlocksCount));
    }

    private static MyObjectBuilder_CubeGrid[] LoadBlueprint(string blueprint)
    {
        if (!IsPlainName(blueprint))
            throw new E2EFailure("blueprint names use letters, digits, - and _ only");
        string path = Path.Combine(BlueprintDirectory(), blueprint + ".sbc");
        if (!File.Exists(path))
            throw new E2EFailure("there is no blueprint file " + path);
        if (!MyObjectBuilderSerializerKeen.DeserializeXML(path, out MyObjectBuilder_Definitions definitions))
            throw new E2EFailure("the game could not read the blueprint file " + path);

        MyObjectBuilder_CubeGrid[] grids = definitions.ShipBlueprints?.FirstOrDefault()?.CubeGrids;
        if (grids == null || grids.Length == 0)
            throw new E2EFailure("the blueprint " + blueprint + " has no grids");
        return grids;
    }

    private static bool IsPlainName(string name) => ArgParse.IsPlainWord(name, "-_");

    // The blueprint file keeps its grids around its own origin. Every grid is moved by the same
    // offset so the main grid lands on the requested position and the subgrids keep their place
    // relative to it. All blueprints use the identity orientation, so only positions change.
    private static void PrepareBuilders(
        MyObjectBuilder_CubeGrid[] builders,
        string name,
        long ownerId,
        Vector3D target,
        bool isStatic
    )
    {
        Vector3D offset = target - PositionOf(builders[0]);
        LinkMechanicalParts(builders);
        for (int i = 0; i < builders.Length; i++)
        {
            MyObjectBuilder_CubeGrid builder = builders[i];
            MyPositionAndOrientation placement =
                builder.PositionAndOrientation ?? MyPositionAndOrientation.Default;
            builder.PositionAndOrientation = new MyPositionAndOrientation(
                placement.Position + offset,
                placement.Forward,
                placement.Up
            );
            builder.PersistentFlags |=
                MyPersistentEntityFlags2.InScene | MyPersistentEntityFlags2.CastShadows;
            builder.IsStatic = i == 0 && isStatic;
            builder.DisplayName = i == 0 ? name : name + "-sub" + ArgParse.Inv(i);
            foreach (MyObjectBuilder_CubeBlock block in builder.CubeBlocks)
            {
                block.Owner = ownerId;
                block.BuiltBy = ownerId;
            }
        }
    }

    private static Vector3D PositionOf(MyObjectBuilder_CubeGrid builder) =>
        builder.PositionAndOrientation.HasValue
            ? (Vector3D)builder.PositionAndOrientation.Value.Position
            : Vector3D.Zero;

    // A mechanical top part (rotor head) records the entity id of its base (the stator). The
    // game remaps TopBlockId of the base but not ParentEntityId of the top, so the parent link
    // is set again from the remapped ids: base block TopBlockId -> top block EntityId.
    private static void LinkMechanicalParts(MyObjectBuilder_CubeGrid[] builders)
    {
        Dictionary<long, long> parentOfTop = new Dictionary<long, long>();
        foreach (MyObjectBuilder_CubeBlock block in builders.SelectMany(grid => grid.CubeBlocks))
        {
            if (block is MyObjectBuilder_MechanicalConnectionBlock connection
                && connection.TopBlockId.HasValue
                && connection.TopBlockId.Value != 0)
                parentOfTop[connection.TopBlockId.Value] = connection.EntityId;
        }

        foreach (MyObjectBuilder_CubeBlock block in builders.SelectMany(grid => grid.CubeBlocks))
        {
            if (block is MyObjectBuilder_AttachableTopBlockBase top)
                top.ParentEntityId = parentOfTop.TryGetValue(top.EntityId, out long parent) ? parent : 0;
        }
    }

    // Decision: the grids are created with CreateFromObjectBuilderAndAdd, the call the game's own
    // ModAPI makes and Essentials' ship fixer uses when it is not asked to build in parallel. It
    // is synchronous, so the one JSON reply line can name the new entity ids before the handler
    // returns. CreateFromObjectBuilderParallel only completes in a later frame, and a reply sent
    // from its callback would reach neither Quasar's chat runner nor commands.run, which keep
    // only what is sent before the handler returns. All grids are created in this one call, so a
    // stator and its rotor head both exist before the stator's first update looks for its top.
    private static List<MyCubeGrid> CreateGrids(MyObjectBuilder_CubeGrid[] builders)
    {
        List<MyCubeGrid> created = new List<MyCubeGrid>();
        foreach (MyObjectBuilder_CubeGrid builder in builders)
        {
            MyEntity entity = MyEntities.CreateFromObjectBuilderAndAdd(builder, fadeIn: false);
            if (entity is not MyCubeGrid grid)
            {
                foreach (MyCubeGrid partial in created)
                    partial.Close();
                throw new E2EFailure("the game could not create the grid " + builder.DisplayName);
            }

            created.Add(grid);
        }

        return created;
    }

    public static JsonObject DumpGrids(string namePrefix)
    {
        E2EWorld.RequireSession();
        IEnumerable<JsonObject> rows = LiveGrids()
            .Where(grid =>
                namePrefix == null
                || (grid.DisplayName ?? string.Empty).StartsWith(namePrefix, StringComparison.Ordinal)
            )
            .Select(DescribeGrid);
        return JsonObject.Ok().Objects("grids", rows);
    }

    private static JsonObject DescribeGrid(MyCubeGrid grid)
    {
        SortedSet<long> owners = new SortedSet<long>();
        SortedSet<long> builtBy = new SortedSet<long>();
        SortedDictionary<string, int> types = new SortedDictionary<string, int>(
            StringComparer.Ordinal
        );
        foreach (MySlimBlock block in grid.CubeBlocks)
        {
            owners.Add(block.OwnerId);
            builtBy.Add(block.BuiltBy);
            string type = ShortTypeName(block.BlockDefinition.Id.TypeId);
            types[type] = types.TryGetValue(type, out int count) ? count + 1 : 1;
        }

        List<long> bigOwners = grid.BigOwners == null ? new List<long>() : grid.BigOwners.ToList();
        return new JsonObject()
            .Int("entityId", grid.EntityId)
            .Str("name", grid.DisplayName)
            .Str("size", grid.GridSizeEnum == MyCubeSize.Small ? "Small" : "Large")
            .Bool("static", grid.IsStatic)
            .Int("blocks", grid.BlocksCount)
            .Int("pcu", grid.BlocksPCU)
            .Vec("position", grid.PositionComp.GetPosition())
            .Longs("owners", owners)
            .Longs("bigOwners", bigOwners)
            .Longs("builtBy", builtBy)
            .Longs("group", GroupIds(grid))
            .Raw("types", TypesJson(types))
            .Objects("functional", FunctionalBlocks(grid));
    }

    private static string ShortTypeName(MyObjectBuilderType type)
    {
        string full = type.ToString() ?? string.Empty;
        return full.StartsWith(TypePrefix, StringComparison.Ordinal)
            ? full.Substring(TypePrefix.Length)
            : full;
    }

    private static string TypesJson(SortedDictionary<string, int> types)
    {
        JsonObject json = new JsonObject();
        foreach (KeyValuePair<string, int> pair in types)
            json.Int(pair.Key, pair.Value);
        return json.ToString();
    }

    private static IEnumerable<long> GroupIds(MyCubeGrid grid)
    {
        SortedSet<long> ids = new SortedSet<long> { grid.EntityId };
        if (MyCubeGridGroups.Static != null)
        {
            foreach (MyCubeGrid member in MyCubeGridGroups.Static.Mechanical.GetGroupNodes(grid))
                ids.Add(member.EntityId);
        }

        return ids;
    }

    private static IEnumerable<JsonObject> FunctionalBlocks(MyCubeGrid grid)
    {
        List<JsonObject> rows = new List<JsonObject>();
        foreach (MyCubeBlock block in grid.GetFatBlocks())
        {
            if (block is not MyFunctionalBlock functional)
                continue;
            rows.Add(
                new JsonObject()
                    .Str("type", ShortTypeName(functional.BlockDefinition.Id.TypeId))
                    .Str("subtype", functional.BlockDefinition.Id.SubtypeName)
                    .Bool("enabled", functional.Enabled)
                    .Bool("working", functional.IsWorking)
            );
        }

        return rows;
    }
}
