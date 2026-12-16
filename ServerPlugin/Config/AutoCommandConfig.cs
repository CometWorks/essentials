using System;
using System.Collections.Generic;
using PluginSdk.Config;

namespace Shared.Config;

// Configuration model for timed/triggered server command sequences ("auto commands").
//
// The model keeps scheduled command sequences compact while fitting the Magnetar
// PluginSdk: a flat List<AutoCommand> is rendered by Quasar, each command owning
// an ordered List<CommandStep>. The whole feature defaults to empty, so a fresh
// install runs no auto commands.

/// <summary>How an <see cref="AutoCommand"/> decides when to start.</summary>
public enum AutoTrigger
{
    [EnumCaption("Disabled (only via runauto)")]
    Disabled,

    [EnumCaption("On server start")]
    OnStart,

    [EnumCaption("Timed (every interval)")]
    Timed,

    [EnumCaption("Scheduled (time of day)")]
    Scheduled,

    [EnumCaption("Player vote")]
    Vote,

    [EnumCaption("Online player count")]
    PlayerCount,

    [EnumCaption("Grid count")]
    GridCount,

    [EnumCaption("Simulation speed")]
    SimSpeed,
}

/// <summary>Comparison operator for the count/ratio triggers.</summary>
public enum TriggerCompare
{
    [EnumCaption("Less than")]
    LessThan,

    [EnumCaption("Greater than")]
    GreaterThan,

    [EnumCaption("Equal to")]
    Equal,
}

/// <summary>Day filter for the <see cref="AutoTrigger.Scheduled"/> trigger. Flags so one scheduled command can run on several days.</summary>
[Flags]
public enum AutoDayOfWeek
{
    [EnumCaption("No day")]
    None = 0,
    Sunday = 1 << 0,
    Monday = 1 << 1,
    Tuesday = 1 << 2,
    Wednesday = 1 << 3,
    Thursday = 1 << 4,
    Friday = 1 << 5,
    Saturday = 1 << 6,

    [EnumCaption("Every day")]
    All = Sunday | Monday | Tuesday | Wednesday | Thursday | Friday | Saturday,
}

/// <summary>What a single <see cref="CommandStep"/> does when it runs.</summary>
public enum StepAction
{
    [EnumCaption("Run command line")]
    Command,

    [EnumCaption("Announce (chat to all)")]
    Announce,

    [EnumCaption("Notify (HUD to all)")]
    Notify,

    [EnumCaption("Save world")]
    Save,

    [EnumCaption("Reload dedicated config")]
    ReloadConfig,

    [EnumCaption("Save and restart server")]
    Restart,

    [EnumCaption("Save and stop server")]
    Stop,

    [EnumCaption("Run another auto command")]
    RunAuto,

    [EnumCaption("Nothing (delay / shell only)")]
    None,
}

/// <summary>Fonts supported by the game's HUD notifications.</summary>
public enum NotificationFont
{
    [EnumCaption("Default (use legacy Color setting)")]
    Default,
    White,
    Red,
    Green,
    Blue,
    DarkBlue,
    Monospace,
}

/// <summary>
/// One step of an <see cref="AutoCommand"/>. An optional shell script runs first
/// (the sequence waits for it to exit, without blocking the server), then the
/// chosen <see cref="Action"/> runs, then the sequence waits <see cref="Delay"/>
/// before the next step.
/// </summary>
public struct CommandStep
{
    [StructMember(
        "Delay after this step before the next one (HH:MM:SS, or D:HH:MM:SS for days). Blank means no wait."
    )]
    public string Delay { get; set; }

    [StructMember("What this step does. Use 'Run command line' to run the line in Command.")]
    public StepAction Action { get; set; }

    [
        StructMember(
            "Command line for 'Run command line' (e.g. !ess broadcast Hi), "
                + "the message for Announce/Notify, or the auto command name for 'Run another auto command'."
        ),
        StructCaption
    ]
    public string Command { get; set; }

    [StructMember(
        "Optional colour for Announce: 'R G B' (0-255) or a name like Red. Also used by legacy Notify steps when NotifyFont is Default."
    )]
    public string Color { get; set; }

    [StructMember(
        "HUD font for Notify. Default uses the legacy Color setting, or White when Color is empty."
    )]
    public NotificationFont NotifyFont { get; set; }

    [StructMember("Notify display time in milliseconds (0 = default 5000).")]
    public int NotifyDurationMs { get; set; }

    [StructMember(
        "Optional shell script/command run before the action. The sequence waits for it to finish."
    )]
    public string ShellScript { get; set; }

    [StructMember("Maximum seconds to wait for the shell script (0 = wait indefinitely).")]
    public int ShellTimeoutSeconds { get; set; }
}

/// <summary>
/// A named sequence of <see cref="CommandStep"/>s plus the trigger that starts it.
/// Trigger <see cref="AutoTrigger.Disabled"/> never starts on its own but can still
/// be invoked with "!ess runauto &lt;name&gt;" or chained from another command's
/// <see cref="StepAction.RunAuto"/> step.
/// </summary>
public struct AutoCommand
{
    public AutoCommand()
    {
        this = default;
        DayOfWeek = AutoDayOfWeek.All;
        HysteresisRatio = 0.7f;
    }

    [
        StructMember("Stable id. Generated when empty; keep it when renaming the command."),
        StructCaption
    ]
    public string Id { get; set; }

    [
        StructMember("Unique name. Use it with !ess admin runauto <name> and the RunAuto step action."),
        StructCaption
    ]
    public string Name { get; set; }

    [StructMember("When this command starts on its own.")]
    public AutoTrigger Trigger { get; set; }

    [StructMember("Comparison used by the Player count / Grid count / Simulation speed triggers.")]
    public TriggerCompare Compare { get; set; }

    [StructMember(
        "HH:MM:SS, or D:HH:MM:SS for days (24:00:00 is 24 hours). Timed: repeat interval. Scheduled: time of day. "
            + "Player count / Grid count: how often the count is checked, at least 00:00:01. "
            + "Vote: how long the vote lasts (blank uses the Vote duration setting). "
            + "SimSpeed: cooldown between runs (blank means 00:01:00)."
    )]
    public string Interval { get; set; }

    [StructMember("Scheduled trigger: which day(s) to run.")]
    public AutoDayOfWeek DayOfWeek { get; set; }

    [StructMember(
        "SimSpeed: the sim speed ratio, 0..1 (0.5 = 50%). "
            + "Vote: the share of the online players that must vote yes, 0..1 (0.5 = half of them)."
    )]
    public float TriggerRatio { get; set; }

    [StructMember(
        "Player count / Grid count triggers: the count to compare against. "
            + "SimSpeed: seconds the condition must hold before firing. "
            + "Vote: seconds a player must wait after starting a vote before starting another."
    )]
    public double TriggerCount { get; set; }

    [
        StructMember(
            "SimSpeed trigger, optional: after the command has run, sim speed must first recover past "
                + "the recovery ratio (the opposite direction of Compare) before it can run again. "
                + "A recovery during the cooldown counts; the cooldown only delays the next run. "
                + "Leave off unless sim speed hovering around the ratio causes repeated runs."
        )
    ]
    public bool HysteresisEnabled { get; set; }

    [
        StructMember(
            "SimSpeed trigger with hysteresis: the recovery ratio, 0..1 (0.7 = 70%). "
                + "Less than: sim speed must rise above it. Greater than: it must fall below it. "
                + "0 or unset means 0.7."
        )
    ]
    public float HysteresisRatio { get; set; }

    [StructMember("Steps run in order when the command starts.")]
    public List<CommandStep> Steps { get; set; }
}

/// <summary>
/// What a newly added sim speed event starts with. A config that is already saved is never
/// changed to these: a blank cooldown still means one minute there.
/// </summary>
public static class AutoCommandDefaults
{
    /// <summary>The seconds the condition must hold before a new sim speed event fires.</summary>
    public const double SimSpeedDurationSeconds = 5d;

    /// <summary>The cooldown, as an Interval, of a new sim speed event.</summary>
    public const string SimSpeedCooldown = "00:00:30";

    /// <summary>The ratio a sim speed event waits to recover past, when hysteresis is on.</summary>
    public const float SimSpeedRecoveryRatio = 0.7f;

    /// <summary>A new sim speed event: the SimSpeed trigger with the default duration and cooldown.</summary>
    public static AutoCommand NewSimSpeedEvent() =>
        new AutoCommand
        {
            Trigger = AutoTrigger.SimSpeed,
            Compare = TriggerCompare.LessThan,
            TriggerCount = SimSpeedDurationSeconds,
            Interval = SimSpeedCooldown,
            HysteresisRatio = SimSpeedRecoveryRatio,
            Steps = new List<CommandStep>(),
        };
}
