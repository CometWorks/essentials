#nullable enable

namespace EssentialsQuasar.Browser;

/// <summary>
/// The time format every auto command and preset setting uses, read the way the server reads it:
/// HH:MM:SS, or D:HH:MM:SS with days in front. Hours may pass 23 in the first form, so 24:00:00 is
/// 24 hours. Days written the old way, 1.00:00:00, are read too. Anything else is refused.
/// </summary>
public static class TimeRules
{
    /// <summary>What to tell a person whose text is not a time.</summary>
    public const string Help =
        "Use HH:MM:SS, or D:HH:MM:SS for days, for example 00:05:00 or 1:00:00:00.";

    private const long MaxSeconds = long.MaxValue / TimeSpan.TicksPerSecond;

    /// <summary>Reads a time. False, with a zero time, when the text is empty or is not in the format.</summary>
    /// <param name="text">The text to read.</param>
    /// <param name="time">The time, or zero when the text is not one.</param>
    public static bool TryParse(string? text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (text is null)
            return false;

        int start = 0;
        int end = text.Length;
        while (start < end && char.IsWhiteSpace(text[start]))
            start++;
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        if (start == end)
            return false;

        int colon = text.IndexOf(':', start, end - start);
        int dot = text.IndexOf('.', start, end - start);
        int legacyDot = dot >= 0 && dot < colon ? dot : -1;

        long first = 0;
        long second = 0;
        long third = 0;
        long fourth = 0;
        int parts = 0;
        long current = 0;
        int digits = 0;

        for (int i = start; i <= end; i++)
        {
            char c = i == end || i == legacyDot ? ':' : text[i];
            if (c == ':')
            {
                if (digits == 0)
                    return false;

                switch (parts)
                {
                    case 0:
                        first = current;
                        break;
                    case 1:
                        second = current;
                        break;
                    case 2:
                        third = current;
                        break;
                    case 3:
                        fourth = current;
                        break;
                    default:
                        return false;
                }

                parts++;
                current = 0;
                digits = 0;
                continue;
            }

            if (c < '0' || c > '9')
                return false;

            current = current * 10 + (c - '0');
            digits++;
            if (current > int.MaxValue)
                return false;
        }

        long days;
        long hours;
        long minutes;
        long seconds;
        if (parts == 3)
        {
            days = 0;
            hours = first;
            minutes = second;
            seconds = third;
        }
        else if (parts == 4)
        {
            days = first;
            hours = second;
            minutes = third;
            seconds = fourth;
            if (hours > 23)
                return false;
        }
        else
        {
            return false;
        }

        if (minutes > 59 || seconds > 59)
            return false;

        long total = days * 86400 + hours * 3600 + minutes * 60 + seconds;
        if (total > MaxSeconds)
            return false;

        time = TimeSpan.FromTicks(total * TimeSpan.TicksPerSecond);
        return true;
    }

    /// <summary>True when the text is empty or a time. A blank setting means no time at all.</summary>
    /// <param name="text">The text to check.</param>
    public static bool IsBlankOrTime(string? text) =>
        string.IsNullOrWhiteSpace(text) || TryParse(text, out _);
}
