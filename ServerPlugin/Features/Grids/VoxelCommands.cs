using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PluginSdk.Commands;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Voxels;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Voxels;
using VRageMath;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using Shared.Config;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class VoxelCommands : EssentialsCommandModule
{
    private const string ConfigNotLoaded = "Configuration is not loaded.";

    private static Action<Vector3D, float, byte, MyVoxelBase.OperationType> VoxelOperationOf(MyVoxelBase voxel) =>
        (Action<Vector3D, float, byte, MyVoxelBase.OperationType>)
            Delegate.CreateDelegate(
                typeof(Action<Vector3D, float, byte, MyVoxelBase.OperationType>),
                voxel,
                typeof(MyVoxelBase).GetMethod(
                    "PerformVoxelOperationSphere_Implementation",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )
            );

    [Command("admin voxels protect status", "Show voxel deformation protection settings.")]
    [Permission(MyPromoteLevel.Admin)]
    public string VoxelsProtectStatus()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return ConfigNotLoaded;

        return $"Voxel protection: missiles {ProtectionState(config.ProtectVoxelsFromMissiles)}, "
            + $"meteors {ProtectionState(config.ProtectVoxelsFromMeteors)}, "
            + $"grid collisions {ProtectionState(config.ProtectVoxelsFromGridCollisions)}.";
    }

    [Command(
        "admin voxels protect missiles",
        "Enable or disable protection from missile voxel deformation."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public string VoxelsProtectMissiles(bool enabled)
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return ConfigNotLoaded;

        if (PersistentConfig.ChangeRefusal is string refusal)
            return refusal;

        config.ProtectVoxelsFromMissiles = enabled;
        return $"Missile voxel protection {ProtectionState(enabled)}.";
    }

    [Command(
        "admin voxels protect meteors",
        "Enable or disable protection from meteor voxel deformation."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public string VoxelsProtectMeteors(bool enabled)
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return ConfigNotLoaded;

        if (PersistentConfig.ChangeRefusal is string refusal)
            return refusal;

        config.ProtectVoxelsFromMeteors = enabled;
        return $"Meteor voxel protection {ProtectionState(enabled)}.";
    }

    [Command(
        "admin voxels protect collisions",
        "Enable or disable protection from grid collision voxel deformation."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public string VoxelsProtectCollisions(bool enabled)
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return ConfigNotLoaded;

        if (PersistentConfig.ChangeRefusal is string refusal)
            return refusal;

        config.ProtectVoxelsFromGridCollisions = enabled;
        return $"Grid collision voxel protection {ProtectionState(enabled)}.";
    }

    private static string ProtectionState(bool enabled) => enabled ? "on" : "off";

    [Command("admin voxels reset all", "Reset all voxel maps and planets.")]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsResetAll(bool deleteStorage = false)
    {
        List<MyVoxelBase> voxels = MyEntities
            .GetEntities()
            .OfType<MyVoxelBase>()
            .Where(IsResettableVoxel)
            .GroupBy(voxel => voxel.EntityId)
            .Select(group => group.First())
            .ToList();

        if (
            !ConfirmVoxelReset(
                DeleteOperation("voxels reset all", deleteStorage),
                voxels,
                "voxel map(s) and planet(s)",
                deleteStorage
            )
        )
            return;

        ResetVoxelStorages(voxels, "all voxels", deleteStorage);
    }

    [Command("admin voxels cleanup asteroids", "Reset asteroids without grids or players nearby.")]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsCleanupAsteroids(bool deleteStorage = false)
    {
        List<MyVoxelMap> maps = MyEntities
            .GetEntities()
            .OfType<MyVoxelMap>()
            .Where(map =>
                IsResettableVoxel(map) && !HasGridOrCharacterNear(map.PositionComp.WorldVolume)
            )
            .ToList();

        if (
            !ConfirmVoxelReset(
                DeleteOperation("voxels cleanup asteroids", deleteStorage),
                maps.Cast<MyVoxelBase>().ToList(),
                "asteroid voxel map(s)",
                deleteStorage
            )
        )
            return;

        ResetVoxelStorages(maps.Cast<MyVoxelBase>().ToList(), "unused asteroids", deleteStorage);
    }

    [Command(
        "admin voxels cleanup distant",
        "Reset asteroids without grids or players inside the radius."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsCleanupDistant(double distance = 1000, bool deleteStorage = false)
    {
        string distanceError = VoxelResetArguments.DistanceError(distance);
        if (distanceError != null)
        {
            Context.Respond(distanceError);
            return;
        }

        List<MyVoxelMap> maps = MyEntities
            .GetEntities()
            .OfType<MyVoxelMap>()
            .Where(map =>
                IsResettableVoxel(map)
                && !HasGridOrCharacterNear(
                    new BoundingSphereD(map.PositionComp.GetPosition(), distance)
                )
            )
            .ToList();

        string operation = DeleteOperation(
            "voxels cleanup distant:" + distance.ToString("R", CultureInfo.InvariantCulture),
            deleteStorage
        );
        if (
            !ConfirmVoxelReset(
                operation,
                maps.Cast<MyVoxelBase>().ToList(),
                "distant asteroid voxel map(s)",
                deleteStorage
            )
        )
            return;

        ResetVoxelStorages(maps.Cast<MyVoxelBase>().ToList(), "distant asteroids", deleteStorage);
    }

    [Command("admin voxels reset planets", "Reset all planets.")]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsResetPlanets()
    {
        List<MyPlanet> planets = MyEntities
            .GetEntities()
            .OfType<MyPlanet>()
            .Where(IsResettableVoxel)
            .ToList();

        if (
            !ConfirmVoxelReset(
                "voxels reset planets",
                planets.Cast<MyVoxelBase>().ToList(),
                "planet(s)",
                deleteStorage: false
            )
        )
            return;

        ResetVoxelStorages(planets.Cast<MyVoxelBase>().ToList(), "planets", deleteStorage: false);
    }

    [Command("admin voxels reset planet", "Reset one planet by storage name.")]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsResetPlanet(string planetName)
    {
        if (string.IsNullOrWhiteSpace(planetName))
        {
            Context.Respond("Usage: !ess admin voxels reset planet <planetName>");
            return;
        }

        List<MyPlanet> planets = MyEntities
            .GetEntities()
            .OfType<MyPlanet>()
            .Where(planet =>
                IsResettableVoxel(planet)
                && VoxelName(planet).IndexOf(planetName, StringComparison.OrdinalIgnoreCase) >= 0
            )
            .OrderBy(VoxelName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        switch (planets.Count)
        {
            case 0:
                Context.Respond($"Could not find planet matching '{planetName}'.");
                return;
            case 1:
                string operation =
                    "voxels reset planet:"
                    + planets[0].EntityId.ToString(CultureInfo.InvariantCulture);
                if (
                    !ConfirmVoxelReset(
                        operation,
                        planets.Cast<MyVoxelBase>().ToList(),
                        "planet",
                        deleteStorage: false
                    )
                )
                    return;

                ResetVoxelStorages(
                    planets.Cast<MyVoxelBase>().ToList(),
                    "planet " + VoxelName(planets[0]),
                    deleteStorage: false
                );
                return;
            default:
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(Inv($"Found {planets.Count:#,##0} planets matching '{planetName}':"));
                foreach (MyPlanet planet in planets)
                    sb.AppendLine(VoxelName(planet));

                Context.Respond(sb.ToString());
                return;
        }
    }

    [Command("admin voxels reset area", "Reset voxel damage in a radius around the caller.")]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsResetArea(float radius)
    {
        string radiusError = VoxelResetArguments.RadiusError(radius);
        if (radiusError != null)
        {
            Context.Respond(radiusError);
            return;
        }

        MyCharacter character = GetCallerCharacter(
            "Console cannot use this command. Use !ess admin voxels reset gps <x y z> <radius>."
        );
        if (character == null)
            return;

        Vector3D center = character.PositionComp.GetPosition();
        ResetVoxelAreaAt(center, radius, "voxels reset area");
    }

    [Command(
        "admin voxels reset gps",
        "Reset voxel damage in a radius around a point: x y z, x:y:z or a pasted GPS string, then the radius."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void VoxelsResetGps(params string[] args)
    {
        if (
            !VoxelResetArguments.TryParse(
                args,
                out double x,
                out double y,
                out double z,
                out double radius,
                out string error
            )
        )
        {
            Context.Respond(error);
            return;
        }

        ResetVoxelAreaAt(new Vector3D(x, y, z), (float)radius, "voxels reset gps");
    }

    private void ResetVoxelAreaAt(Vector3D center, float radius, string command)
    {
        BoundingSphereD sphere = new BoundingSphereD(center, radius);

        // The game's own list is shared and must be cleared by whoever uses it, so this one is ours
        List<MyEntity> found = new List<MyEntity>();
        MyGamePruningStructure.GetAllEntitiesInSphere(ref sphere, found);
        List<MyVoxelBase> voxels = found
            .OfType<MyVoxelBase>()
            .Where(voxel => voxel != null && !voxel.MarkedForClose)
            .Select(voxel => voxel.RootVoxel ?? voxel)
            .Where(voxel => voxel != null && !voxel.MarkedForClose)
            .GroupBy(voxel => voxel.EntityId)
            .Select(group => group.First())
            .ToList();

        if (voxels.Count == 0)
        {
            Context.Respond("No voxel maps intersect that area.");
            return;
        }

        string operation = string.Format(
            CultureInfo.InvariantCulture,
            "{0}:{1:R}:{2:R}:{3:R}:{4:R}",
            command,
            center.X,
            center.Y,
            center.Z,
            radius
        );
        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will reset voxel damage on {voxels.Count:#,##0} voxel map(s). Run the same command again within 30 seconds to confirm.")
            )
        )
            return;

        int count = 0;
        foreach (MyVoxelBase voxel in voxels)
        {
            try
            {
                MyShapeSphere shape = new MyShapeSphere { Center = center, Radius = radius };
                MyVoxelGenerator.RevertShape(voxel, shape);

                // The public request refuses a revert around characters and grids, so the event
                // that carries the revert to the clients is raised directly
                MyMultiplayer.RaiseEvent(
                    voxel,
                    VoxelOperationOf,
                    center,
                    radius,
                    (byte)0,
                    MyVoxelBase.OperationType.Revert
                );
                count++;
            }
            catch (Exception ex)
            {
                Plugin.Instance?.Log.Warning(
                    ex,
                    "Failed to reset voxel area on {0} ({1})",
                    VoxelName(voxel),
                    voxel.EntityId
                );
            }
        }

        Context.Respond(VoxelResetText.AreaReply(count));
        Plugin.Instance?.Log.Info(
            "Reset voxel area at {0}, {1}, {2} radius {3} on {4} voxel maps",
            center.X,
            center.Y,
            center.Z,
            radius,
            count
        );
    }

    // The confirmation is armed per operation, so the same command with and without deleteStorage
    // is a different operation and needs its own second run
    private static string DeleteOperation(string operation, bool deleteStorage) =>
        deleteStorage ? operation + ":deleteStorage" : operation;

    private bool ConfirmVoxelReset(
        string operation,
        List<MyVoxelBase> voxels,
        string noun,
        bool deleteStorage
    )
    {
        if (voxels.Count == 0)
        {
            Context.Respond($"Found 0 {noun}.");
            return false;
        }

        int deleteCount = deleteStorage ? voxels.Count(CanDeleteStorage) : 0;
        return ConfirmMaintenance(
            operation,
            VoxelResetText.ConfirmPrompt(voxels.Count, deleteCount, noun)
        );
    }

    private void ResetVoxelStorages(
        IReadOnlyList<MyVoxelBase> voxels,
        string operation,
        bool deleteStorage
    )
    {
        int reset = 0;
        int deleted = 0;
        foreach (MyVoxelBase voxel in voxels)
        {
            try
            {
                if (!IsResettableVoxel(voxel))
                    continue;

                if (deleteStorage && CanDeleteStorage(voxel))
                {
                    DeleteVoxelMap(voxel);
                    deleted++;
                }
                else
                {
                    voxel.Storage.Reset(MyStorageDataTypeFlags.All);
                    reset++;
                }
            }
            catch (Exception ex)
            {
                Plugin.Instance?.Log.Warning(
                    ex,
                    "Failed to reset voxel {0} ({1})",
                    VoxelName(voxel),
                    voxel.EntityId
                );
            }
        }

        Context.Respond(VoxelResetText.StorageReply(reset, deleted));
        Plugin.Instance?.Log.Info(
            "Reset {0} and deleted {1} voxel map(s) for {2}",
            reset,
            deleted,
            operation
        );
    }

    // Only an asteroid is deleted; a planet is always reset
    private static bool CanDeleteStorage(MyVoxelBase voxel) => voxel is MyVoxelMap;

    // The game's close request also removes an untouched asteroid from the clients, which Close
    // alone does not. The asteroid generator hooks the request so that the asteroid never comes
    // back, and that hook is cleared first.
    private static void DeleteVoxelMap(MyVoxelBase voxel)
    {
        voxel.OnEntityCloseRequest = null;
        MyEntities.SendCloseRequest(voxel);
        if (!voxel.MarkedForClose)
            voxel.Close();
    }

    private static bool IsResettableVoxel(MyVoxelBase voxel) =>
        voxel != null
        && !voxel.MarkedForClose
        && voxel.RootVoxel == voxel
        && !string.IsNullOrWhiteSpace(voxel.StorageName)
        && voxel.Storage?.DataProvider != null;

    private static bool HasGridOrCharacterNear(BoundingSphereD sphere)
    {
        List<MyEntity> entities = new List<MyEntity>();
        MyGamePruningStructure.GetAllTopMostEntitiesInSphere(ref sphere, entities);
        return entities.Exists(entity => entity is MyCubeGrid || entity is MyCharacter);
    }

    private static string VoxelName(MyVoxelBase voxel)
    {
        if (!string.IsNullOrWhiteSpace(voxel?.StorageName))
            return voxel.StorageName;

        if (!string.IsNullOrWhiteSpace(voxel?.Name))
            return voxel.Name;

        return voxel?.EntityId.ToString(CultureInfo.InvariantCulture) ?? "<null>";
    }
}
