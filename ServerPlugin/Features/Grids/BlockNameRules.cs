using System;
using System.Collections.Generic;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// How block type and subtype names the admin types are matched against the block definitions of
/// the world, written over plain strings so it runs in the unit tests. A type may be typed with or
/// without the MyObjectBuilder_ prefix and in any case. A name the world does not define is an error
/// that stops the command: it must never match nothing silently, and in a no... condition it must
/// never match every grid. The game side that supplies the definitions is
/// <see cref="BlockDefinitionIndex"/>.
/// </summary>
internal static class BlockNameRules
{
    /// <summary>The prefix every object builder type name starts with.</summary>
    public const string TypePrefix = "MyObjectBuilder_";

    /// <summary>The type of armor blocks, which have no block entity and are not in the fat block list.</summary>
    public const string ArmorType = "MyObjectBuilder_CubeBlock";

    /// <summary>The name without the MyObjectBuilder_ prefix and without surrounding spaces.</summary>
    public static string NormalizeTypeName(string name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        return trimmed.StartsWith(TypePrefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed.Substring(TypePrefix.Length)
            : trimmed;
    }

    /// <summary>The names of a comma separated list, trimmed, without empty entries.</summary>
    public static List<string> SplitNames(string text)
    {
        List<string> names = new List<string>();
        if (text == null)
            return names;

        foreach (string part in text.Split(','))
        {
            string name = part.Trim();
            if (name.Length > 0)
                names.Add(name);
        }

        return names;
    }

    /// <summary>
    /// The definition's own spelling of the type name, or null when the world has no such type.
    /// </summary>
    /// <param name="name">The name as typed.</param>
    /// <param name="knownTypeIds">Every type id the world's block definitions use, with the prefix.</param>
    public static string FindType(string name, IEnumerable<string> knownTypeIds)
    {
        string wanted = NormalizeTypeName(name);
        if (wanted.Length == 0 || knownTypeIds == null)
            return null;

        foreach (string typeId in knownTypeIds)
        {
            if (string.Equals(NormalizeTypeName(typeId), wanted, StringComparison.OrdinalIgnoreCase))
                return typeId;
        }

        return null;
    }

    /// <summary>Whether the type id is the armor type.</summary>
    public static bool IsArmor(string typeId) =>
        string.Equals(NormalizeTypeName(typeId), NormalizeTypeName(ArmorType), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The subtype spellings of the definitions whose subtype is the name (ignoring case), or an
    /// empty list when the world has none.
    /// </summary>
    /// <param name="name">The name as typed.</param>
    /// <param name="definitions">Type id and subtype of every block definition of the world.</param>
    public static List<(string TypeId, string Subtype)> FindSubtypes(
        string name,
        IEnumerable<(string TypeId, string Subtype)> definitions
    )
    {
        List<(string TypeId, string Subtype)> matches = new List<(string TypeId, string Subtype)>();
        string wanted = (name ?? string.Empty).Trim();
        if (wanted.Length == 0 || definitions == null)
            return matches;

        foreach (var definition in definitions)
        {
            if (string.Equals(definition.Subtype, wanted, StringComparison.OrdinalIgnoreCase))
                matches.Add(definition);
        }

        return matches;
    }

    /// <summary>
    /// Reads a comma separated list of block types. Accepts names with or without the prefix, in any
    /// case. Any name the world does not know stops it with an error, and so does armor when it is
    /// not allowed, because conditions only see blocks that have an entity.
    /// </summary>
    /// <param name="text">The list as typed.</param>
    /// <param name="knownTypeIds">Every type id the world's block definitions use.</param>
    /// <param name="allowArmor">Whether the armor type may be named.</param>
    /// <param name="typeIds">The definitions' own spellings of the types, without duplicates.</param>
    /// <param name="error">What was wrong.</param>
    public static bool TryResolveTypes(
        string text,
        IReadOnlyCollection<string> knownTypeIds,
        bool allowArmor,
        out List<string> typeIds,
        out string error
    )
    {
        typeIds = new List<string>();
        error = null;
        foreach (string name in SplitNames(text))
        {
            string typeId = FindType(name, knownTypeIds);
            if (typeId == null)
            {
                error = $"Unknown block type '{name}'.";
                return false;
            }

            if (!allowArmor && IsArmor(typeId))
            {
                error = $"'{name}' is armor, which conditions cannot check.";
                return false;
            }

            if (!typeIds.Contains(typeId))
                typeIds.Add(typeId);
        }

        if (typeIds.Count == 0)
        {
            error = "No block type was given.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Reads a comma separated list of block subtypes, in any case. Any name the world does not
    /// know stops it with an error, and so does a subtype only armor has when armor is not allowed.
    /// </summary>
    /// <param name="text">The list as typed.</param>
    /// <param name="definitions">Type id and subtype of every block definition of the world.</param>
    /// <param name="allowArmor">Whether subtypes of armor may be named.</param>
    /// <param name="subtypes">The definitions' own spellings of the subtypes, without duplicates.</param>
    /// <param name="error">What was wrong.</param>
    public static bool TryResolveSubtypes(
        string text,
        IReadOnlyCollection<(string TypeId, string Subtype)> definitions,
        bool allowArmor,
        out List<string> subtypes,
        out string error
    )
    {
        subtypes = new List<string>();
        error = null;
        foreach (string name in SplitNames(text))
        {
            List<(string TypeId, string Subtype)> matches = FindSubtypes(name, definitions);
            if (matches.Count == 0)
            {
                error = $"Unknown block subtype '{name}'.";
                return false;
            }

            if (!allowArmor && matches.TrueForAll(match => IsArmor(match.TypeId)))
            {
                error = $"'{name}' is armor, which conditions cannot check.";
                return false;
            }

            foreach (var match in matches)
            {
                if (!subtypes.Contains(match.Subtype))
                    subtypes.Add(match.Subtype);
            }
        }

        if (subtypes.Count == 0)
        {
            error = "No block subtype was given.";
            return false;
        }

        return true;
    }
}
