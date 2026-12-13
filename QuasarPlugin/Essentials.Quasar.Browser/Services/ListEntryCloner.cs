#nullable enable
using System.Globalization;
using System.Text.Json.Nodes;
using EssentialsQuasar.Ui;

namespace EssentialsQuasar.Browser;

/// <summary>
/// Duplicates one entry of a list editor. The copy is a deep copy inserted directly after the
/// original, so editing the copy never changes the original. Members that the server treats as
/// a key are kept unique: a Name text gets a copy suffix, an Id text is cleared
/// (the server generates a new one for an empty id), and an auto command's trigger is set to
/// Disabled so two identical triggers never fire twice. The one exception is a sim speed event:
/// its copy keeps the SimSpeed trigger, so a clone made on the Sim Speed tab stays on that tab.
/// Every other member, the hysteresis flag and recovery ratio of a sim speed event among them,
/// is copied by the deep copy. Lists without those members, such as
/// steps, targets, conditions and items, are copied as they are.
/// </summary>
public static class ListEntryCloner
{
    /// <summary>The member that holds the unique name of a preset or an auto command.</summary>
    public const string NameMember = "Name";

    /// <summary>The member that holds the stable id of an auto command.</summary>
    public const string IdMember = "Id";

    /// <summary>The member that holds the trigger of an auto command.</summary>
    public const string TriggerMember = "Trigger";

    /// <summary>The trigger value that never starts a command on its own.</summary>
    public const string DisabledTrigger = "Disabled";

    /// <summary>The text appended to the name of a copy.</summary>
    public const string CopySuffix = " copy";

    private const string Copy = "copy";

    /// <summary>
    /// Inserts a copy of the entry at <paramref name="index"/> directly after it.
    /// </summary>
    /// <param name="items">The entries of the list. The copy is inserted into this array.</param>
    /// <param name="index">The position of the entry to copy.</param>
    /// <param name="itemFields">
    /// The members of an entry as the schema declares them; empty for a list of plain values.
    /// </param>
    /// <returns>The position of the copy, or -1 when <paramref name="index"/> is not an entry.</returns>
    public static int Clone(JsonArray items, int index, IReadOnlyList<OptionFieldDto> itemFields)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(itemFields);

        if (index < 0 || index >= items.Count)
            return -1;

        int position = index + 1;
        if (itemFields.Count == 0)
        {
            items.Insert(position, items[index]?.DeepClone());
            return position;
        }

        JsonObject source = items[index] as JsonObject ?? new JsonObject();
        JsonObject copy = (JsonObject)source.DeepClone();

        if (HasStringMember(itemFields, NameMember))
            copy[NameMember] = JsonValue.Create(UniqueName(NamesIn(items), TextOf(source, NameMember)));

        if (HasStringMember(itemFields, IdMember))
            copy[IdMember] = JsonValue.Create("");

        if (CanBeDisabled(itemFields) && !SimSpeedView.IsSimSpeed(source))
            copy[TriggerMember] = JsonValue.Create(DisabledTrigger);

        items.Insert(position, copy);
        return position;
    }

    /// <summary>
    /// Returns the name for a copy of <paramref name="name"/>: the name plus " copy", then
    /// " copy 2", " copy 3" and so on until no name of <paramref name="existing"/> is the same.
    /// Names are compared without regard to case, as the server finds presets and commands.
    /// </summary>
    /// <param name="existing">The names the list already holds.</param>
    /// <param name="name">The name of the entry that is copied.</param>
    public static string UniqueName(IEnumerable<string> existing, string name)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(name);

        HashSet<string> taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        string trimmed = name.Trim();
        string stem = trimmed.Length == 0 ? Copy : trimmed + CopySuffix;
        string candidate = stem;
        int number = 1;
        while (!taken.Add(candidate))
        {
            number++;
            candidate = stem + " " + number.ToString(CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    /// <summary>
    /// Whether a copy of an entry of this list starts disabled. A sim speed event is the exception:
    /// its copy keeps the SimSpeed trigger.
    /// </summary>
    public static bool CopyStartsDisabled(IReadOnlyList<OptionFieldDto> itemFields)
    {
        ArgumentNullException.ThrowIfNull(itemFields);
        return CanBeDisabled(itemFields);
    }

    private static bool HasStringMember(IReadOnlyList<OptionFieldDto> itemFields, string name) =>
        itemFields.Any(field =>
            string.Equals(field.Name, name, StringComparison.Ordinal)
            && string.Equals(field.Kind, "string", StringComparison.Ordinal)
        );

    private static bool CanBeDisabled(IReadOnlyList<OptionFieldDto> itemFields) =>
        itemFields.Any(field =>
            string.Equals(field.Name, TriggerMember, StringComparison.Ordinal)
            && string.Equals(field.Kind, "enum", StringComparison.Ordinal)
            && field.EnumValues.Contains(DisabledTrigger, StringComparer.Ordinal)
        );

    private static IEnumerable<string> NamesIn(JsonArray items) =>
        items.OfType<JsonObject>().Select(entry => TextOf(entry, NameMember));

    private static string TextOf(JsonObject entry, string member) =>
        entry[member] is JsonValue value && value.TryGetValue<string>(out string? text)
            ? text ?? ""
            : "";
}
