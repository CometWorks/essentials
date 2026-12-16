using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using VRage.Utils;

namespace Shared.Logging;

public class PluginLogger : LogFormatter, IPluginLogger
{
    private static Action<PluginLogEntry> entryWritten;

    /// <summary>
    /// Raised after an entry is written to the game log. Handlers must be quick and
    /// must never throw; a failing handler is ignored. Null when nobody listens, so
    /// the per-entry cost is one comparison.
    /// </summary>
    public static event Action<PluginLogEntry> EntryWritten
    {
        add => entryWritten += value;
        remove => entryWritten -= value;
    }

    public PluginLogger(string pluginName)
        : base($"{pluginName}: ")
    {
        PluginName = pluginName;
    }

    public string PluginName { get; }

    public bool IsTraceEnabled => MyLog.Default.LogEnabled;
    public bool IsDebugEnabled => MyLog.Default.LogEnabled;
    public bool IsInfoEnabled => MyLog.Default.LogEnabled;
    public bool IsWarningEnabled => MyLog.Default.LogEnabled;
    public bool IsErrorEnabled => MyLog.Default.LogEnabled;
    public bool IsCriticalEnabled => MyLog.Default.LogEnabled;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Trace(Exception ex, string message, params object[] data)
    {
        if (!IsTraceEnabled)
            return;

        // Keen does not have a Trace log level, using Debug instead
        MyLog.Default.Log(MyLogSeverity.Debug, "{0}", Format(ex, message, data));
        Raise(LogEntryLevel.Trace, message, data, ex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Debug(Exception ex, string message, params object[] data)
    {
        if (!IsDebugEnabled)
            return;

        MyLog.Default.Log(MyLogSeverity.Debug, "{0}", Format(ex, message, data));
        Raise(LogEntryLevel.Debug, message, data, ex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Info(Exception ex, string message, params object[] data)
    {
        if (!IsInfoEnabled)
            return;

        MyLog.Default.Log(MyLogSeverity.Info, "{0}", Format(ex, message, data));
        Raise(LogEntryLevel.Info, message, data, ex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Warning(Exception ex, string message, params object[] data)
    {
        if (!IsWarningEnabled)
            return;

        MyLog.Default.Log(MyLogSeverity.Warning, "{0}", Format(ex, message, data));
        Raise(LogEntryLevel.Warning, message, data, ex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Error(Exception ex, string message, params object[] data)
    {
        if (!IsErrorEnabled)
            return;

        MyLog.Default.Log(MyLogSeverity.Error, "{0}", Format(ex, message, data));
        Raise(LogEntryLevel.Error, message, data, ex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Critical(Exception ex, string message, params object[] data)
    {
        if (!IsCriticalEnabled)
            return;

        MyLog.Default.Log(MyLogSeverity.Critical, "{0}", Format(ex, message, data));
        Raise(LogEntryLevel.Critical, message, data, ex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Trace(string message, params object[] data)
    {
        Trace(null, message, data);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Debug(string message, params object[] data)
    {
        Debug(null, message, data);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Info(string message, params object[] data)
    {
        Info(null, message, data);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Warning(string message, params object[] data)
    {
        Warning(null, message, data);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Error(string message, params object[] data)
    {
        Error(null, message, data);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Critical(string message, params object[] data)
    {
        Critical(null, message, data);
    }

    private void Raise(LogEntryLevel level, string message, object[] data, Exception ex)
    {
        Action<PluginLogEntry> handler = entryWritten;
        if (handler == null)
            return;

        try
        {
            string text;
            if (message == null)
                text = "";
            else if (data == null || data.Length == 0)
                text = message;
            else
                text = string.Format(CultureInfo.InvariantCulture, message, data);
            handler(new PluginLogEntry(DateTime.UtcNow, level, PluginName, text, ex));
        }
        catch (Exception e)
        {
            // A relay must never disturb the game's logging, and logging this through Raise would
            // feed the same handler again: the failure goes to the game log only.
            MyLog.Default.Log(
                MyLogSeverity.Warning,
                "{0}",
                Format(e, "A log entry handler failed", null)
            );
        }
    }
}
