using System;
using System.Globalization;

namespace E2EHelper;

/// <summary>Culture-independent argument parsing.</summary>
internal static class ArgParse
{
    public static bool TryLong(string text, out long value) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    public static string Inv(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static bool Same(string left, string right) =>
        string.Equals(left, right, StringComparison.Ordinal);

    /// <summary>
    /// True when the text is not empty and holds only ASCII letters, digits and the characters
    /// of <paramref name="extraChars"/>.
    /// </summary>
    public static bool IsPlainWord(string text, string extraChars)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        foreach (char c in text)
        {
            if (!IsAsciiLetterOrDigit(c) && extraChars.IndexOf(c) < 0)
                return false;
        }

        return true;
    }

    private static bool IsAsciiLetterOrDigit(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
}
