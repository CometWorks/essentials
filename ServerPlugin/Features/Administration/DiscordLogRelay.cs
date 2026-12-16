using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Newtonsoft.Json;
using PluginSdk.Commands;
using Sandbox;
using Sandbox.Game.World;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Logging;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Buffers log entries for the Quasar bot. There are no webhooks: Quasar asks for pending
/// entries over the companion channel and posts them itself. Entries come from Essentials' own
/// log and, while the host allows it, from the PluginSdk log of every Magnetar plugin. They are
/// filtered per configured handler here, so the bot only receives what it may post.
/// </summary>
public static class DiscordLogRelay
{
    /// <summary>The logger name of the relay's own entries. They are never relayed.</summary>
    public const string LoggerName = DiscordLogRules.RelayLoggerName;

    private const int Capacity = 1000;

    private sealed class Entry
    {
        public DateTime TimeUtc;
        public LogEntryLevel Level;
        public string Logger;
        public string Message;

        /// <summary>"entry" for a log entry, "notice" for a rate limit notice, "test" for a test message.</summary>
        public string Kind = "entry";

        /// <summary>Replaces the "Level, logger" heading when set.</summary>
        public string Title;

        /// <summary>The exception as text: the whole exception when a handler wants the stack trace, else its message.</summary>
        public string ExceptionText;
        public string ExceptionType;
        public string ExceptionMessage;
        public string InnerType;
        public string InnerMessage;
        public string StackTrace;
        public string ExceptionFull;

        /// <summary>Stack traces up to this length are shown in the first message.</summary>
        public int StackInlineLimit;
    }

    private sealed class Delivery
    {
        public string ChannelId;
        public string HandlerName;
        public string RolePings;
        public string UserPings;
        public bool IncludeStackTrace;
    }

    private sealed class Pending
    {
        public Entry Entry;
        public List<Delivery> Deliveries;
    }

    private static readonly object Sync = new object();
    private static readonly Queue<Pending> Buffer = new Queue<Pending>();
    private static readonly DiscordRateGate Gate = new DiscordRateGate();
    private static volatile Exception lastFailure;
    private static volatile Exception hostFailure;
    private static bool hooked;
    private static bool hostHooked;
    private static DateTime lastDrainUtc = DateTime.MinValue;

    private static readonly TimeSpan DefaultShutdownGrace = TimeSpan.FromSeconds(3);
    private const int ShutdownStep = 25;

    /// <summary>The longest <see cref="Shutdown"/> holds the game thread for the bot to collect the buffer.</summary>
    internal static TimeSpan ShutdownGrace = DefaultShutdownGrace;

    /// <summary>How recently the bot must have polled for <see cref="Shutdown"/> to expect another poll; the bot polls every two seconds.</summary>
    internal static TimeSpan PollWindow = TimeSpan.FromSeconds(15);

    /// <summary>Tells whether a world is loaded. The plugin reads the game; tests replace it.</summary>
    internal static Func<bool> WorldReady = GameWorldReady;

    /// <summary>Gives the name of the server. The plugin reads the dedicated configuration; tests replace it.</summary>
    internal static Func<string> ServerNameSource = GameServerName;

    /// <summary>Puts the world and server name back to reading the game, after a test replaced them.</summary>
    internal static void UseGameSources()
    {
        WorldReady = GameWorldReady;
        ServerNameSource = GameServerName;
        lastFailure = null;
        ShutdownGrace = DefaultShutdownGrace;
        lastDrainUtc = DateTime.MinValue;
    }

    /// <summary>The last failure of the relay itself (it cannot log it without feeding itself), or null.</summary>
    public static Exception LastFailure => lastFailure;

    /// <summary>True while the relay listens to the log of every Magnetar plugin, not only Essentials' own.</summary>
    public static bool HostLogHooked => hostHooked;

    /// <summary>Why the relay could not listen to the log of the other plugins, or null.</summary>
    public static Exception HostLogFailure => hostFailure;

    public static void Init()
    {
        if (hooked)
            return;
        PluginLogger.EntryWritten += OnEntryWritten;
        hooked = true;
        SubscribeHost();
    }

    /// <summary>
    /// Stops taking entries and gives the bot a moment to collect what is buffered, since the last
    /// entries before a shutdown are often the ones that matter. The relay cannot push: Quasar polls
    /// every few seconds, so the wait only helps when a poll comes within <see cref="ShutdownGrace"/>.
    /// It is skipped when the bot has not polled lately (no Quasar relay, or not connected), and what
    /// is still buffered afterwards stays, to be collected by a later poll or after a reload.
    /// </summary>
    public static void Shutdown()
    {
        if (!hooked)
            return;
        PluginLogger.EntryWritten -= OnEntryWritten;
        hooked = false;

        // Best effort: the server is stopping, so nothing here may raise an error or log one.
        try
        {
            UnsubscribeHost();
            WaitForBot();
        }
        catch (Exception ex)
        {
            lastFailure = ex;
        }
    }

    private static void WaitForBot()
    {
        if (PendingCount == 0 || !BotIsPolling())
            return;

        Stopwatch watch = Stopwatch.StartNew();
        while (watch.Elapsed < ShutdownGrace && PendingCount > 0)
            Thread.Sleep(ShutdownStep);
    }

    private static bool BotIsPolling()
    {
        lock (Sync)
            return lastDrainUtc != DateTime.MinValue && EssentialsPorts.UtcNow() - lastDrainUtc <= PollWindow;
    }

    public static void Clear()
    {
        lock (Sync)
            Buffer.Clear();
        Gate.Clear();
    }

    /// <summary>
    /// Listens to the PluginSdk log, which every Magnetar plugin writes through. A host without
    /// that event leaves the relay with Essentials' own entries; the reason is kept for "admin discord".
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SubscribeHost()
    {
        try
        {
            PluginSdk.Logging.Logger.EntryEmitted += OnHostEntry;
            hostHooked = true;
            hostFailure = null;
        }
        catch (Exception ex)
        {
            hostFailure = ex;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnsubscribeHost()
    {
        if (!hostHooked)
            return;

        try
        {
            PluginSdk.Logging.Logger.EntryEmitted -= OnHostEntry;
        }
        catch (Exception ex)
        {
            hostFailure = ex;
        }

        hostHooked = false;
    }

    private static void OnHostEntry(PluginSdk.Logging.LogEntry entry)
    {
        Submit(
            new PluginLogEntry(
                entry.UtcTimestamp,
                HostLevel(entry.Level),
                entry.PluginName,
                entry.Message,
                entry.Exception
            )
        );
    }

    internal static LogEntryLevel HostLevel(PluginSdk.Logging.LogLevel level)
    {
        switch (level)
        {
            case PluginSdk.Logging.LogLevel.Debug:
                return LogEntryLevel.Debug;
            case PluginSdk.Logging.LogLevel.Info:
                return LogEntryLevel.Info;
            case PluginSdk.Logging.LogLevel.Warning:
                return LogEntryLevel.Warning;
            case PluginSdk.Logging.LogLevel.Error:
                return LogEntryLevel.Error;
            case PluginSdk.Logging.LogLevel.Critical:
                return LogEntryLevel.Critical;
            default:
                return LogEntryLevel.Info;
        }
    }

    private static void OnEntryWritten(PluginLogEntry entry) => Submit(entry);

    /// <summary>
    /// Hands one log entry to every handler that selects it. Quick, and never throws: a relay must
    /// never disturb logging, and logging a failure here would feed the relay itself.
    /// </summary>
    internal static void Submit(PluginLogEntry entry)
    {
        try
        {
            if (DiscordLogRules.IsRelayLogger(entry.Logger))
                return;

            PluginConfig config = EssentialsPorts.Config();
            if (config == null || !config.DiscordLoggingEnabled)
                return;

            List<DiscordLogHandlerConfig> handlers = config.DiscordLogHandlers;
            if (handlers == null || handlers.Count == 0)
                return;

            DateTime now = EssentialsPorts.UtcNow();
            int minSeconds = config.DiscordLogRateLimitSeconds;
            bool? worldReady = null;
            Dictionary<string, bool> channelDecisions = null;
            List<Delivery> deliveries = null;

            foreach (DiscordLogHandlerConfig handler in handlers)
            {
                if (!DiscordLogRules.CanPost(handler))
                    continue;

                if (!DiscordLogRules.Matches(handler, entry.Level, entry.Logger))
                    continue;

                if (handler.OnlyWhenServerOnline || config.DiscordLogOnlyWhenServerOnline)
                {
                    if (worldReady == null)
                        worldReady = WorldReady();
                    if (!worldReady.Value)
                        continue;
                }

                // Every matching handler gets the entry. The rate limit counts it once per
                // channel, so two handlers on one channel do not drop each other's entries.
                string channel = handler.ChannelId.Trim();
                if (channelDecisions == null)
                    channelDecisions = new Dictionary<string, bool>(StringComparer.Ordinal);
                if (!channelDecisions.TryGetValue(channel, out bool allowed))
                {
                    allowed = Gate.TryTake(channel, DiscordLogRules.HandlerLabel(handler), now, minSeconds);
                    channelDecisions[channel] = allowed;
                }

                if (!allowed)
                    continue;

                if (deliveries == null)
                    deliveries = new List<Delivery>();
                deliveries.Add(
                    new Delivery
                    {
                        ChannelId = channel,
                        HandlerName = DiscordLogRules.HandlerLabel(handler),
                        RolePings = handler.RolePings,
                        UserPings = handler.UserPings,
                        IncludeStackTrace =
                            handler.IncludeStackTrace || config.DiscordLogIncludeStackTrace,
                    }
                );
            }

            if (deliveries == null)
                return;

            Entry buffered = new Entry
            {
                TimeUtc = entry.TimeUtc,
                Level = entry.Level,
                Logger = entry.Logger ?? "",
                Message = entry.Message ?? "",
                StackInlineLimit = Math.Min(Math.Max(config.DiscordStackTraceInlineLimit, 0), 2500),
            };
            FillException(buffered, entry.Exception, deliveries.Exists(delivery => delivery.IncludeStackTrace));
            Enqueue(new Pending { Entry = buffered, Deliveries = deliveries });
        }
        catch (Exception ex)
        {
            // Kept for the "admin discord" overview instead of being logged.
            lastFailure = ex;
        }
    }

    private static void FillException(Entry entry, Exception exception, bool includeStackTrace)
    {
        if (exception == null)
            return;

        entry.ExceptionType = exception.GetType().FullName ?? "Exception";
        entry.ExceptionMessage = exception.Message ?? "";

        Exception inner = exception.GetBaseException();
        if (!ReferenceEquals(inner, exception))
        {
            entry.InnerType = inner.GetType().FullName ?? "Exception";
            entry.InnerMessage = inner.Message ?? "";
        }

        if (includeStackTrace)
        {
            entry.ExceptionText = exception.ToString();
            entry.ExceptionFull = entry.ExceptionText;
            entry.StackTrace = exception.StackTrace ?? "";
        }
        else
        {
            entry.ExceptionText = exception.Message;
        }
    }

    private static void Enqueue(Pending pending)
    {
        lock (Sync)
        {
            Buffer.Enqueue(pending);
            while (Buffer.Count > Capacity)
            {
                Pending lost = Buffer.Dequeue();
                foreach (Delivery delivery in lost.Deliveries)
                    Gate.CountBufferDrop(delivery.ChannelId, delivery.HandlerName);
            }
        }
    }

    /// <summary>
    /// Removes up to <paramref name="max"/> buffered entries and returns them as JSON, followed by a
    /// notice for every channel that lost entries to the rate limit or a full buffer.
    /// </summary>
    public static string DrainJson(int max)
    {
        if (max <= 0)
            max = 100;

        PluginConfig config = EssentialsPorts.Config();
        DateTime now = EssentialsPorts.UtcNow();
        List<DiscordRateGate.DropNotice> notices = Gate.TakeNotices(
            now,
            config?.DiscordLogRateLimitSeconds ?? 0
        );

        List<object> entries = new List<object>();
        lock (Sync)
        {
            lastDrainUtc = now;
            while (Buffer.Count > 0 && entries.Count < max)
                entries.Add(Project(Buffer.Dequeue()));
        }

        foreach (DiscordRateGate.DropNotice notice in notices)
        {
            if (notice.RateDropped > 0)
                entries.Add(Project(NoticePending(notice.ChannelId, notice.HandlerName, now, DiscordLogRules.RateLimitNotice(notice.HandlerName, notice.RateDropped))));
            if (notice.BufferDropped > 0)
                entries.Add(Project(NoticePending(notice.ChannelId, notice.HandlerName, now, DiscordLogRules.BufferNotice(notice.BufferDropped))));
        }

        return JsonConvert.SerializeObject(new { success = true, serverName = ServerName(), entries });
    }

    private static Pending NoticePending(string channelId, string handlerName, DateTime now, string text)
    {
        return new Pending
        {
            Entry = new Entry
            {
                TimeUtc = now,
                Level = LogEntryLevel.Warning,
                Logger = LoggerName,
                Message = text,
                Kind = "notice",
            },
            Deliveries = new List<Delivery>
            {
                new Delivery
                {
                    ChannelId = channelId,
                    HandlerName = handlerName ?? "",
                    RolePings = "",
                    UserPings = "",
                },
            },
        };
    }

    private static object Project(Pending pending)
    {
        Entry entry = pending.Entry;
        return new
        {
            timeUtc = entry.TimeUtc.ToString("o", CultureInfo.InvariantCulture),
            kind = entry.Kind,
            title = entry.Title,
            level = DiscordLogRules.LevelName(entry.Level),
            logger = entry.Logger,
            message = entry.Message,
            exception = entry.ExceptionText,
            exceptionType = entry.ExceptionType,
            exceptionMessage = entry.ExceptionMessage,
            innerType = entry.InnerType,
            innerMessage = entry.InnerMessage,
            stackTrace = entry.StackTrace,
            exceptionFull = entry.ExceptionFull,
            stackInlineLimit = entry.StackInlineLimit,
            handlers = pending
                .Deliveries.Select(delivery => new
                {
                    channelId = delivery.ChannelId,
                    name = delivery.HandlerName,
                    rolePings = delivery.RolePings,
                    userPings = delivery.UserPings,
                    includeStackTrace = delivery.IncludeStackTrace,
                })
                .ToList(),
        };
    }

    /// <summary>Entries waiting for the bot.</summary>
    public static int PendingCount
    {
        get
        {
            lock (Sync)
                return Buffer.Count;
        }
    }

    /// <summary>
    /// The handlers a test message goes to: the one named (or numbered from 1), or every handler when
    /// no name is given. A test ignores the level filters, the rate limit and the on/off switch of the
    /// handler; it still needs a handler that has a usable channel.
    /// </summary>
    internal static TestSelection SelectForTest(PluginConfig config, string selector)
    {
        TestSelection result = new TestSelection();
        List<DiscordLogHandlerConfig> all =
            config?.DiscordLogHandlers ?? new List<DiscordLogHandlerConfig>();
        string wanted = (selector ?? "").Trim();

        List<DiscordLogHandlerConfig> chosen = new List<DiscordLogHandlerConfig>();
        if (wanted.Length == 0)
        {
            chosen.AddRange(all);
        }
        else
        {
            foreach (DiscordLogHandlerConfig handler in all)
            {
                if (string.Equals(DiscordLogRules.HandlerLabel(handler), wanted, StringComparison.OrdinalIgnoreCase))
                    chosen.Add(handler);
            }

            if (
                chosen.Count == 0
                && int.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out int position)
                && position >= 1
                && position <= all.Count
            )
                chosen.Add(all[position - 1]);

            if (chosen.Count == 0)
            {
                result.Problems.Add(Inv($"No handler is named or numbered '{wanted}'."));
                return result;
            }
        }

        foreach (DiscordLogHandlerConfig handler in chosen)
        {
            string problem = DiscordLogRules.Problem(handler);
            if (problem == null)
                result.Handlers.Add(handler);
            else
                result.Problems.Add(DiscordLogRules.HandlerLabel(handler) + ": " + problem);
        }

        return result;
    }

    internal sealed class TestSelection
    {
        public readonly List<DiscordLogHandlerConfig> Handlers = new List<DiscordLogHandlerConfig>();
        public readonly List<string> Problems = new List<string>();
    }

    private static Pending TestPending(DiscordLogHandlerConfig handler, DateTime now)
    {
        string label = DiscordLogRules.HandlerLabel(handler);
        return new Pending
        {
            Entry = new Entry
            {
                TimeUtc = now,
                Level = LogEntryLevel.Info,
                Logger = LoggerName,
                Kind = "test",
                Title = "Test message",
                Message =
                    "Essentials can post to this channel.\nHandler: **"
                    + DiscordLogRules.Escape(label)
                    + "**\nLevels: "
                    + handler.MinLevel.ToString()
                    + " to "
                    + handler.MaxLevel.ToString(),
            },
            Deliveries = new List<Delivery>
            {
                new Delivery
                {
                    ChannelId = handler.ChannelId.Trim(),
                    HandlerName = label,
                    RolePings = handler.RolePings,
                    UserPings = handler.UserPings,
                },
            },
        };
    }

    /// <summary>
    /// Puts a test message for each handler into the buffer, ahead of the filters and the rate limit,
    /// so Quasar posts it to the handler's channel with the next entries.
    /// </summary>
    internal static void QueueTests(IEnumerable<DiscordLogHandlerConfig> handlers)
    {
        DateTime now = EssentialsPorts.UtcNow();
        foreach (DiscordLogHandlerConfig handler in handlers)
            Enqueue(TestPending(handler, now));
    }

    /// <summary>
    /// The test messages of the selected handlers for the Quasar operation, which posts them at once and
    /// tells the admin whether Discord took them. They are not buffered.
    /// </summary>
    public static string TestJson(string selector)
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return JsonConvert.SerializeObject(new { success = false, error = "Configuration is not loaded." });

        TestSelection selection = SelectForTest(config, selector);
        if (selection.Handlers.Count == 0)
        {
            string reason =
                selection.Problems.Count == 0
                    ? "No Discord log handler is configured."
                    : string.Join(" ", selection.Problems);
            return JsonConvert.SerializeObject(new { success = false, error = reason });
        }

        DateTime now = EssentialsPorts.UtcNow();
        List<object> entries = selection
            .Handlers.Select(handler => Project(TestPending(handler, now)))
            .ToList();
        return JsonConvert.SerializeObject(
            new
            {
                success = true,
                serverName = ServerName(),
                entries,
                problems = selection.Problems,
            }
        );
    }

    /// <summary>The server's own name, or an empty string while it is not known.</summary>
    private static string ServerName()
    {
        try
        {
            string name = ServerNameSource();
            return string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
        }
        catch (Exception ex)
        {
            lastFailure = ex;
            return "";
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool GameWorldReady() => MySession.Static?.Ready == true;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string GameServerName() => MySandboxGame.ConfigDedicated?.ServerName ?? "";
}

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class DiscordCommands : CommandModule
{
    [Command("admin discord", "Show the Discord log relay settings.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Overview()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return "Configuration is not loaded.";

        List<DiscordLogHandlerConfig> all =
            config.DiscordLogHandlers ?? new List<DiscordLogHandlerConfig>();
        int ready = all.Count(handler => DiscordLogRules.CanPost(handler));

        string state = config.DiscordLoggingEnabled ? "on" : "off";
        string overview = Inv(
            $"Discord logging is {state}; {ready} channel(s) ready, {DiscordLogRelay.PendingCount} entry(ies) buffered. Quasar posts the buffered entries; there are no webhooks."
        );

        List<string> problems = new List<string>();
        foreach (DiscordLogHandlerConfig handler in all)
        {
            string problem = DiscordLogRules.Problem(handler);
            if (problem != null)
                problems.Add(
                    DiscordLogRules.HandlerLabel(handler) + (handler.Enabled ? "" : " (off)") + ": " + problem
                );
        }

        if (problems.Count > 0)
            overview += " Handlers that cannot post: " + string.Join(" ", problems);

        Exception hostFailure = DiscordLogRelay.HostLogFailure;
        if (config.DiscordLoggingEnabled && hostFailure != null)
        {
            overview +=
                " Only Essentials' own log is relayed; the log of the other plugins is not available: "
                + hostFailure.GetType().Name
                + ": "
                + hostFailure.Message;
        }

        Exception failure = DiscordLogRelay.LastFailure;
        return failure == null
            ? overview
            : overview + " Last relay failure: " + failure.GetType().Name + ": " + failure.Message;
    }

    [Command(
        "admin discord test",
        "Send a test message to one Discord log handler (by name or number), or to every handler."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public string Test(string handler = null)
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return "Configuration is not loaded.";

        DiscordLogRelay.TestSelection selection = DiscordLogRelay.SelectForTest(config, handler);
        if (selection.Handlers.Count == 0)
        {
            return "No test message was queued. "
                + (
                    selection.Problems.Count == 0
                        ? "No Discord log handler is configured."
                        : string.Join(" ", selection.Problems)
                );
        }

        DiscordLogRelay.QueueTests(selection.Handlers);
        string names = string.Join(
            ", ",
            selection.Handlers.Select(queued => DiscordLogRules.HandlerLabel(queued))
        );
        string reply = Inv(
            $"Test message queued for {selection.Handlers.Count} handler(s): {names}. Quasar posts it with the next entries and ignores the level filters; check the channel."
        );
        return selection.Problems.Count == 0
            ? reply
            : reply + " Skipped: " + string.Join("; ", selection.Problems);
    }
}
