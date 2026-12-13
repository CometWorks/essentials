using System;

namespace Shared.Logging;

public enum LogEntryLevel
{
    Trace,
    Debug,
    Info,
    Warning,
    Error,
    Critical,
}

/// <summary>One log entry, raised by <see cref="PluginLogger"/> for other features to relay.</summary>
public readonly struct PluginLogEntry
{
    public PluginLogEntry(
        DateTime timeUtc,
        LogEntryLevel level,
        string logger,
        string message,
        Exception exception
    )
    {
        TimeUtc = timeUtc;
        Level = level;
        Logger = logger;
        Message = message;
        Exception = exception;
    }

    public DateTime TimeUtc { get; }
    public LogEntryLevel Level { get; }
    public string Logger { get; }
    public string Message { get; }
    public Exception Exception { get; }
}
