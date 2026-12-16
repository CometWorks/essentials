using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

public class PresetBuilderTests
{
    [Fact]
    public void A_block_preset_builds_one_command_per_item_with_conditions()
    {
        BlockPreset preset = new BlockPreset
        {
            Name = "Reactor maintenance",
            Action = BlockPresetAction.Off,
            Conditions =
            [
                new PresetCondition { Condition = "hastype", Parameter = "LargeGrid" },
            ],
            Items =
            [
                new BlockPresetItem
                {
                    Selector = BlockPresetSelector.Type,
                    Value = "Reactor",
                    Delay = "00:00:02",
                },
                new BlockPresetItem
                {
                    Selector = BlockPresetSelector.Subtype,
                    Value = "LargeBlockBatteryBlock",
                },
            ],
        };

        var steps = PresetBuilder.BlockSteps(preset);

        Assert.Equal(2, steps.Count);
        Assert.Equal(
            "!ess admin blocks off type Reactor hastype LargeGrid",
            steps[0].Command
        );
        Assert.Equal(
            "!ess admin blocks off subtype LargeBlockBatteryBlock hastype LargeGrid",
            steps[1].Command
        );
        Assert.Equal(System.TimeSpan.FromSeconds(2), steps[0].Delay);
        Assert.Equal(System.TimeSpan.Zero, steps[1].Delay);
    }

    [Fact]
    public void A_cleanup_preset_builds_targets_or_apply_to_all()
    {
        CleanupPreset all = new CleanupPreset
        {
            Name = "No power",
            ApplyToAll = true,
            Conditions = [new PresetCondition { Condition = "nopower" }],
        };
        var allSteps = PresetBuilder.CleanupSteps(all);
        Assert.Single(allSteps);
        Assert.Equal("!ess admin cleanup delete nopower", allSteps[0].Command);

        CleanupPreset targets = new CleanupPreset
        {
            Name = "Small ships",
            Targets =
            [
                new CleanupTarget
                {
                    Condition = "hasgridtype",
                    Parameter = "ship",
                    Delay = "00:00:03",
                },
                new CleanupTarget { Condition = "blockslessthan", Parameter = "10" },
            ],
            Conditions = [new PresetCondition { Condition = "haspower" }],
        };
        var targetSteps = PresetBuilder.CleanupSteps(targets);
        Assert.Equal(2, targetSteps.Count);
        Assert.Equal(
            "!ess admin cleanup delete hasgridtype ship haspower",
            targetSteps[0].Command
        );
        Assert.Equal(System.TimeSpan.FromSeconds(3), targetSteps[0].Delay);
    }

    [Fact]
    public void Floating_objects_need_no_conditions()
    {
        CleanupPreset preset = new CleanupPreset
        {
            Name = "Loose objects",
            Action = CleanupPresetAction.DeleteFloatingObjects,
        };

        var steps = PresetBuilder.CleanupSteps(preset);
        Assert.Single(steps);
        Assert.Equal("!ess admin cleanup delete floatingobjects", steps[0].Command);
        Assert.Null(PresetBuilder.Problem(preset));
    }

    [Fact]
    public void A_preset_with_nothing_to_do_is_rejected()
    {
        Assert.Equal(
            "the preset needs at least one item",
            PresetBuilder.Problem(new BlockPreset { Name = "Empty" })
        );
        Assert.Equal(
            "the preset needs at least one target, or Apply To All",
            PresetBuilder.Problem(new CleanupPreset { Name = "Empty" })
        );
    }

    [Fact]
    public void Values_with_spaces_are_quoted()
    {
        Assert.Equal("Reactor", PresetBuilder.Quote("Reactor"));
        Assert.Equal("\"Large Reactor\"", PresetBuilder.Quote("Large Reactor"));
    }
}

public class PresetValidationTests
{
    [Fact]
    public void Duplicate_names_across_both_preset_lists_are_reported()
    {
        PluginConfig config = new PluginConfig
        {
            BlockPresets =
            [
                new BlockPreset
                {
                    Name = "Same",
                    Items = [new BlockPresetItem { Value = "Reactor" }],
                },
            ],
            CleanupPresets =
            [
                new CleanupPreset
                {
                    Name = "same",
                    Action = CleanupPresetAction.DeleteFloatingObjects,
                },
            ],
        };

        Assert.Contains(
            ServerPlugin.Features.Administration.ConfigValidator.Validate(config),
            problem => SharedText.ContainsOrdinal(problem, "the name is used more than once")
        );
    }

    [Fact]
    public void Block_selector_options_list_the_categories_then_the_types_once_each()
    {
        var options = ServerPlugin.Features.Support.BlockSelectorOptions.Build(
            new[] { "Reactor", "reactor", " Refinery ", "", null, "Power", "Assembler" }
        );

        Assert.Equal(
            ["Power", "Production", "Weapons", "Assembler", "Reactor", "Refinery"],
            options.ConvertAll(option => option.Value)
        );
        Assert.Equal("General category", options[0].Caption);
        Assert.Equal("Block type", options[options.Count - 1].Caption);
    }

    [Fact]
    public void Block_selector_options_offer_the_categories_when_no_types_are_known()
    {
        var options = ServerPlugin.Features.Support.BlockSelectorOptions.Build(null);

        Assert.Equal(["Power", "Production", "Weapons"], options.ConvertAll(option => option.Value));
    }
}

