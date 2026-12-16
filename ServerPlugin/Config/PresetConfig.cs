using System.Collections.Generic;
using PluginSdk.Config;

namespace Shared.Config;

/// <summary>What a block preset does to its matched blocks.</summary>
public enum BlockPresetAction
{
    [EnumCaption("Turn on")]
    On,

    [EnumCaption("Turn off")]
    Off,

    [EnumCaption("Remove")]
    Remove,
}

/// <summary>How a block preset item selects blocks.</summary>
public enum BlockPresetSelector
{
    [EnumCaption("Type")]
    Type,

    [EnumCaption("Subtype")]
    Subtype,

    [EnumCaption("General category")]
    General,
}

/// <summary>What a cleanup preset does.</summary>
public enum CleanupPresetAction
{
    [EnumCaption("Delete matching grids")]
    Delete,

    [EnumCaption("Delete floating objects")]
    DeleteFloatingObjects,
}

/// <summary>A named block operation. Every item runs as one server command.</summary>
public struct BlockPreset
{
    [StructMember("Unique preset name."), StructCaption]
    public string Name { get; set; }

    [StructMember("What to do with each matched block.")]
    public BlockPresetAction Action { get; set; }

    [StructMember("Conditions every item must match. Same syntax as !ess admin cleanup.")]
    public List<PresetCondition> Conditions { get; set; }

    [StructMember("Blocks to act on.")]
    public List<BlockPresetItem> Items { get; set; }
}

/// <summary>One selector/value pair in a block preset.</summary>
public struct BlockPresetItem
{
    [StructMember("Select by type, subtype or general category.")]
    public BlockPresetSelector Selector { get; set; }

    [StructMember("Type, subtype or category name."), StructCaption]
    public string Value { get; set; }

    [StructMember("Delay after this item (HH:MM:SS, or D:HH:MM:SS for days). Blank means no wait.")]
    public string Delay { get; set; }
}

/// <summary>A named cleanup operation, with the same conditions as the cleanup command.</summary>
public struct CleanupPreset
{
    [StructMember("Unique preset name."), StructCaption]
    public string Name { get; set; }

    [StructMember("Delete matching grids, or floating objects.")]
    public CleanupPresetAction Action { get; set; }

    [StructMember("Use the Conditions once, without a per-target list.")]
    public bool ApplyToAll { get; set; }

    [StructMember("Per-target conditions and delays.")]
    public List<CleanupTarget> Targets { get; set; }

    [StructMember("Conditions added to every target, or used alone with ApplyToAll.")]
    public List<PresetCondition> Conditions { get; set; }
}

/// <summary>One target condition in a cleanup preset, with its own delay.</summary>
public struct CleanupTarget
{
    [StructMember("Condition name, for example nopower or blockslessthan."), StructCaption]
    public string Condition { get; set; }

    [StructMember("The condition parameter. Needed by conditions that compare or match something, left empty for the ones that do not, such as nopower or haspilot.")]
    public string Parameter { get; set; }

    [StructMember("Delay after this target (HH:MM:SS, or D:HH:MM:SS for days). Blank means no wait.")]
    public string Delay { get; set; }
}

/// <summary>A condition shared by every item of a preset.</summary>
public struct PresetCondition
{
    [StructMember("Condition name, for example hastype or haspower."), StructCaption]
    public string Condition { get; set; }

    [StructMember("The condition parameter. Needed by conditions that compare or match something, left empty for the ones that do not, such as nopower or haspilot.")]
    public string Parameter { get; set; }
}
