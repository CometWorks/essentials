using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using VRage.ObjectBuilders;
using VRage.Utils;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The block definitions of the running world, so type and subtype names (modded blocks included)
/// are checked against what the world really has. The matching rules are
/// <see cref="BlockNameRules"/>; this class only reads the game and turns the matched names into
/// the game's own type and subtype keys. It needs a running game, so the unit tests do not cover it.
/// </summary>
internal sealed class BlockDefinitionIndex
{
    private static readonly object Sync = new object();
    private static object cachedFor;
    private static int cachedCount = -1;
    private static BlockDefinitionIndex cached;

    private readonly List<(string TypeId, string Subtype)> definitions;
    private readonly Dictionary<string, MyObjectBuilderType> typesById;
    private readonly Dictionary<string, MyStringHash> subtypeHashes;

    private BlockDefinitionIndex(
        List<(string TypeId, string Subtype)> definitions,
        Dictionary<string, MyObjectBuilderType> typesById,
        Dictionary<string, MyStringHash> subtypeHashes
    )
    {
        this.definitions = definitions;
        this.typesById = typesById;
        this.subtypeHashes = subtypeHashes;
    }

    /// <summary>
    /// The index of the loaded world. It is rebuilt only when the definitions change, which is
    /// when a world loads, so a condition that is checked often does not walk them again.
    /// </summary>
    public static BlockDefinitionIndex Current()
    {
        MyDefinitionManager manager = MyDefinitionManager.Static;
        if (manager == null)
        {
            return new BlockDefinitionIndex(
                new List<(string TypeId, string Subtype)>(),
                new Dictionary<string, MyObjectBuilderType>(StringComparer.Ordinal),
                new Dictionary<string, MyStringHash>(StringComparer.Ordinal)
            );
        }

        List<MyCubeBlockDefinition> blocks = manager
            .GetAllDefinitions()
            .OfType<MyCubeBlockDefinition>()
            .ToList();

        lock (Sync)
        {
            if (cached != null && ReferenceEquals(cachedFor, manager) && cachedCount == blocks.Count)
                return cached;

            List<(string TypeId, string Subtype)> definitions = new List<(string TypeId, string Subtype)>(
                blocks.Count
            );
            Dictionary<string, MyObjectBuilderType> typesById =
                new Dictionary<string, MyObjectBuilderType>(StringComparer.Ordinal);
            Dictionary<string, MyStringHash> subtypeHashes =
                new Dictionary<string, MyStringHash>(StringComparer.Ordinal);

            foreach (MyCubeBlockDefinition block in blocks)
            {
                string typeId = block.Id.TypeId.ToString();
                string subtype = block.Id.SubtypeName ?? string.Empty;
                definitions.Add((typeId, subtype));
                typesById[typeId] = block.Id.TypeId;
                subtypeHashes[subtype] = block.Id.SubtypeId;
            }

            cached = new BlockDefinitionIndex(definitions, typesById, subtypeHashes);
            cachedFor = manager;
            cachedCount = blocks.Count;
            return cached;
        }
    }

    /// <summary>
    /// A comma separated list of types as the game's type keys. An unknown name stops it with an
    /// error.
    /// </summary>
    /// <param name="text">The list as typed, with or without the MyObjectBuilder_ prefix.</param>
    /// <param name="allowArmor">Whether the armor type may be named.</param>
    /// <param name="types">The types.</param>
    /// <param name="error">What was wrong.</param>
    public bool TryResolveTypes(
        string text,
        bool allowArmor,
        out HashSet<MyObjectBuilderType> types,
        out string error
    )
    {
        types = new HashSet<MyObjectBuilderType>();
        if (
            !BlockNameRules.TryResolveTypes(
                text,
                typesById.Keys,
                allowArmor,
                out List<string> typeIds,
                out error
            )
        )
            return false;

        foreach (string typeId in typeIds)
            types.Add(typesById[typeId]);

        return true;
    }

    /// <summary>
    /// A comma separated list of subtypes as the game's subtype keys. An unknown name stops it with
    /// an error.
    /// </summary>
    /// <param name="text">The list as typed.</param>
    /// <param name="allowArmor">Whether subtypes of armor may be named.</param>
    /// <param name="subtypes">The subtypes.</param>
    /// <param name="error">What was wrong.</param>
    public bool TryResolveSubtypes(
        string text,
        bool allowArmor,
        out HashSet<MyStringHash> subtypes,
        out string error
    )
    {
        subtypes = new HashSet<MyStringHash>();
        if (
            !BlockNameRules.TryResolveSubtypes(
                text,
                definitions,
                allowArmor,
                out List<string> names,
                out error
            )
        )
            return false;

        foreach (string name in names)
            subtypes.Add(subtypeHashes[name]);

        return true;
    }

    /// <summary>One type, armor included, for the blocks commands; false when the world has no such type.</summary>
    public bool TryFindType(string name, out MyObjectBuilderType type)
    {
        string typeId = BlockNameRules.FindType(name, typesById.Keys);
        if (typeId == null)
        {
            type = default;
            return false;
        }

        type = typesById[typeId];
        return true;
    }

    /// <summary>One subtype, armor included, for the blocks commands; false when the world has no such subtype.</summary>
    public bool TryFindSubtype(string name, out HashSet<MyStringHash> subtypes)
    {
        subtypes = new HashSet<MyStringHash>();
        foreach (var match in BlockNameRules.FindSubtypes(name, definitions))
            subtypes.Add(subtypeHashes[match.Subtype]);

        return subtypes.Count > 0;
    }
}
