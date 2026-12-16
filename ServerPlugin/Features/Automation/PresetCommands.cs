using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Core;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// Runs the saved block and cleanup presets through the same StepDirector queue as
/// auto commands, so their delays, cancellation and world checks are identical.
/// </summary>
[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class PresetCommands : CommandModule
{
    [Command("admin runpreset", "Run a saved block preset.")]
    [Permission(MyPromoteLevel.Admin)]
    public string RunPreset(string name)
    {
        BlockPreset? preset = FindBlockPreset(name);
        if (preset == null)
            return $"No block preset named '{name}'.";

        string problem = BlockProblem(EssentialsPorts.Config(), preset.Value);
        if (problem != null)
            return $"Block preset '{preset.Value.Name}' cannot run: {problem}.";

        List<PresetStep> steps = PresetBuilder.BlockSteps(preset.Value);
        return Start($"preset:{preset.Value.Name}", steps, "Block preset");
    }

    [Command("admin runcleanup", "Run a saved cleanup preset.")]
    [Permission(MyPromoteLevel.Admin)]
    public string RunCleanup(string name)
    {
        CleanupPreset? preset = FindCleanupPreset(name);
        if (preset == null)
            return $"No cleanup preset named '{name}'.";

        string problem = CleanupProblem(EssentialsPorts.Config(), preset.Value);
        if (problem != null)
            return $"Cleanup preset '{preset.Value.Name}' cannot run: {problem}.";

        List<PresetStep> steps = PresetBuilder.CleanupSteps(preset.Value);
        return Start($"preset:{preset.Value.Name}", steps, "Cleanup preset");
    }

    [Command("admin presets", "List the saved block and cleanup presets.")]
    [Permission(MyPromoteLevel.Admin)]
    public IEnumerable<string> List()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
        {
            yield return "Configuration is not loaded.";
            yield break;
        }

        List<BlockPreset> blocks = config.BlockPresets ?? new List<BlockPreset>();
        List<CleanupPreset> cleanups = config.CleanupPresets ?? new List<CleanupPreset>();

        yield return $"Presets: {blocks.Count} block, {cleanups.Count} cleanup";

        foreach (BlockPreset preset in blocks)
        {
            string problem = BlockProblem(config, preset);
            yield return problem == null
                ? Inv($"- {preset.Name} [block, {preset.Action}, {preset.Items?.Count ?? 0} item(s)]")
                : $"- {preset.Name} [block, blocked: {problem}]";
        }

        foreach (CleanupPreset preset in cleanups)
        {
            string problem = CleanupProblem(config, preset);
            yield return problem == null
                ? $"- {preset.Name} [cleanup, {preset.Action}]"
                : $"- {preset.Name} [cleanup, blocked: {problem}]";
        }
    }

    [Command("admin cancelpreset", "Cancel the running instances of a preset.")]
    [Permission(MyPromoteLevel.Admin)]
    public string CancelPreset(string name)
    {
        string source = "preset:" + name;
        int count = 0;
        foreach (StepDirector.RunInfo run in StepDirector.SnapshotDetails())
        {
            if (!string.Equals(run.Source, source, StringComparison.OrdinalIgnoreCase))
                continue;
            StepDirector.Stop(run.Handle);
            count++;
        }

        return count == 0
            ? $"No preset named '{name}' is running."
            : Inv($"Cancelled {count} instance(s) of preset '{name}'.");
    }

    // What is wrong with the preset itself, or else a name that more than one preset of its kind has.
    private static string BlockProblem(PluginConfig config, BlockPreset preset) =>
        PresetBuilder.Problem(preset)
        ?? PresetBuilder.DuplicateProblem(
            preset.Name,
            (config?.BlockPresets ?? new List<BlockPreset>()).Select(other => other.Name)
        );

    private static string CleanupProblem(PluginConfig config, CleanupPreset preset) =>
        PresetBuilder.Problem(preset)
        ?? PresetBuilder.DuplicateProblem(
            preset.Name,
            (config?.CleanupPresets ?? new List<CleanupPreset>()).Select(other => other.Name)
        );

    private static string Start(string source, List<PresetStep> steps, string kind)
    {
        if (steps.Count == 0)
            return $"{kind} has no runnable steps.";

        if (EssentialsPorts.AutoCommands() == null)
            return "Auto commands are not available.";

        AutoStep[] autoSteps = steps
            .Select(step => new AutoStep(step.Command, step.Delay))
            .ToArray();

        return StepDirector.StartPreset(source, autoSteps)
            ? $"{kind} '{source.Substring("preset:".Length)}' started with {steps.Count} step(s)."
            : "No world is loaded.";
    }

    private static BlockPreset? FindBlockPreset(string name)
    {
        List<BlockPreset> presets = EssentialsPorts.Config()?.BlockPresets;
        if (presets == null)
            return null;

        foreach (BlockPreset preset in presets)
        {
            if (string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase))
                return preset;
        }

        return null;
    }

    private static CleanupPreset? FindCleanupPreset(string name)
    {
        List<CleanupPreset> presets = EssentialsPorts.Config()?.CleanupPresets;
        if (presets == null)
            return null;

        foreach (CleanupPreset preset in presets)
        {
            if (string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase))
                return preset;
        }

        return null;
    }
}
