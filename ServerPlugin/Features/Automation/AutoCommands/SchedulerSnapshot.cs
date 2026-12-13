using System;
using System.Collections.Generic;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// One immutable view of the auto-command system, used by chat, Quasar and
/// Discord. Presentation is a renderer over this model, never a rescan of the
/// executor's internal state.
/// </summary>
public sealed class SchedulerSnapshot
{
    public List<AutoCommandInfo> Commands { get; set; } = new List<AutoCommandInfo>();
    public List<AutoRunInfo> Runs { get; set; } = new List<AutoRunInfo>();
}

public sealed class AutoCommandInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Trigger { get; set; } = "";
    public int StepCount { get; set; }
    public int RunningCount { get; set; }
    public DateTime? NextRunUtc { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public string Problem { get; set; }
}

public sealed class AutoRunInfo
{
    public string Name { get; set; } = "";
    public int Step { get; set; }
    public int StepCount { get; set; }
    public bool Waiting { get; set; }
    public DateTime? LastStepUtc { get; set; }
}
