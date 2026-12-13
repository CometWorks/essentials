using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// The argument rules of the cleanup conditions, written over plain values so they run in the unit
/// tests: how a number, a grid type or a name pattern is read, and what an error says. A value that
/// is not valid stops the command with the message, instead of matching nothing or everything.
/// </summary>
internal static class CleanupConditionRules
{
    /// <summary>How long a name pattern may run on one grid name before the scan stops.</summary>
    public static readonly TimeSpan NameMatchTimeout = TimeSpan.FromSeconds(1);

    /// <summary>The reply of cleanup delete when it is given no condition.</summary>
    public const string DeleteNeedsCondition =
        "Nothing was deleted. Give at least one condition, or use !ess admin cleanup delete all to delete every grid without a pilot.";

    /// <summary>The one word that makes cleanup delete act on every grid without a pilot.</summary>
    public const string DeleteAll = "all";

    /// <summary>
    /// A whole number of blocks or PCU. A negative number is refused: blocksgreaterthan with one
    /// would match every grid.
    /// </summary>
    public static bool TryParseCount(string condition, string value, out int count, out string error)
    {
        error = null;
        if (
            !int.TryParse(
                value?.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out count
            )
        )
        {
            error = $"Condition '{condition}' could not read '{value}' as a whole number.";
            return false;
        }

        if (count < 0)
        {
            error = $"Condition '{condition}' needs a positive number, not '{value}'.";
            return false;
        }

        return true;
    }

    /// <summary>A distance in metres: a finite number that is not negative.</summary>
    public static bool TryParseDistance(
        string condition,
        string value,
        out double distance,
        out string error
    )
    {
        error = null;
        if (
            !double.TryParse(
                value?.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out distance
            )
        )
        {
            error = $"Condition '{condition}' could not read '{value}' as a number.";
            return false;
        }

        if (double.IsNaN(distance) || double.IsInfinity(distance) || distance < 0)
        {
            error = $"Condition '{condition}' needs a positive number, not '{value}'.";
            return false;
        }

        return true;
    }

    /// <summary>The grid type of hasgridtype in lower case; an unknown type is an error.</summary>
    public static bool TryParseGridType(string value, out string gridType, out string error)
    {
        gridType = value?.Trim().ToLowerInvariant();
        switch (gridType)
        {
            case "large":
            case "small":
            case "ship":
            case "static":
                error = null;
                return true;
            default:
                gridType = null;
                error = $"Unknown grid type '{value}'. Use large, small, ship or static.";
                return false;
        }
    }

    /// <summary>
    /// The pattern of the name condition. It is checked once here, so a bad pattern stops the
    /// command; the timeout keeps a pattern that backtracks from hanging the server.
    /// </summary>
    public static bool TryCreateNameRegex(
        string pattern,
        TimeSpan timeout,
        out Regex regex,
        out string error
    )
    {
        regex = null;
        error = null;
        try
        {
            regex = new Regex(pattern ?? string.Empty, RegexOptions.CultureInvariant, timeout);
            return true;
        }
        catch (ArgumentException ex)
        {
            error = "Invalid regex: " + ex.Message;
            return false;
        }
    }

    /// <summary>Whether the name is not empty and the pattern matches it.</summary>
    public static bool NameMatches(Regex regex, string name) =>
        !string.IsNullOrEmpty(name) && regex.IsMatch(name);

    /// <summary>
    /// The conditions cleanup delete works with. Without any condition it refuses (the reply is
    /// <see cref="DeleteNeedsCondition"/>); the single word all means no condition, which deletes
    /// every grid without a pilot.
    /// </summary>
    /// <param name="args">What was typed after cleanup delete.</param>
    /// <param name="conditions">The conditions to scan with.</param>
    /// <param name="refusal">The reply when the command must stop, otherwise null.</param>
    public static bool TryResolveDeleteConditions(
        IReadOnlyList<string> args,
        out IReadOnlyList<string> conditions,
        out string refusal
    )
    {
        refusal = null;
        if (args == null || args.Count == 0)
        {
            conditions = new string[0];
            refusal = DeleteNeedsCondition;
            return false;
        }

        if (args.Count == 1 && string.Equals(args[0], DeleteAll, StringComparison.OrdinalIgnoreCase))
        {
            conditions = new string[0];
            return true;
        }

        conditions = args;
        return true;
    }

    /// <summary>The reply when evaluating the conditions against the grids threw.</summary>
    public static string DescribeEvaluationFailure(Exception exception)
    {
        if (exception is RegexMatchTimeoutException timeout)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Condition check failed: the name pattern ran longer than {0} s on one grid name and was stopped. Nothing was matched.",
                timeout.MatchTimeout.TotalSeconds
            );
        }

        string reason = exception?.GetBaseException().Message ?? "unknown error";
        return $"Condition check failed: {reason} Nothing was matched.";
    }
}
