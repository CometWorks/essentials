using System;
using System.Collections.Generic;
using Shared.Config;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// The time rules of an auto command, in one place so the runtime and the config validator agree.
/// Pure: it reads the config only. A problem is a short text for a person, or null when the
/// command is fine.
/// </summary>
public static class AutoCommandRules
{
    /// <summary>The problem text for an interval that cannot be read as a time.</summary>
    public const string IntervalNotATime = "interval is not a time";

    /// <summary>The problem text for an interval below a second.</summary>
    public const string IntervalTooShort = "interval must be at least 1 second";

    /// <summary>The problem text for a time of day that reaches a full day.</summary>
    public const string TimeOfDayTooLate = "time of day must be below 24:00:00";

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    /// <summary>
    /// What is wrong with the Interval for the command's trigger, or null. Timed, player count and
    /// grid count need an interval of at least a second: a count trigger checks the count that
    /// often, so a blank one is a problem, not a default. Scheduled needs a time of day. A sim
    /// speed cooldown and a vote length may be blank, which means their defaults, but not garbage.
    /// </summary>
    /// <param name="command">The command to check.</param>
    public static string IntervalProblem(AutoCommand command)
    {
        switch (command.Trigger)
        {
            case AutoTrigger.Timed:
            case AutoTrigger.PlayerCount:
            case AutoTrigger.GridCount:
                if (!TimeText.TryParse(command.Interval, out TimeSpan interval))
                    return IntervalNotATime;
                return interval < OneSecond ? IntervalTooShort : null;

            case AutoTrigger.Scheduled:
                if (!TimeText.TryParse(command.Interval, out TimeSpan timeOfDay))
                    return IntervalNotATime;
                return timeOfDay >= OneDay ? TimeOfDayTooLate : null;

            case AutoTrigger.SimSpeed:
                return TimeText.IsBlankOrTime(command.Interval) ? null : IntervalNotATime;

            case AutoTrigger.Vote:
                if (string.IsNullOrWhiteSpace(command.Interval))
                    return null;
                if (!TimeText.TryParse(command.Interval, out TimeSpan length))
                    return IntervalNotATime;
                return length < OneSecond ? IntervalTooShort : null;

            default:
                return null;
        }
    }

    /// <summary>
    /// The 1-based number of the first step whose Delay is filled in and is not a time, or 0. A
    /// blank Delay means no wait. A mistyped one must stop the command: read as zero it would run
    /// every step back to back, for example a restart countdown with no countdown.
    /// </summary>
    /// <param name="command">The command to check.</param>
    public static int BadDelayStep(AutoCommand command)
    {
        List<CommandStep> steps = command.Steps;
        if (steps == null)
            return 0;

        for (int i = 0; i < steps.Count; i++)
        {
            if (!TimeText.IsBlankOrTime(steps[i].Delay))
                return i + 1;
        }

        return 0;
    }

    /// <summary>The problem text for the first step with a bad Delay, or null when every Delay is fine.</summary>
    /// <param name="command">The command to check.</param>
    public static string DelayProblem(AutoCommand command)
    {
        int step = BadDelayStep(command);
        return step == 0 ? null : Inv($"step {step} has a delay that is not a time");
    }

    /// <summary>The interval problem, or else the step delay problem, or null.</summary>
    /// <param name="command">The command to check.</param>
    public static string TimeProblem(AutoCommand command) =>
        IntervalProblem(command) ?? DelayProblem(command);
}
