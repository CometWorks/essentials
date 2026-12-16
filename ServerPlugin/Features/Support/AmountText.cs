using System.Text;

namespace ServerPlugin.Features.Support;

/// <summary>Reads the amounts players type: 1,000,000 and 1 000 000 and 1.000.000 all mean one million.</summary>
internal static class AmountText
{
    /// <summary>The text without the thousands separators players put in (comma, point and space).</summary>
    public static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        StringBuilder digits = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c != ',' && c != '.' && c != ' ')
                digits.Append(c);
        }

        return digits.ToString();
    }
}
