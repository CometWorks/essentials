using System;
using System.Collections.Generic;
using ServerPlugin.Ports;

namespace Essentials.Tests.Fakes;

/// <summary>
/// An in-memory faction list behind the faction port. It answers only from the records it was
/// given, in the order it was given them; a tag matches ignoring case, as the game's faction
/// collection does.
/// </summary>
internal sealed class FakeFactionDirectory : IFactionDirectory
{
    private readonly List<FactionRecord> factions = new List<FactionRecord>();
    private readonly Dictionary<long, long> factionOfIdentity = new Dictionary<long, long>();

    /// <summary>Adds a faction.</summary>
    public FakeFactionDirectory Add(long factionId, string tag, string name, bool isNpc = false)
    {
        factions.Add(new FactionRecord(factionId, tag, name, isNpc));
        return this;
    }

    /// <summary>Makes the identity a member of the faction.</summary>
    public FakeFactionDirectory AddMember(long identityId, long factionId)
    {
        factionOfIdentity[identityId] = factionId;
        return this;
    }

    public bool TryFindByTag(string tag, out FactionRecord faction)
    {
        foreach (FactionRecord record in factions)
        {
            if (string.Equals(record.Tag, tag, StringComparison.OrdinalIgnoreCase))
            {
                faction = record;
                return true;
            }
        }

        faction = default;
        return false;
    }

    public IEnumerable<FactionRecord> All()
    {
        foreach (FactionRecord record in factions)
            yield return record;
    }

    public bool TryGetFactionOf(long identityId, out FactionRecord faction)
    {
        if (factionOfIdentity.TryGetValue(identityId, out long factionId))
        {
            foreach (FactionRecord record in factions)
            {
                if (record.FactionId == factionId)
                {
                    faction = record;
                    return true;
                }
            }
        }

        faction = default;
        return false;
    }
}
