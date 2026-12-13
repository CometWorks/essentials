using System;
using System.Collections.Generic;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// Which cleanup conditions take a parameter, so a preset can be checked before it runs: a
/// condition that needs one and has none makes the cleanup command fail, and one that is given a
/// parameter it does not take makes it fail too. The names are those of the condition table in
/// CleanupCommandBase, the invert forms (nopower, notype and the like) included. A name that is
/// not listed is left to that command, which refuses it when the preset runs: a condition added
/// to the table later is never blocked here. Keep the two lists in step when a condition is added.
/// </summary>
internal static class PresetConditions
{
    private static readonly HashSet<string> TakeParameter = new HashSet<string>(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "name",
        "blockslessthan",
        "blocksgreaterthan",
        "pcugreaterthan",
        "pculessthan",
        "hasgridtype",
        "hasownertype",
        "playerdistancelessthan",
        "playerdistancegreaterthan",
        "poweredgriddistancegreaterthan",
        "centerdistancelessthan",
        "centerdistancegreaterthan",
        "ownedby",
        "hastype",
        "notype",
        "hastype-fast",
        "notype-fast",
        "hassubtype",
        "nosubtype",
        "hassubtype-fast",
        "nosubtype-fast",
    };

    private static readonly HashSet<string> TakeNoParameter = new HashSet<string>(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "haspower",
        "nopower",
        "insideplanet",
        "haspilot",
    };

    /// <summary>
    /// Whether the condition is known, and if so whether it needs a parameter. False for a name
    /// that is not in the table.
    /// </summary>
    /// <param name="condition">The condition name.</param>
    /// <param name="needsParameter">True when the condition needs a parameter, false when it takes none.</param>
    public static bool TryGet(string condition, out bool needsParameter)
    {
        needsParameter = false;
        string name = condition?.Trim();
        if (string.IsNullOrEmpty(name))
            return false;

        if (TakeParameter.Contains(name))
        {
            needsParameter = true;
            return true;
        }

        return TakeNoParameter.Contains(name);
    }
}
