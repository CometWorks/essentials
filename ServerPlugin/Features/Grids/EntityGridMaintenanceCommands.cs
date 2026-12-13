using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using PluginSdk.Commands;
using Sandbox;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage;
using VRage.FileSystem;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Interfaces;
using VRage.ModAPI;
using VRage.Network;
using VRage.ObjectBuilders.Private;
using VRageMath;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class EntityGridMaintenanceCommands : EssentialsCommandModule
{
    private static readonly Dictionary<ulong, DateTime> EntityRefreshCooldowns =
        new Dictionary<ulong, DateTime>();
    private static readonly FieldInfo ReplicationClientStatesField =
        typeof(MyReplicationServer).GetField(
            "m_clientStates",
            BindingFlags.NonPublic | BindingFlags.Instance
        );
    private static readonly MethodInfo ReplicationRemoveForClientMethod =
        typeof(MyReplicationServer)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(method =>
                method.Name == "RemoveForClient" && method.GetParameters().Length == 3
            );
    private static readonly MethodInfo ReplicationForceReplicableMethod =
        typeof(MyReplicationServer)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(method =>
            {
                ParameterInfo[] parameters = method.GetParameters();
                return method.Name == "ForceReplicable"
                    && parameters.Length == 2
                    && parameters[1].ParameterType == typeof(Endpoint);
            });

    [Command("entities refresh", "Resync all entities for the caller.")]
    [Permission(MyPromoteLevel.None)]
    public string EntitiesRefresh()
    {
        if (Context.Caller.IsConsole || Context.Caller.SteamId == 0)
            return "Only players can refresh entity replication.";

        DateTime now = DateTime.UtcNow;
        if (EntityRefreshCooldowns.TryGetValue(Context.Caller.SteamId, out DateTime lastRefresh))
        {
            TimeSpan elapsed = now - lastRefresh;
            if (elapsed < TimeSpan.FromMinutes(1))
                return Inv($"Cooldown active. You can use this command again in {60 - elapsed.TotalSeconds:N0} seconds.");
        }

        MyReplicationServer replicationServer =
            MyMultiplayer.ReplicationLayer as MyReplicationServer;
        if (
            replicationServer == null
            || ReplicationClientStatesField == null
            || ReplicationRemoveForClientMethod == null
            || ReplicationForceReplicableMethod == null
        )
            return "Replication refresh is not available.";

        Endpoint endpoint = new Endpoint(Context.Caller.SteamId, 0);
        object clientStates = ReplicationClientStatesField.GetValue(replicationServer);
        MethodInfo tryGetValue = clientStates?.GetType().GetMethod("TryGetValue");
        if (tryGetValue == null)
            return "Replication client state is not available.";

        object[] args = { endpoint, null };
        if (!(bool)tryGetValue.Invoke(clientStates, args) || args[1] == null)
            return "Could not find your replication client state.";

        object client = args[1];
        FieldInfo replicablesField = client
            .GetType()
            .GetField("Replicables", BindingFlags.Public | BindingFlags.Instance);
        if (replicablesField?.GetValue(client) is not IEnumerable replicables)
            return "Could not enumerate client replicables.";

        List<IMyReplicable> list = new List<IMyReplicable>();
        foreach (object pair in replicables)
        {
            object key = pair.GetType().GetProperty("Key")?.GetValue(pair);
            if (key is IMyReplicable replicable)
                list.Add(replicable);
        }

        foreach (IMyReplicable replicable in list)
        {
            ReplicationRemoveForClientMethod.Invoke(
                replicationServer,
                new object[] { replicable, client, true }
            );
            ReplicationForceReplicableMethod.Invoke(
                replicationServer,
                new object[] { replicable, endpoint }
            );
        }

        // Only a refresh that ran starts the cooldown, so a failed one can be tried again at once
        EntityRefreshCooldowns[Context.Caller.SteamId] = DateTime.UtcNow;
        return Inv($"Forced replication of {list.Count:#,##0} entities.");
    }

    [Command("admin entities kill", "Kill a player or character entity.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public string EntitiesKill(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName))
            return "Usage: !ess admin entities kill <player>";

        string killer = string.IsNullOrWhiteSpace(Context.Caller.Name)
            ? "Console"
            : Context.Caller.Name;

        // An online player is killed through their identity
        if (
            Utilities.GetPlayerByNameOrId(playerName) is MyPlayer player
            && player.Identity != null
            && player.Identity.IdentityId != 0
        )
        {
            string playerRefusal = RankProtection.IdentityRefusal(
                Context.Caller,
                player.Identity.IdentityId,
                "kill"
            );
            if (playerRefusal != null)
                return playerRefusal;

            if (player.Character == null)
                return $"{player.DisplayName} has no character right now.";

            MyVisualScriptLogicProvider.SetPlayersHealth(player.Identity.IdentityId, 0);
            AnnounceKill(player.DisplayName, killer);
            return $"Killed {player.DisplayName}.";
        }

        // An offline player's character. A seated character is not in the entity list, so the
        // identity is asked first.
        IMyIdentity identity = Utilities.GetIdentityByNameOrIds(playerName);
        IMyCharacter character =
            identity == null
                ? null
                : MySession.Static.Players.TryGetIdentity(identity.IdentityId)?.Character;
        if (character == null && Utilities.TryGetEntityByNameOrId(playerName, out IMyEntity entity))
            character = entity as IMyCharacter;

        if (character == null || character is not IMyDestroyableObject destroyable)
            return $"No character found for '{playerName}'.";

        List<long> people = new List<long>();
        if (identity != null)
            people.Add(identity.IdentityId);
        people.AddRange(RankProtectionTargets.PeopleOn(character));

        string characterRefusal = RankProtection.IdentitiesRefusal(Context.Caller, people, "kill");
        if (characterRefusal != null)
            return characterRefusal;

        destroyable.DoDamage(0, MyDamageType.Suicide, true);
        string characterName = EntityDisplayName(character);
        AnnounceKill(characterName, killer);
        return $"Killed {characterName}.";
    }

    private static void AnnounceKill(string victim, string killer) =>
        MyVisualScriptLogicProvider.SendChatMessage(
            $"{victim} was killed by an admin [{killer}]",
            "Server",
            0L,
            MyFontEnum.White
        );

    [Command("admin grids export", "Export a grid to an XML file.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void GridsExport(string gridName, string exportName)
    {
        if (!TryResolveGrid(gridName, out MyCubeGrid grid))
            return;

        string path = GridExportPath(exportName);
        if (File.Exists(path))
        {
            Context.Respond("Export file already exists.");
            return;
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        bool saved = MyObjectBuilderSerializerKeen.SerializeXML(
            path,
            false,
            grid.GetObjectBuilder()
        );
        Context.Respond(saved ? $"Grid saved to {path}" : "Grid export failed.");
    }

    [Command("admin grids import", "Import a grid XML file near a target entity or player.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public string GridsImport(string exportName, string targetName = null)
    {
        IMyEntity target;
        if (string.IsNullOrWhiteSpace(targetName))
        {
            target = GetCallerControlledEntity();
            if (target == null)
                return "Target entity must be specified.";
        }
        else if (!Utilities.TryGetEntityByNameOrId(targetName, out target))
        {
            return "Target entity not found.";
        }

        string path = GridExportPath(exportName);
        if (!File.Exists(path))
            return "File does not exist.";

        if (!MyObjectBuilderSerializerKeen.DeserializeXML(path, out MyObjectBuilder_CubeGrid grid))
            return "Grid import failed.";

        MyEntities.RemapObjectBuilder(grid);
        Vector3D? position = FindFreePlaceNear(
            target.GetPosition(),
            grid.CalculateBoundingSphere().Radius
        );
        if (position == null)
            return "No free place.";

        MyPositionAndOrientation orientation =
            grid.PositionAndOrientation ?? new MyPositionAndOrientation();
        orientation.Position = position.Value;
        grid.PositionAndOrientation = orientation;
        MyEntities.CreateFromObjectBuilderParallel(grid, true);
        return $"Importing grid from {path}";
    }

    private static string GridExportPath(string exportName)
    {
        string fileName = SafeFileStem(exportName);
        if (!fileName.EndsWith(".xml", StringComparison.InvariantCultureIgnoreCase))
            fileName += ".xml";

        return System.IO.Path.Combine(
            MyFileSystem.UserDataPath,
            "Essentials",
            "ExportedGrids",
            fileName
        );
    }

    private static string SafeFileStem(string value)
    {
        string fileName = System.IO.Path.GetFileName(
            string.IsNullOrWhiteSpace(value) ? "grid" : value.Trim()
        );
        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        string sanitized = new string(
            fileName.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()
        );
        return string.IsNullOrWhiteSpace(sanitized)
            ? DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
            : sanitized;
    }

}
