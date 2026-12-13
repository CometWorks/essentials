using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using ServerPlugin.Features.Grids;

namespace ServerPlugin.Features.Support;

/// <summary>
/// The values a block preset item can select: the general categories and the block types
/// the loaded world defines. The config editor offers them as suggestions, so an admin
/// picks a real type instead of typing one. Subtypes stay free text: with mods there are
/// thousands of them.
/// </summary>
internal static class BlockSelectorOptions
{
    private const string TypePrefix = "MyObjectBuilder_";

    private static readonly object Sync = new object();
    private static object cachedFor;
    private static int cachedCount = -1;
    private static List<(string Value, string Caption)> cached;

    /// <summary>Categories first, then the distinct type names in alphabetical order.</summary>
    public static List<(string Value, string Caption)> Build(IEnumerable<string> typeNames)
    {
        List<(string, string)> options = new List<(string, string)>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string category in Enum.GetNames(typeof(BlockCommands.BlockCategory)))
        {
            if (seen.Add(category))
                options.Add((category, "General category"));
        }

        List<string> types = (typeNames ?? Enumerable.Empty<string>())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        types.Sort(StringComparer.OrdinalIgnoreCase);
        foreach (string type in types)
        {
            if (seen.Add(type))
                options.Add((type, "Block type"));
        }

        return options;
    }

    /// <summary>The options for the loaded world; categories only when no world is loaded.</summary>
    public static List<(string Value, string Caption)> Current()
    {
        try
        {
            MyDefinitionManager manager = MyDefinitionManager.Static;
            if (manager == null)
                return Build(null);

            List<MyCubeBlockDefinition> definitions = manager
                .GetAllDefinitions()
                .OfType<MyCubeBlockDefinition>()
                .ToList();

            // The schema is read often and the definitions change only when the world loads.
            lock (Sync)
            {
                if (
                    cached != null
                    && ReferenceEquals(cachedFor, manager)
                    && cachedCount == definitions.Count
                )
                    return cached;

                cached = Build(
                    definitions
                        .Select(definition => definition.Id.TypeId.ToString())
                        .Where(name => name.StartsWith(TypePrefix, StringComparison.Ordinal))
                        .Select(name => name.Substring(TypePrefix.Length))
                );
                cachedFor = manager;
                cachedCount = definitions.Count;
                return cached;
            }
        }
        catch (Exception ex)
        {
            // No definitions yet (a world is still loading): the categories are still useful.
            Plugin.Instance?.Log.Debug(ex, "Block types are not available yet");
            return Build(null);
        }
    }
}
