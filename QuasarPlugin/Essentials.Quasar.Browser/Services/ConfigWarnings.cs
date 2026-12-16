#nullable enable
using System.Globalization;
using System.Text.Json.Nodes;

namespace EssentialsQuasar.Browser;

/// <summary>
/// The warnings of the entries of the config lists, computed on the unsaved editor state. The rules
/// and their wording are those of the server's own checks (the auto command runtime, the preset
/// builder, the Discord log rules and the config validator), so an entry that shows no warning here
/// passes them. Only the checks that need nothing but the list itself are made here. Everything is
/// plain code on JSON nodes, so it runs without a browser.
/// </summary>
public static class ConfigWarnings
{
    /// <summary>The start of a reason that stops an auto command or a preset from running.</summary>
    public const string WillNotRun = "Will not run: ";

    /// <summary>The start of a reason that stops a Discord handler from posting.</summary>
    public const string WillNotPost = "Will not post: ";

    private static readonly string[] Triggers =
    [
        "Disabled", "OnStart", "Timed", "Scheduled", "Vote", "PlayerCount", "GridCount", "SimSpeed",
    ];

    private static readonly string[] Compares = ["LessThan", "GreaterThan", "Equal"];

    private static readonly string[] StepActions =
    [
        "Command", "Announce", "Notify", "Save", "ReloadConfig", "Restart", "Stop", "RunAuto", "None",
    ];

    private static readonly string[] CleanupActions = ["Delete", "DeleteFloatingObjects"];

    private static readonly string[] LogLevels = ["Trace", "Debug", "Info", "Warning", "Error", "Fatal"];

    private static readonly string[] Scopes = ["Game", "Discord", "Both"];

    private static readonly char[] CommandSeparators = [' ', '\t'];
    private static readonly char[] IdSeparators = [',', ' '];

    /// <summary>The game ranks a game role rule may name.</summary>
    public static readonly IReadOnlyList<string> PromoteLevels =
        ["None", "Scripter", "Moderator", "SpaceMaster", "Admin", "Owner"];

    private static readonly HashSet<string> TakeParameter = new(StringComparer.OrdinalIgnoreCase)
    {
        "name",
        "blockslessthan",
        "blocksgreaterthan",
        "pcugreaterthan",
        "pculessthan",
        "hasgridtype",
        "hasownertype",
        "playerdistancelessthan",
        "playerdistancegreaterthan",
        "poweredgriddistancegreaterthan",
        "centerdistancelessthan",
        "centerdistancegreaterthan",
        "ownedby",
        "hastype",
        "notype",
        "hastype-fast",
        "notype-fast",
        "hassubtype",
        "nosubtype",
        "hassubtype-fast",
        "nosubtype-fast",
    };

    private static readonly HashSet<string> TakeNoParameter = new(StringComparer.OrdinalIgnoreCase)
    {
        "haspower",
        "nopower",
        "insideplanet",
        "haspilot",
    };

    /// <summary>
    /// The reasons the entry at <paramref name="index"/> of a list needs attention, in the words of
    /// the server's checks. Empty when it needs none, or when the list has no rules here.
    /// </summary>
    /// <param name="optionName">The name of the list: the option name, or the member name of a nested list.</param>
    /// <param name="items">The entries of the list as they are in the editor.</param>
    /// <param name="index">The position of the entry.</param>
    public static IReadOnlyList<string> ForRow(string optionName, JsonArray items, int index)
    {
        ArgumentNullException.ThrowIfNull(optionName);
        ArgumentNullException.ThrowIfNull(items);

        List<string> reasons = [];
        if (index < 0 || index >= items.Count || items[index] is not JsonObject item)
            return reasons;

        switch (optionName)
        {
            case "AutoCommands":
                AutoCommand(items, item, reasons);
                break;
            case "Steps":
                StepRow(item, reasons);
                break;
            case "BlockPresets":
                Preset(items, item, BlockPresetProblem(item), reasons);
                break;
            case "Items":
                BlockItemRow(item, reasons);
                break;
            case "CleanupPresets":
                Preset(items, item, CleanupPresetProblem(item), reasons);
                break;
            case "Targets":
                TargetRow(item, reasons);
                break;
            case "Conditions":
                ConditionRow(item, reasons);
                break;
            case "DiscordLogHandlers":
                DiscordHandler(item, reasons);
                break;
            case "PlayerPermissions":
                PermissionRule(items, item, "player", reasons);
                break;
            case "GameRolePermissions":
                PermissionRule(items, item, "game role", reasons);
                break;
            case "DiscordRolePermissions":
                PermissionRule(items, item, "Discord role", reasons);
                break;
            case "InfoCommands":
                InfoCommand(items, item, reasons);
                break;
            case "HomeRankLimits":
                HomeRankLimit(item, reasons);
                break;
        }

        return reasons;
    }

    /// <summary>
    /// The message for a time field that the server would refuse, or null: a step, item or target
    /// Delay, and the Interval of an auto command, which depends on its trigger.
    /// </summary>
    /// <param name="optionName">The name of the list the entry is in.</param>
    /// <param name="item">The entry.</param>
    /// <param name="fieldName">The member that holds the text.</param>
    public static string? TimeFieldProblem(string optionName, JsonObject item, string fieldName)
    {
        ArgumentNullException.ThrowIfNull(optionName);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fieldName);

        string text = Text(item[fieldName]);
        if (
            string.Equals(fieldName, "Delay", StringComparison.Ordinal)
            && optionName is "Steps" or "Items" or "Targets"
        )
            return TimeRules.IsBlankOrTime(text) ? null : "Not a time. " + TimeRules.Help;

        if (
            string.Equals(fieldName, "Interval", StringComparison.Ordinal)
            && string.Equals(optionName, "AutoCommands", StringComparison.Ordinal)
        )
        {
            if (!TimeRules.IsBlankOrTime(text))
                return "Not a time. " + TimeRules.Help;

            string? problem = IntervalProblem(EnumName(item["Trigger"], Triggers), text);
            return problem is null ? null : Capitalize(problem) + ". " + TimeRules.Help;
        }

        return null;
    }

    /// <summary>The words of a permission command: no leading "!", and a trailing "*" dropped unless it stands alone.</summary>
    /// <param name="command">The command text of a rule.</param>
    public static string[] CommandWords(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return [];

        List<string> words = command
            .Trim()
            .TrimStart('!')
            .Split(CommandSeparators, StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        if (words.Count == 1 && words[0] == "*")
            return ["*"];

        while (words.Count > 0 && words[^1] == "*")
            words.RemoveAt(words.Count - 1);

        return words.ToArray();
    }

    private static void AutoCommand(JsonArray items, JsonObject command, List<string> reasons)
    {
        string name = Text(command["Name"]).Trim();
        if (name.Length == 0)
            reasons.Add("Every command needs a name.");
        else if (Shared(items, command, "Name", name, trim: true, StringComparison.OrdinalIgnoreCase))
            reasons.Add("The name is used more than once.");

        string id = Text(command["Id"]);
        if (
            !string.IsNullOrWhiteSpace(id)
            && Shared(items, command, "Id", id, trim: false, StringComparison.Ordinal)
        )
            reasons.Add("The id is used more than once.");

        JsonArray? steps = command["Steps"] as JsonArray;
        if (steps is null || steps.Count == 0)
            reasons.Add(WillNotRun + "it has no steps.");

        string trigger = EnumName(command["Trigger"], Triggers);
        string interval = Text(command["Interval"]);
        string? intervalProblem = IntervalProblem(trigger, interval);
        if (!TimeRules.IsBlankOrTime(interval))
            reasons.Add(
                (intervalProblem is null ? "" : WillNotRun)
                    + $"the interval '{interval}' is not a time. {TimeRules.Help}"
            );
        else if (intervalProblem is not null)
            reasons.Add($"{WillNotRun}{intervalProblem}.");

        HashSet<string> names = ConfiguredNames(items);
        for (int step = 0; steps is not null && step < steps.Count; step++)
        {
            JsonObject entry = steps[step] as JsonObject ?? new JsonObject();
            string delay = Text(entry["Delay"]);
            int number = step + 1;
            if (!TimeRules.IsBlankOrTime(delay))
                reasons.Add(
                    WillNotRun
                        + FormattableString.Invariant(
                            $"step {number} has the delay '{delay}', which is not a time. {TimeRules.Help}"
                        )
                );

            string target = Text(entry["Command"]).Trim();
            if (
                string.Equals(EnumName(entry["Action"], StepActions), "RunAuto", StringComparison.OrdinalIgnoreCase)
                && !names.Contains(target)
            )
                reasons.Add(
                    FormattableString.Invariant(
                        $"RunAuto step {number} names '{target}', which is not configured."
                    )
                );
        }

        bool simSpeed = string.Equals(trigger, "SimSpeed", StringComparison.OrdinalIgnoreCase);
        if (simSpeed && string.Equals(EnumName(command["Compare"], Compares), "Equal", StringComparison.OrdinalIgnoreCase))
            reasons.Add(WillNotRun + "Sim speed needs LessThan or GreaterThan.");

        if (simSpeed && !RatioIsValid(command["TriggerRatio"]))
            reasons.Add(WillNotRun + "sim speed ratio must be a number from 0 to 1.");

        if (simSpeed && !RatioIsValid(command["HysteresisRatio"]))
            reasons.Add(WillNotRun + "hysteresis ratio must be a number from 0 to 1.");

        if (
            string.Equals(trigger, "Vote", StringComparison.OrdinalIgnoreCase)
            && !RatioIsValid(command["TriggerRatio"])
        )
            reasons.Add(WillNotRun + "vote ratio must be a number from 0 to 1.");
    }

    private static void StepRow(JsonObject step, List<string> reasons)
    {
        string delay = Text(step["Delay"]);
        if (!TimeRules.IsBlankOrTime(delay))
            reasons.Add($"{WillNotRun}the delay '{delay}' is not a time. {TimeRules.Help}");
    }

    private static void Preset(JsonArray items, JsonObject preset, string? problem, List<string> reasons)
    {
        if (problem is not null)
            reasons.Add($"{WillNotRun}{problem}.");

        string name = Text(preset["Name"]).Trim();
        if (name.Length > 0 && Shared(items, preset, "Name", name, trim: true, StringComparison.OrdinalIgnoreCase))
            reasons.Add("The name is used more than once.");
    }

    private static string? BlockPresetProblem(JsonObject preset)
    {
        if (string.IsNullOrWhiteSpace(Text(preset["Name"])))
            return "the preset needs a name";
        if (preset["Items"] is not JsonArray { Count: > 0 } blockItems)
            return "the preset needs at least one item";
        if (blockItems.Any(entry => string.IsNullOrWhiteSpace(Text((entry as JsonObject)?["Value"]))))
            return "every block item needs a value";

        string? conditions = SharedConditionsProblem(preset["Conditions"]);
        if (conditions is not null)
            return conditions;

        for (int i = 0; i < blockItems.Count; i++)
        {
            if (!TimeRules.IsBlankOrTime(Text((blockItems[i] as JsonObject)?["Delay"])))
                return FormattableString.Invariant($"item {i + 1} has a delay that is not a time");
        }

        return null;
    }

    private static string? CleanupPresetProblem(JsonObject preset)
    {
        if (string.IsNullOrWhiteSpace(Text(preset["Name"])))
            return "the preset needs a name";

        if (string.Equals(EnumName(preset["Action"], CleanupActions), "DeleteFloatingObjects", StringComparison.OrdinalIgnoreCase))
            return null;

        if (Bool(preset["ApplyToAll"]))
        {
            return preset["Conditions"] is not JsonArray { Count: > 0 }
                ? "Apply To All needs at least one condition"
                : SharedConditionsProblem(preset["Conditions"]);
        }

        if (preset["Targets"] is not JsonArray { Count: > 0 } targets)
            return "the preset needs at least one target, or Apply To All";

        foreach (JsonNode? node in targets)
        {
            JsonObject target = node as JsonObject ?? new JsonObject();
            string condition = Text(target["Condition"]);
            if (string.IsNullOrWhiteSpace(condition))
                return "every target needs a condition";

            string? problem = ParameterProblem("target", condition, Text(target["Parameter"]));
            if (problem is not null)
                return problem;
        }

        string? shared = SharedConditionsProblem(preset["Conditions"]);
        if (shared is not null)
            return shared;

        for (int i = 0; i < targets.Count; i++)
        {
            if (!TimeRules.IsBlankOrTime(Text((targets[i] as JsonObject)?["Delay"])))
                return FormattableString.Invariant($"target {i + 1} has a delay that is not a time");
        }

        return null;
    }

    private static string? SharedConditionsProblem(JsonNode? conditions)
    {
        if (conditions is not JsonArray list)
            return null;

        foreach (JsonNode? node in list)
        {
            JsonObject condition = node as JsonObject ?? new JsonObject();
            string name = Text(condition["Condition"]);
            if (string.IsNullOrWhiteSpace(name))
                return "every condition needs a name";

            string? problem = ParameterProblem("condition", name, Text(condition["Parameter"]));
            if (problem is not null)
                return problem;
        }

        return null;
    }

    private static string? ParameterProblem(string kind, string condition, string parameter)
    {
        string name = condition.Trim();
        bool needsParameter = TakeParameter.Contains(name);
        if (!needsParameter && !TakeNoParameter.Contains(name))
            return null;

        bool hasParameter = !string.IsNullOrWhiteSpace(parameter);
        if (needsParameter && !hasParameter)
            return $"{kind} '{name}' needs a parameter";
        if (!needsParameter && hasParameter)
            return $"{kind} '{name}' does not take a parameter";
        return null;
    }

    private static void BlockItemRow(JsonObject item, List<string> reasons)
    {
        if (string.IsNullOrWhiteSpace(Text(item["Value"])))
            reasons.Add($"{WillNotRun}every block item needs a value.");

        string delay = Text(item["Delay"]);
        if (!TimeRules.IsBlankOrTime(delay))
            reasons.Add($"{WillNotRun}the delay '{delay}' is not a time. {TimeRules.Help}");
    }

    private static void TargetRow(JsonObject target, List<string> reasons)
    {
        string condition = Text(target["Condition"]);
        if (string.IsNullOrWhiteSpace(condition))
            reasons.Add("Every target needs a condition.");
        else if (ParameterProblem("target", condition, Text(target["Parameter"])) is { } problem)
            reasons.Add(Capitalize(problem) + ".");

        string delay = Text(target["Delay"]);
        if (!TimeRules.IsBlankOrTime(delay))
            reasons.Add($"The delay '{delay}' is not a time. {TimeRules.Help}");
    }

    private static void ConditionRow(JsonObject condition, List<string> reasons)
    {
        string name = Text(condition["Condition"]);
        if (string.IsNullOrWhiteSpace(name))
            reasons.Add("Every condition needs a name.");
        else if (ParameterProblem("condition", name, Text(condition["Parameter"])) is { } problem)
            reasons.Add(Capitalize(problem) + ".");
    }

    private static void DiscordHandler(JsonObject handler, List<string> reasons)
    {
        bool enabled = Bool(handler["Enabled"]);
        string channel = Text(handler["ChannelId"]);
        if (string.IsNullOrWhiteSpace(channel))
        {
            if (enabled)
                reasons.Add(WillNotPost + "Enter the Discord channel ID.");
        }
        else if (!IsChannelId(channel))
        {
            reasons.Add((enabled ? WillNotPost : "") + "The channel ID must be a number.");
        }

        int min = IndexOf(handler["MinLevel"], LogLevels);
        int max = IndexOf(handler["MaxLevel"], LogLevels);
        if (min >= 0 && max >= 0 && min > max)
            reasons.Add("MinLevel is above MaxLevel, so nothing is sent.");

        if (!IdsAreValid(Text(handler["RolePings"])))
            reasons.Add("Role pings must be numeric IDs separated by commas.");
        if (!IdsAreValid(Text(handler["UserPings"])))
            reasons.Add("User pings must be numeric IDs separated by commas.");
    }

    private static void PermissionRule(JsonArray items, JsonObject rule, string kind, List<string> reasons)
    {
        string subject = Text(rule["Subject"]);
        string command = Text(rule["Command"]);
        bool allowed = Bool(rule["Allowed"]);

        if (string.IsNullOrWhiteSpace(subject))
            reasons.Add("The subject is empty.");
        if (string.IsNullOrWhiteSpace(command))
            reasons.Add("The command is empty.");

        if (
            kind == "game role"
            && !string.IsNullOrWhiteSpace(subject)
            && !PromoteLevels.Contains(subject.Trim(), StringComparer.OrdinalIgnoreCase)
        )
            reasons.Add($"'{subject}' is not a promote level.");

        string[] words = CommandWords(command);
        if (allowed && words.Length == 1 && words[0] == "*")
            reasons.Add("An Allow rule of * lends every command up to the Admin rank to everyone it names.");

        if (kind == "player" && subject.Trim() == "0")
            reasons.Add("0 is not a Steam ID, so this rule never applies. Enter the player's Steam ID or name.");

        if (string.IsNullOrWhiteSpace(subject) || words.Length == 0)
            return;

        string key = RuleKey(rule);
        foreach (JsonNode? node in items)
        {
            if (node is not JsonObject other || ReferenceEquals(other, rule) || RuleKey(other) != key)
                continue;

            string reason = Bool(other["Allowed"]) == allowed
                ? "The rule is listed more than once."
                : "There is both an Allow and a Deny rule; Deny wins.";
            if (!reasons.Contains(reason))
                reasons.Add(reason);
        }
    }

    private static string RuleKey(JsonObject rule) =>
        Text(rule["Subject"]).Trim().ToUpperInvariant()
        + "|"
        + string.Join(' ', CommandWords(Text(rule["Command"]))).ToUpperInvariant()
        + "|"
        + EnumName(rule["Scope"], Scopes).ToUpperInvariant();

    private static void InfoCommand(JsonArray items, JsonObject info, List<string> reasons)
    {
        string command = Text(info["Command"]).Trim();
        if (command.Length == 0)
        {
            reasons.Add("Every entry needs a command name.");
            return;
        }

        if (Shared(items, info, "Command", command, trim: true, StringComparison.OrdinalIgnoreCase))
            reasons.Add("The name is used more than once.");

        if (
            command.Equals("help", StringComparison.OrdinalIgnoreCase)
            || command.Equals("admin", StringComparison.OrdinalIgnoreCase)
        )
            reasons.Add("The name is reserved.");
    }

    private static void HomeRankLimit(JsonObject limit, List<string> reasons)
    {
        if (SimSpeedView.TryNumber(limit["MaxHomes"], out double maxHomes) && maxHomes < 0)
            reasons.Add("The limit cannot be negative.");
    }

    private static string? IntervalProblem(string trigger, string interval)
    {
        switch (trigger)
        {
            case "Timed":
            case "PlayerCount":
            case "GridCount":
                if (!TimeRules.TryParse(interval, out TimeSpan every))
                    return "interval is not a time";
                return every < TimeSpan.FromSeconds(1) ? "interval must be at least 1 second" : null;

            case "Scheduled":
                if (!TimeRules.TryParse(interval, out TimeSpan timeOfDay))
                    return "interval is not a time";
                return timeOfDay >= TimeSpan.FromDays(1) ? "time of day must be below 24:00:00" : null;

            case "SimSpeed":
                return TimeRules.IsBlankOrTime(interval) ? null : "interval is not a time";

            case "Vote":
                if (string.IsNullOrWhiteSpace(interval))
                    return null;
                if (!TimeRules.TryParse(interval, out TimeSpan length))
                    return "interval is not a time";
                return length < TimeSpan.FromSeconds(1) ? "interval must be at least 1 second" : null;

            default:
                return null;
        }
    }

    private static HashSet<string> ConfiguredNames(JsonArray items)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonNode? node in items)
        {
            string name = Text((node as JsonObject)?["Name"]).Trim();
            if (name.Length > 0)
                names.Add(name);
        }

        return names;
    }

    private static bool Shared(
        JsonArray items,
        JsonObject self,
        string member,
        string value,
        bool trim,
        StringComparison comparison
    )
    {
        foreach (JsonNode? node in items)
        {
            if (node is not JsonObject other || ReferenceEquals(other, self))
                continue;

            string text = Text(other[member]);
            if (string.Equals(trim ? text.Trim() : text, value, comparison))
                return true;
        }

        return false;
    }

    private static bool IsChannelId(string value) =>
        ulong.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
        && id != 0;

    private static bool IdsAreValid(string value) =>
        string.IsNullOrWhiteSpace(value)
        || value
            .Split(IdSeparators, StringSplitOptions.RemoveEmptyEntries)
            .All(part => ulong.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _));

    private static bool RatioIsValid(JsonNode? node) =>
        node is null
        || (SimSpeedView.TryNumber(node, out double ratio) && double.IsFinite(ratio) && ratio >= 0 && ratio <= 1);

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? text) ? text ?? "" : "";

    private static bool Bool(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<bool>(out bool flag) && flag;

    private static string EnumName(JsonNode? node, string[] names)
    {
        if (node is not JsonValue value)
            return "";

        if (value.TryGetValue<string>(out string? text))
            return (text ?? "").Trim();

        return value.TryGetValue<int>(out int index) && index >= 0 && index < names.Length
            ? names[index]
            : "";
    }

    private static int IndexOf(JsonNode? node, string[] names)
    {
        string name = EnumName(node, names);
        for (int i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
