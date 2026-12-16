using System;
using System.Collections.Generic;
using System.Globalization;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// What the owner rules need to know about one identity. The plugin fills it from the running game
/// (<see cref="GridOwnership"/>), the tests from plain values, so the rules below need no game.
/// An identity is an NPC when it exists and has no Steam id, and a player when it exists and has a
/// Steam id. An identity that no longer exists is neither.
/// </summary>
internal sealed class IdentityFacts
{
    private readonly Func<long, bool> hasIdentity;
    private readonly Func<long, ulong> steamIdOf;
    private readonly Func<long, bool> isPirate;

    /// <param name="hasIdentity">Whether the identity still exists.</param>
    /// <param name="steamIdOf">The Steam id of the identity; 0 when it has none.</param>
    /// <param name="isPirate">Whether the identity is the pirate identity or in the pirate faction.</param>
    public IdentityFacts(
        Func<long, bool> hasIdentity,
        Func<long, ulong> steamIdOf,
        Func<long, bool> isPirate
    )
    {
        this.hasIdentity = hasIdentity ?? throw new ArgumentNullException(nameof(hasIdentity));
        this.steamIdOf = steamIdOf ?? throw new ArgumentNullException(nameof(steamIdOf));
        this.isPirate = isPirate ?? throw new ArgumentNullException(nameof(isPirate));
    }

    /// <summary>Whether the identity still exists. Identity 0 never does.</summary>
    public bool HasIdentity(long identityId) => identityId != 0 && hasIdentity(identityId);

    /// <summary>An existing identity with no Steam id.</summary>
    public bool IsNpc(long identityId) => HasIdentity(identityId) && steamIdOf(identityId) == 0;

    /// <summary>An existing identity with a Steam id.</summary>
    public bool IsPlayer(long identityId) => HasIdentity(identityId) && steamIdOf(identityId) != 0;

    /// <summary>The pirate identity, or a member of the pirate faction.</summary>
    public bool IsPirate(long identityId) => identityId != 0 && isPirate(identityId);
}

/// <summary>What the cleanup condition ownedby looks for: an owner type, or one identity.</summary>
internal sealed class OwnerFilter
{
    public OwnerFilter(string keyword, long identityId)
    {
        Keyword = keyword;
        IdentityId = identityId;
    }

    /// <summary>One of the keywords of <see cref="OwnerRules"/>, or null when the filter is an identity.</summary>
    public string Keyword { get; }

    /// <summary>The identity to look for; only meaningful when <see cref="Keyword"/> is null.</summary>
    public long IdentityId { get; }
}

/// <summary>
/// The decisions behind the cleanup conditions hasownertype and ownedby, written over plain values
/// so they run in the unit tests. The grid walking that feeds them is <see cref="GridOwnership"/>.
/// <para>
/// The owner of a group of grids is the identity that owns the most functional blocks across the
/// whole group. When several identities own the same highest number, the one with the lowest
/// identity id is the owner, so the answer never depends on the order the game lists blocks in.
/// </para>
/// </summary>
internal static class OwnerRules
{
    public const string Npc = "npc";
    public const string Nobody = "nobody";
    public const string Player = "player";
    public const string Pirates = "pirates";

    /// <summary>
    /// The owner type keyword the text names (any case, plural npcs and players accepted), or null
    /// when it is not one.
    /// </summary>
    public static string Keyword(string value)
    {
        if (value == null)
            return null;

        switch (value.Trim().ToLowerInvariant())
        {
            case "npc":
            case "npcs":
                return Npc;
            case "player":
            case "players":
                return Player;
            case "nobody":
                return Nobody;
            case "pirates":
                return Pirates;
            default:
                return null;
        }
    }

    /// <summary>The keyword for hasownertype; an unknown value is an error that stops the command.</summary>
    public static bool TryParseOwnerType(string value, out string keyword, out string error)
    {
        keyword = Keyword(value);
        if (keyword != null)
        {
            error = null;
            return true;
        }

        error = $"Unknown owner type '{value}'. Use npc, nobody, player or pirates.";
        return false;
    }

    /// <summary>
    /// The filter for ownedby: an owner type keyword, else the identity the lookup finds for the
    /// name, identity id or Steam id, else a plain identity id (an owner whose identity was deleted
    /// can still own blocks). Anything else is an error that stops the command.
    /// </summary>
    /// <param name="value">What the admin typed.</param>
    /// <param name="findIdentity">Looks an identity up by name, identity id or Steam id; null when none matches.</param>
    public static bool TryParseOwnedBy(
        string value,
        Func<string, long?> findIdentity,
        out OwnerFilter filter,
        out string error
    )
    {
        filter = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Condition 'ownedby' needs a player name, an identity id or npc, nobody, player or pirates.";
            return false;
        }

        string keyword = Keyword(value);
        if (keyword != null)
        {
            filter = new OwnerFilter(keyword, 0);
            return true;
        }

        long? identityId = findIdentity?.Invoke(value);
        if (identityId.HasValue)
        {
            filter = new OwnerFilter(null, identityId.Value);
            return true;
        }

        if (
            long.TryParse(
                value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out long numeric
            )
        )
        {
            filter = new OwnerFilter(null, numeric);
            return true;
        }

        error = $"No player or identity called '{value}'.";
        return false;
    }

    /// <summary>
    /// The identity that owns the most blocks, or 0 when no block is owned. Ties go to the lowest
    /// identity id. Entries of 0 (no owner) are not counted.
    /// </summary>
    /// <param name="ownerPerBlock">The owner identity of each block, one entry per block.</param>
    public static long MajorityOwner(IEnumerable<long> ownerPerBlock)
    {
        if (ownerPerBlock == null)
            return 0;

        Dictionary<long, int> counts = new Dictionary<long, int>();
        foreach (long owner in ownerPerBlock)
        {
            if (owner == 0)
                continue;

            counts.TryGetValue(owner, out int count);
            counts[owner] = count + 1;
        }

        long best = 0;
        int bestCount = 0;
        foreach (KeyValuePair<long, int> entry in counts)
        {
            if (entry.Value > bestCount || (entry.Value == bestCount && entry.Key < best))
            {
                best = entry.Key;
                bestCount = entry.Value;
            }
        }

        return best;
    }

    /// <summary>
    /// hasownertype: whether the identity, normally the majority owner of a group, is of the type.
    /// nobody covers no owner at all and an identity that no longer exists.
    /// </summary>
    /// <param name="keyword">npc, nobody, player or pirates.</param>
    /// <param name="identityId">The identity, 0 for none.</param>
    /// <param name="facts">What is known about identities.</param>
    public static bool IdentityIsOfType(string keyword, long identityId, IdentityFacts facts)
    {
        switch (keyword)
        {
            case Nobody:
                return identityId == 0 || !facts.HasIdentity(identityId);
            case Npc:
                return facts.IsNpc(identityId);
            case Player:
                return facts.IsPlayer(identityId);
            case Pirates:
                return facts.IsPirate(identityId);
            default:
                return false;
        }
    }

    /// <summary>
    /// ownedby: whether any block belongs to the owner the filter names. The one exception is
    /// nobody, which means no block has an owner at all.
    /// </summary>
    /// <param name="filter">What ownedby looks for.</param>
    /// <param name="allOwners">Every identity that owns a block (0 left out).</param>
    /// <param name="facts">What is known about identities.</param>
    public static bool AnyOwnerMatches(
        OwnerFilter filter,
        ICollection<long> allOwners,
        IdentityFacts facts
    )
    {
        switch (filter.Keyword)
        {
            case null:
                return allOwners.Contains(filter.IdentityId);
            case Nobody:
                return allOwners.Count == 0;
            default:
                foreach (long owner in allOwners)
                {
                    if (IdentityIsOfType(filter.Keyword, owner, facts))
                        return true;
                }

                return false;
        }
    }
}
