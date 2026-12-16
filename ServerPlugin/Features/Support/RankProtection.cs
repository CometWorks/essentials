using System.Collections.Generic;
using PluginSdk.Commands;
using ServerPlugin.Ports;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Support;

/// <summary>
/// Rank protection for the commands that act on a player through an identity or a Steam id they
/// were not given by name: the owner of a grid, the pilot of a seat, a member of a faction, an
/// old identity. It answers from the player and administration ports only, so the same rule
/// runs in the plugin and in tests; the parts that read the game (who owns a grid, who sits in a
/// seat) live in <see cref="RankProtectionTargets"/>.
/// <para>
/// The rule is the one <see cref="EssentialsCommandModule.HarmRefusal"/> states: a caller may not
/// do harm to a player whose rank is the same as or higher than their own. The console is never
/// refused, and a caller is never refused for acting on their own identity. An identity with no
/// Steam id (an NPC, or one that never connected) has the rank None.
/// </para>
/// </summary>
internal static class RankProtection
{
    /// <summary>The rank of the identity's player; None when it has no Steam id or is unknown.</summary>
    internal static MyPromoteLevel LevelOfIdentity(long identityId)
    {
        if (identityId == 0)
            return MyPromoteLevel.None;

        foreach (PlayerRecord identity in EssentialsPorts.Players.Identities())
        {
            if (identity.IdentityId == identityId)
                return LevelOf(identity);
        }

        return MyPromoteLevel.None;
    }

    /// <summary>
    /// The refusal for acting on one Steam id, or null when the caller may go ahead. The caller's
    /// own Steam id is never refused.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="steamId">The Steam id of the player the command acts on.</param>
    /// <param name="action">The verb for the refusal text, for example "delete the homes of".</param>
    /// <param name="targetName">The name of the player, for the refusal text.</param>
    internal static string SteamIdRefusal(
        CommandCaller caller,
        ulong steamId,
        string action,
        string targetName
    )
    {
        if (caller.IsConsole || (steamId != 0 && steamId == caller.SteamId))
            return null;

        MyPromoteLevel level =
            steamId == 0 ? MyPromoteLevel.None : EssentialsPorts.Admin.GetPromoteLevel(steamId);
        return EssentialsCommandModule.HarmRefusal(caller, level, action, targetName);
    }

    /// <summary>
    /// The refusal for acting on one identity, or null when the caller may go ahead. The caller's
    /// own identity is never refused.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="identityId">The identity the command acts on.</param>
    /// <param name="action">The verb for the refusal text, for example "eject".</param>
    internal static string IdentityRefusal(CommandCaller caller, long identityId, string action) =>
        IdentitiesRefusal(caller, new[] { identityId }, action);

    /// <summary>
    /// The refusal for the first identity of the list whose rank the caller does not outrank, or
    /// null when the caller may go ahead. The list is read once against the player directory, in
    /// the order given; an id of 0 and the caller's own identity are skipped.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="identityIds">The identities the command acts on.</param>
    /// <param name="action">The verb for the refusal text, for example "delete a grid owned by".</param>
    internal static string IdentitiesRefusal(
        CommandCaller caller,
        IEnumerable<long> identityIds,
        string action
    )
    {
        if (caller.IsConsole)
            return null;

        List<long> ordered = new List<long>();
        HashSet<long> seen = new HashSet<long>();
        foreach (long identityId in identityIds)
        {
            if (identityId != 0 && identityId != caller.IdentityId && seen.Add(identityId))
                ordered.Add(identityId);
        }

        if (ordered.Count == 0)
            return null;

        Dictionary<long, PlayerRecord> records = new Dictionary<long, PlayerRecord>();
        foreach (PlayerRecord identity in EssentialsPorts.Players.Identities())
        {
            if (seen.Contains(identity.IdentityId) && !records.ContainsKey(identity.IdentityId))
                records.Add(identity.IdentityId, identity);
        }

        foreach (long identityId in ordered)
        {
            MyPromoteLevel level = MyPromoteLevel.None;
            string name = PlayerLookups.NameOrId(null, identityId);
            if (records.TryGetValue(identityId, out PlayerRecord record))
            {
                level = LevelOf(record);
                name = PlayerLookups.NameOrId(record.Name, identityId);
            }

            string refusal = EssentialsCommandModule.HarmRefusal(caller, level, action, name);
            if (refusal != null)
                return refusal;
        }

        return null;
    }

    /// <summary>
    /// The identities of the list that a command must leave alone, because their rank is the same
    /// as or higher than the caller's. A bulk command skips these and says how many it skipped.
    /// Empty for the console; the caller's own identity is never in it.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="identityIds">The identities the command would act on.</param>
    internal static HashSet<long> ProtectedIdentities(
        CommandCaller caller,
        IEnumerable<long> identityIds
    )
    {
        HashSet<long> protectedIds = new HashSet<long>();
        if (caller.IsConsole)
            return protectedIds;

        HashSet<long> wanted = new HashSet<long>(identityIds);
        if (wanted.Count == 0)
            return protectedIds;

        foreach (PlayerRecord identity in EssentialsPorts.Players.Identities())
        {
            if (wanted.Contains(identity.IdentityId) && IsProtected(caller, identity))
                protectedIds.Add(identity.IdentityId);
        }

        return protectedIds;
    }

    /// <summary>Every identity on the server that a command must leave alone; see the overload.</summary>
    /// <param name="caller">Who runs the command.</param>
    internal static HashSet<long> ProtectedIdentities(CommandCaller caller)
    {
        HashSet<long> protectedIds = new HashSet<long>();
        if (caller.IsConsole)
            return protectedIds;

        foreach (PlayerRecord identity in EssentialsPorts.Players.Identities())
        {
            if (IsProtected(caller, identity))
                protectedIds.Add(identity.IdentityId);
        }

        return protectedIds;
    }

    /// <summary>
    /// The sentence a bulk command adds to its reply when it skipped protected identities, or an
    /// empty text when it skipped none.
    /// </summary>
    /// <param name="skipped">How many it skipped.</param>
    /// <param name="what">What was skipped, for example "player(s)".</param>
    internal static string SkippedText(int skipped, string what) =>
        skipped <= 0
            ? string.Empty
            : Inv($" Skipped {skipped:#,##0} {what} whose rank is the same as or higher than yours.");

    private static MyPromoteLevel LevelOf(PlayerRecord identity) =>
        identity.SteamId == 0
            ? MyPromoteLevel.None
            : EssentialsPorts.Admin.GetPromoteLevel(identity.SteamId);

    private static bool IsProtected(CommandCaller caller, PlayerRecord identity) =>
        identity.IdentityId != 0
        && identity.IdentityId != caller.IdentityId
        && EssentialsCommandModule.HarmRefusal(caller, LevelOf(identity), "harm", string.Empty)
            != null;
}
