#nullable enable
using System.Text.Json.Nodes;
using EssentialsQuasar.Ui;

namespace EssentialsQuasar.Browser;

/// <summary>
/// Which members of an auto command its trigger uses. The editor shows the members of the chosen
/// trigger, and keeps any other member that holds more than its default in view, with a note, so
/// no stored value is hidden. Plain code on JSON nodes, so it runs without a browser.
/// </summary>
public static class TriggerFieldSets
{
    private const string TriggerMember = "Trigger";
    private const string StepsMember = "Steps";

    private static readonly string[] Triggers =
    [
        "Disabled", "OnStart", "Timed", "Scheduled", "Vote", "PlayerCount", "GridCount", "SimSpeed",
    ];

    private static readonly string[] Compares = ["LessThan", "GreaterThan", "Equal"];

    private static readonly Dictionary<string, string[]> UsedBy = new(StringComparer.Ordinal)
    {
        ["Compare"] = ["PlayerCount", "GridCount", "SimSpeed"],
        ["Interval"] = ["Timed", "Scheduled", "Vote", "PlayerCount", "GridCount", "SimSpeed"],
        ["DayOfWeek"] = ["Scheduled"],
        ["TriggerRatio"] = ["Vote", "SimSpeed"],
        ["TriggerCount"] = ["PlayerCount", "GridCount", "Vote", "SimSpeed"],
        ["HysteresisEnabled"] = ["SimSpeed"],
        ["HysteresisRatio"] = ["SimSpeed"],
    };

    /// <summary>Whether the members describe an auto command: they hold a trigger and steps.</summary>
    /// <param name="fields">The members of a list entry.</param>
    public static bool IsAutoCommand(IReadOnlyList<OptionFieldDto> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return fields.Any(field => string.Equals(field.Name, TriggerMember, StringComparison.Ordinal))
            && fields.Any(field => string.Equals(field.Name, StepsMember, StringComparison.Ordinal));
    }

    /// <summary>The name of the trigger of an auto command, or an empty text when it is not one the editor knows.</summary>
    /// <param name="item">The auto command.</param>
    public static string TriggerOf(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item[TriggerMember] is not JsonValue value)
            return "";

        if (value.TryGetValue<string>(out string? text))
        {
            string trimmed = (text ?? "").Trim();
            return Triggers.FirstOrDefault(name => string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase))
                ?? "";
        }

        return value.TryGetValue<int>(out int index) && index >= 0 && index < Triggers.Length
            ? Triggers[index]
            : "";
    }

    /// <summary>Whether the trigger uses the member. Members every trigger needs, and unknown ones, are always used.</summary>
    /// <param name="trigger">The trigger name, or an empty text for an unknown one.</param>
    /// <param name="member">The member name.</param>
    public static bool Uses(string trigger, string member) =>
        trigger.Length == 0
        || !UsedBy.TryGetValue(member, out string[]? triggers)
        || Array.IndexOf(triggers, trigger) >= 0;

    /// <summary>Whether the member of an auto command still holds the value a new command starts with.</summary>
    /// <param name="item">The auto command.</param>
    /// <param name="member">The member name.</param>
    public static bool IsDefault(JsonObject item, string member)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(member);

        JsonNode? node = item[member];
        switch (member)
        {
            case "Compare":
                return node is null
                    || EnumName(node, Compares).Length == 0
                    || string.Equals(EnumName(node, Compares), "LessThan", StringComparison.OrdinalIgnoreCase);
            case "Interval":
                return node is null || string.IsNullOrWhiteSpace(TextOf(node));
            case "DayOfWeek":
                return node is null
                    || string.IsNullOrWhiteSpace(TextOf(node))
                    || string.Equals(TextOf(node).Trim(), "All", StringComparison.OrdinalIgnoreCase)
                    || (node is JsonValue day && day.TryGetValue<int>(out int days) && days == 127);
            case "TriggerRatio":
            case "TriggerCount":
                return node is null || (SimSpeedView.TryNumber(node, out double number) && number == 0);
            case "HysteresisEnabled":
                return node is null || !(node is JsonValue flag && flag.TryGetValue<bool>(out bool on) && on);
            case "HysteresisRatio":
                return node is null
                    || (SimSpeedView.TryNumber(node, out double ratio) && (ratio == 0 || Math.Abs(ratio - 0.7) < 0.0001));
            default:
                return true;
        }
    }

    /// <summary>The members to show for an auto command: those its trigger uses first, then the others that hold a value.</summary>
    /// <param name="item">The auto command.</param>
    /// <param name="fields">All the members of an auto command.</param>
    public static IReadOnlyList<FieldSlot> Slots(JsonObject item, IReadOnlyList<OptionFieldDto> fields)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fields);

        string trigger = TriggerOf(item);
        List<FieldSlot> slots = fields
            .Where(field => Uses(trigger, field.Name))
            .Select(field => new FieldSlot(field, false, false))
            .ToList();

        bool first = true;
        foreach (OptionFieldDto field in fields)
        {
            if (Uses(trigger, field.Name) || IsDefault(item, field.Name))
                continue;

            slots.Add(new FieldSlot(field, true, first));
            first = false;
        }

        return slots;
    }

    /// <summary>The label of a member for a trigger, or null to keep the member's own label.</summary>
    /// <param name="trigger">The trigger name.</param>
    /// <param name="member">The member name.</param>
    public static string? LabelFor(string trigger, string member) =>
        (member, trigger) switch
        {
            ("Interval", "Timed") => "Repeat every (HH:MM:SS)",
            ("Interval", "Scheduled") => "Time of day (HH:MM:SS)",
            ("Interval", "PlayerCount" or "GridCount") => "Check every (HH:MM:SS)",
            ("Interval", "Vote") => "Vote length (HH:MM:SS)",
            ("Interval", "SimSpeed") => "Cooldown (HH:MM:SS)",
            ("Compare", "PlayerCount") => "Run when the player count is",
            ("Compare", "GridCount") => "Run when the grid count is",
            ("Compare", "SimSpeed") => "Run when sim speed is",
            ("TriggerCount", "PlayerCount" or "GridCount") => "Count",
            ("TriggerCount", "Vote") => "Cooldown per player (seconds)",
            ("TriggerCount", "SimSpeed") => "Duration (seconds)",
            ("TriggerRatio", "Vote") => "Yes votes needed (0 to 1)",
            ("TriggerRatio", "SimSpeed") => "Threshold ratio (0 to 1)",
            ("HysteresisEnabled", "SimSpeed") => "Enable Hysteresis",
            ("HysteresisRatio", "SimSpeed") => "Recovery Ratio",
            _ => null,
        };

    /// <summary>The help text of a member for a trigger, or null to keep the member's own description.</summary>
    /// <param name="trigger">The trigger name.</param>
    /// <param name="member">The member name.</param>
    public static string? HintFor(string trigger, string member) =>
        (member, trigger) switch
        {
            ("Interval", "Timed") => "How often the steps start, at least 00:00:01.",
            ("Interval", "Scheduled") => "Server time of day, below 24:00:00. 04:30:00 runs at 4:30 AM.",
            ("Interval", "PlayerCount" or "GridCount") => "How often the count is checked, at least 00:00:01.",
            ("Interval", "Vote") => "How long the vote lasts. Blank uses the Vote duration setting.",
            ("Interval", "SimSpeed") => "The wait between two runs. Blank means 00:01:00.",
            ("TriggerCount", "PlayerCount" or "GridCount") => "The count to compare against.",
            ("TriggerCount", "Vote") => "Seconds a player must wait after starting a vote before starting another.",
            ("TriggerCount", "SimSpeed") => "Seconds the condition must hold before the steps run.",
            ("TriggerRatio", "Vote") => "The share of the online players that must vote yes, 0 to 1 (0.5 is half of them).",
            ("TriggerRatio", "SimSpeed") => "The steps run when sim speed is past this ratio, 0 to 1 (0.5 is 50%).",
            _ => null,
        };

    /// <summary>One line on what a trigger does.</summary>
    /// <param name="trigger">The trigger name.</param>
    public static string Describe(string trigger) =>
        trigger switch
        {
            "Disabled" => "Never starts on its own. Run it with !ess admin runauto <name> or from a RunAuto step of another command.",
            "OnStart" => "Runs the steps once when the server starts.",
            "Timed" => "Runs the steps every interval.",
            "Scheduled" => "Runs the steps once a day at the time of day, on the chosen days.",
            "Vote" => "Players start a vote. If enough of the online players vote yes before it ends, the steps run.",
            "PlayerCount" => "Checks the number of online players every interval and runs the steps when the comparison with the count is true.",
            "GridCount" => "Checks the number of grids every interval and runs the steps when the comparison with the count is true.",
            "SimSpeed" => "Runs the steps when sim speed stays past the threshold ratio for the duration, then waits for the cooldown.",
            _ => "",
        };

    /// <summary>The note above the members a trigger does not use but that still hold a value.</summary>
    /// <param name="trigger">The trigger name.</param>
    public static string IgnoredNote(string trigger) =>
        $"The {trigger} trigger does not use these settings. They are kept as they are.";

    private static string TextOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out string? text) ? text ?? "" : "";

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

    /// <summary>One member of a list entry as the editor lays it out.</summary>
    /// <param name="Field">The member.</param>
    /// <param name="Ignored">True for a member the trigger does not use.</param>
    /// <param name="FirstIgnored">True for the first member of the ignored ones.</param>
    public sealed record FieldSlot(OptionFieldDto Field, bool Ignored, bool FirstIgnored);
}
