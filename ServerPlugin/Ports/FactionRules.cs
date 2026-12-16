namespace ServerPlugin.Ports;

/// <summary>The rules about factions that need no game.</summary>
public static class FactionRules
{
    /// <summary>Whether both identities are members of one and the same faction.</summary>
    public static bool AreInSameFaction(IFactionDirectory factions, long identityId, long otherIdentityId) =>
        factions.TryGetFactionOf(identityId, out FactionRecord first)
        && factions.TryGetFactionOf(otherIdentityId, out FactionRecord second)
        && first.FactionId == second.FactionId;
}
