using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PluginSdk.Clustering;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using ServerPlugin.Ports;
using ServerPlugin.Ports.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;

namespace ServerPlugin;

public static class Utilities
{
    // The real game behind IPlayerDirectory. It holds no state; the game is only read when a lookup runs.
    private static readonly GamePlayerDirectory GamePlayers = new GamePlayerDirectory();

    public static bool TryGetEntityByNameOrId(string nameOrId, out IMyEntity entity)
    {
        if (long.TryParse(nameOrId, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
            return MyAPIGateway.Entities.TryGetEntityById(id, out entity);

        foreach (IMyEntity ent in MyEntities.GetEntities())
        {
            if (
                string.Equals(
                    ent.DisplayName,
                    nameOrId,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                entity = ent;
                return true;
            }
        }

        entity = null;
        return false;
    }

    /// <summary>
    /// The identity the text names: the first whose name, identity id or Steam id it is. The
    /// matching rules are the ones in <see cref="PlayerLookups"/>, shared with the test fake.
    /// </summary>
    public static IMyIdentity GetIdentityByNameOrIds(string playerNameOrIds)
    {
        PlayerRecord? found = GamePlayers.FindIdentity(playerNameOrIds);
        return found.HasValue
            ? MySession.Static.Players.TryGetIdentity(found.Value.IdentityId)
            : null;
    }

    /// <summary>
    /// The online player the text names, by identity id or by name; the rules are the ones in
    /// <see cref="PlayerLookups"/>.
    /// </summary>
    public static MyPlayer GetPlayerByNameOrId(string nameOrPlayerId) =>
        GetPlayerByIdentityId(GamePlayers.ResolveOnlineIdentityId(nameOrPlayerId));

    /// <summary>
    /// A player online anywhere in a cluster, by name, identity id or Steam id; null on a plain
    /// server. A player on another node has an identity on this one but no player.
    /// </summary>
    public static PluginPlayerInfo FindClusterPlayer(string nameOrId)
    {
        if (string.IsNullOrWhiteSpace(nameOrId))
            return null;

        return EssentialsCluster
            .OnlinePlayers()
            ?.FirstOrDefault(player =>
                PlayerLookups.ClusterMatches(player.Name, player.IdentityId, player.SteamId, nameOrId)
            );
    }

    public static MyPlayer GetPlayerByIdentityId(long identityId)
    {
        if (
            MySession.Static.Players.TryGetPlayerId(identityId, out MyPlayer.PlayerId playerId)
            && MySession.Static.Players.TryGetPlayerById(playerId, out MyPlayer player)
        )
            return player;

        return null;
    }

    public static string GetPlayerNameById(long identityId)
    {
        IMyIdentity identity = MySession.Static.Players.TryGetIdentity(identityId);
        return PlayerLookups.NameOrId(identity?.DisplayName, identityId);
    }

    public static ulong GetSteamId(long identityId) =>
        MySession.Static.Players.TryGetSteamId(identityId);

    public static int GetOnlinePlayerCount() =>
        MySession
            .Static.Players.GetOnlinePlayers()
            .Count(player => player.IsRealPlayer && !string.IsNullOrEmpty(player.DisplayName));

    public static List<MyPlayer> GetOnlinePlayers() =>
        MySession
            .Static.Players.GetOnlinePlayers()
            .Where(player => player.IsRealPlayer && !string.IsNullOrEmpty(player.DisplayName))
            .ToList();
}
