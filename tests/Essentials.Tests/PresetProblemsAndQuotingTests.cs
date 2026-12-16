using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
/// What makes a preset refuse to run: a condition that needs a parameter and has none, one that
/// takes none and has one, a delay that is not a time, a name used twice. The conditions are the
/// cleanup conditions, so a preset cannot do more than its author meant.
/// </summary>
public class PresetProblemTests
{
    private static BlockPreset Block(
        List<PresetCondition>? conditions = null,
        params BlockPresetItem[] items
    ) =>
        new BlockPreset
        {
            Name = "Night",
            Action = BlockPresetAction.Off,
            Items = (items.Length == 0 ? new[] { new BlockPresetItem { Value = "Reactor" } } : items).ToList(),
            Conditions = conditions ?? new List<PresetCondition>(),
        };

    private static List<PresetCondition> With(string condition, string? parameter = null) =>
        new List<PresetCondition> { new PresetCondition { Condition = condition, Parameter = parameter! } };

    private static CleanupPreset Targets(params CleanupTarget[] targets) =>
        new CleanupPreset
        {
            Name = "Sweep",
            Action = CleanupPresetAction.Delete,
            Targets = targets.ToList(),
            Conditions = new List<PresetCondition>(),
        };

    private static CleanupTarget Target(string condition, string? parameter = null, string? delay = null) =>
        new CleanupTarget { Condition = condition, Parameter = parameter!, Delay = delay! };

    // ----- Block presets --------------------------------------------------------------------

    [Theory]
    [InlineData("hastype", null, "condition 'hastype' needs a parameter")]
    [InlineData("hastype", "  ", "condition 'hastype' needs a parameter")]
    [InlineData("notype", null, "condition 'notype' needs a parameter")]
    [InlineData("name", "", "condition 'name' needs a parameter")]
    [InlineData("blockslessthan", null, "condition 'blockslessthan' needs a parameter")]
    [InlineData("playerdistancegreaterthan", null, "condition 'playerdistancegreaterthan' needs a parameter")]
    [InlineData("OwnedBy", null, "condition 'OwnedBy' needs a parameter")]
    [InlineData("nopower", "yes", "condition 'nopower' does not take a parameter")]
    [InlineData("haspower", "true", "condition 'haspower' does not take a parameter")]
    [InlineData("insideplanet", "1", "condition 'insideplanet' does not take a parameter")]
    [InlineData("haspilot", "x", "condition 'haspilot' does not take a parameter")]
    public void A_block_preset_condition_must_have_exactly_the_parameter_it_needs(
        string condition,
        string? parameter,
        string expected
    )
    {
        Assert.Equal(expected, PresetBuilder.Problem(Block(With(condition, parameter))));
    }

    [Theory]
    [InlineData("hastype", "LargeGrid")]
    [InlineData("HASTYPE", "LargeGrid")]
    [InlineData("hastype-fast", "MyObjectBuilder_Reactor,MyObjectBuilder_BatteryBlock")]
    [InlineData("name", "Grid\\d+")]
    [InlineData("blockslessthan", "10")]
    [InlineData("nopower", null)]
    [InlineData("haspower", "")]
    [InlineData("insideplanet", "   ")]
    [InlineData("haspilot", null)]
    [InlineData("somethingnew", null)]
    [InlineData("somethingnew", "x")]
    public void A_block_preset_condition_that_is_filled_in_properly_is_fine(string condition, string? parameter)
    {
        Assert.Null(PresetBuilder.Problem(Block(With(condition, parameter))));
    }

    [Fact]
    public void A_block_preset_condition_without_a_name_is_a_problem_because_it_would_be_skipped()
    {
        Assert.Equal("every condition needs a name", PresetBuilder.Problem(Block(With("", "x"))));
        Assert.Equal("every condition needs a name", PresetBuilder.Problem(Block(With("  "))));
    }

    [Fact]
    public void The_earlier_block_preset_problems_keep_their_wording_and_order()
    {
        Assert.Equal("the preset needs a name", PresetBuilder.Problem(new BlockPreset()));
        Assert.Equal("the preset needs at least one item", PresetBuilder.Problem(new BlockPreset { Name = "A" }));
        Assert.Equal(
            "every block item needs a value",
            PresetBuilder.Problem(Block(With("hastype"), new BlockPresetItem { Value = " " }))
        );
    }

    [Fact]
    public void A_block_item_delay_that_is_not_a_time_is_a_problem_naming_the_item()
    {
        BlockPreset preset = Block(
            null,
            new BlockPresetItem { Value = "Reactor", Delay = "00:00:02" },
            new BlockPresetItem { Value = "Battery", Delay = "" },
            new BlockPresetItem { Value = "Gyro", Delay = "2 seconds" }
        );

        Assert.Equal("item 3 has a delay that is not a time", PresetBuilder.Problem(preset));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("00:00:00")]
    [InlineData("24:00:00")]
    [InlineData("1:00:00:00")]
    public void A_blank_or_valid_delay_is_not_a_problem(string? delay)
    {
        BlockPreset preset = Block(null, new BlockPresetItem { Value = "Reactor", Delay = delay! });

        Assert.Null(PresetBuilder.Problem(preset));
    }

    // ----- Cleanup presets --------------------------------------------------------------------

    [Fact]
    public void A_cleanup_target_must_have_exactly_the_parameter_its_condition_needs()
    {
        Assert.Equal(
            "target 'blockslessthan' needs a parameter",
            PresetBuilder.Problem(Targets(Target("blockslessthan")))
        );
        Assert.Equal(
            "target 'nopower' does not take a parameter",
            PresetBuilder.Problem(Targets(Target("nopower", "yes")))
        );
        Assert.Null(PresetBuilder.Problem(Targets(Target("blockslessthan", "10"), Target("nopower"))));
        Assert.Equal("every target needs a condition", PresetBuilder.Problem(Targets(Target(" "))));
    }

    [Fact]
    public void A_cleanup_preset_checks_its_shared_conditions_like_the_targets()
    {
        CleanupPreset preset = Targets(Target("blockslessthan", "10"));
        preset.Conditions = With("hasgridtype");

        Assert.Equal("condition 'hasgridtype' needs a parameter", PresetBuilder.Problem(preset));

        preset.Conditions = With("haspower", "x");
        Assert.Equal("condition 'haspower' does not take a parameter", PresetBuilder.Problem(preset));
    }

    [Fact]
    public void Apply_to_all_needs_a_condition_and_the_conditions_must_be_complete()
    {
        CleanupPreset preset = new CleanupPreset { Name = "All", ApplyToAll = true };

        Assert.Equal("Apply To All needs at least one condition", PresetBuilder.Problem(preset));

        preset.Conditions = With("nopower");
        Assert.Null(PresetBuilder.Problem(preset));

        preset.Conditions = With("hastype");
        Assert.Equal("condition 'hastype' needs a parameter", PresetBuilder.Problem(preset));

        preset.Conditions = With("");
        Assert.Equal("every condition needs a name", PresetBuilder.Problem(preset));
    }

    [Fact]
    public void Apply_to_all_ignores_the_targets_and_their_delays()
    {
        CleanupPreset preset = new CleanupPreset
        {
            Name = "All",
            ApplyToAll = true,
            Conditions = With("nopower"),
            Targets = [Target("blockslessthan", null, "not a time")],
        };

        Assert.Null(PresetBuilder.Problem(preset));
    }

    [Fact]
    public void A_cleanup_target_delay_that_is_not_a_time_is_a_problem_naming_the_target()
    {
        CleanupPreset preset = Targets(
            Target("blockslessthan", "10", "00:00:03"),
            Target("nopower", null, "3 seconds")
        );

        Assert.Equal("target 2 has a delay that is not a time", PresetBuilder.Problem(preset));
    }

    [Fact]
    public void Floating_objects_need_nothing_but_a_name()
    {
        CleanupPreset preset = new CleanupPreset
        {
            Name = "Loose",
            Action = CleanupPresetAction.DeleteFloatingObjects,
            Targets = [Target("blockslessthan")],
            Conditions = With("hastype"),
        };

        Assert.Null(PresetBuilder.Problem(preset));
        Assert.Equal("the preset needs a name", PresetBuilder.Problem(new CleanupPreset()));
    }

    // ----- Names ------------------------------------------------------------------------------

    [Fact]
    public void A_name_used_by_two_presets_of_a_kind_is_a_problem_for_each_of_them()
    {
        string[] names = { "Night", "Day", " night " };

        Assert.Equal("the name is used more than once", PresetBuilder.DuplicateProblem("Night", names));
        Assert.Equal("the name is used more than once", PresetBuilder.DuplicateProblem(" NIGHT", names));
        Assert.Null(PresetBuilder.DuplicateProblem("Day", names));
        Assert.Null(PresetBuilder.DuplicateProblem("Dusk", names));
        Assert.Null(PresetBuilder.DuplicateProblem("", new[] { "", "" }));
        Assert.Null(PresetBuilder.DuplicateProblem(null!, names));
        Assert.Null(PresetBuilder.DuplicateProblem("Night", null!));
    }

    // ----- Delays -----------------------------------------------------------------------------

    [Fact]
    public void A_preset_delay_uses_the_one_time_format()
    {
        Assert.Equal(TimeSpan.FromHours(24), PresetBuilder.ParseDelay("24:00:00"));
        Assert.Equal(TimeSpan.FromDays(1), PresetBuilder.ParseDelay("1:00:00:00"));
        Assert.Equal(TimeSpan.FromSeconds(90), PresetBuilder.ParseDelay("00:01:30"));
        Assert.Equal(TimeSpan.Zero, PresetBuilder.ParseDelay(null!));
        Assert.Equal(TimeSpan.Zero, PresetBuilder.ParseDelay(""));

        Assert.True(PresetBuilder.TryParseDelay("", out TimeSpan blank));
        Assert.Equal(TimeSpan.Zero, blank);
        Assert.False(PresetBuilder.TryParseDelay("soon", out TimeSpan bad));
        Assert.Equal(TimeSpan.Zero, bad);
    }

    [Fact]
    public void The_steps_of_a_preset_wait_the_delay_each_item_has()
    {
        BlockPreset preset = Block(
            null,
            new BlockPresetItem { Value = "Reactor", Delay = "24:00:00" },
            new BlockPresetItem { Value = "Gyro", Delay = "1:00:00:00" }
        );

        List<PresetStep> steps = PresetBuilder.BlockSteps(preset);

        Assert.Equal(TimeSpan.FromHours(24), steps[0].Delay);
        Assert.Equal(TimeSpan.FromHours(24), steps[1].Delay);
    }
}

/// <summary>
/// The preset commands refuse a preset with a problem, and say so in the listing, including a name
/// that more than one preset of the same kind has.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class PresetProblemCommandsTests : IDisposable
{
    private readonly CommandHarness harness = new CommandHarness(typeof(PresetCommands));
    private readonly CapturingLogger log = new CapturingLogger();
    private readonly List<string> executed = new List<string>();
    private AutoCommandExecutor? executor;

    public PresetProblemCommandsTests()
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

    private void UseConfig(PluginConfig configuration)
    {
        harness.Config = configuration;
        executor = new AutoCommandExecutor(configuration, log);
        StepDirector.StepExecutor = step => executed.Add(step.Command);
    }

    private string? Reply(string line) => Assert.Single(harness.Run(Callers.Admin, line)).Text;

    private static BlockPreset Block(string name, string condition, string? parameter) =>
        new BlockPreset
        {
            Name = name,
            Action = BlockPresetAction.Off,
            Items = [new BlockPresetItem { Value = "Reactor" }],
            Conditions = [new PresetCondition { Condition = condition, Parameter = parameter! }],
        };

    [Fact]
    public void Runpreset_refuses_a_condition_without_its_parameter_and_starts_nothing()
    {
        UseConfig(new PluginConfig { BlockPresets = [Block("Night", "hastype", null)] });

        Assert.Equal(
            "Block preset 'Night' cannot run: condition 'hastype' needs a parameter.",
            Reply("!ess admin runpreset Night")
        );
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runcleanup_refuses_a_flag_condition_that_was_given_a_parameter()
    {
        UseConfig(
            new PluginConfig
            {
                CleanupPresets =
                [
                    new CleanupPreset
                    {
                        Name = "Sweep",
                        ApplyToAll = true,
                        Conditions = [new PresetCondition { Condition = "nopower", Parameter = "yes" }],
                    },
                ],
            }
        );

        Assert.Equal(
            "Cleanup preset 'Sweep' cannot run: condition 'nopower' does not take a parameter.",
            Reply("!ess admin runcleanup Sweep")
        );
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void Runpreset_refuses_a_delay_that_is_not_a_time_instead_of_running_the_items_back_to_back()
    {
        BlockPreset preset = Block("Night", "haspower", null);
        preset.Items =
        [
            new BlockPresetItem { Value = "Reactor", Delay = "00:5:00x" },
            new BlockPresetItem { Value = "Gyro" },
        ];
        UseConfig(new PluginConfig { BlockPresets = [preset] });

        Assert.Equal(
            "Block preset 'Night' cannot run: item 1 has a delay that is not a time.",
            Reply("!ess admin runpreset Night")
        );
        Assert.Empty(StepDirector.SnapshotDetails());
    }

    [Fact]
    public void A_name_used_twice_in_one_kind_stops_both_presets_from_running_and_shows_in_the_list()
    {
        UseConfig(
            new PluginConfig
            {
                BlockPresets = [Block("Night", "haspower", null), Block("night", "nopower", null)],
                CleanupPresets = [new CleanupPreset { Name = "Night", Action = CleanupPresetAction.DeleteFloatingObjects }],
            }
        );

        Assert.Equal(
            "Block preset 'Night' cannot run: the name is used more than once.",
            Reply("!ess admin runpreset Night")
        );
        Assert.Empty(StepDirector.SnapshotDetails());

        // The cleanup preset has the same name as a block preset, but runs by its own command.
        Assert.StartsWith("Cleanup preset 'Night' started", Reply("!ess admin runcleanup Night"), StringComparison.Ordinal);

        string?[] lines = harness.Run(Callers.Admin, "!ess admin presets").Select(reply => reply.Text).ToArray();
        Assert.Equal("- Night [block, blocked: the name is used more than once]", lines[1]);
        Assert.Equal("- night [block, blocked: the name is used more than once]", lines[2]);
        Assert.Equal("- Night [cleanup, DeleteFloatingObjects]", lines[3]);
    }
}

/// <summary>
/// A preset argument must come out of the command line tokenizer exactly as it went in. A regular
/// expression with a backslash used to be passed without escaping, so the tokenizer ate the
/// backslash and a cleanup matched more than intended.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public class PresetQuotingTests
{
    // The command line tokenizer of the Magnetar PluginSdk (CommandLine.Tokenize, internal to it),
    // written out here as it reads: a backslash takes the next character as it is, in or out of
    // quotes; a double quote opens or closes a group; a space or tab outside quotes ends a word.
    private static List<string> Tokenize(string input)
    {
        List<string> tokens = new List<string>();
        if (string.IsNullOrEmpty(input))
            return tokens;

        StringBuilder sb = new StringBuilder();
        bool inToken = false;
        bool inQuotes = false;
        bool escape = false;

        foreach (char c in input)
        {
            if (escape)
            {
                sb.Append(c);
                inToken = true;
                escape = false;
                continue;
            }

            if (c == '\\')
            {
                escape = true;
                continue;
            }

            if (c == '"')
            {
                inQuotes = !inQuotes;
                inToken = true;
                continue;
            }

            if (!inQuotes && (c == ' ' || c == '\t'))
            {
                if (inToken)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                    inToken = false;
                }

                continue;
            }

            sb.Append(c);
            inToken = true;
        }

        if (inToken)
            tokens.Add(sb.ToString());

        return tokens;
    }

    public static IEnumerable<object[]> Values()
    {
        string[] values =
        {
            "",
            " ",
            "\t",
            "Reactor",
            "Large Reactor",
            "  padded  ",
            "Grid\\d+",
            "^Big (Ship|Boat)\\s*\\d{2,3}$",
            "C:\\temp\\",
            "\\",
            "\\\\",
            "trailing\\",
            "a\"b",
            "\"",
            "\"\"",
            "\\\"",
            "say \"hi\" there",
            "tab\tinside",
            "line\nbreak",
            "carriage\rreturn",
            "ünïcode Gr\u00fcn",
            "single 'quotes'",
            "plain-text_1.2",
            "-flag",
            "!bang",
        };

        foreach (string value in values)
            yield return new object[] { value };
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void Every_value_comes_back_exactly_from_the_tokenizer(string value)
    {
        List<string> back = Tokenize(PresetBuilder.Quote(value));

        Assert.Equal(new[] { value }, back);
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void A_value_stays_one_argument_among_others(string value)
    {
        string line = "!ess admin cleanup delete name " + PresetBuilder.Quote(value) + " haspower";

        Assert.Equal(
            new[] { "!ess", "admin", "cleanup", "delete", "name", value, "haspower" },
            Tokenize(line)
        );
    }

    [Fact]
    public void Every_short_text_over_the_awkward_characters_survives()
    {
        char[] alphabet = { 'a', 'd', '+', '\\', '"', ' ', '\t', '\n' };
        List<char> current = new List<char>();
        int checkedCount = 0;

        void Visit(int depth)
        {
            string value = new string(current.ToArray());
            Assert.Equal(new[] { value }, Tokenize(PresetBuilder.Quote(value)));
            checkedCount++;
            if (depth == 5)
                return;

            foreach (char c in alphabet)
            {
                current.Add(c);
                Visit(depth + 1);
                current.RemoveAt(current.Count - 1);
            }
        }

        Visit(0);

        Assert.True(checkedCount > 30000);
    }

    [Fact]
    public void A_regex_keeps_its_backslashes_and_a_plain_word_stays_plain()
    {
        Assert.Equal("\"Grid\\\\d+\"", PresetBuilder.Quote("Grid\\d+"));
        Assert.Equal("Reactor", PresetBuilder.Quote("Reactor"));
        Assert.Equal("\"Large Reactor\"", PresetBuilder.Quote("Large Reactor"));
        Assert.Equal("\"\"", PresetBuilder.Quote(""));
        Assert.Equal("\"\"", PresetBuilder.Quote(null!));
        Assert.Equal("\"a\\\"b\"", PresetBuilder.Quote("a\"b"));
    }

    [Fact]
    public void A_cleanup_preset_builds_a_name_condition_whose_regex_survives_the_tokenizer()
    {
        CleanupPreset preset = new CleanupPreset
        {
            Name = "Wrecks",
            Targets = [new CleanupTarget { Condition = "name", Parameter = "Grid\\d+ (old|new)" }],
        };

        List<PresetStep> steps = PresetBuilder.CleanupSteps(preset);

        Assert.Null(PresetBuilder.Problem(preset));
        List<string> words = Tokenize(Assert.Single(steps).Command);
        Assert.Equal(
            new[] { "!ess", "admin", "cleanup", "delete", "name", "Grid\\d+ (old|new)" },
            words
        );
    }

    [Fact]
    public void A_block_preset_value_and_condition_parameter_survive_the_tokenizer()
    {
        BlockPreset preset = new BlockPreset
        {
            Name = "Blocks",
            Action = BlockPresetAction.Remove,
            Items = [new BlockPresetItem { Selector = BlockPresetSelector.Subtype, Value = "Large\\Gyro \"X\"" }],
            Conditions = [new PresetCondition { Condition = "name", Parameter = "Base\\d" }],
        };

        List<string> words = Tokenize(Assert.Single(PresetBuilder.BlockSteps(preset)).Command);

        Assert.Equal(
            new[] { "!ess", "admin", "blocks", "remove", "subtype", "Large\\Gyro \"X\"", "name", "Base\\d" },
            words
        );
    }

    [Fact]
    public void The_real_host_dispatcher_reads_the_quoted_arguments_back_the_same()
    {
        using CommandHarness harness = new CommandHarness(typeof(QuoteEchoModule));
        string[] values = { "Grid\\d+", "C:\\temp\\", "a\"b", "Large Reactor", "", "x\\\\y", "^(a|b)\\s+$" };

        foreach (string value in values)
        {
            QuoteEchoModule.Captured = null;

            harness.Run(Callers.None, "!qt echo first " + PresetBuilder.Quote(value) + " last");

            Assert.Equal(new[] { "first", value, "last" }, QuoteEchoModule.Captured);
        }
    }
}

/// <summary>A command that records its arguments, to see what the host dispatcher hands a handler.</summary>
[CommandRoot("qt", "QuoteTest", "Quoting round trip")]
public sealed class QuoteEchoModule : CommandModule
{
    public static string[]? Captured { get; set; }

    [Command("echo", "Records its arguments.")]
    [Permission(MyPromoteLevel.None)]
    public string Echo(params string[] words)
    {
        Captured = words;
        return "ok";
    }
}
