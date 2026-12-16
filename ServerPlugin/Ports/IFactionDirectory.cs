using System.Collections.Generic;

namespace ServerPlugin.Ports;

/// <summary>
/// The factions the server knows, as plain records. The plugin backs it with the game's faction
/// collection; tests back it with an in-memory list.
/// </summary>
public interface IFactionDirectory
{
    /// <summary>
    /// The faction with this tag, ignoring case, as the game's faction collection does. Returns
    /// false when there is none.
    /// </summary>
    bool TryFindByTag(string tag, out FactionRecord faction);

    /// <summary>Every faction, in the game's order. Lazy.</summary>
    IEnumerable<FactionRecord> All();

    /// <summary>The faction the identity is a member of. Returns false when it is in none.</summary>
    bool TryGetFactionOf(long identityId, out FactionRecord faction);
}
