using System;
using System.Collections.Generic;
using Shared.Logging;

namespace Essentials.Tests.Fakes;

/// <summary>
/// A plugin logger that keeps what it was given. The commands log through the ports, so a test
/// can assert that a command wrote a line, with which level, text and arguments.
/// </summary>
internal sealed class CapturingLogger : IPluginLogger
{
    public const string TraceLevel = "Trace";
    public const string DebugLevel = "Debug";
    public const string InfoLevel = "Info";
    public const string WarningLevel = "Warning";
    public const string ErrorLevel = "Error";
    public const string CriticalLevel = "Critical";

    /// <summary>Every entry written, in order.</summary>
    public List<Entry> Entries { get; } = new List<Entry>();

    public bool IsTraceEnabled => true;
    public bool IsDebugEnabled => true;
    public bool IsInfoEnabled => true;
    public bool IsWarningEnabled => true;
    public bool IsErrorEnabled => true;
    public bool IsCriticalEnabled => true;

    public void Trace(Exception ex, string message, params object[] data) => Add(TraceLevel, ex, message, data);

    public void Debug(Exception ex, string message, params object[] data) => Add(DebugLevel, ex, message, data);

    public void Info(Exception ex, string message, params object[] data) => Add(InfoLevel, ex, message, data);

    public void Warning(Exception ex, string message, params object[] data) => Add(WarningLevel, ex, message, data);

    public void Error(Exception ex, string message, params object[] data) => Add(ErrorLevel, ex, message, data);

    public void Critical(Exception ex, string message, params object[] data) => Add(CriticalLevel, ex, message, data);

    public void Trace(string message, params object[] data) => Add(TraceLevel, null, message, data);

    public void Debug(string message, params object[] data) => Add(DebugLevel, null, message, data);

    public void Info(string message, params object[] data) => Add(InfoLevel, null, message, data);

    public void Warning(string message, params object[] data) => Add(WarningLevel, null, message, data);

    public void Error(string message, params object[] data) => Add(ErrorLevel, null, message, data);

    public void Critical(string message, params object[] data) => Add(CriticalLevel, null, message, data);

    private void Add(string level, Exception? exception, string message, object[]? data) =>
        Entries.Add(new Entry(level, exception, message, data ?? Array.Empty<object>()));

    /// <summary>One log line.</summary>
    public sealed class Entry
    {
        public Entry(string level, Exception? exception, string message, object[] data)
        {
            Level = level;
            Exception = exception;
            Message = message;
            Data = data;
        }

        public string Level { get; }

        public Exception? Exception { get; }

        public string Message { get; }

        public object[] Data { get; }
    }
}
