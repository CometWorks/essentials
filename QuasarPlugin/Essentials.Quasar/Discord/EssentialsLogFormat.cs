#nullable enable
using System.Globalization;
using System.Text;
using System.Text.Json;
using EssentialsQuasar.Ui;
using Quasar.Plugin.Abstractions.Discord;

namespace EssentialsQuasar.Discord;

/// <summary>One drained log entry, read from the server's JSON, with the server it came from.</summary>
public sealed record LogEntryView(
    string Kind,
    string ServerName,
    string Level,
    string Logger,
    string? Title,
    string Message,
    string ExceptionType,
    string ExceptionMessage,
    string InnerType,
    string InnerMessage,
    string StackTrace,
    string ExceptionFull,
    int StackInlineLimit = EssentialsLogFormat.DefaultStackInlineLimit
);

/// <summary>
/// What to post for one drained entry: the Discord messages in order, and the channels they go to.
/// Handlers with the same pings and stack trace setting share one post.
/// </summary>
public sealed class LogPost
{
    public List<string> ChannelIds { get; } = [];

    /// <summary>The messages to post, in order. Each is within Discord's 2000 characters.</summary>
    public List<string> Messages { get; } = [];

    /// <summary>The messages joined, for reading.</summary>
    public string Text => string.Join("\n\n", Messages);
}

/// <summary>
/// Turns the log entries the server hands over into Discord messages. Quasar posts plain text only,
/// so the Sens Essentials layout (sender, level, logger, message, exception) is written as text:
/// the server name leads every post so servers can share a channel, a ping line comes first, long
/// parts are cut at fixed limits, and anything cut is sent whole in follow-up messages. These are
/// plain static helpers, kept apart from Discord so they can be tested.
/// </summary>
public static class EssentialsLogFormat
{
    /// <summary>Discord's limit for one message.</summary>
    public const int MessageLength = 2000;

    /// <summary>The message of the entry is cut here.</summary>
    public const int MessageLimit = 1500;

    /// <summary>The message of the exception is cut here.</summary>
    public const int ExceptionMessageLimit = 500;

    /// <summary>The message of the innermost exception is cut here.</summary>
    public const int InnerMessageLimit = 300;

    /// <summary>A stack trace longer than the entry's limit is left to the follow-up messages. This is the limit when the server sends none.</summary>
    public const int DefaultStackInlineLimit = 2000;

    /// <summary>The largest limit the server may send.</summary>
    public const int MaxStackInlineLimit = 2500;

    /// <summary>The length of one follow-up message's text, which leaves room for its code fence.</summary>
    public const int FollowUpLength = 1900;

    /// <summary>At most this many follow-up messages carry the whole entry; the rest is cut and counted.</summary>
    public const int MaxFollowUps = 3;

    private const int MaxTitle = 256;
    private const int MaxServerName = 80;
    private const int MaxLogger = 120;
    private const int MaxPingText = 600;
    private const string ZeroWidthSpace = "​";
    private const string Separator = " · ";
    private const string Ellipsis = "…";
    private static readonly char[] IdSeparators = [',', ' '];

    /// <summary>
    /// The name posts are made under: the server's own name from the response, else the name Quasar
    /// knows the server by, else the plugin's name.
    /// </summary>
    public static string ServerNameOf(JsonElement response, string? fallback)
    {
        string name = TextOf(response, "serverName").Trim();
        if (name.Length == 0)
            name = (fallback ?? "").Trim();
        return name.Length == 0 ? EssentialsIdentity.DisplayName : name;
    }

    private static int StackLimitOf(JsonElement entry) =>
        entry.TryGetProperty("stackInlineLimit", out JsonElement limit)
        && limit.ValueKind == JsonValueKind.Number
        && limit.TryGetInt32(out int value)
            ? Math.Min(Math.Max(value, 0), MaxStackInlineLimit)
            : DefaultStackInlineLimit;

    /// <summary>Reads one entry of a drain response.</summary>
    public static LogEntryView ParseEntry(JsonElement entry, string serverName)
    {
        string kind = TextOf(entry, "kind");
        if (kind.Length == 0)
            kind = "entry";

        string level = TextOf(entry, "level");
        string logger = TextOf(entry, "logger");
        string title = TextOf(entry, "title");

        string exceptionType = TextOf(entry, "exceptionType");
        string exceptionMessage = TextOf(entry, "exceptionMessage");
        if (exceptionType.Length == 0)
        {
            // A server from before the exception details sends only the exception as text.
            string legacy = TextOf(entry, "exception");
            if (!string.IsNullOrWhiteSpace(legacy))
            {
                exceptionType = "Exception";
                exceptionMessage = legacy;
            }
        }

        return new LogEntryView(
            kind,
            serverName,
            level.Length == 0 ? "Info" : level,
            logger.Length == 0 ? EssentialsIdentity.DisplayName : logger,
            title.Length == 0 ? null : title,
            TextOf(entry, "message"),
            exceptionType,
            exceptionMessage,
            TextOf(entry, "innerType"),
            TextOf(entry, "innerMessage"),
            TextOf(entry, "stackTrace"),
            TextOf(entry, "exceptionFull"),
            StackLimitOf(entry)
        );
    }

    /// <summary>
    /// The posts for one drained entry: one per distinct set of pings and stack trace setting among its
    /// handlers, each with the channels of the handlers that share it. No handler with a channel gives none.
    /// </summary>
    public static List<LogPost> Build(JsonElement entry, string serverName)
    {
        List<LogPost> posts = [];
        if (
            entry.ValueKind != JsonValueKind.Object
            || !entry.TryGetProperty("handlers", out JsonElement handlers)
            || handlers.ValueKind != JsonValueKind.Array
        )
            return posts;

        LogEntryView view = ParseEntry(entry, serverName);
        Dictionary<string, LogPost> byKey = new(StringComparer.Ordinal);
        for (int i = 0; i < handlers.GetArrayLength(); i++)
        {
            JsonElement handler = handlers[i];
            if (handler.ValueKind != JsonValueKind.Object)
                continue;

            string channel = TextOf(handler, "channelId").Trim();
            if (channel.Length == 0)
                continue;

            string rolePings = TextOf(handler, "rolePings");
            string userPings = TextOf(handler, "userPings");
            bool includeStack =
                handler.TryGetProperty("includeStackTrace", out JsonElement stack)
                && stack.ValueKind == JsonValueKind.True;

            string key = rolePings + "\n" + userPings + "\n" + (includeStack ? "1" : "0");
            if (!byKey.TryGetValue(key, out LogPost? post))
            {
                post = new LogPost();
                post.Messages.AddRange(Format(view, includeStack, rolePings, userPings));
                byKey[key] = post;
                posts.Add(post);
            }

            if (!post.ChannelIds.Contains(channel))
                post.ChannelIds.Add(channel);
        }

        return posts;
    }

    /// <summary>
    /// The Discord messages for one entry as one handler wants it. The first holds the ping line, the
    /// sender and the entry, cut to fit; when anything was cut, or the exception has an inner exception,
    /// follow-up messages hold the whole entry in code blocks.
    /// </summary>
    public static List<string> Format(
        LogEntryView entry,
        bool includeStackTrace,
        string? rolePings,
        string? userPings
    )
    {
        string pings = PingText(rolePings, userPings);
        string server = Escape(Shorten(OneLine(entry.ServerName), MaxServerName));

        string title = "";
        if (!string.IsNullOrWhiteSpace(entry.Title))
            title = Escape(Shorten(OneLine(entry.Title), MaxTitle));
        else if (entry.Kind == "entry")
            title =
                Escape(OneLine(entry.Level))
                + Separator
                + Escape(Shorten(OneLine(entry.Logger), MaxLogger));

        string header = "**" + server + "**" + (title.Length > 0 ? Separator + title : "");
        string preamble = (pings.Length > 0 ? pings + "\n" : "") + header + "\n";

        string description;
        bool cut = false;
        if (entry.Kind == "entry")
            description = Describe(entry, includeStackTrace, out cut);
        else
            description = entry.Message.Trim();

        int budget = Math.Max(MessageLength - preamble.Length, 0);
        if (description.Length > budget)
        {
            // Sens cuts the description a little short and says the rest is attached.
            cut = true;
            description =
                CloseFence(Shorten(description, Math.Max(budget - 60, 0))) + "\nFull entry follows.";
        }

        List<string> messages = [(preamble + description).TrimEnd()];
        if (cut && entry.Kind == "entry")
        {
            string full = (entry.Message + "\n\n" + FullException(entry, includeStackTrace)).Trim();
            messages.AddRange(FollowUps(full));
        }

        return messages;
    }

    /// <summary>
    /// The message and exception of an entry as the first message shows them, and whether any part had to
    /// be cut or left out, which is when the whole entry follows.
    /// </summary>
    private static string Describe(LogEntryView entry, bool includeStackTrace, out bool cut)
    {
        StringBuilder text = new();
        Line(text, CodeBlock(Shorten(entry.Message, MessageLimit), "No message"));
        cut = entry.Message.Length > MessageLimit;

        if (entry.ExceptionType.Length > 0)
        {
            Line(text, "**" + Escape(entry.ExceptionType) + "**");
            Line(
                text,
                CodeBlock(Shorten(entry.ExceptionMessage, ExceptionMessageLimit), "No exception message")
            );

            bool hasInner = entry.InnerType.Length > 0;
            if (hasInner)
                Line(
                    text,
                    "Caused by **"
                        + Escape(entry.InnerType)
                        + "**: "
                        + Escape(Shorten(entry.InnerMessage, InnerMessageLimit))
                );

            string stack = includeStackTrace ? entry.StackTrace : "";
            if (stack.Length > 0 && stack.Length <= entry.StackInlineLimit)
                Line(text, CodeBlock(stack, ""));
            else if (stack.Length > 0)
                Line(text, "Stack trace follows.");

            cut |=
                stack.Length > entry.StackInlineLimit
                || hasInner
                || entry.ExceptionMessage.Length > ExceptionMessageLimit;
        }

        return text.ToString().Trim();
    }

    /// <summary>The exception as text for the follow-up: the whole exception with its stack trace, or just its types and messages.</summary>
    private static string FullException(LogEntryView entry, bool includeStackTrace)
    {
        if (entry.ExceptionType.Length == 0)
            return "";
        if (includeStackTrace && entry.ExceptionFull.Length > 0)
            return entry.ExceptionFull;

        string text = entry.ExceptionType + ": " + entry.ExceptionMessage;
        if (entry.InnerType.Length > 0)
            text += "\nCaused by " + entry.InnerType + ": " + entry.InnerMessage;
        return text;
    }

    /// <summary>
    /// The whole entry in code blocks, at most <see cref="MaxFollowUps"/> messages. What does not fit is
    /// cut, and the last message says how many characters.
    /// </summary>
    public static List<string> FollowUps(string full)
    {
        List<string> messages = [];
        if (string.IsNullOrWhiteSpace(full))
            return messages;

        // A code fence inside the text would end the block early, so it is broken up first.
        string safe = full.Replace("```", "`" + ZeroWidthSpace + "``", StringComparison.Ordinal);
        int offset = 0;
        while (offset < safe.Length && messages.Count < MaxFollowUps)
        {
            int length = Math.Min(FollowUpLength, safe.Length - offset);
            if (offset + length < safe.Length && char.IsHighSurrogate(safe[offset + length - 1]))
                length--;

            string chunk = safe.Substring(offset, length);
            offset += length;
            messages.Add((messages.Count == 0 ? "Full entry:\n" : "") + "```\n" + chunk + "\n```");
        }

        if (offset < safe.Length)
            messages[^1] +=
                "\n"
                + Ellipsis
                + "(cut, "
                + (safe.Length - offset).ToString(CultureInfo.InvariantCulture)
                + " more characters)";

        return messages;
    }

    /// <summary>
    /// The mentions of the roles and users to ping, as Discord writes them. An ID that is not a number is
    /// left out. Quasar posts every mention without notifying anyone, so today the line shows who would be
    /// pinged; it works as a ping as soon as Quasar can send allowed mentions.
    /// </summary>
    public static string PingText(string? rolePings, string? userPings)
    {
        List<string> mentions = [];
        foreach (string id in ParseIds(rolePings))
            mentions.Add("<@&" + id + ">");
        foreach (string id in ParseIds(userPings))
            mentions.Add("<@" + id + ">");

        StringBuilder text = new();
        foreach (string mention in mentions)
        {
            if (text.Length > 0 && text.Length + 1 + mention.Length > MaxPingText)
                break;
            if (text.Length > 0)
                text.Append(' ');
            text.Append(mention);
        }

        return text.ToString();
    }

    /// <summary>The numbers in a list separated by commas or spaces, without leading zeros or repeats. Other parts are skipped.</summary>
    public static List<string> ParseIds(string? text)
    {
        List<string> ids = [];
        if (string.IsNullOrWhiteSpace(text))
            return ids;

        foreach (string part in text.Split(IdSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (
                ulong.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
                && !ids.Contains(id.ToString(CultureInfo.InvariantCulture))
            )
                ids.Add(id.ToString(CultureInfo.InvariantCulture));
        }

        return ids;
    }

    /// <summary>Posts each message to the channel in order. False as soon as Discord refuses one.</summary>
    public static async Task<bool> PostAsync(
        IQuasarDiscordChannels channels,
        string channelId,
        IReadOnlyList<string> messages,
        CancellationToken token
    )
    {
        foreach (string message in messages)
        {
            if (!await channels.PostAsync(channelId, message, token))
                return false;
        }

        return true;
    }

    /// <summary>Cuts the text to at most <paramref name="max"/> characters, ending in an ellipsis when it was cut.</summary>
    public static string Shorten(string text, int max)
    {
        if (text.Length <= max)
            return text;
        if (max <= 1)
            return text.Substring(0, Math.Max(max, 0));

        int length = max - 1;
        if (char.IsHighSurrogate(text[length - 1]))
            length--;
        return text.Substring(0, length) + Ellipsis;
    }

    /// <summary>Escapes the characters Discord reads as formatting.</summary>
    public static string Escape(string text) =>
        text.Replace("*", "\\*", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);

    private static string CodeBlock(string text, string empty)
    {
        if (string.IsNullOrWhiteSpace(text))
            return empty.Length == 0 ? "" : "*" + empty + "*";

        // A ``` inside the text would end the block early; a zero width space breaks it up.
        return "```\n" + text.Replace("```", "`" + ZeroWidthSpace + "``", StringComparison.Ordinal) + "\n```";
    }

    /// <summary>Closes a code block the text was cut inside of.</summary>
    private static string CloseFence(string text)
    {
        int fences = 0;
        int index = 0;
        while ((index = text.IndexOf("```", index, StringComparison.Ordinal)) >= 0)
        {
            fences++;
            index += 3;
        }

        return fences % 2 == 0 ? text : text + "\n```";
    }

    private static string OneLine(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ');

    private static void Line(StringBuilder text, string line)
    {
        if (line.Length == 0)
            return;
        text.Append(line).Append('\n');
    }

    private static string TextOf(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
}
