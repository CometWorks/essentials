#nullable enable

namespace EssentialsQuasar.Browser;

/// <summary>One choice offered for a text field: the text it writes and the words that describe it.</summary>
/// <param name="Value">The text the field takes when the choice is picked.</param>
/// <param name="Caption">What the choice is shown as.</param>
public sealed record SuggestionEntry(string Value, string Caption);
