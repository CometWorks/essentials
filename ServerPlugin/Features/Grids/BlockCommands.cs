using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using ServerPlugin.Features.Support;
using VRage.ObjectBuilders;
using VRage.Utils;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The admin blocks commands: turn blocks on or off, remove them or count them, by type, by subtype or
/// by general category, on every grid without a pilot or on the grids that match cleanup conditions. A type may be
/// typed with or without the MyObjectBuilder_ prefix. A type or subtype the world does not define
/// stops the command with a reply, and nothing is changed.
/// </summary>
[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class BlockCommands : CleanupCommandBase
{
    [Command("admin blocks on type", "Turn on all blocks of the given type.")]
    public void OnType(string type, params string[] conditions)
    {
        if (TryTypeSelector(type, out BlockSelector selector))
            SwitchBlocks(true, selector, conditions);
    }

    [Command("admin blocks on subtype", "Turn on all blocks of the given subtype.")]
    public void OnSubtype(string subtype, params string[] conditions)
    {
        if (TrySubtypeSelector(subtype, out BlockSelector selector))
            SwitchBlocks(true, selector, conditions);
    }

    [Command("admin blocks off type", "Turn off all blocks of the given type.")]
    public void OffType(string type, params string[] conditions)
    {
        if (TryTypeSelector(type, out BlockSelector selector))
            SwitchBlocks(false, selector, conditions);
    }

    [Command("admin blocks off subtype", "Turn off all blocks of the given subtype.")]
    public void OffSubtype(string subtype, params string[] conditions)
    {
        if (TrySubtypeSelector(subtype, out BlockSelector selector))
            SwitchBlocks(false, selector, conditions);
    }

    [Command("admin blocks remove subtype", "Remove all blocks of the given subtype.")]
    public void RemoveSubtype(string subtype, params string[] conditions)
    {
        if (TrySubtypeSelector(subtype, out BlockSelector selector))
            RemoveBlocks(selector, conditions);
    }

    [Command("admin blocks remove type", "Remove all blocks of the given type.")]
    public void RemoveType(string type, params string[] conditions)
    {
        if (TryTypeSelector(type, out BlockSelector selector))
            RemoveBlocks(selector, conditions);
    }

    // Removing a block is harm to whoever owns or sits in the grid. A grid of a player the caller does
    // not outrank keeps all its blocks, and is counted in skippedGrids. Turning blocks on is not
    // restricted here: it undoes harm.
    private List<MySlimBlock> BlocksCallerMayRemove(List<MySlimBlock> candidates, out int skippedGrids) =>
        KeepUnprotected(candidates, block => block.CubeGrid, out skippedGrids);

    // Switching a block off, a weapon or a power block included, can strand the player who owns or
    // sits in the grid, so it follows the same rule as removing one (and as admin entities poweroff).
    private List<MyFunctionalBlock> BlocksCallerMayDisable(
        List<MyFunctionalBlock> candidates,
        out int skippedGrids
    ) => KeepUnprotected(candidates, block => block.CubeGrid, out skippedGrids);

    // The items whose grid the caller may act on. Every other item is left out, and the grids that
    // held them are counted in skippedGrids.
    private List<T> KeepUnprotected<T>(
        List<T> candidates,
        Func<T, MyCubeGrid> gridOf,
        out int skippedGrids
    )
    {
        List<MyCubeGrid> grids = candidates
            .Select(gridOf)
            .Where(grid => grid != null)
            .GroupBy(grid => grid.EntityId)
            .Select(group => group.First())
            .ToList();
        HashSet<long> allowedIds = new HashSet<long>(
            WithoutProtectedGrids(grids, out skippedGrids).Select(grid => grid.EntityId)
        );
        if (skippedGrids == 0)
            return candidates;

        return candidates
            .Where(item =>
            {
                MyCubeGrid grid = gridOf(item);
                return grid == null || allowedIds.Contains(grid.EntityId);
            })
            .ToList();
    }

    [Command("admin blocks on general", "Turn on all blocks of the specified category.")]
    public void OnGeneral(BlockCategory category, params string[] conditions) =>
        SwitchBlocks(true, CategorySelector(category), conditions);

    [Command("admin blocks off general", "Turn off all blocks of the specified category.")]
    public void OffGeneral(BlockCategory category, params string[] conditions) =>
        SwitchBlocks(false, CategorySelector(category), conditions);

    [Command("admin blocks on category", "Turn on all blocks of the specified category (same as general).")]
    public void OnCategory(BlockCategory category, params string[] conditions) =>
        OnGeneral(category, conditions);

    [Command("admin blocks off category", "Turn off all blocks of the specified category (same as general).")]
    public void OffCategory(BlockCategory category, params string[] conditions) =>
        OffGeneral(category, conditions);

    [Command("admin blocks count category", "Count the blocks of the specified category (same as general).")]
    public void CountCategory(BlockCategory category, params string[] conditions) =>
        CountGeneral(category, conditions);

    [Command("admin blocks remove general", "Not supported for categories. Remove by type or subtype instead.")]
    public void RemoveGeneral(string category, params string[] conditions) => RefuseCategoryRemoval(category);

    [Command("admin blocks remove category", "Not supported for categories. Remove by type or subtype instead.")]
    public void RemoveCategory(string category, params string[] conditions) => RefuseCategoryRemoval(category);

    private void RefuseCategoryRemoval(string category)
    {
        if (!Enum.TryParse(category, true, out BlockCategory parsed) || !Enum.IsDefined(typeof(BlockCategory), parsed))
        {
            Context.Respond(
                $"{category} is not a valid category. Use one of the following: "
                    + string.Join(", ", Enum.GetNames(typeof(BlockCategory)))
            );
            return;
        }

        Context.Respond("Remove action is not supported for categories. Use type or subtype instead.");
    }

    [Command("admin blocks count type", "Count the blocks of the given type.")]
    public void CountType(string type, params string[] conditions)
    {
        if (TryTypeSelector(type, out BlockSelector selector))
            CountBlocks(selector, conditions);
    }

    [Command("admin blocks count subtype", "Count the blocks of the given subtype.")]
    public void CountSubtype(string subtype, params string[] conditions)
    {
        if (TrySubtypeSelector(subtype, out BlockSelector selector))
            CountBlocks(selector, conditions);
    }

    [Command("admin blocks count general", "Count the blocks of the specified category.")]
    public void CountGeneral(BlockCategory category, params string[] conditions) =>
        CountBlocks(CategorySelector(category), conditions);

    /// <summary>What a command selects: blocks of a definition type or subtype, or of a general category.</summary>
    private sealed class BlockSelector
    {
        private readonly Func<MyCubeBlockDefinition, bool> byDefinition;
        private readonly Func<MyFunctionalBlock, bool> byBlock;

        public BlockSelector(
            string description,
            Func<MyCubeBlockDefinition, bool> byDefinition,
            Func<MyFunctionalBlock, bool> byBlock
        )
        {
            Description = description;
            this.byDefinition = byDefinition;
            this.byBlock = byBlock;
        }

        /// <summary>The words that say what was selected, for the reply: of type X, of subtype X, in category X.</summary>
        public string Description { get; }

        /// <summary>
        /// Whether the selection goes by definition, so armor and other simple blocks can be
        /// selected. A category selects functional blocks only.
        /// </summary>
        public bool CanSelectSimpleBlocks => byDefinition != null;

        public bool Matches(MyFunctionalBlock block) =>
            byDefinition != null ? byDefinition(block.BlockDefinition) : byBlock(block);

        public bool Matches(MySlimBlock block) => byDefinition(block.BlockDefinition);
    }

    private bool TryTypeSelector(string type, out BlockSelector selector)
    {
        selector = null;
        if (!BlockDefinitionIndex.Current().TryFindType(type, out MyObjectBuilderType blockType))
        {
            Context.Respond($"Unknown block type '{type}'. Nothing was changed.");
            return false;
        }

        selector = new BlockSelector(
            $"of type {type}",
            definition => definition.Id.TypeId == blockType,
            null
        );
        return true;
    }

    private bool TrySubtypeSelector(string subtype, out BlockSelector selector)
    {
        selector = null;
        if (!BlockDefinitionIndex.Current().TryFindSubtype(subtype, out HashSet<MyStringHash> subtypes))
        {
            Context.Respond($"Unknown block subtype '{subtype}'. Nothing was changed.");
            return false;
        }

        selector = new BlockSelector(
            $"of subtype {subtype}",
            definition => subtypes.Contains(definition.Id.SubtypeId),
            null
        );
        return true;
    }

    private static BlockSelector CategorySelector(BlockCategory category) =>
        new BlockSelector($"in category {category}", null, block => IsBlockTypeOf(block, category));

    /// <summary>
    /// Turns the selected functional blocks on or off. Only a block whose state really changes is
    /// counted. Switching off leaves out the grids of players the caller does not outrank.
    /// </summary>
    private void SwitchBlocks(bool turnOn, BlockSelector selector, string[] conditions)
    {
        if (!TryGetGrids(conditions, out List<MyCubeGrid> grids))
            return;

        List<MyFunctionalBlock> blocks = grids
            .SelectMany(grid => grid.GetFatBlocks().OfType<MyFunctionalBlock>())
            .Where(block => !block.MarkedForClose && selector.Matches(block) && block.Enabled != turnOn)
            .ToList();

        int skipped = 0;
        if (!turnOn)
            blocks = BlocksCallerMayDisable(blocks, out skipped);

        foreach (MyFunctionalBlock block in blocks)
            block.Enabled = turnOn;

        Context.Respond(
            Inv($"{(turnOn ? "Enabled" : "Disabled")} {blocks.Count} blocks {selector.Description}.")
                + (turnOn ? string.Empty : RankProtection.SkippedText(skipped, "grid(s)"))
        );
    }

    /// <summary>
    /// Removes the selected blocks, armor and other simple blocks included. Each goes through the
    /// grid's own removal, which updates the physics, and a block that is already gone is skipped.
    /// </summary>
    private void RemoveBlocks(BlockSelector selector, string[] conditions)
    {
        if (!TryGetGrids(conditions, out List<MyCubeGrid> grids))
            return;

        List<MySlimBlock> matches = grids
            .SelectMany(grid => grid.GetBlocks())
            .Where(selector.Matches)
            .ToList();
        List<MySlimBlock> toRemove = BlocksCallerMayRemove(matches, out int skipped);

        int removed = 0;
        foreach (MySlimBlock block in toRemove)
        {
            MyCubeGrid grid = block.CubeGrid;
            if (grid == null || grid.MarkedForClose || grid.GetCubeBlock(block.Min) != block)
                continue;

            grid.RemoveBlock(block, updatePhysics: grid.Physics != null);
            removed++;
        }

        Context.Respond(
            Inv($"Removed {removed} blocks {selector.Description}.")
                + RankProtection.SkippedText(skipped, "grid(s)")
        );
    }

    /// <summary>Counts the selected blocks. A type or subtype counts every block, armor included.</summary>
    private void CountBlocks(BlockSelector selector, string[] conditions)
    {
        if (!TryGetGrids(conditions, out List<MyCubeGrid> grids))
            return;

        int count = selector.CanSelectSimpleBlocks
            ? grids.Sum(grid => grid.GetBlocks().Count(selector.Matches))
            : grids.Sum(grid =>
                grid.GetFatBlocks().OfType<MyFunctionalBlock>().Count(selector.Matches)
            );
        Context.Respond(Inv($"Counted {count} blocks {selector.Description}."));
    }

    /// <summary>
    /// The grids the command works on: the grids that match the conditions. Without conditions the
    /// scan still runs, so a grid with a pilot is left alone unless haspilot is given. When no grid
    /// matches the command stops with a reply.
    /// </summary>
    private bool TryGetGrids(string[] conditions, out List<MyCubeGrid> grids)
    {
        if (!TryScanCleanupGrids(conditions ?? new string[0], out grids, out string error))
        {
            Context.Respond(error);
            grids = null;
            return false;
        }

        if (grids.Count == 0)
        {
            Context.Respond("No grids found matching the specified conditions.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// The categories are meant, not fixed lists of types: power is every block that produces
    /// electricity (modded ones included), production every production block and oxygen generator,
    /// weapons every block a player can control as a gun.
    /// </summary>
    private static bool IsBlockTypeOf(MyFunctionalBlock block, BlockCategory category)
    {
        switch (category)
        {
            case BlockCategory.Power:
                return ProducesPower(block);

            case BlockCategory.Production:
                return block is MyProductionBlock
                    || block.BlockDefinition.Id.TypeId == typeof(MyObjectBuilder_OxygenGenerator);

            case BlockCategory.Weapons:
                return block is IMyUserControllableGun;

            default:
                throw new ArgumentOutOfRangeException(nameof(category), category, null);
        }
    }

    private static bool ProducesPower(MyFunctionalBlock block)
    {
        MyResourceSourceComponent source = block.Components?.Get<MyResourceSourceComponent>();
        return source != null
            && source.ResourceTypes.Contains(MyResourceDistributorComponent.ElectricityId);
    }

    public enum BlockCategory
    {
        Power,
        Production,
        Weapons,
    }
}
