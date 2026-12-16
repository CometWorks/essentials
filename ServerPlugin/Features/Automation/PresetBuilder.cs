using System;
using System.Collections.Generic;
using System.Text;
using Shared.Config;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

/// <summary>One generated preset step.</summary>
public readonly struct PresetStep
{
    public PresetStep(string command, TimeSpan delay)
    {
        Command = command;
        Delay = delay;
    }

    public string Command { get; }
    public TimeSpan Delay { get; }
}

/// <summary>
/// Builds the server command lines a preset runs. This is pure: it does not touch
/// the game, so the command text and delays are unit-tested directly.
/// </summary>
public static class PresetBuilder
{
    public static List<PresetStep> BlockSteps(BlockPreset preset)
    {
        List<PresetStep> steps = new List<PresetStep>();
        List<BlockPresetItem> items = preset.Items ?? new List<BlockPresetItem>();
        List<PresetCondition> conditions = preset.Conditions ?? new List<PresetCondition>();

        foreach (BlockPresetItem item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Value))
                continue;

            string command =
                "!ess admin blocks "
                + ActionName(preset.Action)
                + " "
                + SelectorName(item.Selector)
                + " "
                + Quote(item.Value);
            command += ConditionText(conditions);
            steps.Add(new PresetStep(command, ParseDelay(item.Delay)));
        }

        return steps;
    }

    public static List<PresetStep> CleanupSteps(CleanupPreset preset)
    {
        List<PresetStep> steps = new List<PresetStep>();
        List<PresetCondition> conditions = preset.Conditions ?? new List<PresetCondition>();

        if (preset.Action == CleanupPresetAction.DeleteFloatingObjects)
        {
            steps.Add(new PresetStep("!ess admin cleanup delete floatingobjects", TimeSpan.Zero));
            return steps;
        }

        if (preset.ApplyToAll)
        {
            string command = "!ess admin cleanup delete" + ConditionText(conditions);
            steps.Add(new PresetStep(command, TimeSpan.Zero));
            return steps;
        }

        foreach (CleanupTarget target in preset.Targets ?? new List<CleanupTarget>())
        {
            if (string.IsNullOrWhiteSpace(target.Condition))
                continue;

            string command =
                "!ess admin cleanup delete "
                + Quote(target.Condition)
                + (string.IsNullOrWhiteSpace(target.Parameter) ? "" : " " + Quote(target.Parameter));
            command += ConditionText(conditions);
            steps.Add(new PresetStep(command, ParseDelay(target.Delay)));
        }

        return steps;
    }

    /// <summary>
    /// A problem that would make the preset do nothing or be unsafe, or null: no name, no items, an
    /// item without a value, a condition that needs a parameter and has none or takes none and has
    /// one, or a delay that is not a time.
    /// </summary>
    public static string Problem(BlockPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Name))
            return "the preset needs a name";
        if (preset.Items == null || preset.Items.Count == 0)
            return "the preset needs at least one item";
        if (preset.Items.Exists(item => string.IsNullOrWhiteSpace(item.Value)))
            return "every block item needs a value";

        string conditions = SharedConditionsProblem(preset.Conditions);
        if (conditions != null)
            return conditions;

        for (int i = 0; i < preset.Items.Count; i++)
        {
            if (!TimeText.IsBlankOrTime(preset.Items[i].Delay))
                return Inv($"item {i + 1} has a delay that is not a time");
        }

        return null;
    }

    /// <summary>
    /// A problem that would make the preset do nothing or be unsafe, or null: no name, nothing to
    /// delete, Apply To All without a condition, a target or condition that needs a parameter and
    /// has none or takes none and has one, or a delay that is not a time.
    /// </summary>
    public static string Problem(CleanupPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Name))
            return "the preset needs a name";

        if (preset.Action == CleanupPresetAction.DeleteFloatingObjects)
            return null;

        if (preset.ApplyToAll)
        {
            return preset.Conditions == null || preset.Conditions.Count == 0
                ? "Apply To All needs at least one condition"
                : SharedConditionsProblem(preset.Conditions);
        }

        if (preset.Targets == null || preset.Targets.Count == 0)
            return "the preset needs at least one target, or Apply To All";

        foreach (CleanupTarget target in preset.Targets)
        {
            if (string.IsNullOrWhiteSpace(target.Condition))
                return "every target needs a condition";

            string problem = ParameterProblem("target", target.Condition, target.Parameter);
            if (problem != null)
                return problem;
        }

        string shared = SharedConditionsProblem(preset.Conditions);
        if (shared != null)
            return shared;

        for (int i = 0; i < preset.Targets.Count; i++)
        {
            if (!TimeText.IsBlankOrTime(preset.Targets[i].Delay))
                return Inv($"target {i + 1} has a delay that is not a time");
        }

        return null;
    }

    /// <summary>
    /// A problem when the name is used by more than one of the names given, ignoring case, or
    /// null. A preset runs by name, so two with one name leave it unclear which one runs.
    /// </summary>
    /// <param name="name">The preset name.</param>
    /// <param name="names">The names of every preset of its kind, this one included.</param>
    public static string DuplicateProblem(string name, IEnumerable<string> names)
    {
        string wanted = name == null ? "" : name.Trim();
        if (wanted.Length == 0 || names == null)
            return null;

        int count = 0;
        foreach (string other in names)
        {
            if (other != null && string.Equals(other.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                count++;
        }

        return count > 1 ? "the name is used more than once" : null;
    }

    /// <summary>
    /// The wait after a step. A blank delay is no wait. A delay that is not a time reads as no
    /// wait here too, but <see cref="Problem(BlockPreset)"/> and <see cref="Problem(CleanupPreset)"/>
    /// refuse such a preset, so it never reaches the queue.
    /// </summary>
    public static TimeSpan ParseDelay(string text) =>
        TryParseDelay(text, out TimeSpan delay) ? delay : TimeSpan.Zero;

    /// <summary>
    /// Reads a delay: a blank one is zero, anything else must be HH:MM:SS or D:HH:MM:SS. False,
    /// with a zero delay, when the text is filled in and is not a time.
    /// </summary>
    public static bool TryParseDelay(string text, out TimeSpan delay)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            delay = TimeSpan.Zero;
            return true;
        }

        return TimeText.TryParse(text, out delay);
    }

    /// <summary>
    /// One command argument, written so the command line tokenizer reads back exactly this text.
    /// The tokenizer ends a word at a space or a tab, takes a double quote as opening or closing a
    /// group, and takes the character after a backslash as it is. So text with whitespace, a quote
    /// or a backslash goes in quotes with every backslash and every quote escaped, and a regular
    /// expression keeps each of its backslashes. Empty text is a pair of quotes.
    /// </summary>
    public static string Quote(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "\"\"";

        if (!NeedsQuotes(value))
            return value;

        StringBuilder quoted = new StringBuilder(value.Length + 2);
        quoted.Append('"');
        foreach (char c in value)
        {
            if (c == '\\' || c == '"')
                quoted.Append('\\');
            quoted.Append(c);
        }

        return quoted.Append('"').ToString();
    }

    private static bool NeedsQuotes(string value)
    {
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || c == '"' || c == '\\')
                return true;
        }

        return false;
    }

    private static string SharedConditionsProblem(List<PresetCondition> conditions)
    {
        if (conditions == null)
            return null;

        foreach (PresetCondition condition in conditions)
        {
            if (string.IsNullOrWhiteSpace(condition.Condition))
                return "every condition needs a name";

            string problem = ParameterProblem("condition", condition.Condition, condition.Parameter);
            if (problem != null)
                return problem;
        }

        return null;
    }

    private static string ParameterProblem(string kind, string condition, string parameter)
    {
        if (!PresetConditions.TryGet(condition, out bool needsParameter))
            return null;

        bool hasParameter = !string.IsNullOrWhiteSpace(parameter);
        string name = condition.Trim();
        if (needsParameter && !hasParameter)
            return $"{kind} '{name}' needs a parameter";
        if (!needsParameter && hasParameter)
            return $"{kind} '{name}' does not take a parameter";
        return null;
    }

    private static string ConditionText(List<PresetCondition> conditions)
    {
        StringBuilder text = new StringBuilder();
        foreach (PresetCondition condition in conditions)
        {
            if (string.IsNullOrWhiteSpace(condition.Condition))
                continue;
            text.Append(' ').Append(Quote(condition.Condition));
            if (!string.IsNullOrWhiteSpace(condition.Parameter))
                text.Append(' ').Append(Quote(condition.Parameter));
        }
        return text.ToString();
    }

    private static string ActionName(BlockPresetAction action) =>
        action switch
        {
            BlockPresetAction.On => "on",
            BlockPresetAction.Off => "off",
            BlockPresetAction.Remove => "remove",
            _ => "on",
        };

    private static string SelectorName(BlockPresetSelector selector) =>
        selector switch
        {
            BlockPresetSelector.Subtype => "subtype",
            BlockPresetSelector.General => "general",
            _ => "type",
        };
}
