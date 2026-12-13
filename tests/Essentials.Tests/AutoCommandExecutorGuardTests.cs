using System;
using System.Collections.Generic;
using System.Linq;
using Essentials.Tests.Fakes;
using ServerPlugin.Features.Automation;
using Shared.Config;
using Shared.Core;
using Shared.Logging;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What the executor does around the commands' own logic: one command that throws does not stop the
/// others, its failure is logged once a minute with a count, and the game facts a trigger needs are
/// the only ones sampled. The runtimes are updated with facts handed in, so no game is involved.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class AutoCommandExecutorGuardTests : IDisposable
{
    private static readonly TriggerFacts Facts = new TriggerFacts(0, 0, 1);

    private readonly FlakyLogger log = new FlakyLogger("'Broken'");
    private readonly List<string> executed = new List<string>();
    private DateTime now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private AutoCommandExecutor? executor;

    public AutoCommandExecutorGuardTests()
    {
        StepDirector.Clear();
        WorldSession.End();
        WorldSession.Begin();
    }

    public void Dispose()
    {
        executor?.Dispose();
        StepDirector.Clear();
        WorldSession.End();
    }

    private static CommandStep Say(string line) =>
        new CommandStep { Action = StepAction.Command, Command = line };

    private static AutoCommand Broken(string interval) =>
        new AutoCommand
        {
            Id = "broken",
            Name = "Broken",
            Trigger = AutoTrigger.Timed,
            Interval = interval,
            Steps = [Say("!broken")],
        };

    private static AutoCommand Good() =>
        new AutoCommand
        {
            Id = "good",
            Name = "Good",
            Trigger = AutoTrigger.OnStart,
            Steps = [Say("!good")],
        };

    private AutoCommandExecutor Create(PluginConfig config)
    {
        executor = new AutoCommandExecutor(config, log, () => now);
        StepDirector.StepExecutor = step => executed.Add(step.Command);
        executor.Snapshot();
        return executor;
    }

    private List<CapturingLogger.Entry> Errors() =>
        log.Inner.Entries.Where(entry => entry.Level == CapturingLogger.ErrorLevel).ToList();

    [Fact]
    public void A_command_that_throws_is_reported_and_the_others_still_update()
    {
        AutoCommandExecutor created = Create(
            new PluginConfig { AutoCommands = [Broken("soon"), Good()] }
        );

        created.UpdateRuntimes(Facts);
        StepDirector.Update();
        StepDirector.Update();

        Assert.Equal(new[] { "!good" }, executed);
        CapturingLogger.Entry error = Assert.Single(Errors());
        Assert.Equal("Auto command 'Broken'", error.Data[0]);
        Assert.Equal("log is down", error.Exception?.Message);
    }

    [Fact]
    public void A_command_that_keeps_throwing_is_reported_once_a_minute_with_the_count()
    {
        PluginConfig config = new PluginConfig { AutoCommands = [Broken("soon"), Good()] };
        AutoCommandExecutor created = Create(config);
        string[] intervals = { "soon", "00:00:00" };

        // Each interval is a different problem, so the command says it again and throws again.
        for (int second = 0; second < 5; second++)
        {
            config.AutoCommands[0] = Broken(intervals[second % 2]);
            created.Snapshot();
            created.UpdateRuntimes(Facts);
            now = now.AddSeconds(1);
        }

        Assert.Single(Errors());

        now = now.AddSeconds(60);
        config.AutoCommands[0] = Broken("00:00:00");
        created.Snapshot();
        created.UpdateRuntimes(Facts);

        List<CapturingLogger.Entry> errors = Errors();
        Assert.Equal(2, errors.Count);
        Assert.Equal("Auto command 'Broken'", errors[1].Data[0]);
        Assert.Equal(4, errors[1].Data[1]);
    }

    [Fact]
    public void A_command_that_threw_is_updated_again_on_the_next_second()
    {
        PluginConfig config = new PluginConfig { AutoCommands = [Broken("soon")] };
        AutoCommandExecutor created = Create(config);
        created.UpdateRuntimes(Facts);
        Assert.Single(Errors());

        config.AutoCommands[0] = Broken("01:00:00");
        created.Snapshot();
        created.UpdateRuntimes(Facts);

        AutoCommandInfo info = Assert.Single(created.Snapshot().Commands);
        Assert.Null(info.Problem);
        Assert.NotNull(info.NextRunUtc);
        Assert.Single(Errors());
    }

    [Theory]
    [InlineData(AutoTrigger.Disabled, false, false)]
    [InlineData(AutoTrigger.OnStart, false, false)]
    [InlineData(AutoTrigger.Timed, false, false)]
    [InlineData(AutoTrigger.Scheduled, false, false)]
    [InlineData(AutoTrigger.Vote, false, false)]
    [InlineData(AutoTrigger.SimSpeed, false, false)]
    [InlineData(AutoTrigger.PlayerCount, true, false)]
    [InlineData(AutoTrigger.GridCount, false, true)]
    public void Only_the_counts_a_command_reads_are_needed(AutoTrigger trigger, bool players, bool grids)
    {
        AutoCommand command = Good();
        command.Trigger = trigger;
        AutoCommandExecutor created = Create(new PluginConfig { AutoCommands = [command] });

        created.NeededFacts(out bool needPlayers, out bool needGrids);

        Assert.Equal(players, needPlayers);
        Assert.Equal(grids, needGrids);
    }

    [Fact]
    public void Nothing_is_needed_without_commands_and_both_counts_when_both_are_read()
    {
        AutoCommandExecutor none = Create(new PluginConfig { AutoCommands = [] });
        none.NeededFacts(out bool players, out bool grids);
        Assert.False(players);
        Assert.False(grids);
        none.Dispose();

        AutoCommand playerCount = Good();
        playerCount.Trigger = AutoTrigger.PlayerCount;
        AutoCommand gridCount = Good();
        gridCount.Id = "grids";
        gridCount.Trigger = AutoTrigger.GridCount;
        AutoCommandExecutor both = Create(new PluginConfig { AutoCommands = [playerCount, gridCount] });
        both.NeededFacts(out players, out grids);
        Assert.True(players);
        Assert.True(grids);
    }

    /// <summary>A logger whose Info throws for a message that mentions a name, as a failing command would.</summary>
    private sealed class FlakyLogger : IPluginLogger
    {
        private readonly string fails;

        public FlakyLogger(string fails)
        {
            this.fails = fails;
        }

        public CapturingLogger Inner { get; } = new CapturingLogger();

        public bool IsTraceEnabled => true;
        public bool IsDebugEnabled => true;
        public bool IsInfoEnabled => true;
        public bool IsWarningEnabled => true;
        public bool IsErrorEnabled => true;
        public bool IsCriticalEnabled => true;

        public void Trace(Exception ex, string message, params object[] data) => Inner.Trace(ex, message, data);

        public void Debug(Exception ex, string message, params object[] data) => Inner.Debug(ex, message, data);

        public void Info(Exception ex, string message, params object[] data) => Inner.Info(ex, message, data);

        public void Warning(Exception ex, string message, params object[] data) =>
            Inner.Warning(ex, message, data);

        public void Error(Exception ex, string message, params object[] data) => Inner.Error(ex, message, data);

        public void Critical(Exception ex, string message, params object[] data) =>
            Inner.Critical(ex, message, data);

        public void Trace(string message, params object[] data) => Inner.Trace(message, data);

        public void Debug(string message, params object[] data) => Inner.Debug(message, data);

        public void Info(string message, params object[] data)
        {
            if (SharedText.ContainsOrdinal(message, fails))
                throw new InvalidOperationException("log is down");

            Inner.Info(message, data);
        }

        public void Warning(string message, params object[] data) => Inner.Warning(message, data);

        public void Error(string message, params object[] data) => Inner.Error(message, data);

        public void Critical(string message, params object[] data) => Inner.Critical(message, data);
    }
}
