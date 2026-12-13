using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Features.Automation;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Core;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The saved block and cleanup preset commands (runpreset, runcleanup, presets, cancelpreset), run
/// through the host dispatcher against the in-memory configuration and a real step director that
/// records the command lines it would run instead of dispatching them.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class PresetCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string NotLoaded = "Configuration is not loaded.";

    private readonly CommandHarness harness = new CommandHarness(typeof(PresetCommands));
    private readonly CapturingLogger log = new CapturingLogger();
    private readonly List<string> executed = new List<string>();
    private AutoCommandExecutor? executor;

    public PresetCommandsTests()
    {
        EssentialsPorts.Log = () => log;
        EssentialsPorts.AutoCommands = () => executor;

        StepDirector.Clear();
        WorldSession.End();
        WorldSession.Begin();
        StepDirector.ErrorHandler = (_, _) => { };
    }

    public void Dispose()
    {
        executor?.Dispose();
        StepDirector.Clear();
        WorldSession.End();
        harness.Dispose();
    }

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private string?[] Lines(CommandCaller caller, string line) =>
        harness.Run(caller, line).Select(reply => reply.Text).ToArray();

    /// <summary>Uses the configuration, with an executor behind it unless told not to.</summary>
    private void UseConfig(PluginConfig configuration, bool withExecutor = true)
    {
        harness.Config = configuration;
        if (!withExecutor)
            return;

        executor?.Dispose();
        AutoCommandExecutor created = new AutoCommandExecutor(configuration, log);

        // The executor installs its own step runner, which reaches the game; the tests record instead.
        StepDirector.StepExecutor = step => executed.Add(step.Command);
        executor = created;
    }

    private static void Pump()
    {
        for (int pass = 0; pass < 6; pass++)
            StepDirector.Update();
    }

    private static BlockPresetItem Item(BlockPresetSelector selector, string value, string delay = "") =>
        new BlockPresetItem
        {
            Selector = selector,
            Value = value,
            Delay = delay,
        };

    private static BlockPreset Block(string name, BlockPresetAction action, params BlockPresetItem[] items) =>
        new BlockPreset
        {
            Name = name,
            Action = action,
            Items = items.ToList(),
            Conditions = new List<PresetCondition>(),
        };

    private static CleanupPreset CleanupAll(string name, params PresetCondition[] conditions) =>
        new CleanupPreset
        {
            Name = name,
            Action = CleanupPresetAction.Delete,
            ApplyToAll = true,
            Conditions = conditions.ToList(),
        };

    private static PluginConfig SampleConfig() =>
        new PluginConfig
        {
            BlockPresets =
            [
                Block(
                    "Night",
                    BlockPresetAction.Off,
                    Item(BlockPresetSelector.Type, "Reactor", "00:00:02"),
                    Item(BlockPresetSelector.Subtype, "Large Gyro")
                ),
                Block(
                    "Quick",
                    BlockPresetAction.On,
                    Item(BlockPresetSelector.General, "Power"),
                    Item(BlockPresetSelector.Type, "Battery")
                ),
                Block("Empty", BlockPresetAction.On),
                Block("Blank", BlockPresetAction.On, Item(BlockPresetSelector.Type, " ")),
                new BlockPreset { Name = "NullItems" },
            ],
            CleanupPresets =
            [
                CleanupAll("Sweep", new PresetCondition { Condition = "nopower" }),
                CleanupAll("NoCondition"),
                new CleanupPreset { Name = "Floating", Action = CleanupPresetAction.DeleteFloatingObjects },
                new CleanupPreset
                {
                    Name = "Targets",
                    Action = CleanupPresetAction.Delete,
                    Targets =
                    [
                        new CleanupTarget { Condition = "blockslessthan", Parameter = "10", Delay = "00:00:01" },
                    ],
                },
                new CleanupPreset { Name = "NoTargets", Action = CleanupPresetAction.Delete },
            ],
        };

    // permission levels

    [Fact]
    public void Every_command_of_the_class_needs_Admin()
    {
        string[] expected = { "admin runpreset", "admin runcleanup", "admin presets", "admin cancelpreset" };
        List<string> seen = new List<string>();

        foreach (
            MethodInfo method in typeof(PresetCommands).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )
        )
        {
            CommandAttribute? command = method.GetCustomAttribute<CommandAttribute>();
            if (command == null)
                continue;

            PermissionAttribute? permission = method.GetCustomAttribute<PermissionAttribute>();
            Assert.NotNull(permission);
            Assert.Equal(MyPromoteLevel.Admin, permission.Level);
            seen.Add(command.Command);
        }

        Assert.Equal(expected.OrderBy(name => name, StringComparer.Ordinal), seen.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(MyPromoteLevel.None)]
    [InlineData(MyPromoteLevel.Scripter)]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Every_command_is_refused_below_Admin_and_starts_nothing(MyPromoteLevel level)
    {
        UseConfig(SampleConfig());

        foreach (
            string line in new[]
            {
                "!ess admin runpreset Night",
                "!ess admin runcleanup Sweep",
                "!ess admin presets",
                "!ess admin cancelpreset Night",
            }
        )
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
            Assert.Equal("Essentials", reply.Author);
        }

        Assert.Empty(StepDirector.SnapshotDetails());
        Pump();
        Assert.Empty(executed);
    }

    // runpreset

    [Fact]
    public void Runpreset_queues_the_block_preset_as_one_run_with_its_command_lines()
    {
        UseConfig(SampleConfig());

        string? text = Reply(Callers.Admin, "!ess admin runpreset Night");

        Assert.Equal("Block preset 'Night' started with 2 step(s).", text);
        StepDirector.RunInfo run = Assert.Single(StepDirector.SnapshotDetails());
        Assert.Equal("preset:Night", run.Source);
        Assert.Equal(2, run.StepCount);
        Assert.Null(run.Owner);
    }

    [Fact]
    public void Runpreset_runs_the_steps_in_order_with_the_selectors_actions_and_quoting()
    {
        UseConfig(SampleConfig());

        Reply(Callers.Admin, "!ess admin runpreset Quick");
        Pump();

        Assert.Equal(
            new[] { "!ess admin blocks on general Power", "!ess admin blocks on type Battery" },
            executed
        );
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runpreset_waits_for_the_delay_of_an_item_before_the_next_one()
    {
        UseConfig(SampleConfig());

        Reply(Callers.Admin, "!ess admin runpreset Night");
        Pump();

        Assert.Equal(new[] { "!ess admin blocks off type Reactor" }, executed);
        StepDirector.RunInfo run = Assert.Single(StepDirector.SnapshotDetails());
        Assert.Equal(1, run.StepIndex);
    }

    [Fact]
    public void Runpreset_finds_the_preset_ignoring_case_and_names_it_as_saved()
    {
        UseConfig(SampleConfig());

        string? text = Reply(Callers.Admin, "!ess admin runpreset quick");

        Assert.Equal("Block preset 'Quick' started with 2 step(s).", text);
        Assert.Equal("preset:Quick", Assert.Single(StepDirector.SnapshotDetails()).Source);
    }

    [Fact]
    public void Runpreset_quotes_a_value_with_spaces()
    {
        UseConfig(
            new PluginConfig
            {
                BlockPresets = [Block("Gyros", BlockPresetAction.Remove, Item(BlockPresetSelector.Subtype, "Large Gyro"))],
            }
        );

        Reply(Callers.Admin, "!ess admin runpreset Gyros");
        Pump();

        Assert.Equal(new[] { "!ess admin blocks remove subtype \"Large Gyro\"" }, executed);
    }

    [Fact]
    public void Runpreset_of_an_unknown_name_says_so_and_starts_nothing()
    {
        UseConfig(SampleConfig());

        Assert.Equal("No block preset named 'Ghost'.", Reply(Callers.Admin, "!ess admin runpreset Ghost"));
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Theory]
    [InlineData("Empty", "the preset needs at least one item")]
    [InlineData("NullItems", "the preset needs at least one item")]
    [InlineData("Blank", "every block item needs a value")]
    public void Runpreset_of_a_preset_with_a_problem_names_the_problem_and_starts_nothing(
        string name,
        string problem
    )
    {
        UseConfig(SampleConfig());

        Assert.Equal(
            "Block preset '" + name + "' cannot run: " + problem + ".",
            Reply(Callers.Admin, "!ess admin runpreset " + name)
        );
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runpreset_without_an_executor_says_auto_commands_are_not_available()
    {
        UseConfig(SampleConfig(), withExecutor: false);

        Assert.Equal("Auto commands are not available.", Reply(Callers.Admin, "!ess admin runpreset Night"));
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runpreset_without_a_loaded_world_says_so_and_starts_nothing()
    {
        UseConfig(SampleConfig());
        WorldSession.End();

        Assert.Equal("No world is loaded.", Reply(Callers.Admin, "!ess admin runpreset Night"));
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runpreset_with_an_unloaded_configuration_finds_no_preset()
    {
        UseConfig(SampleConfig());
        harness.Config = null;

        Assert.Equal("No block preset named 'Night'.", Reply(Callers.Admin, "!ess admin runpreset Night"));
        Assert.Equal("No cleanup preset named 'Sweep'.", Reply(Callers.Admin, "!ess admin runcleanup Sweep"));
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    // runcleanup

    [Fact]
    public void Runcleanup_with_conditions_for_all_runs_one_delete_with_them()
    {
        UseConfig(SampleConfig());

        string? text = Reply(Callers.Admin, "!ess admin runcleanup Sweep");
        Pump();

        Assert.Equal("Cleanup preset 'Sweep' started with 1 step(s).", text);
        Assert.Equal(new[] { "!ess admin cleanup delete nopower" }, executed);
    }

    [Fact]
    public void Runcleanup_of_floating_objects_runs_the_floating_objects_delete()
    {
        UseConfig(SampleConfig());

        string? text = Reply(Callers.Admin, "!ess admin runcleanup floating");
        Pump();

        Assert.Equal("Cleanup preset 'Floating' started with 1 step(s).", text);
        Assert.Equal(new[] { "!ess admin cleanup delete floatingobjects" }, executed);
    }

    [Fact]
    public void Runcleanup_with_targets_runs_one_delete_per_target_with_its_parameter()
    {
        UseConfig(SampleConfig());

        string? text = Reply(Callers.Admin, "!ess admin runcleanup Targets");
        Pump();

        Assert.Equal("Cleanup preset 'Targets' started with 1 step(s).", text);
        Assert.Equal(new[] { "!ess admin cleanup delete blockslessthan 10" }, executed);
        Assert.Equal("preset:Targets", Assert.Single(StepDirector.SnapshotDetails()).Source);
    }

    [Fact]
    public void Runcleanup_of_an_unknown_name_says_so()
    {
        UseConfig(SampleConfig());

        Assert.Equal("No cleanup preset named 'Ghost'.", Reply(Callers.Admin, "!ess admin runcleanup Ghost"));
    }

    [Theory]
    [InlineData("NoCondition", "Apply To All needs at least one condition")]
    [InlineData("NoTargets", "the preset needs at least one target, or Apply To All")]
    public void Runcleanup_of_a_preset_with_a_problem_names_the_problem_and_starts_nothing(
        string name,
        string problem
    )
    {
        UseConfig(SampleConfig());

        Assert.Equal(
            "Cleanup preset '" + name + "' cannot run: " + problem + ".",
            Reply(Callers.Admin, "!ess admin runcleanup " + name)
        );
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runcleanup_without_an_executor_or_a_world_says_so()
    {
        UseConfig(SampleConfig(), withExecutor: false);
        Assert.Equal("Auto commands are not available.", Reply(Callers.Admin, "!ess admin runcleanup Sweep"));

        UseConfig(SampleConfig());
        WorldSession.End();
        Assert.Equal("No world is loaded.", Reply(Callers.Admin, "!ess admin runcleanup Sweep"));
    }

    // presets

    [Fact]
    public void Presets_lists_every_preset_with_its_kind_action_and_problem()
    {
        UseConfig(SampleConfig());

        Assert.Equal(
            new string?[]
            {
                "Presets: 5 block, 5 cleanup",
                "- Night [block, Off, 2 item(s)]",
                "- Quick [block, On, 2 item(s)]",
                "- Empty [block, blocked: the preset needs at least one item]",
                "- Blank [block, blocked: every block item needs a value]",
                "- NullItems [block, blocked: the preset needs at least one item]",
                "- Sweep [cleanup, Delete]",
                "- NoCondition [cleanup, blocked: Apply To All needs at least one condition]",
                "- Floating [cleanup, DeleteFloatingObjects]",
                "- Targets [cleanup, Delete]",
                "- NoTargets [cleanup, blocked: the preset needs at least one target, or Apply To All]",
            },
            Lines(Callers.Admin, "!ess admin presets")
        );
    }

    [Fact]
    public void Presets_with_none_saved_gives_only_the_counts()
    {
        UseConfig(new PluginConfig());

        Assert.Equal(new string?[] { "Presets: 0 block, 0 cleanup" }, Lines(Callers.Admin, "!ess admin presets"));
    }

    [Fact]
    public void Presets_with_lists_that_are_null_counts_them_as_empty()
    {
        UseConfig(new PluginConfig { BlockPresets = null, CleanupPresets = null });

        Assert.Equal(new string?[] { "Presets: 0 block, 0 cleanup" }, Lines(Callers.Admin, "!ess admin presets"));
    }

    [Fact]
    public void Presets_with_an_unloaded_configuration_says_so()
    {
        harness.Config = null;

        Assert.Equal(new string?[] { NotLoaded }, Lines(Callers.Admin, "!ess admin presets"));
    }

    // cancelpreset

    [Fact]
    public void Cancelpreset_stops_every_running_instance_of_the_preset_and_nothing_else_runs()
    {
        UseConfig(SampleConfig());
        Reply(Callers.Admin, "!ess admin runpreset Night");
        Reply(Callers.Admin, "!ess admin runpreset Night");
        Reply(Callers.Admin, "!ess admin runpreset Quick");

        string? text = Reply(Callers.Admin, "!ess admin cancelpreset night");

        Assert.Equal("Cancelled 2 instance(s) of preset 'night'.", text);
        StepDirector.RunInfo remaining = Assert.Single(StepDirector.SnapshotDetails());
        Assert.Equal("preset:Quick", remaining.Source);
        Pump();
        Assert.Equal(new[] { "!ess admin blocks on general Power", "!ess admin blocks on type Battery" }, executed);
    }

    [Fact]
    public void Cancelpreset_of_a_preset_that_is_not_running_says_so()
    {
        UseConfig(SampleConfig());

        Assert.Equal("No preset named 'Night' is running.", Reply(Callers.Admin, "!ess admin cancelpreset Night"));
    }

    [Fact]
    public void Cancelpreset_works_without_a_loaded_configuration()
    {
        harness.Config = null;

        Assert.Equal("No preset named 'Night' is running.", Reply(Callers.Admin, "!ess admin cancelpreset Night"));
    }

    [Fact]
    public void No_command_of_the_class_raises_an_error_in_the_host()
    {
        UseConfig(SampleConfig());

        Reply(Callers.Admin, "!ess admin runpreset Night");
        Reply(Callers.Admin, "!ess admin runcleanup Sweep");
        Lines(Callers.Admin, "!ess admin presets");
        Reply(Callers.Admin, "!ess admin cancelpreset Night");

        Assert.Empty(harness.Failures);
    }
}
