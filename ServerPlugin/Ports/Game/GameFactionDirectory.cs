using System.Collections.Generic;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;

namespace ServerPlugin.Ports.Game;

/// <summary>
/// The real faction directory: the game's faction collection behind <see cref="IFactionDirectory"/>.
/// It holds no state and creating it touches nothing; the game is only read when a method runs.
/// </summary>
internal sealed class GameFactionDirectory : IFactionDirectory
{
    public bool TryFindByTag(string tag, out FactionRecord faction)
    {
        MyFactionCollection factions = MySession.Static.Factions;
        MyFaction found = factions.TryGetFactionByTag(tag);
        if (found == null)
        {
            faction = default;
            return false;
        }

        faction = ToRecord(factions, found);
        return true;
    }

    public IEnumerable<FactionRecord> All()
    {
        MyFactionCollection factions = MySession.Static.Factions;
        List<FactionRecord> records = new List<FactionRecord>();
        foreach (KeyValuePair<long, MyFaction> pair in factions)
            records.Add(ToRecord(factions, pair.Value));

        return records;
    }

    public bool TryGetFactionOf(long identityId, out FactionRecord faction)
    {
        MyFactionCollection factions = MySession.Static.Factions;
        if (factions.TryGetPlayerFaction(identityId) is not MyFaction found)
        {
            faction = default;
            return false;
        }

        faction = ToRecord(factions, found);
        return true;
    }

    private static FactionRecord ToRecord(MyFactionCollection factions, MyFaction faction) =>
        new FactionRecord(
            faction.FactionId,
            faction.Tag,
            faction.Name,
            factions.IsNpcFaction(faction.FactionId)
        );
}
