using System;
using System.Collections.Generic;
using System.Globalization;

namespace ServerPlugin.Ports;

/// <summary>
/// How a typed name, identity id or Steam id is matched to a player. These are the rules the
/// commands have always used; the game-backed lookups in Utilities and the in-memory fake used
/// by the tests both run this code, so the two cannot drift apart.
/// </summary>
public static class PlayerLookups
{
    /// <summary>
    /// The first identity whose name equals the text (ignoring case), whose identity id is the
    /// text, or whose non-zero Steam id is the text, checked in that order for each identity in
    /// turn. Online or not.
    /// </summary>
    public static PlayerRecord? FindIdentity(this IPlayerDirectory directory, string text)
    {
        foreach (PlayerRecord identity in directory.Identities())
        {
            if (IdentityMatches(identity, text))
                return identity;
        }

        return null;
    }

    /// <summary>The identity id of the online player the text names, or 0 when it names none.</summary>
    public static long ResolveOnlineIdentityId(this IPlayerDirectory directory, string text) =>
        directory.FindOnline(text)?.IdentityId ?? 0;

    /// <summary>
    /// The online player the text names, tried in this order: the first online identity whose
    /// name equals the text, ignoring case (an offline identity of the same name is passed over,
    /// so a player whose name is a number is found by it); an online identity whose id is the
    /// text; an online player whose non-zero Steam id is the text. Null when none.
    /// </summary>
    public static PlayerRecord? FindOnline(this IPlayerDirectory directory, string text)
    {
        foreach (PlayerRecord identity in directory.Identities())
        {
            if (
                string.Equals(identity.Name, text, StringComparison.OrdinalIgnoreCase)
                && directory.TryGetOnline(identity.IdentityId, out PlayerRecord named)
            )
                return named;
        }

        if (
            long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long identityId)
            && directory.TryGetOnline(identityId, out PlayerRecord byIdentity)
        )
            return byIdentity;

        if (
            ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong steamId)
            && steamId != 0
            && directory.TryGetIdentityOfSteamId(steamId, out long steamIdentityId, out string _)
            && directory.TryGetOnline(steamIdentityId, out PlayerRecord bySteamId)
        )
            return bySteamId;

        return null;
    }

    /// <summary>
    /// A player online anywhere in a cluster, by name, identity id or Steam id; null on a plain
    /// server or when the text is blank.
    /// </summary>
    public static PlayerRecord? FindCluster(this IPlayerDirectory directory, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        IReadOnlyList<PlayerRecord> players = directory.ClusterOnlinePlayers();
        if (players == null)
            return null;

        foreach (PlayerRecord player in players)
        {
            if (ClusterMatches(player.Name, player.IdentityId, player.SteamId, text))
                return player;
        }

        return null;
    }

    /// <summary>The name of the identity, or its id as text when it has no name or is unknown.</summary>
    public static string NameOf(this IPlayerDirectory directory, long identityId)
    {
        foreach (PlayerRecord identity in directory.Identities())
        {
            if (identity.IdentityId == identityId)
                return NameOrId(identity.Name, identityId);
        }

        return NameOrId(null, identityId);
    }

    /// <summary>The cluster matching rule: name ignoring case, or the identity id or Steam id as exact text.</summary>
    public static bool ClusterMatches(string name, long identityId, ulong steamId, string text) =>
        string.Equals(name, text, StringComparison.OrdinalIgnoreCase)
        || string.Equals(
            identityId.ToString(CultureInfo.InvariantCulture),
            text,
            StringComparison.Ordinal
        )
        || string.Equals(
            steamId.ToString(CultureInfo.InvariantCulture),
            text,
            StringComparison.Ordinal
        );

    /// <summary>The display name, or the identity id as text when the name is missing.</summary>
    public static string NameOrId(string displayName, long identityId) =>
        displayName ?? identityId.ToString(CultureInfo.InvariantCulture);

    private static bool IdentityMatches(PlayerRecord identity, string text)
    {
        if (string.Equals(identity.Name, text, StringComparison.OrdinalIgnoreCase))
            return true;

        if (
            long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long identityId)
            && identity.IdentityId == identityId
        )
            return true;

        return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong steamId)
            && steamId != 0
            && identity.SteamId == steamId;
    }
}
