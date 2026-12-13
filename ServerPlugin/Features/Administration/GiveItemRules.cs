using System;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// What the admin give command asks of the item and says about who got it: the type may be typed
/// with or without the object builder prefix, the item must exist, and a player without a
/// character cannot be given anything. The game lookups are passed in, so the rules run without
/// a game.
/// </summary>
internal static class GiveItemRules
{
    /// <summary>The start of every object builder type name.</summary>
    internal const string TypePrefix = "MyObjectBuilder_";

    /// <summary>
    /// The type name without the object builder prefix, ignoring case, so Ore and
    /// MyObjectBuilder_Ore read the same. Blank text stays blank.
    /// </summary>
    /// <param name="typeName">The type name as typed.</param>
    internal static string NormalizeTypeName(string typeName)
    {
        string trimmed = (typeName ?? string.Empty).Trim();
        return trimmed.StartsWith(TypePrefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed.Substring(TypePrefix.Length)
            : trimmed;
    }

    /// <summary>
    /// The full object builder type name for what was typed, or false when nothing was typed.
    /// </summary>
    /// <param name="typeName">The type name as typed, with or without the prefix.</param>
    /// <param name="fullTypeName">The type name with the prefix, or null when none was typed.</param>
    internal static bool TryGetFullTypeName(string typeName, out string fullTypeName)
    {
        string normalized = NormalizeTypeName(typeName);
        fullTypeName = normalized.Length == 0 ? null : TypePrefix + normalized;
        return fullTypeName != null;
    }

    /// <summary>
    /// Checks that the typed type and subtype name an item that exists.
    /// </summary>
    /// <param name="typeName">The type name as typed, with or without the prefix.</param>
    /// <param name="subtype">The subtype name as typed.</param>
    /// <param name="isPhysicalItem">
    /// Asks the game whether a full type name and a subtype are a physical item definition.
    /// </param>
    /// <param name="fullTypeName">The full type name the item was found under, or null.</param>
    internal static bool TryResolve(
        string typeName,
        string subtype,
        Func<string, string, bool> isPhysicalItem,
        out string fullTypeName
    )
    {
        fullTypeName = null;
        if (
            string.IsNullOrWhiteSpace(subtype)
            || !TryGetFullTypeName(typeName, out string full)
            || !isPhysicalItem(full, subtype.Trim())
        )
            return false;

        fullTypeName = full;
        return true;
    }

    /// <summary>The reply when an item went to everyone online.</summary>
    /// <param name="given">How many players received it.</param>
    /// <param name="withoutCharacter">How many were left out because they have no character.</param>
    internal static string EveryoneReply(int given, int withoutCharacter) =>
        withoutCharacter > 0
            ? Inv($"Item(s) given to {given:#,##0} online player(s); skipped {withoutCharacter:#,##0} with no character.")
            : Inv($"Item(s) given to {given:#,##0} online player(s).");

    /// <summary>The reply when the one player asked for has no character.</summary>
    /// <param name="playerName">The player's name.</param>
    internal static string NoCharacterReply(string playerName) =>
        $"{playerName} has no character to give items to.";
}
