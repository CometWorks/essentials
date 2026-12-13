using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace E2EHelper;

/// <summary>JSON text helpers shared by <see cref="JsonObject"/>.</summary>
internal static class JsonText
{
    /// <summary>Writes <paramref name="value"/> as a quoted JSON string.</summary>
    public static void AppendQuoted(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (char c in value ?? string.Empty)
            AppendChar(sb, c);
        sb.Append('"');
    }

    public static string Quote(string value)
    {
        StringBuilder sb = new StringBuilder();
        AppendQuoted(sb, value);
        return sb.ToString();
    }

    /// <summary>A JSON number. NaN and infinity have no JSON form and become 0.</summary>
    public static string Number(double value) =>
        double.IsNaN(value) || double.IsInfinity(value)
            ? "0"
            : value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Joins ready-made JSON values into an array.</summary>
    public static string ArrayOf(IEnumerable<string> jsonItems) =>
        "[" + string.Join(",", jsonItems) + "]";

    private static void AppendChar(StringBuilder sb, char c)
    {
        switch (c)
        {
            case '"':
                sb.Append("\\\"");
                break;
            case '\\':
                sb.Append("\\\\");
                break;
            case '\n':
                sb.Append("\\n");
                break;
            case '\r':
                sb.Append("\\r");
                break;
            case '\t':
                sb.Append("\\t");
                break;
            default:
                if (c < ' ')
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else
                    sb.Append(c);
                break;
        }
    }
}
