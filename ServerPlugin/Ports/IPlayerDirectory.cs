using System.Collections.Generic;

namespace ServerPlugin.Ports;

/// <summary>
/// The players the server knows, as plain records. The plugin backs it with the game's player
/// collection; tests back it with an in-memory list. The matching rules (name, identity id,
/// Steam id) are not part of the port: they live in <see cref="PlayerLookups"/> so both
/// backings share them.
/// </summary>
public interface IPlayerDirectory
{
    /// <summary>Every identity the server knows, online or not, in the game's order. Lazy.</summary>
    IEnumerable<PlayerRecord> Identities();

    /// <summary>The real players online on this server that have a display name.</summary>
    IReadOnlyList<PlayerRecord> OnlinePlayers();

    /// <summary>The player online with this identity id.</summary>
    bool TryGetOnline(long identityId, out PlayerRecord player);

    /// <summary>
    /// The identity the server knows for a Steam id. Returns false, with identity id 0 and an
    /// empty name, when it knows none.
    /// </summary>
    bool TryGetIdentityOfSteamId(ulong steamId, out long identityId, out string name);

    /// <summary>The players online anywhere in the cluster, or null on a plain server.</summary>
    IReadOnlyList<PlayerRecord> ClusterOnlinePlayers();
}
