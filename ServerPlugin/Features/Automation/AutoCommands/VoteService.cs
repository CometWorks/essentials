using System;
using System.Collections.Generic;
using System.Globalization;
using ServerPlugin.Ports;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

/// <summary>A command a vote can start, resolved by the executor.</summary>
internal readonly struct VoteTarget
{
    /// <param name="name">The command name.</param>
    /// <param name="requiredRatio">The share of online players that must vote yes, 0 to 1.</param>
    /// <param name="start">
    /// Starts the command when the vote passes, given <paramref name="generation"/>, and says whether it started.
    /// </param>
    /// <param name="duration">How long the vote lasts, or null for the default vote length.</param>
    /// <param name="cooldownSeconds">Seconds a player must wait after starting a vote before starting another.</param>
    /// <param name="problem">Why the command cannot run, or null; a command with a problem cannot be voted on.</param>
    /// <param name="generation">The command's run generation when the vote started, so a cancel during the vote stops the run.</param>
    public VoteTarget(
        string name,
        float requiredRatio,
        Func<int, bool> start,
        TimeSpan? duration = null,
        double cooldownSeconds = 0d,
        string problem = null,
        int generation = 0
    )
    {
        Name = name;
        RequiredRatio = requiredRatio;
        Start = start;
        Duration = duration;
        CooldownSeconds = cooldownSeconds;
        Problem = problem;
        Generation = generation;
    }

    public string Name { get; }
    public float RequiredRatio { get; }
    public Func<int, bool> Start { get; }
    public TimeSpan? Duration { get; }
    public double CooldownSeconds { get; }
    public string Problem { get; }
    public int Generation { get; }
}

/// <summary>What happened when a vote reached its end.</summary>
internal readonly struct VoteOutcome
{
    /// <param name="name">The command name.</param>
    /// <param name="passed">Whether enough online players voted yes.</param>
    /// <param name="started">Whether the command was started: false when the vote failed, or passed but nothing could start.</param>
    /// <param name="yes">How many voted yes.</param>
    /// <param name="total">How many players were online when the vote ended.</param>
    /// <param name="ratio">The yes votes as a share of the online players.</param>
    /// <param name="target">The command the vote was about.</param>
    public VoteOutcome(
        string name,
        bool passed,
        bool started,
        int yes,
        int total,
        float ratio,
        VoteTarget target
    )
    {
        Name = name;
        Passed = passed;
        Started = started;
        Yes = yes;
        Total = total;
        Ratio = ratio;
        Target = target;
    }

    public string Name { get; }
    public bool Passed { get; }
    public bool Started { get; }
    public int Yes { get; }
    public int Total { get; }
    public float Ratio { get; }
    public VoteTarget Target { get; }
}

/// <summary>
/// The vote state machine, ported from Sens Essentials. A vote lasts as long as the command's
/// Interval says (the vote length setting when it is blank). It passes when the yes votes are at
/// least the command's TriggerRatio of the players online at the end. The player who starts a vote
/// votes yes, and may not start another for the command's TriggerCount seconds. Voting no takes a
/// yes back, and a vote nobody supports any more is cancelled. The countdown and the result are
/// said to everyone through the messenger port. Starting the command is the target's callback: the
/// service calls it when the vote passes and says what happened, so a command that could not start
/// is not announced as a success. Time is injected, so the whole state machine is unit-testable
/// without a game.
/// </summary>
internal sealed class VoteService
{
    private const int StartNoticeMilliseconds = 15000;
    private const int FallbackMinimumSeconds = 5;
    private const long LastTenSeconds = 10;
    private const long SecondsPerMinute = 60;
    private const float RatioTolerance = 0.000001f;
    private const string Author = "Server";
    private const string Font = "White";

    private readonly Func<DateTime> clock;
    private readonly Func<int> fallbackSeconds;
    private readonly Func<int> onlinePlayers;
    private readonly Func<IPlayerMessenger> messenger;
    private readonly Func<string, VoteTarget?> resolve;

    private readonly HashSet<long> yes = new HashSet<long>();
    private readonly Dictionary<long, DateTime> cooldowns = new Dictionary<long, DateTime>();
    private string voteName;
    private VoteTarget activeTarget;
    private DateTime voteEndsAt;
    private long lastAnnounced;
    private string lastVoteName;
    private string lastVoteResult = "none";
    private float lastVotePercentage;

    /// <param name="clock">The current time.</param>
    /// <param name="fallbackSeconds">The vote length in seconds for a command whose Interval is blank.</param>
    /// <param name="onlinePlayers">How many real players are online.</param>
    /// <param name="messenger">Where the vote is announced.</param>
    /// <param name="resolve">Finds the vote command with a name, or null.</param>
    public VoteService(
        Func<DateTime> clock,
        Func<int> fallbackSeconds,
        Func<int> onlinePlayers,
        Func<IPlayerMessenger> messenger,
        Func<string, VoteTarget?> resolve
    )
    {
        this.clock = clock;
        this.fallbackSeconds = fallbackSeconds;
        this.onlinePlayers = onlinePlayers;
        this.messenger = messenger;
        this.resolve = resolve;
    }

    /// <summary>The name of the vote in progress, or null.</summary>
    public string CurrentName => voteName;

    /// <summary>Starts a vote, with the starter's own yes in it, or says why it cannot start.</summary>
    /// <param name="voterIdentityId">The identity of the player who starts it.</param>
    /// <param name="voterName">The name of that player, for the announcement.</param>
    /// <param name="name">The name of the vote command.</param>
    public string Start(long voterIdentityId, string voterName, string name)
    {
        if (voteName != null)
            return "A vote is already in progress.";

        VoteTarget? found = resolve(name);
        if (found == null)
            return $"No vote command named '{name}'.";

        VoteTarget target = found.Value;
        if (target.Problem != null)
            return $"Vote '{target.Name}' cannot start: {target.Problem}.";

        DateTime now = clock();
        if (cooldowns.TryGetValue(voterIdentityId, out DateTime until) && until > now)
            return CooldownText(until - now);

        TimeSpan duration =
            target.Duration
            ?? TimeSpan.FromSeconds(Math.Max(FallbackMinimumSeconds, fallbackSeconds()));

        cooldowns[voterIdentityId] = TriggerMath.SafeAdd(
            now,
            TriggerMath.SafeSeconds(target.CooldownSeconds)
        );

        activeTarget = target;
        voteName = target.Name;
        yes.Clear();
        yes.Add(voterIdentityId);
        voteEndsAt = TriggerMath.SafeAdd(now, duration);

        // The start notice already says how long the vote lasts, so the countdown begins below that.
        long totalSeconds = (long)Math.Ceiling(duration.TotalSeconds);
        lastAnnounced = totalSeconds;
        lastVoteName = voteName;
        lastVoteResult = "in progress";
        lastVotePercentage = 0f;

        string starter = string.IsNullOrWhiteSpace(voterName) ? "a player" : voterName;
        Say(
            Inv(
                $"Vote started: {voteName} by {starter}. Type !ess vote yes to vote or !ess vote no to retract your vote ({totalSeconds}s)."
            )
        );
        messenger().ShowNotification(
            Inv(
                $"Voting started for {voteName} by {starter}.\nUse !ess vote yes to vote and !ess vote no to retract your vote."
            ),
            StartNoticeMilliseconds,
            Font,
            0L
        );

        return $"Vote '{voteName}' started.";
    }

    /// <summary>A yes adds the player's vote. A no takes it back.</summary>
    /// <param name="voterIdentityId">The identity of the player.</param>
    /// <param name="inFavour">True for yes, false to retract.</param>
    public string Cast(long voterIdentityId, bool inFavour)
    {
        if (voteName == null)
            return "No vote is in progress.";

        if (inFavour)
        {
            return yes.Add(voterIdentityId)
                ? "Your vote has been submitted."
                : "Your vote has already been submitted.";
        }

        return yes.Remove(voterIdentityId)
            ? "Your vote has been retracted."
            : "You have not voted yes, so there is nothing to retract.";
    }

    /// <summary>
    /// Carries a vote forward: cancels it when nobody votes yes any more, announces the countdown,
    /// and ends it when its time is up, starting the command when it passed. The outcome is returned
    /// once, when it ends. Null while the vote is still running or when none is.
    /// </summary>
    /// <param name="now">The current time.</param>
    public VoteOutcome? Tick(DateTime now)
    {
        if (voteName == null)
            return null;

        if (yes.Count == 0)
        {
            string abandoned = voteName;
            End("cancelled", 0f);
            Say($"Vote for {abandoned} cancelled");
            return null;
        }

        if (now < voteEndsAt)
        {
            Countdown(now);
            return null;
        }

        string finished = voteName;
        VoteTarget target = activeTarget;
        int yesCount = yes.Count;
        int online = Math.Max(0, onlinePlayers());
        float ratio = online == 0 ? 0f : (float)yesCount / online;
        bool passed = ratio + RatioTolerance >= target.RequiredRatio;

        // The vote is over whatever the start does, so an error in it cannot repeat every second.
        End(passed ? "passed" : "failed", ratio * 100f);

        bool started = false;
        try
        {
            started = passed && target.Start(target.Generation);
        }
        finally
        {
            if (passed && !started)
                lastVoteResult = "failed";

            Say(Inv($"Vote for {finished} {ResultText(passed, started)} ({yesCount} yes of {online} online)."));
        }

        return new VoteOutcome(finished, passed, started, yesCount, online, ratio, target);
    }

    private static string ResultText(bool passed, bool started)
    {
        if (!passed)
            return "failed";

        return started ? "is successful" : "passed, but it could not be started";
    }

    /// <summary>
    /// Ends a vote in progress whose countdown failed, so the same error does not come back every
    /// second. Nothing is announced: the failure may be in the announcing.
    /// </summary>
    public void EndAfterError()
    {
        if (voteName != null)
            End("error", 0f);
    }

    /// <summary>Cancels the vote in progress and tells everyone.</summary>
    public string Cancel()
    {
        if (voteName == null)
            return "No vote is in progress.";

        string cancelled = voteName;
        End("cancelled", 0f);
        Say($"Vote for {cancelled} cancelled");
        return $"Vote '{cancelled}' cancelled.";
    }

    /// <summary>
    /// Ends a vote in progress without a word because the world it belonged to has unloaded, as
    /// Sens Essentials does. The cooldowns stay; the last result says it was cancelled.
    /// </summary>
    public void EndForWorldChange()
    {
        if (voteName != null)
            End("cancelled", 0f);
    }

    /// <summary>Cancels a vote in progress and forgets the last result and every cooldown.</summary>
    public string Reset()
    {
        string running = voteName;
        End("reset", 0f);
        if (running != null)
            Say($"Vote for {running} cancelled");

        cooldowns.Clear();
        lastVoteName = null;
        lastVoteResult = "none";
        lastVotePercentage = 0f;
        return "Vote state reset.";
    }

    /// <summary>The vote state, for admins.</summary>
    /// <param name="now">The current time.</param>
    public string[] Debug(DateTime now)
    {
        int yesCount = yes.Count;
        int online = Math.Max(0, onlinePlayers());
        float percentage = online > 0 ? (float)yesCount / online * 100f : 0f;

        return new[]
        {
            "Voting state:",
            $"Current vote: {voteName ?? "(none)"}",
            $"Ends at: {(voteName == null ? "(none)" : voteEndsAt.ToString("O", CultureInfo.InvariantCulture))}",
            Inv($"Votes: {yesCount} yes of {online} online ({percentage:0.##}% yes)"),
            $"Last vote: {lastVoteName ?? "(none)"}",
            $"Last result: {lastVoteResult}",
            Inv($"Last yes percent: {lastVotePercentage:0.##}%"),
        };
    }

    // Says the time left at each whole minute and for each of the last ten seconds, once each.
    private void Countdown(DateTime now)
    {
        long remaining = (long)Math.Ceiling((voteEndsAt - now).TotalSeconds);
        if (remaining < 1)
            return;

        long point =
            remaining <= LastTenSeconds
                ? remaining
                : (remaining + SecondsPerMinute - 1) / SecondsPerMinute * SecondsPerMinute;
        if (point >= lastAnnounced)
            return;

        lastAnnounced = point;
        if (point >= SecondsPerMinute)
        {
            long minutes = point / SecondsPerMinute;
            Say(Inv($"Voting for {voteName} ends in {minutes} minute{Plural(minutes)}."));
        }
        else
        {
            Say(Inv($"Voting for {voteName} ends in {point} second{Plural(point)}."));
        }
    }

    private void Say(string text) => messenger().SendChat(0L, text, Author, Font);

    private static string Plural(long count) => count == 1 ? "" : "s";

    private static string CooldownText(TimeSpan left)
    {
        int minutes = (int)Math.Min(int.MaxValue, Math.Floor(left.TotalMinutes));
        return Inv(
            $"Cooldown active. You can start another vote in {minutes} minute{Plural(minutes)} and {left.Seconds} second{Plural(left.Seconds)}."
        );
    }

    private void End(string result, float percentage)
    {
        if (voteName != null)
            lastVoteName = voteName;

        voteName = null;
        voteEndsAt = default;
        yes.Clear();
        lastVoteResult = result;
        lastVotePercentage = percentage;
    }
}
