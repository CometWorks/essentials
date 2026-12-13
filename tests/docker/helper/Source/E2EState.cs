using System.Collections.Generic;

namespace E2EHelper;

/// <summary>
/// What the helper created in this server process. Command modules are rebuilt for every
/// command, so the bookkeeping lives here. "clear" removes exactly these identities,
/// factions and safe zones; "reset" also forgets whatever could not be removed.
/// </summary>
internal static class E2EState
{
    public static readonly HashSet<long> Identities = new HashSet<long>();

    public static readonly HashSet<long> Factions = new HashSet<long>();

    public static readonly HashSet<long> SafeZones = new HashSet<long>();

    /// <summary>Empties the bookkeeping and returns how many entries it held.</summary>
    public static int Forget()
    {
        int count = Identities.Count + Factions.Count + SafeZones.Count;
        Identities.Clear();
        Factions.Clear();
        SafeZones.Clear();
        return count;
    }
}
