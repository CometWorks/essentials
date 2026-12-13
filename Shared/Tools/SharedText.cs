using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Shared.Tools;

/// <summary>
/// Text helpers for the shared code, which is compiled for net48 and net10: invariant-culture
/// formatting and ordinal string operations spelled so that one call works on both runtimes.
/// </summary>
internal static class SharedText
{
    /// <summary>Formats <paramref name="text"/> with <see cref="CultureInfo.InvariantCulture"/>.</summary>
    public static string Inv(FormattableString text) =>
        text == null ? string.Empty : text.ToString(CultureInfo.InvariantCulture);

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

    /// <summary>Appends the values separated by <paramref name="separator"/> (net48 has no AppendJoin).</summary>
    public static StringBuilder AppendJoined(
        this StringBuilder builder,
        string separator,
        IEnumerable<string> values
    ) =>
#if NETCOREAPP
        builder.AppendJoin(separator, values);
#else
        builder.Append(string.Join(separator, values));
#endif

    /// <summary>Ordinal substring test.</summary>
    public static bool ContainsOrdinal(string text, string value) =>
        text.IndexOf(value, StringComparison.Ordinal) >= 0;

    /// <summary>Ordinal index of one character, or -1.</summary>
    public static int IndexOfChar(string text, char value)
    {
        for (int i = 0; i < text.Length; i++)
            if (text[i] == value)
                return i;
        return -1;
    }
}
