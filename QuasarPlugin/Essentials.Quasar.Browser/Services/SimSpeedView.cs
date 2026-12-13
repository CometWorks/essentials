#nullable enable
using System.Globalization;
using System.Text.Json.Nodes;

namespace EssentialsQuasar.Browser;

/// <summary>
/// The Sim Speed tab's view of the auto command list. A sim speed event is an auto command whose
/// trigger is SimSpeed, so the tab holds no data of its own: it filters the one list that the
/// Auto Commands editor also edits, and writes the members the server reads. The members map as
/// follows: Name is the Name, Compare is the Compare, Threshold Ratio is TriggerRatio, Duration is
/// TriggerCount (whole seconds the condition must hold, typed as HH:MM:SS), Cooldown is Interval,
/// Enable Hysteresis is HysteresisEnabled, Recovery Ratio is HysteresisRatio and the steps are the
/// Steps. Everything here is plain code on JSON nodes, so it runs without a browser.
/// </summary>
public static class SimSpeedView
{
    /// <summary>The trigger value that makes an auto command a sim speed event.</summary>
    public const string TriggerValue = "SimSpeed";

    /// <summary>The member that holds the unique name of the event.</summary>
    public const string NameMember = "Name";

    /// <summary>The member that holds the trigger (the filter of this view).</summary>
    public const string TriggerMember = "Trigger";

    /// <summary>The member that holds the comparison, Less than or Greater than.</summary>
    public const string CompareMember = "Compare";

    /// <summary>The member that holds the threshold ratio, 0 to 1.</summary>
    public const string RatioMember = "TriggerRatio";

    /// <summary>The member that holds the seconds the condition must hold.</summary>
    public const string DurationMember = "TriggerCount";

    /// <summary>The member that holds the cooldown as a time.</summary>
    public const string CooldownMember = "Interval";

    /// <summary>The member that turns the hysteresis on.</summary>
    public const string HysteresisMember = "HysteresisEnabled";

    /// <summary>The member that holds the recovery ratio, 0 to 1.</summary>
    public const string RecoveryMember = "HysteresisRatio";

    /// <summary>The member that holds the steps of the event.</summary>
    public const string StepsMember = "Steps";

    /// <summary>The comparison of a new event.</summary>
    public const string LessThan = "LessThan";

    /// <summary>The other comparison a sim speed event accepts.</summary>
    public const string GreaterThan = "GreaterThan";

    /// <summary>The comparison the server refuses for sim speed.</summary>
    public const string Equal = "Equal";

    /// <summary>The name of the first new event; later ones count up from 2.</summary>
    public const string DefaultName = "Sim speed event";

    /// <summary>The threshold ratio of a new event.</summary>
    public const double DefaultRatio = 0.7;

    /// <summary>The recovery ratio of a new event, and what the server uses when none is set.</summary>
    public const double DefaultRecoveryRatio = 0.7;

    /// <summary>The seconds the condition must hold in a new event.</summary>
    public const double DefaultDurationSeconds = 5;

    /// <summary>The cooldown of a new event.</summary>
    public const string DefaultCooldown = "00:00:30";

    /// <summary>Shown when a name is empty.</summary>
    public const string NameRequiredMessage = "Name is required.";

    /// <summary>Shown when another auto command has the same name.</summary>
    public const string NameTakenMessage = "Another auto command already has this name.";

    /// <summary>Shown when the threshold ratio is not from 0 to 1.</summary>
    public const string RatioMessage = "Threshold Ratio must be a number from 0 to 1 (0.7 is 70%).";

    /// <summary>Shown when the recovery ratio is not from 0 to 1.</summary>
    public const string RecoveryMessage = "Recovery Ratio must be a number from 0 to 1 (0.7 is 70%).";

    /// <summary>Shown when the duration is not a time or is negative.</summary>
    public const string DurationMessage =
        "Duration must be HH:MM:SS, for example 00:00:05. 00:00:00 is allowed.";

    /// <summary>Shown when the cooldown is not a time of at least one second.</summary>
    public const string CooldownMessage =
        "Cooldown must be HH:MM:SS (hours 00 to 23) or D:HH:MM:SS, and at least 00:00:01.";

    /// <summary>Shown when the comparison is Equal.</summary>
    public const string CompareMessage = "Sim speed needs Less than or Greater than.";

    /// <summary>Shown when an event has no steps.</summary>
    public const string NoStepsMessage = "An event without steps does not run. Add a step.";

    // The position of SimSpeed in the server's trigger enum, for a config that holds numbers.
    private const int SimSpeedIndex = 7;
    private const int EqualIndex = 2;
    private const int MaxDigits = 5;
    private const long MaxDays = 999;
    private const long SecondsPerMinute = 60;
    private const long SecondsPerHour = 3600;
    private const long MaxDurationSeconds = 99999L * SecondsPerHour + 59 * SecondsPerMinute + 59;
    private const int MaxMinuteOrSecond = 59;
    private const int MaxHour = 23;

    /// <summary>Whether a list entry is a sim speed event: an object with the SimSpeed trigger.</summary>
    /// <param name="node">An entry of the auto command list.</param>
    public static bool IsSimSpeed(JsonNode? node)
    {
        if (node is not JsonObject item || item[TriggerMember] is not JsonValue value)
            return false;

        if (value.TryGetValue<string>(out string? text))
            return string.Equals(text?.Trim(), TriggerValue, StringComparison.OrdinalIgnoreCase);

        return value.TryGetValue<int>(out int index) && index == SimSpeedIndex;
    }

    /// <summary>The positions in the auto command list of the sim speed events, in list order.</summary>
    /// <param name="items">The auto command list.</param>
    public static IReadOnlyList<int> Indexes(JsonArray items)
    {
        ArgumentNullException.ThrowIfNull(items);

        List<int> found = [];
        for (int index = 0; index < items.Count; index++)
        {
            if (IsSimSpeed(items[index]))
                found.Add(index);
        }

        return found;
    }

    /// <summary>The names of every auto command in the list, of any trigger.</summary>
    /// <param name="items">The auto command list.</param>
    public static IReadOnlyList<string> Names(JsonArray items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.OfType<JsonObject>().Select(entry => TextOf(entry, NameMember)).ToList();
    }

    /// <summary>A new sim speed event with the default name.</summary>
    public static JsonObject Defaults() => Defaults(DefaultName);

    /// <summary>
    /// A new sim speed event: Less than 0.7 for 5 seconds, a cooldown of 00:00:30, no hysteresis,
    /// a recovery ratio of 0.7 and no steps. Every member the server reads is present.
    /// </summary>
    /// <param name="name">The name of the event.</param>
    public static JsonObject Defaults(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return new JsonObject
        {
            ["Id"] = "",
            [NameMember] = name,
            [TriggerMember] = TriggerValue,
            [CompareMember] = LessThan,
            [CooldownMember] = DefaultCooldown,
            ["DayOfWeek"] = "All",
            [RatioMember] = DefaultRatio,
            [DurationMember] = DefaultDurationSeconds,
            [HysteresisMember] = false,
            [RecoveryMember] = DefaultRecoveryRatio,
            [StepsMember] = new JsonArray(),
        };
    }

    /// <summary>
    /// A new sim speed event whose name is not taken: the default name, then the default name with
    /// 2, 3 and so on. Names are compared without regard to case, as the server finds commands.
    /// </summary>
    /// <param name="existing">The names the list already holds.</param>
    public static JsonObject NewEvent(IEnumerable<string> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);

        HashSet<string> taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        string candidate = DefaultName;
        int number = 1;
        while (taken.Contains(candidate))
        {
            number++;
            candidate = DefaultName + " " + number.ToString(CultureInfo.InvariantCulture);
        }

        return Defaults(candidate);
    }

    /// <summary>The text that names an event in the list: its name, or a numbered fallback.</summary>
    /// <param name="item">The event.</param>
    /// <param name="ordinal">The position of the event in this view, counted from 1.</param>
    public static string Caption(JsonObject item, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(item);

        string name = TextOf(item, NameMember);
        return string.IsNullOrWhiteSpace(name)
            ? DefaultName + " " + ordinal.ToString(CultureInfo.InvariantCulture)
            : name;
    }

    /// <summary>Reads a number that may be stored as a whole number or a fraction.</summary>
    /// <param name="node">The value.</param>
    /// <param name="number">The number when there is one.</param>
    public static bool TryNumber(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value)
            return false;

        if (value.TryGetValue<double>(out number))
            return true;
        if (value.TryGetValue<long>(out long whole))
        {
            number = whole;
            return true;
        }

        if (value.TryGetValue<int>(out int small))
        {
            number = small;
            return true;
        }

        if (value.TryGetValue<decimal>(out decimal exact))
        {
            number = (double)exact;
            return true;
        }

        if (value.TryGetValue<float>(out float single))
        {
            number = single;
            return true;
        }

        number = 0;
        return false;
    }

    /// <summary>Reads a ratio: a number from 0 to 1, typed with a decimal point.</summary>
    /// <param name="text">What was typed.</param>
    /// <param name="ratio">The ratio when the text is one.</param>
    public static bool TryParseRatio(string? text, out double ratio)
    {
        if (
            double.TryParse(
                text?.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out ratio
            )
            && double.IsFinite(ratio)
            && ratio >= 0
            && ratio <= 1
        )
            return true;

        ratio = 0;
        return false;
    }

    /// <summary>
    /// Reads a duration typed as HH:MM:SS into whole seconds. The hours may pass 23, the minutes
    /// and seconds are 00 to 59, and nothing else is accepted: no sign, no fraction, no plain number.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="seconds">The seconds when the text is a duration.</param>
    public static bool TryParseDuration(string? text, out long seconds)
    {
        seconds = 0;
        string[] parts = (text ?? "").Trim().Split(':');
        if (
            parts.Length != 3
            || !TryDigits(parts[0], out long hours)
            || !TryDigits(parts[1], out long minutes)
            || !TryDigits(parts[2], out long rest)
            || minutes > MaxMinuteOrSecond
            || rest > MaxMinuteOrSecond
        )
            return false;

        seconds = hours * SecondsPerHour + minutes * SecondsPerMinute + rest;
        return true;
    }

    /// <summary>
    /// Writes a number of seconds as HH:MM:SS. A fraction is rounded to the nearest second, half
    /// away from zero; a negative or not-finite value shows as 00:00:00; a huge one is capped.
    /// </summary>
    /// <param name="seconds">The stored seconds.</param>
    public static string FormatDuration(double seconds)
    {
        double rounded = double.IsFinite(seconds) && seconds > 0
            ? Math.Round(Math.Min(seconds, MaxDurationSeconds), MidpointRounding.AwayFromZero)
            : 0;
        long total = (long)rounded;
        long hours = total / SecondsPerHour;
        long minutes = total % SecondsPerHour / SecondsPerMinute;
        long rest = total % SecondsPerMinute;
        return FormattableString.Invariant($"{hours:00}:{minutes:00}:{rest:00}");
    }

    /// <summary>
    /// Reads a cooldown the way the server reads an interval: HH:MM:SS with the hours 00 to 23, or
    /// D:HH:MM:SS (also written D.HH:MM:SS). Surrounding spaces are ignored.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="span">The time when the text is one.</param>
    public static bool TryParseCooldown(string? text, out TimeSpan span)
    {
        span = TimeSpan.Zero;
        string trimmed = (text ?? "").Trim();
        long days = 0;
        string[] parts;
        int dot = trimmed.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            if (!TryDigits(trimmed[..dot], out days))
                return false;

            parts = trimmed[(dot + 1)..].Split(':');
            if (parts.Length != 3)
                return false;
        }
        else
        {
            parts = trimmed.Split(':');
            if (parts.Length == 4)
            {
                if (!TryDigits(parts[0], out days))
                    return false;

                parts = parts[1..];
            }
            else if (parts.Length != 3)
            {
                return false;
            }
        }

        if (
            !TryDigits(parts[0], out long hours)
            || !TryDigits(parts[1], out long minutes)
            || !TryDigits(parts[2], out long rest)
            || hours > MaxHour
            || minutes > MaxMinuteOrSecond
            || rest > MaxMinuteOrSecond
            || days > MaxDays
        )
            return false;

        span = new TimeSpan((int)days, (int)hours, (int)minutes, (int)rest);
        return true;
    }

    /// <summary>
    /// Checks a cooldown and gives the text to store in Interval: a time of at least one second.
    /// HH:MM:SS is stored exactly as typed (without surrounding spaces); D:HH:MM:SS is stored as
    /// D.HH:MM:SS, the form every .NET time parser reads.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="normalized">The text to store when the cooldown is valid.</param>
    public static bool TryNormalizeCooldown(string? text, out string normalized)
    {
        normalized = "";
        if (!TryParseCooldown(text, out TimeSpan span) || span < TimeSpan.FromSeconds(1))
            return false;

        string trimmed = (text ?? "").Trim();
        normalized = trimmed.Count(character => character == ':') == 3
            ? span.ToString("c", CultureInfo.InvariantCulture)
            : trimmed;
        return true;
    }

    /// <summary>The text of the Duration field: the stored seconds as HH:MM:SS.</summary>
    /// <param name="item">The event.</param>
    public static string DurationText(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return TryNumber(item[DurationMember], out double seconds)
            ? FormatDuration(seconds)
            : FormatDuration(0);
    }

    /// <summary>The text of a ratio field. A recovery ratio of 0 or none shows what the server uses, 0.7.</summary>
    /// <param name="item">The event.</param>
    /// <param name="member">RatioMember or RecoveryMember.</param>
    public static string RatioText(JsonObject item, string member)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(member);

        double ratio = TryNumber(item[member], out double stored) ? stored : 0;
        if (string.Equals(member, RecoveryMember, StringComparison.Ordinal) && ratio == 0)
            ratio = DefaultRecoveryRatio;

        return ratio.ToString("G", CultureInfo.InvariantCulture);
    }

    /// <summary>Whether the hysteresis is on for an event.</summary>
    /// <param name="item">The event.</param>
    public static bool IsHysteresisOn(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item[HysteresisMember] is JsonValue value
            && value.TryGetValue<bool>(out bool on)
            && on;
    }

    /// <summary>
    /// Turns the hysteresis on or off. Turning it on writes the recovery ratio the server would
    /// use, 0.7, when none is set.
    /// </summary>
    /// <param name="item">The event.</param>
    /// <param name="on">Whether the hysteresis is on.</param>
    public static void ApplyHysteresis(JsonObject item, bool on)
    {
        ArgumentNullException.ThrowIfNull(item);

        item[HysteresisMember] = on;
        if (on && (!TryNumber(item[RecoveryMember], out double ratio) || ratio <= 0))
            item[RecoveryMember] = DefaultRecoveryRatio;
    }

    /// <summary>Stores a typed ratio. Returns the message to show when the text is refused, else null.</summary>
    /// <param name="item">The event.</param>
    /// <param name="member">RatioMember or RecoveryMember.</param>
    /// <param name="text">What was typed.</param>
    public static string? ApplyRatio(JsonObject item, string member, string? text)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(member);

        if (!TryParseRatio(text, out double ratio))
            return RatioMessageFor(member);

        item[member] = ratio;
        return null;
    }

    /// <summary>
    /// Stores a typed duration as whole seconds in TriggerCount. Returns the message to show when
    /// the text is refused, else null.
    /// </summary>
    /// <param name="item">The event.</param>
    /// <param name="text">What was typed.</param>
    public static string? ApplyDuration(JsonObject item, string? text)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!TryParseDuration(text, out long seconds))
            return DurationMessage;

        item[DurationMember] = (double)seconds;
        return null;
    }

    /// <summary>Stores a typed cooldown in Interval. Returns the message to show when the text is refused, else null.</summary>
    /// <param name="item">The event.</param>
    /// <param name="text">What was typed.</param>
    public static string? ApplyCooldown(JsonObject item, string? text)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!TryNormalizeCooldown(text, out string normalized))
            return CooldownMessage;

        item[CooldownMember] = normalized;
        return null;
    }

    /// <summary>The problem with the stored threshold ratio, or null.</summary>
    /// <param name="item">The event.</param>
    public static string? RatioProblem(JsonObject item) =>
        RatioIsValid(item, RatioMember) ? null : RatioMessage;

    /// <summary>The problem with the stored recovery ratio, or null. The server checks it even when the hysteresis is off.</summary>
    /// <param name="item">The event.</param>
    public static string? RecoveryProblem(JsonObject item) =>
        RatioIsValid(item, RecoveryMember) ? null : RecoveryMessage;

    /// <summary>The problem with the stored duration, or null.</summary>
    /// <param name="item">The event.</param>
    public static string? DurationProblem(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);

        JsonNode? node = item[DurationMember];
        if (node is null)
            return null;

        return TryNumber(node, out double seconds) && double.IsFinite(seconds) && seconds >= 0
            ? null
            : DurationMessage;
    }

    /// <summary>The problem with the stored cooldown, or null.</summary>
    /// <param name="item">The event.</param>
    public static string? CooldownProblem(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return TryNormalizeCooldown(TextOf(item, CooldownMember), out _) ? null : CooldownMessage;
    }

    /// <summary>The problem with the stored comparison, or null.</summary>
    /// <param name="item">The event.</param>
    public static string? CompareProblem(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item[CompareMember] is not JsonValue value)
            return null;

        bool equal = value.TryGetValue<string>(out string? text)
            ? string.Equals(text?.Trim(), Equal, StringComparison.OrdinalIgnoreCase)
            : value.TryGetValue<int>(out int index) && index == EqualIndex;
        return equal ? CompareMessage : null;
    }

    /// <summary>The problem with the name of the event at <paramref name="index"/>, or null.</summary>
    /// <param name="items">The whole auto command list.</param>
    /// <param name="index">The position of the event in the list.</param>
    public static string? NameProblem(JsonArray items, int index)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (index < 0 || index >= items.Count || items[index] is not JsonObject item)
            return null;

        string name = TextOf(item, NameMember).Trim();
        if (name.Length == 0)
            return NameRequiredMessage;

        for (int other = 0; other < items.Count; other++)
        {
            if (
                other != index
                && items[other] is JsonObject entry
                && string.Equals(TextOf(entry, NameMember).Trim(), name, StringComparison.OrdinalIgnoreCase)
            )
                return NameTakenMessage;
        }

        return null;
    }

    /// <summary>The problem of an event that has no steps, or null.</summary>
    /// <param name="item">The event.</param>
    public static string? StepsProblem(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item[StepsMember] is JsonArray { Count: > 0 } ? null : NoStepsMessage;
    }

    /// <summary>Every problem of the stored values of an event, in field order. Empty when there is none.</summary>
    /// <param name="item">The event.</param>
    public static IReadOnlyList<string> Problems(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return new[]
        {
            CompareProblem(item),
            RatioProblem(item),
            DurationProblem(item),
            CooldownProblem(item),
            RecoveryProblem(item),
            StepsProblem(item),
        }
            .OfType<string>()
            .ToList();
    }

    /// <summary>The text of a string member of an entry, or an empty text.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="member">The member name.</param>
    public static string TextOf(JsonObject entry, string member)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(member);

        return entry[member] is JsonValue value && value.TryGetValue<string>(out string? text)
            ? text ?? ""
            : "";
    }

    private static string RatioMessageFor(string member) =>
        string.Equals(member, RecoveryMember, StringComparison.Ordinal)
            ? RecoveryMessage
            : RatioMessage;

    private static bool RatioIsValid(JsonObject item, string member)
    {
        ArgumentNullException.ThrowIfNull(item);

        JsonNode? node = item[member];
        return node is null
            || (TryNumber(node, out double ratio) && double.IsFinite(ratio) && ratio >= 0 && ratio <= 1);
    }

    private static bool TryDigits(string text, out long value)
    {
        value = 0;
        return text.Length is > 0 and <= MaxDigits
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
