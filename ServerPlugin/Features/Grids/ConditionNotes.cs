using System;
using System.Collections.Generic;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// Warnings about cleanup conditions. The command replies and the config editor show the same text,
/// so an admin sees the warning wherever the condition is written.
/// </summary>
public static class ConditionNotes
{
    /// <summary>The warning for ownedby nobody, which is not the same as hasownertype nobody.</summary>
    public const string OwnedByNobody =
        "OwnedBy Nobody matches grids where no block has an owner. A delete or remove action on it "
        + "is permanent. Check this is what you want, or use HasOwnerType nobody, which goes by the majority owner.";

    /// <summary>Whether the condition and its value are ownedby nobody.</summary>
    /// <param name="condition">The condition word, for example ownedby.</param>
    /// <param name="parameter">The value given to it.</param>
    public static bool IsOwnedByNobody(string condition, string parameter) =>
        string.Equals(condition?.Trim(), "ownedby", StringComparison.OrdinalIgnoreCase)
        && string.Equals(parameter?.Trim(), "nobody", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The warning for a list of conditions typed as one rule text, or null when none applies.
    /// </summary>
    /// <param name="conditions">Words as typed after a cleanup command, for example ownedby nobody notype Beacon.</param>
    public static string For(IReadOnlyList<string> conditions)
    {
        if (conditions == null)
            return null;

        for (int i = 0; i + 1 < conditions.Count; i++)
        {
            if (IsOwnedByNobody(conditions[i], conditions[i + 1]))
                return OwnedByNobody;
        }

        return null;
    }
}
