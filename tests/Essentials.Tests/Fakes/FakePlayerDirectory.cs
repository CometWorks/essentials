using System.Collections.Generic;
using System.Linq;
using ServerPlugin.Ports;

namespace Essentials.Tests.Fakes;

/// <summary>
/// An in-memory player list behind the player port. It answers only from the records it was
/// given, in the order it was given them; the name, identity id and Steam id matching comes from
/// the shared PlayerLookups code, the same code the real directory runs.
/// </summary>
internal sealed class FakePlayerDirectory : IPlayerDirectory
{
    private readonly List<PlayerRecord> records = new List<PlayerRecord>();
    private List<PlayerRecord>? cluster;

    /// <summary>Adds a record exactly as given, for a case the other methods do not cover.</summary>
    public FakePlayerDirectory Add(PlayerRecord record)
    {
        records.Add(record);
        return this;
    }

    /// <summary>Adds a real player who is online.</summary>
    public FakePlayerDirectory AddOnline(ulong steamId, long identityId, string name)
    {
        records.Add(new PlayerRecord(steamId, identityId, name, isOnline: true, isNpc: false));
        return this;
    }

    /// <summary>Adds an identity whose player is not online.</summary>
    public FakePlayerDirectory AddOffline(ulong steamId, long identityId, string name)
    {
        records.Add(new PlayerRecord(steamId, identityId, name, isOnline: false, isNpc: false));
        return this;
    }

    /// <summary>Adds a non-player identity: it has no Steam id and is never online.</summary>
    public FakePlayerDirectory AddNpc(long identityId, string name)
    {
        records.Add(new PlayerRecord(0, identityId, name, isOnline: false, isNpc: true));
        return this;
    }

    /// <summary>Makes the directory report a cluster view with these players, or none with null.</summary>
    public void SetCluster(IEnumerable<PlayerRecord>? players) =>
        cluster = players == null ? null : players.ToList();

    public IEnumerable<PlayerRecord> Identities()
    {
        foreach (PlayerRecord record in records)
            yield return record;
    }

    public IReadOnlyList<PlayerRecord> OnlinePlayers() =>
        records
            .Where(record => record.IsOnline && !record.IsNpc && !string.IsNullOrEmpty(record.Name))
            .ToList();

    public bool TryGetOnline(long identityId, out PlayerRecord player)
    {
        foreach (PlayerRecord record in records)
        {
            if (record.IsOnline && record.IdentityId == identityId)
            {
                player = record;
                return true;
            }
        }

        player = default;
        return false;
    }

    public bool TryGetIdentityOfSteamId(ulong steamId, out long identityId, out string name)
    {
        foreach (PlayerRecord record in records)
        {
            if (steamId != 0 && record.SteamId == steamId)
            {
                identityId = record.IdentityId;
                name = record.Name ?? string.Empty;
                return true;
            }
        }

        identityId = 0;
        name = string.Empty;
        return false;
    }

    public IReadOnlyList<PlayerRecord>? ClusterOnlinePlayers() => cluster;
}
