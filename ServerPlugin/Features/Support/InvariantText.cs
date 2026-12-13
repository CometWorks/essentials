using System;
using System.Collections.Generic;
using System.Globalization;

namespace ServerPlugin;

/// <summary>
/// Formats interpolated text with the invariant culture, so chat replies and log lines read
/// the same on every server whatever its locale (numbers, dates and the like).
/// </summary>
internal static class InvariantText
{
    /// <summary>Formats <paramref name="text"/> with <see cref="CultureInfo.InvariantCulture"/>.</summary>
    public static string Inv(FormattableString text) =>
        text == null ? string.Empty : text.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Joins <paramref name="values"/> with a one-character separator. net48 has no
    /// string.Join(char, ...), so the plugin has one call that works on both runtimes.
    /// </summary>
    public static string JoinWith(char separator, IEnumerable<string> values) =>
        string.Join(separator.ToString(), values);

    /// <summary>
    /// Replaces every ordinal occurrence of <paramref name="oldValue"/>. net48 has no
    /// string.Replace with a comparison argument; its plain Replace is already ordinal.
    /// </summary>
    public static string ReplaceOrdinal(string text, string oldValue, string newValue) =>
#if NETCOREAPP
        text.Replace(oldValue, newValue, StringComparison.Ordinal);
#else
        text.Replace(oldValue, newValue);
#endif

    /// <summary>Ordinal check for one character, spelled the same way on net48 and net10.</summary>
    public static bool ContainsChar(string text, char value)
    {
        for (int i = 0; i < text.Length; i++)
            if (text[i] == value)
                return true;
        return false;
    }

    /// <summary>Ordinal check that <paramref name="text"/> starts with the character.</summary>
    public static bool StartsWithChar(string text, char value) =>
        text.Length > 0 && text[0] == value;

    /// <summary>Ordinal check that <paramref name="text"/> ends with the character.</summary>
    public static bool EndsWithChar(string text, char value) =>
        text.Length > 0 && text[text.Length - 1] == value;
}
