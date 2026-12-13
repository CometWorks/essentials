using System.Collections.Generic;
using PluginSdk.Clustering;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using VRage.Game.ModAPI;

namespace ServerPlugin.Ports.Game;

/// <summary>
/// The real player directory: the game's player collection behind <see cref="IPlayerDirectory"/>.
/// It holds no state and creating it touches nothing; the game is only read when a method runs.
/// </summary>
internal sealed class GamePlayerDirectory : IPlayerDirectory
{
    public IEnumerable<PlayerRecord> Identities()
    {
        MyPlayerCollection players = MySession.Static.Players;
        foreach (IMyIdentity identity in players.GetAllIdentities())
        {
            long identityId = identity.IdentityId;
            yield return new PlayerRecord(
                players.TryGetSteamId(identityId),
                identityId,
                identity.DisplayName,
                IsOnline(players, identityId),
                players.IdentityIsNpc(identityId)
            );
        }
    }

    public IReadOnlyList<PlayerRecord> OnlinePlayers()
    {
        List<PlayerRecord> records = new List<PlayerRecord>();
        foreach (MyPlayer player in Utilities.GetOnlinePlayers())
            records.Add(ToRecord(player));

        return records;
    }

    public bool TryGetOnline(long identityId, out PlayerRecord player)
    {
        MyPlayer found = Utilities.GetPlayerByIdentityId(identityId);
        if (found == null)
        {
            player = default;
            return false;
        }

        player = ToRecord(found);
        return true;
    }

    public bool TryGetIdentityOfSteamId(ulong steamId, out long identityId, out string name)
    {
        MyPlayerCollection players = MySession.Static?.Players;
        if (players == null)
        {
            identityId = 0;
            name = string.Empty;
            return false;
        }

        identityId = players.TryGetIdentityId(steamId);
        name = players.TryGetIdentityNameFromSteamId(steamId) ?? string.Empty;
        return identityId != 0;
    }

    public IReadOnlyList<PlayerRecord> ClusterOnlinePlayers()
    {
        IReadOnlyList<PluginPlayerInfo> clusterPlayers = EssentialsCluster.OnlinePlayers();
        if (clusterPlayers == null)
            return null;

        List<PlayerRecord> records = new List<PlayerRecord>(clusterPlayers.Count);
        foreach (PluginPlayerInfo player in clusterPlayers)
            records.Add(new PlayerRecord(player.SteamId, player.IdentityId, player.Name, true, false));

        return records;
    }

    private static bool IsOnline(MyPlayerCollection players, long identityId) =>
        players.TryGetPlayerId(identityId, out MyPlayer.PlayerId playerId)
        && players.TryGetPlayerById(playerId, out MyPlayer _);

    private static PlayerRecord ToRecord(MyPlayer player)
    {
        long identityId = player.Identity?.IdentityId ?? 0;
        return new PlayerRecord(
            player.Id.SteamId,
            identityId,
            player.DisplayName,
            true,
            player.IsBot || MySession.Static.Players.IdentityIsNpc(identityId)
        );
    }
}
