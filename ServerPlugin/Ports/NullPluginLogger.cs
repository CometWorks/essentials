using System;
using Shared.Logging;

namespace ServerPlugin.Ports;

/// <summary>
/// The logger used when the plugin is not running, so command code can always log. It keeps
/// nothing: a plugin that is not loaded has no log to write to.
/// </summary>
internal sealed class NullPluginLogger : IPluginLogger
{
    public bool IsTraceEnabled => false;
    public bool IsDebugEnabled => false;
    public bool IsInfoEnabled => false;
    public bool IsWarningEnabled => false;
    public bool IsErrorEnabled => false;
    public bool IsCriticalEnabled => false;

    public void Trace(Exception ex, string message, params object[] data) { }
    public void Debug(Exception ex, string message, params object[] data) { }
    public void Info(Exception ex, string message, params object[] data) { }
    public void Warning(Exception ex, string message, params object[] data) { }
    public void Error(Exception ex, string message, params object[] data) { }
    public void Critical(Exception ex, string message, params object[] data) { }
    public void Trace(string message, params object[] data) { }
    public void Debug(string message, params object[] data) { }
    public void Info(string message, params object[] data) { }
    public void Warning(string message, params object[] data) { }
    public void Error(string message, params object[] data) { }
    public void Critical(string message, params object[] data) { }
}
