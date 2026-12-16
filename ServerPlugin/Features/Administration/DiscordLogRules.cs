using System;
using System.Collections.Generic;
using System.Globalization;
using Shared.Config;
using Shared.Logging;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// The rules of the Discord log relay that need no game: which handler may post, which
/// entries it selects, which problems a handler has and what the notices say. They are
/// plain static helpers so the relay and its tests share one definition.
/// </summary>
internal static class DiscordLogRules
{
    /// <summary>
    /// Entries of this logger are never relayed, otherwise a failing relay would report its own
    /// failure forever. Any logger whose name starts with it is skipped.
    /// </summary>
    public const string RelayLoggerName = "Essentials Discord";

    private static readonly char[] NameSeparators = { ',' };
    private static readonly char[] IdSeparators = { ',', ' ' };
    private static readonly object NameSync = new object();
    private static readonly Dictionary<string, string[]> NameCache = new Dictionary<string, string[]>(
        StringComparer.Ordinal
    );

    /// <summary>True for the relay's own log entries, which are never relayed.</summary>
    public static bool IsRelayLogger(string logger) =>
        logger != null && logger.StartsWith(RelayLoggerName, StringComparison.Ordinal);

    public static string LevelName(LogEntryLevel level)
    {
        switch (level)
        {
            case LogEntryLevel.Trace:
                return "Trace";
            case LogEntryLevel.Debug:
                return "Debug";
            case LogEntryLevel.Info:
                return "Info";
            case LogEntryLevel.Warning:
                return "Warning";
            case LogEntryLevel.Error:
                return "Error";
            case LogEntryLevel.Critical:
                return "Fatal";
            default:
                return "Info";
        }
    }

    public static bool LevelInRange(LogEntryLevel level, DiscordLogLevel min, DiscordLogLevel max)
    {
        int value = (int)level;
        return value >= (int)min && value <= (int)max;
    }

    /// <summary>The name a handler is shown under in notices and replies.</summary>
    public static string HandlerLabel(DiscordLogHandlerConfig handler) =>
        string.IsNullOrWhiteSpace(handler.Name) ? "(unnamed)" : handler.Name.Trim();

    /// <summary>True for a Discord snowflake: digits only, and not zero.</summary>
    public static bool IsChannelId(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && ulong.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
        && id != 0;

    /// <summary>
    /// Parses role or user IDs separated by commas or spaces. False when any part is not a
    /// number; the valid parts are still returned, without leading zeros.
    /// </summary>
    public static bool TryParseIds(string text, out string[] ids)
    {
        List<string> result = new List<string>();
        bool valid = true;
        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (string part in text.Split(IdSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                if (ulong.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id))
                    result.Add(id.ToString(CultureInfo.InvariantCulture));
                else
                    valid = false;
            }
        }

        ids = result.ToArray();
        return valid;
    }

    /// <summary>
    /// What stops a handler from working, or null when it is ready. A handler needs a numeric
    /// channel before it can post; the other problems make its filters or pings wrong.
    /// </summary>
    public static string Problem(DiscordLogHandlerConfig handler)
    {
        if (string.IsNullOrWhiteSpace(handler.ChannelId))
            return "Enter the Discord channel ID.";
        if (!IsChannelId(handler.ChannelId))
            return "The channel ID must be a number.";
        if (handler.MinLevel > handler.MaxLevel)
            return "MinLevel is above MaxLevel, so nothing is sent.";
        if (!TryParseIds(handler.RolePings, out string[] _))
            return "Role pings must be numeric IDs separated by commas.";
        if (!TryParseIds(handler.UserPings, out string[] _))
            return "User pings must be numeric IDs separated by commas.";
        return null;
    }

    /// <summary>True when the handler is switched on and has a usable channel.</summary>
    public static bool CanPost(DiscordLogHandlerConfig handler) =>
        handler.Enabled && IsChannelId(handler.ChannelId);

    /// <summary>True when the handler selects an entry of this level and logger.</summary>
    public static bool Matches(DiscordLogHandlerConfig handler, LogEntryLevel level, string logger)
    {
        if (!LevelInRange(level, handler.MinLevel, handler.MaxLevel))
            return false;

        string name = logger ?? "";
        string[] included = SplitNames(handler.LoggerNames);
        if (included.Length > 0 && !AnyMatches(included, name))
            return false;

        string[] ignored = SplitNames(handler.IgnoredLoggerNames);
        return ignored.Length == 0 || !AnyMatches(ignored, name);
    }

    /// <summary>Splits comma separated logger names. The result is cached, because every log entry of every plugin asks.</summary>
    public static string[] SplitNames(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Array.Empty<string>();

        lock (NameSync)
        {
            if (NameCache.TryGetValue(text, out string[] cached))
                return cached;

            List<string> names = new List<string>();
            foreach (string part in text.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                    names.Add(trimmed);
            }

            string[] parsed = names.ToArray();
            if (NameCache.Count >= 256)
                NameCache.Clear();
            NameCache[text] = parsed;
            return parsed;
        }
    }

    private static bool AnyMatches(string[] patterns, string logger)
    {
        for (int i = 0; i < patterns.Length; i++)
        {
            if (NameMatches(patterns[i], logger))
                return true;
        }

        return false;
    }

    /// <summary>A logger name equals the pattern, or starts with it when the pattern ends with an asterisk. Case does not matter.</summary>
    public static bool NameMatches(string pattern, string logger)
    {
        if (string.IsNullOrEmpty(pattern))
            return false;

        return EndsWithChar(pattern, '*')
            ? logger.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase)
            : logger.Equals(pattern, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Escapes the characters Discord reads as formatting.</summary>
    public static string Escape(string text)
    {
        string result = ReplaceOrdinal(text ?? "", "*", "\\*");
        result = ReplaceOrdinal(result, "_", "\\_");
        return ReplaceOrdinal(result, "`", "\\`");
    }

    public static string RateLimitNotice(string handlerName, int dropped) =>
        Inv($"Rate limit reached for handler **{Escape(handlerName)}**. Dropped {dropped} log {EntryWord(dropped)}.");

    public static string BufferNotice(int dropped) =>
        Inv($"The log buffer was full. Dropped {dropped} log {EntryWord(dropped)}.");

    private static string EntryWord(int count) => count == 1 ? "entry" : "entries";
}

/// <summary>
/// The rate limit of the relay: at most one entry per channel every N seconds. Entries over the
/// limit are dropped and counted, and a notice says how many were dropped once the limit has
/// passed. Entries lost because the buffer was full are counted the same way.
/// </summary>
internal sealed class DiscordRateGate
{
    /// <summary>The entries dropped for one channel since the last notice.</summary>
    internal sealed class DropNotice
    {
        public string ChannelId;
        public string HandlerName;
        public int RateDropped;
        public int BufferDropped;
    }

    private sealed class Window
    {
        public bool HasSent;
        public DateTime LastSent;
        public int RateDropped;
        public int BufferDropped;
        public string HandlerName = "";
    }

    private readonly object sync = new object();
    private readonly Dictionary<string, Window> windows = new Dictionary<string, Window>(
        StringComparer.Ordinal
    );

    /// <summary>
    /// True when the channel may take another entry now. With a limit of zero nothing is dropped.
    /// A refused entry is counted for the notice.
    /// </summary>
    public bool TryTake(string channelId, string handlerName, DateTime now, int minSeconds)
    {
        if (minSeconds <= 0)
            return true;

        lock (sync)
        {
            Window window = WindowOf(channelId);
            window.HandlerName = handlerName ?? "";
            if (window.HasSent && (now - window.LastSent).TotalSeconds < minSeconds)
            {
                window.RateDropped++;
                return false;
            }

            window.HasSent = true;
            window.LastSent = now;
            return true;
        }
    }

    /// <summary>Counts an entry that was lost because the relay buffer was full.</summary>
    public void CountBufferDrop(string channelId, string handlerName)
    {
        lock (sync)
        {
            Window window = WindowOf(channelId);
            if (!string.IsNullOrEmpty(handlerName))
                window.HandlerName = handlerName;
            window.BufferDropped++;
        }
    }

    /// <summary>
    /// The channels that lost entries and may be told now. A channel that was rate limited is told
    /// once its limit has passed; a channel that lost entries to a full buffer is told at once. The
    /// counts start again from zero.
    /// </summary>
    public List<DropNotice> TakeNotices(DateTime now, int minSeconds)
    {
        List<DropNotice> notices = new List<DropNotice>();
        lock (sync)
        {
            foreach (KeyValuePair<string, Window> pair in windows)
            {
                Window window = pair.Value;
                if (window.RateDropped == 0 && window.BufferDropped == 0)
                    continue;

                bool rateWindowPassed =
                    minSeconds <= 0
                    || !window.HasSent
                    || (now - window.LastSent).TotalSeconds >= minSeconds;
                if (window.RateDropped > 0 && !rateWindowPassed)
                    continue;

                notices.Add(
                    new DropNotice
                    {
                        ChannelId = pair.Key,
                        HandlerName = window.HandlerName,
                        RateDropped = window.RateDropped,
                        BufferDropped = window.BufferDropped,
                    }
                );
                window.RateDropped = 0;
                window.BufferDropped = 0;
            }
        }

        notices.Sort((left, right) => string.CompareOrdinal(left.ChannelId, right.ChannelId));
        return notices;
    }

    public void Clear()
    {
        lock (sync)
            windows.Clear();
    }

    private Window WindowOf(string channelId)
    {
        if (!windows.TryGetValue(channelId, out Window window))
        {
            window = new Window();
            windows[channelId] = window;
        }

        return window;
    }
}
