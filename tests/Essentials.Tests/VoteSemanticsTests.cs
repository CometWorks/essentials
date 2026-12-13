using System;
using System.Collections.Generic;
using System.Linq;
using Essentials.Tests.Fakes;
using ServerPlugin.Features.Automation;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Core;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The vote rules ported from Sens Essentials, run on a fake clock against the fake messenger: the
/// share of online players that must vote yes, the vote length, the per-player cooldown, retracting
/// a yes, the automatic cancel, and the countdown and result lines everyone is told.
/// </summary>
public sealed class VoteServiceTests
{
    private static readonly DateTime Start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private const long Alice = 11;
    private const long Bob = 12;
    private const long Carol = 13;

    private readonly FakePlayerMessenger messenger = new FakePlayerMessenger();
    private DateTime now = Start;
    private int online = 4;
    private int fallbackSeconds = 60;
    private int started;
    private int startedGeneration = -1;
    private bool startSucceeds = true;
    private Exception? startFails;

    private VoteService Service(
        float ratio = 0.5f,
        TimeSpan? duration = null,
        double cooldownSeconds = 0d,
        string? problem = null,
        int generation = 0
    ) =>
        new VoteService(
            () => now,
            () => fallbackSeconds,
            () => online,
            () => messenger,
            name =>
                string.Equals(name, "Night", StringComparison.OrdinalIgnoreCase)
                    ? new VoteTarget(
                        "Night",
                        ratio,
                        passedGeneration =>
                        {
                            started++;
                            startedGeneration = passedGeneration;
                            if (startFails != null)
                                throw startFails;
                            return startSucceeds;
                        },
                        duration,
                        cooldownSeconds,
                        problem,
                        generation
                    )
                    : null
        );

    private void After(int seconds) => now = Start.AddSeconds(seconds);

    private List<string> Said() => messenger.Chats.Select(chat => chat.Text).ToList();

    // ----- Who must vote ----------------------------------------------------------------------

    [Fact]
    public void A_vote_passes_when_the_yes_votes_are_the_required_share_of_the_online_players()
    {
        VoteService service = Service(ratio: 0.5f);
        Assert.Equal("Vote 'Night' started.", service.Start(Alice, "Alice", "Night"));
        Assert.Equal("Your vote has been submitted.", service.Cast(Bob, true));

        After(59);
        Assert.Null(service.Tick(now));
        After(60);
        VoteOutcome? outcome = service.Tick(now);

        Assert.NotNull(outcome);
        Assert.True(outcome.Value.Passed);
        Assert.True(outcome.Value.Started);
        Assert.Equal(2, outcome.Value.Yes);
        Assert.Equal(4, outcome.Value.Total);
        Assert.Equal(0.5f, outcome.Value.Ratio);
        Assert.Equal("Vote for Night is successful (2 yes of 4 online).", Said()[Said().Count - 1]);
        Assert.Equal(1, started);
        Assert.Null(service.CurrentName);
        Assert.Contains("Last result: passed", service.Debug(now));
    }

    [Fact]
    public void A_passed_vote_that_could_not_start_its_command_says_so_instead_of_success()
    {
        startSucceeds = false;
        VoteService service = Service(ratio: 0.5f);
        service.Start(Alice, "Alice", "Night");
        service.Cast(Bob, true);

        After(60);
        VoteOutcome outcome = service.Tick(now)!.Value;

        Assert.True(outcome.Passed);
        Assert.False(outcome.Started);
        Assert.Equal(1, started);
        Assert.Equal(
            "Vote for Night passed, but it could not be started (2 yes of 4 online).",
            Said()[Said().Count - 1]
        );
        Assert.DoesNotContain(Said(), line => SharedText.ContainsOrdinal(line, "successful"));
        Assert.Contains("Last result: failed", service.Debug(now));
        Assert.Null(service.CurrentName);
    }

    [Fact]
    public void A_failed_vote_does_not_try_to_start_its_command()
    {
        VoteService service = Service(ratio: 0.5f);
        service.Start(Alice, "Alice", "Night");

        After(60);
        VoteOutcome outcome = service.Tick(now)!.Value;

        Assert.False(outcome.Passed);
        Assert.False(outcome.Started);
        Assert.Equal(0, started);
    }

    [Fact]
    public void The_command_is_started_with_the_generation_it_had_when_the_vote_began()
    {
        VoteService service = Service(ratio: 0f, generation: 7);
        service.Start(Alice, "Alice", "Night");

        After(60);
        service.Tick(now);

        Assert.Equal(7, startedGeneration);
    }

    [Fact]
    public void A_start_that_throws_still_ends_the_vote_and_tells_everyone_it_did_not_start()
    {
        startFails = new InvalidOperationException("boom");
        VoteService service = Service(ratio: 0f);
        service.Start(Alice, "Alice", "Night");

        After(60);
        Assert.Throws<InvalidOperationException>(() => service.Tick(now));

        Assert.Null(service.CurrentName);
        Assert.Equal(
            "Vote for Night passed, but it could not be started (1 yes of 4 online).",
            Said()[Said().Count - 1]
        );
        Assert.Null(service.Tick(now));
        Assert.Equal(1, started);
    }

    [Fact]
    public void A_vote_whose_countdown_failed_is_ended_without_a_word()
    {
        VoteService service = Service();
        service.Start(Alice, "Alice", "Night");
        int said = messenger.Chats.Count;

        service.EndAfterError();

        Assert.Null(service.CurrentName);
        Assert.Equal(said, messenger.Chats.Count);
        Assert.Contains("Last result: error", service.Debug(now));
        service.EndAfterError();
        Assert.Contains("Last result: error", service.Debug(now));
    }

    [Fact]
    public void A_vote_fails_below_the_required_share_and_a_lone_starter_is_not_enough()
    {
        VoteService service = Service(ratio: 0.5f);
        service.Start(Alice, "Alice", "Night");

        After(60);
        VoteOutcome? outcome = service.Tick(now);

        Assert.NotNull(outcome);
        Assert.False(outcome.Value.Passed);
        Assert.Equal(1, outcome.Value.Yes);
        Assert.Equal(0.25f, outcome.Value.Ratio);
        Assert.Equal("Vote for Night failed (1 yes of 4 online).", Said()[Said().Count - 1]);
    }

    [Fact]
    public void A_ratio_of_zero_passes_with_the_starters_vote_alone()
    {
        VoteService service = Service(ratio: 0f);
        service.Start(Alice, "Alice", "Night");

        After(60);

        Assert.True(service.Tick(now)!.Value.Passed);
    }

    [Theory]
    [InlineData(5, 3, 0.6f, true)]
    [InlineData(10, 7, 0.7f, true)]
    [InlineData(3, 1, 0.33f, true)]
    [InlineData(5, 2, 0.6f, false)]
    [InlineData(10, 6, 0.7f, false)]
    [InlineData(2, 1, 1f, false)]
    [InlineData(2, 2, 1f, true)]
    public void The_share_is_compared_without_float_rounding_trouble(int onlineNow, int yesVotes, float ratio, bool passes)
    {
        online = onlineNow;
        VoteService service = Service(ratio: ratio);
        service.Start(Alice, "Alice", "Night");
        for (long voter = 100; voter < 100 + yesVotes - 1; voter++)
            service.Cast(voter, true);

        After(60);

        Assert.Equal(passes, service.Tick(now)!.Value.Passed);
    }

    [Fact]
    public void The_share_is_taken_of_the_players_online_when_the_vote_ends()
    {
        online = 2;
        VoteService service = Service(ratio: 0.5f);
        service.Start(Alice, "Alice", "Night");

        online = 4;
        After(60);

        Assert.False(service.Tick(now)!.Value.Passed);
    }

    [Fact]
    public void With_nobody_online_at_the_end_only_a_ratio_of_zero_passes()
    {
        online = 0;
        VoteService strict = Service(ratio: 0.5f);
        strict.Start(Alice, "Alice", "Night");
        After(60);
        VoteOutcome result = strict.Tick(now)!.Value;

        Assert.False(result.Passed);
        Assert.Equal(0, result.Total);
        Assert.Equal(0f, result.Ratio);
    }

    // ----- Starting ---------------------------------------------------------------------------

    [Fact]
    public void One_vote_runs_at_a_time_and_only_known_vote_commands_start()
    {
        VoteService service = Service();

        Assert.Equal("No vote command named 'Party'.", service.Start(Alice, "Alice", "Party"));
        Assert.Equal("Vote 'Night' started.", service.Start(Alice, "Alice", "night"));
        Assert.Equal("A vote is already in progress.", service.Start(Bob, "Bob", "Night"));
        Assert.Equal("Night", service.CurrentName);
    }

    [Fact]
    public void A_command_with_a_problem_cannot_be_voted_on()
    {
        VoteService service = Service(problem: "step 2 has a delay that is not a time");

        Assert.Equal(
            "Vote 'Night' cannot start: step 2 has a delay that is not a time.",
            service.Start(Alice, "Alice", "Night")
        );
        Assert.Null(service.CurrentName);
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void Starting_a_vote_tells_everyone_in_chat_and_on_the_hud_for_fifteen_seconds()
    {
        VoteService service = Service();

        service.Start(Alice, "Alice", "Night");

        FakePlayerMessenger.SentChat chat = Assert.Single(messenger.Chats);
        Assert.Equal(0L, chat.IdentityId);
        Assert.Equal("Server", chat.Author);
        Assert.Equal("White", chat.Font);
        Assert.Equal(
            "Vote started: Night by Alice. Type !ess vote yes to vote or !ess vote no to retract your vote (60s).",
            chat.Text
        );

        FakePlayerMessenger.SentNotification notice = Assert.Single(messenger.Notifications);
        Assert.Equal(15000, notice.DurationMs);
        Assert.Equal(0L, notice.IdentityId);
        Assert.Equal("White", notice.Font);
        Assert.StartsWith("Voting started for Night by Alice.", notice.Text, StringComparison.Ordinal);
    }

    // ----- Length -----------------------------------------------------------------------------

    [Fact]
    public void The_vote_lasts_as_long_as_the_command_says()
    {
        VoteService service = Service(duration: TimeSpan.FromMinutes(2));
        service.Start(Alice, "Alice", "Night");
        service.Cast(Bob, true);

        After(119);
        Assert.Null(service.Tick(now));
        After(120);
        Assert.NotNull(service.Tick(now));
    }

    [Theory]
    [InlineData(90, 90)]
    [InlineData(5, 5)]
    [InlineData(1, 5)]
    [InlineData(0, 5)]
    public void A_command_without_a_length_uses_the_vote_length_setting_but_never_under_five_seconds(
        int setting,
        int expected
    )
    {
        fallbackSeconds = setting;
        VoteService service = Service(duration: null);
        service.Start(Alice, "Alice", "Night");

        After(expected - 1);
        Assert.Null(service.Tick(now));
        After(expected);
        Assert.NotNull(service.Tick(now));
    }

    // ----- Retracting and the automatic cancel ------------------------------------------------

    [Fact]
    public void A_no_takes_a_yes_back_and_a_no_without_a_yes_says_there_is_nothing_to_retract()
    {
        VoteService service = Service();
        service.Start(Alice, "Alice", "Night");
        Assert.Equal("Your vote has already been submitted.", service.Cast(Alice, true));
        Assert.Equal("Your vote has been submitted.", service.Cast(Bob, true));

        Assert.Equal("Your vote has been retracted.", service.Cast(Bob, false));
        Assert.Equal("You have not voted yes, so there is nothing to retract.", service.Cast(Bob, false));
        Assert.Equal("You have not voted yes, so there is nothing to retract.", service.Cast(Carol, false));

        After(60);
        VoteOutcome outcome = service.Tick(now)!.Value;
        Assert.Equal(1, outcome.Yes);
    }

    [Fact]
    public void Voting_with_no_vote_going_says_so()
    {
        VoteService service = Service();

        Assert.Equal("No vote is in progress.", service.Cast(Alice, true));
        Assert.Equal("No vote is in progress.", service.Cast(Alice, false));
    }

    [Fact]
    public void A_vote_nobody_supports_any_more_is_cancelled_on_the_next_check()
    {
        VoteService service = Service();
        service.Start(Alice, "Alice", "Night");
        Assert.Equal("Your vote has been retracted.", service.Cast(Alice, false));

        After(1);
        VoteOutcome? outcome = service.Tick(now);

        Assert.Null(outcome);
        Assert.Null(service.CurrentName);
        Assert.Equal("Vote for Night cancelled", Said()[Said().Count - 1]);
        Assert.Contains("Last result: cancelled", service.Debug(now));
        Assert.Equal(0, started);
    }

    [Fact]
    public void A_vote_goes_on_while_somebody_else_still_supports_it()
    {
        VoteService service = Service();
        service.Start(Alice, "Alice", "Night");
        service.Cast(Bob, true);
        service.Cast(Alice, false);

        After(1);
        Assert.Null(service.Tick(now));

        Assert.Equal("Night", service.CurrentName);
    }

    [Fact]
    public void An_admin_cancel_stops_the_vote_and_tells_everyone()
    {
        VoteService service = Service();
        Assert.Equal("No vote is in progress.", service.Cancel());
        service.Start(Alice, "Alice", "Night");

        Assert.Equal("Vote 'Night' cancelled.", service.Cancel());

        Assert.Null(service.CurrentName);
        Assert.Equal("Vote for Night cancelled", Said()[Said().Count - 1]);
        Assert.Equal("No vote is in progress.", service.Cast(Bob, true));
    }

    // ----- Cooldown ---------------------------------------------------------------------------

    [Fact]
    public void A_player_who_started_a_vote_waits_the_cooldown_before_starting_another()
    {
        VoteService service = Service(cooldownSeconds: 120d);
        service.Start(Alice, "Alice", "Night");
        After(60);
        service.Tick(now);

        After(61);
        Assert.Equal(
            "Cooldown active. You can start another vote in 0 minutes and 59 seconds.",
            service.Start(Alice, "Alice", "Night")
        );
        Assert.Null(service.CurrentName);

        // Another player is not held back by it.
        Assert.Equal("Vote 'Night' started.", service.Start(Bob, "Bob", "Night"));
    }

    [Fact]
    public void The_cooldown_ends_after_its_seconds()
    {
        VoteService service = Service(cooldownSeconds: 300d);
        service.Start(Alice, "Alice", "Night");
        service.Cancel();

        After(299);
        Assert.StartsWith("Cooldown active.", service.Start(Alice, "Alice", "Night"), StringComparison.Ordinal);
        After(301);
        Assert.Equal("Vote 'Night' started.", service.Start(Alice, "Alice", "Night"));
    }

    [Fact]
    public void The_cooldown_text_counts_whole_minutes_and_the_seconds_left_over()
    {
        VoteService service = Service(cooldownSeconds: 4000d);
        service.Start(Alice, "Alice", "Night");
        service.Cancel();

        After(1);

        Assert.Equal(
            "Cooldown active. You can start another vote in 66 minutes and 39 seconds.",
            service.Start(Alice, "Alice", "Night")
        );
    }

    [Fact]
    public void A_cooldown_of_zero_never_holds_a_player_back()
    {
        VoteService service = Service(cooldownSeconds: 0d);

        for (int round = 0; round < 3; round++)
        {
            Assert.Equal("Vote 'Night' started.", service.Start(Alice, "Alice", "Night"));
            service.Cancel();
        }
    }

    [Fact]
    public void A_cooldown_that_is_not_a_number_or_far_too_long_cannot_break_the_vote()
    {
        VoteService nan = Service(cooldownSeconds: double.NaN);
        Assert.Equal("Vote 'Night' started.", nan.Start(Alice, "Alice", "Night"));
        nan.Cancel();
        Assert.Equal("Vote 'Night' started.", nan.Start(Alice, "Alice", "Night"));

        VoteService huge = Service(cooldownSeconds: double.MaxValue);
        Assert.Equal("Vote 'Night' started.", huge.Start(Alice, "Alice", "Night"));
        huge.Cancel();
        Assert.StartsWith("Cooldown active.", huge.Start(Alice, "Alice", "Night"), StringComparison.Ordinal);
    }

    [Fact]
    public void An_admin_reset_clears_the_cooldowns_and_the_last_result()
    {
        VoteService service = Service(cooldownSeconds: 600d);
        service.Start(Alice, "Alice", "Night");
        service.Cancel();
        Assert.StartsWith("Cooldown active.", service.Start(Alice, "Alice", "Night"), StringComparison.Ordinal);

        Assert.Equal("Vote state reset.", service.Reset());

        Assert.Equal("Vote 'Night' started.", service.Start(Alice, "Alice", "Night"));
        Assert.Contains("Last vote: Night", service.Debug(now));
        service.Cancel();
        service.Reset();
        Assert.Contains("Last vote: (none)", service.Debug(now));
        Assert.Contains("Last result: none", service.Debug(now));
    }

    [Fact]
    public void A_reset_during_a_vote_ends_it_and_tells_everyone()
    {
        VoteService service = Service();
        service.Start(Alice, "Alice", "Night");

        service.Reset();

        Assert.Null(service.CurrentName);
        Assert.Equal("Vote for Night cancelled", Said()[Said().Count - 1]);
    }

    [Fact]
    public void A_world_change_ends_the_vote_quietly_and_keeps_the_cooldowns()
    {
        VoteService service = Service(cooldownSeconds: 600d);
        service.Start(Alice, "Alice", "Night");
        int said = messenger.Chats.Count;

        service.EndForWorldChange();

        Assert.Null(service.CurrentName);
        Assert.Equal(said, messenger.Chats.Count);
        Assert.Equal("No vote is in progress.", service.Cast(Bob, true));
        Assert.Contains("Last result: cancelled", service.Debug(now));
        After(60);
        Assert.Null(service.Tick(now));
        Assert.StartsWith("Cooldown active.", service.Start(Alice, "Alice", "Night"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_world_change_with_no_vote_going_changes_nothing()
    {
        VoteService service = Service();

        service.EndForWorldChange();

        Assert.Contains("Last result: none", service.Debug(now));
    }

    // ----- The countdown ----------------------------------------------------------------------

    private List<string> Countdown(VoteService service, int length)
    {
        List<string> lines = new List<string>();
        for (int second = 1; second < length; second++)
        {
            int before = messenger.Chats.Count;
            After(second);
            Assert.Null(service.Tick(now));
            for (int i = before; i < messenger.Chats.Count; i++)
                lines.Add(messenger.Chats[i].Text);
        }

        return lines;
    }

    [Fact]
    public void The_countdown_says_each_minute_and_each_of_the_last_ten_seconds()
    {
        VoteService service = Service(duration: TimeSpan.FromSeconds(125));
        service.Start(Alice, "Alice", "Night");

        List<string> lines = Countdown(service, 125);

        List<string> expected = new List<string>
        {
            "Voting for Night ends in 2 minutes.",
            "Voting for Night ends in 1 minute.",
        };
        for (int seconds = 10; seconds >= 1; seconds--)
            expected.Add("Voting for Night ends in " + seconds + " second" + (seconds == 1 ? "" : "s") + ".");
        Assert.Equal(expected, lines);
    }

    [Fact]
    public void The_countdown_does_not_repeat_the_length_the_start_notice_gave()
    {
        VoteService service = Service(duration: TimeSpan.FromSeconds(60));
        service.Start(Alice, "Alice", "Night");

        List<string> lines = Countdown(service, 60);

        Assert.DoesNotContain(lines, line => SharedText.ContainsOrdinal(line, "minute"));
        Assert.Equal("Voting for Night ends in 10 seconds.", lines[0]);
        Assert.Equal(10, lines.Count);
    }

    [Fact]
    public void A_late_check_says_the_nearest_second_it_reached_and_does_not_go_back()
    {
        VoteService service = Service(duration: TimeSpan.FromSeconds(30));
        service.Start(Alice, "Alice", "Night");

        After(18);
        service.Tick(now);
        After(22);
        service.Tick(now);
        After(27);
        service.Tick(now);
        After(28);
        service.Tick(now);

        Assert.Equal(
            new[]
            {
                "Voting for Night ends in 8 seconds.",
                "Voting for Night ends in 3 seconds.",
                "Voting for Night ends in 2 seconds.",
            },
            Said().Where(line => line.StartsWith("Voting for", StringComparison.Ordinal)).ToArray()
        );
    }

    [Fact]
    public void The_debug_lines_show_the_votes_against_the_players_online()
    {
        VoteService service = Service();
        service.Start(Alice, "Alice", "Night");

        string[] lines = service.Debug(now);

        Assert.Equal("Voting state:", lines[0]);
        Assert.Equal("Current vote: Night", lines[1]);
        Assert.StartsWith("Ends at: " + Start.AddSeconds(60).ToString("O", System.Globalization.CultureInfo.InvariantCulture), lines[2], StringComparison.Ordinal);
        Assert.Equal("Votes: 1 yes of 4 online (25% yes)", lines[3]);
        Assert.Equal("Last vote: Night", lines[4]);
        Assert.Equal("Last result: in progress", lines[5]);
    }
}

/// <summary>
/// The vote commands through the host dispatcher, with a real executor that has no game behind it:
/// the vote length, ratio and cooldown come from the auto command, and the console cannot vote.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class VoteCommandsTests : IDisposable
{
    private readonly CommandHarness harness = new CommandHarness(typeof(AutoCommandsModule));
    private readonly FakePlayerMessenger messenger = new FakePlayerMessenger();
    private readonly CapturingLogger log = new CapturingLogger();
    private AutoCommandExecutor? executor;

    public VoteCommandsTests()
    {
        EssentialsPorts.Messenger = messenger;
        EssentialsPorts.Log = () => log;
        EssentialsPorts.AutoCommands = () => executor;

        StepDirector.Clear();
        WorldSession.End();
        WorldSession.Begin();
        StepDirector.ErrorHandler = (_, _) => { };
    }

    public void Dispose()
    {
        executor?.Dispose();
        StepDirector.Clear();
        WorldSession.End();
        harness.Dispose();
    }

    private string? Reply(PluginSdk.Commands.CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private static AutoCommand Night(float ratio = 0.5f, string interval = "00:02:00", double cooldown = 300d) =>
        new AutoCommand
        {
            Name = "Night",
            Trigger = AutoTrigger.Vote,
            TriggerRatio = ratio,
            Interval = interval,
            TriggerCount = cooldown,
            Steps = [new CommandStep { Action = StepAction.None }],
        };

    private DateTime clockNow = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private void UseVote(AutoCommand command, bool enabled = true)
    {
        PluginConfig configuration = new PluginConfig { AutoCommands = [command], Enabled = enabled };
        harness.Config = configuration;
        harness.Players.AddOnline(Callers.AdminSteamId, 101, "Boss");
        harness.Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob");
        harness.Players.AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester");
        executor = new AutoCommandExecutor(configuration, log, () => clockNow);
        StepDirector.StepExecutor = _ => { };
    }

    [Fact]
    public void A_vote_runs_its_course_while_the_triggers_are_disabled()
    {
        UseVote(Night(ratio: 0f, interval: "00:00:05"), enabled: false);
        executor!.Update();
        Assert.Equal("Vote 'Night' started.", Reply(Callers.Admin, "!ess vote Night"));

        clockNow = clockNow.AddSeconds(6);
        executor.Update();

        Assert.Contains(
            messenger.Chats,
            chat => chat.Text.StartsWith("Vote for Night is successful", StringComparison.Ordinal)
        );
        Assert.Equal("No vote is in progress.", Reply(Callers.Admin, "!ess vote yes"));
    }

    private string? LastChat() => messenger.Chats[messenger.Chats.Count - 1].Text;

    [Fact]
    public void A_passed_vote_starts_its_command()
    {
        UseVote(Night(ratio: 0f, interval: "00:00:05"), enabled: false);
        executor!.Update();
        Reply(Callers.Admin, "!ess vote Night");

        clockNow = clockNow.AddSeconds(6);
        executor.Update();

        Assert.Equal("Night", Assert.Single(StepDirector.SnapshotDetails()).Source);
        Assert.StartsWith("Vote for Night is successful", LastChat(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_cancelled_while_players_vote_on_it_does_not_run_when_the_vote_passes()
    {
        UseVote(Night(ratio: 0f, interval: "00:00:05"), enabled: false);
        executor!.Update();
        Reply(Callers.Admin, "!ess vote Night");

        Assert.Equal("No running auto command named 'Night'.", Reply(Callers.Admin, "!ess admin cancelauto Night"));
        clockNow = clockNow.AddSeconds(6);
        executor.Update();

        Assert.Empty(StepDirector.SnapshotDetails());
        Assert.StartsWith("Vote for Night passed, but it could not be started", LastChat(), StringComparison.Ordinal);
        Assert.DoesNotContain(messenger.Chats, chat => SharedText.ContainsOrdinal(chat.Text, "successful"));
        Assert.Contains(
            log.Entries,
            entry => entry.Level == CapturingLogger.WarningLevel
                && SharedText.ContainsOrdinal(entry.Message, "passed, but it could not be started")
        );
        Assert.Contains("Last result: failed", executor.DescribeVoteDebug());
    }

    [Fact]
    public void A_command_edited_to_another_trigger_during_its_vote_does_not_run_when_the_vote_passes()
    {
        UseVote(Night(ratio: 0f, interval: "00:00:05"), enabled: false);
        executor!.Update();
        Reply(Callers.Admin, "!ess vote Night");

        // The id was assigned when the vote started; keeping it keeps the same command.
        AutoCommand night = harness.Config!.AutoCommands[0];
        harness.Config.AutoCommands[0] = night with { Trigger = AutoTrigger.Disabled };
        executor.Snapshot();
        clockNow = clockNow.AddSeconds(6);
        executor.Update();

        Assert.Empty(StepDirector.SnapshotDetails());
        Assert.StartsWith("Vote for Night passed, but it could not be started", LastChat(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_edited_to_have_a_problem_during_its_vote_does_not_run_when_the_vote_passes()
    {
        UseVote(Night(ratio: 0f, interval: "00:00:05"), enabled: false);
        executor!.Update();
        Reply(Callers.Admin, "!ess vote Night");

        AutoCommand night = harness.Config!.AutoCommands[0];
        harness.Config.AutoCommands[0] = night with { Steps = new List<CommandStep>() };
        executor.Snapshot();
        clockNow = clockNow.AddSeconds(6);
        executor.Update();

        Assert.Empty(StepDirector.SnapshotDetails());
        Assert.StartsWith("Vote for Night passed, but it could not be started", LastChat(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_vote_whose_countdown_throws_is_reported_and_ended()
    {
        UseVote(Night(ratio: 0f, interval: "00:00:30"), enabled: false);
        executor!.Update();
        Reply(Callers.Admin, "!ess vote Night");

        EssentialsPorts.Messenger = new ThrowingMessenger();
        clockNow = clockNow.AddSeconds(25);
        executor.Update();
        EssentialsPorts.Messenger = messenger;

        CapturingLogger.Entry entry = Assert.Single(log.Entries, candidate => candidate.Level == CapturingLogger.ErrorLevel);
        Assert.Equal("Auto command vote", entry.Data[0]);
        Assert.Equal("No vote is in progress.", Reply(Callers.Admin, "!ess vote yes"));
        Assert.Contains("Last result: error", executor.DescribeVoteDebug());
    }

    private sealed class ThrowingMessenger : IPlayerMessenger
    {
        public void SendChat(long identityId, string text, string author, string font) =>
            throw new InvalidOperationException("chat is down");

        public void ShowNotification(string text, int durationMs, string font, long identityId) { }

        public bool ShowMissionScreen(long identityId, string title, string objective, string body) => false;
    }

    [Fact]
    public void A_vote_ends_when_the_world_unloads()
    {
        UseVote(Night(), enabled: false);
        executor!.Update();
        Reply(Callers.Admin, "!ess vote Night");

        WorldSession.End();
        executor.Update();

        Assert.Equal("No vote is in progress.", Reply(Callers.None, "!ess vote yes"));
        Assert.Contains("Last result: cancelled", executor.DescribeVoteDebug());
    }

    [Fact]
    public void A_player_starts_a_vote_with_their_own_yes_and_everyone_is_told()
    {
        UseVote(Night());

        string? text = Reply(Callers.Admin, "!ess vote night");

        Assert.Equal("Vote 'Night' started.", text);
        Assert.Contains(
            messenger.Chats,
            chat => chat.Text.StartsWith("Vote started: Night by Boss.", StringComparison.Ordinal)
                && chat.Text.EndsWith("(120s).", StringComparison.Ordinal)
        );
        Assert.Equal(15000, Assert.Single(messenger.Notifications).DurationMs);
        Assert.Equal("Your vote has already been submitted.", Reply(Callers.Admin, "!ess vote yes"));
    }

    [Fact]
    public void Another_player_votes_yes_and_takes_it_back_with_no()
    {
        UseVote(Night());
        Reply(Callers.Admin, "!ess vote Night");

        Assert.Equal("Your vote has been submitted.", Reply(Callers.None, "!ess vote yes"));
        Assert.Equal("Your vote has been retracted.", Reply(Callers.None, "!ess vote no"));
        Assert.Equal(
            "You have not voted yes, so there is nothing to retract.",
            Reply(Callers.None, "!ess vote no")
        );
        Assert.Equal("A vote is already in progress.", Reply(Callers.None, "!ess vote Night"));
    }

    [Fact]
    public void The_cooldown_of_the_command_holds_the_starter_back_after_a_cancel()
    {
        UseVote(Night(cooldown: 300d));
        Reply(Callers.Admin, "!ess vote Night");
        Assert.Equal("Vote 'Night' cancelled.", Reply(Callers.Admin, "!ess admin vote cancel"));

        Assert.StartsWith("Cooldown active.", Reply(Callers.Admin, "!ess vote Night"), StringComparison.Ordinal);
        Assert.Equal("Vote 'Night' started.", Reply(Callers.None, "!ess vote Night"));
        Assert.Equal("Vote state reset.", Reply(Callers.Admin, "!ess admin vote reset"));
        Assert.Equal("Vote 'Night' started.", Reply(Callers.Admin, "!ess vote Night"));
    }

    [Fact]
    public void A_vote_command_with_a_problem_is_refused_with_the_problem()
    {
        UseVote(Night(ratio: 2f));

        Assert.Equal(
            "Vote 'Night' cannot start: vote ratio must be a number from 0 to 1.",
            Reply(Callers.Admin, "!ess vote Night")
        );

        AutoCommand badTime = Night();
        badTime.Interval = "two minutes";
        executor?.Dispose();
        UseVote(badTime);
        Assert.Equal(
            "Vote 'Night' cannot start: interval is not a time.",
            Reply(Callers.Admin, "!ess vote Night")
        );
    }

    [Fact]
    public void A_blank_interval_gives_the_vote_length_setting()
    {
        UseVote(Night(interval: ""));
        harness.Config!.VoteDurationSeconds = 90;

        Reply(Callers.Admin, "!ess vote Night");

        Assert.Contains(messenger.Chats, chat => chat.Text.EndsWith("(90s).", StringComparison.Ordinal));
    }

    [Fact]
    public void The_console_cannot_start_or_cast_a_vote()
    {
        UseVote(Night());

        Assert.Equal("This is an in-game command.", Reply(Callers.Console, "!ess vote Night"));
        Assert.Equal("This is an in-game command.", Reply(Callers.Console, "!ess vote yes"));
        Assert.Equal("This is an in-game command.", Reply(Callers.Console, "!ess vote no"));
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void Admin_cancel_tells_everyone_in_chat()
    {
        UseVote(Night());
        Reply(Callers.Admin, "!ess vote Night");

        Reply(Callers.Admin, "!ess admin vote cancel");

        Assert.Equal("Vote for Night cancelled", messenger.Chats[messenger.Chats.Count - 1].Text);
    }

    [Fact]
    public void Debug_counts_the_players_online_through_the_player_port()
    {
        UseVote(Night());
        Reply(Callers.Admin, "!ess vote Night");

        string?[] lines = harness.Run(Callers.Admin, "!ess admin vote debug").Select(reply => reply.Text).ToArray();

        Assert.Equal("Current vote: Night", lines[1]);
        Assert.Equal("Votes: 1 yes of 3 online (33.33% yes)", lines[3]);
    }
}
