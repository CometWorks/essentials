using System;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The GPS markers that "grids list" leaves for the caller. Every run removes all the markers of
/// the earlier run and adds one for each grid, so a grid that did not move never gets a second
/// marker. Plain text in and out, so the unit tests cover the rule without a game.
/// </summary>
internal static class GridListMarkers
{
    /// <summary>The tag every marker description starts with.</summary>
    internal const string Tag = "[Grids List]";

    private const string BlocksSuffix = " block(s)";

    /// <summary>The description of the marker for one grid.</summary>
    /// <param name="name">The grid name.</param>
    /// <param name="size">The grid size, Large or Small.</param>
    /// <param name="blocks">How many blocks the grid has.</param>
    internal static string Describe(string name, string size, int blocks) =>
        Inv($"{Tag} {name} - {size} - {blocks:#,##0}{BlocksSuffix}");

    /// <summary>
    /// True when the marker was made by "grids list": its description starts with the tag, or it
    /// has the shape of the description older versions wrote (the name, then the size and the
    /// block count) before the tag existed.
    /// </summary>
    /// <param name="name">The name of the marker.</param>
    /// <param name="description">The description of the marker.</param>
    internal static bool IsMarker(string name, string description)
    {
        if (string.IsNullOrEmpty(description))
            return false;

        if (description.StartsWith(Tag, StringComparison.Ordinal))
            return true;

        return name != null
            && description.StartsWith(name + " - ", StringComparison.Ordinal)
            && description.EndsWith(BlocksSuffix, StringComparison.Ordinal);
    }
}
