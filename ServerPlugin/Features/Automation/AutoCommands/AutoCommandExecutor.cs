using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PluginSdk;
using PluginSdk.Commands;
using Sandbox;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Core;
using Shared.Logging;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

/// <summary>
/// Reads <see cref="PluginConfig.AutoCommands"/>, keeps one
/// <see cref="AutoCommandRuntime"/> per configured command, and feeds the game
/// facts to their trigger evaluation once a second. The runs themselves and their
/// shell waits belong to <see cref="StepDirector"/>; this class only owns config,
/// triggers, votes and the step actions.
/// </summary>
public sealed class AutoCommandExecutor : IDisposable
{
    private readonly PluginConfig config;
    private readonly IPluginLogger log;
    private readonly Func<DateTime> clock;
    private readonly CommandDispatcher dispatcher;
    private readonly HashSet<string> ownRoots;
    private readonly AutoCommandResponder responder;
    private readonly VoteService votes;

    private readonly CommandCaller serverCaller = new CommandCaller(
        0UL,
        0L,
        "Server",
        MyPromoteLevel.Owner,
        isConsole: true
    );

    private readonly Dictionary<string, AutoCommandRuntime> runtimes = new Dictionary<
        string,
        AutoCommandRuntime
    >(StringComparer.Ordinal);

    private readonly HashSet<string> currentIds = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<string> removedIds = new List<string>();
    private readonly List<AutoCommandRuntime> updating = new List<AutoCommandRuntime>();
    private readonly FeatureGuard guard;
    private readonly Action runTriggers;
    private readonly Action<AutoCommandRuntime> updateRuntime;
    private readonly Action<DateTime> tickVote;
    private TriggerFacts facts;
    private const string TriggersFeature = "Auto command triggers";
    private const string VoteFeature = "Auto command vote";
    private static readonly char[] ColorSeparators = { ' ', ',', ';' };
    private List<AutoCommand> runtimeSource;

    // On a managed cluster: the settings' list, and its copy that carries the generated ids
    private List<AutoCommand> managedSource;
    private List<AutoCommand> managedCommands;
    private DateTime lastEvaluation = DateTime.MinValue;
    private int worldGeneration = -1;
    private bool sessionStarted;
    private static readonly List<AutoCommand> NoCommands = new List<AutoCommand>();

    /// <param name="config">The plugin configuration.</param>
    /// <param name="log">The plugin logger.</param>
    /// <param name="clock">The current time, or null for the system clock.</param>
    public AutoCommandExecutor(PluginConfig config, IPluginLogger log, Func<DateTime> clock = null)
    {
        this.config = config;
        this.log = log;
        this.clock = clock ?? (() => DateTime.UtcNow);

        guard = new FeatureGuard(log, this.clock);
        runTriggers = RunTriggers;
        updateRuntime = runtime => runtime.Update(facts);
        tickVote = TickVote;
        responder = new AutoCommandResponder(log);

        CommandRegistry registry = new CommandRegistry();
        registry.RegisterAssembly(typeof(EssentialsCommandModule).Assembly);
        dispatcher = new CommandDispatcher(registry, (message, ex) => log.Error(ex, message));
        ownRoots = new HashSet<string>(
            registry.Prefixes.Select(prefix => prefix.TrimStart('!')),
            StringComparer.OrdinalIgnoreCase
        );

        StepDirector.StepExecutor = ExecuteStep;
        StepDirector.ErrorHandler = (error, message) => log.Error(error, message);

        votes = new VoteService(
            this.clock,
            () => config.VoteDurationSeconds,
            () => EssentialsPorts.Players.OnlinePlayers().Count,
            () => EssentialsPorts.Messenger,
            ResolveVoteTarget
        );
    }

    internal IPluginLogger Log => log;

    public void Dispose()
    {
        foreach (AutoCommandRuntime runtime in runtimes.Values)
            runtime.Cancel();
        runtimes.Clear();
        StepDirector.Clear();
        StepDirector.StepExecutor = null;
    }

    public string RestartSequenceName => config.OnRestartSequence ?? "";

    public string ShutdownSequenceName => config.OnShutdownSequence ?? "";

    /// <summary>Called every simulation frame from the plugin update loop.</summary>
    public void Update()
    {
        if (config == null)
            return;

        StepDirector.Update();

        if (worldGeneration != WorldSession.Current)
        {
            worldGeneration = WorldSession.Current;
            StepDirector.DropOtherWorlds();
            foreach (AutoCommandRuntime runtime in runtimes.Values)
                runtime.ResetWorld();
            votes.EndForWorldChange();
            sessionStarted = false;
            lastEvaluation = DateTime.MinValue;
        }

        if (!WorldSession.IsLoaded)
            return;

        DateTime now = clock();
        if ((now - lastEvaluation).TotalSeconds < 1.0)
            return;
        lastEvaluation = now;

        // Enabled stops the triggers only. A vote is a player asking for its command, as a manual
        // run is, so it carries on while the triggers are off.
        if (config.Enabled)
            guard.Run(TriggersFeature, runTriggers);

        // A failure in the triggers does not stop the vote.
        guard.Run(VoteFeature, tickVote, now);
    }

    private void RunTriggers()
    {
        EnsureRuntimes();
        NeededFacts(out bool players, out bool grids);
        UpdateRuntimes(SampleFacts(players, grids));
        sessionStarted = true;
    }

    /// <summary>
    /// Updates every command with the facts. A command that throws is reported and does not stop the
    /// others, nor its own update a second later.
    /// </summary>
    /// <param name="sampled">The game facts of this second.</param>
    internal void UpdateRuntimes(TriggerFacts sampled)
    {
        facts = sampled;
        updating.Clear();
        updating.AddRange(runtimes.Values);
        try
        {
            foreach (AutoCommandRuntime runtime in updating)
                guard.Run(runtime.FailureName, updateRuntime, runtime);
        }
        finally
        {
            updating.Clear();
        }
    }

    /// <summary>
    /// Which game facts the commands read, so a count the game has to walk for is taken only when a
    /// command looks at it.
    /// </summary>
    /// <param name="players">True when a player count command exists.</param>
    /// <param name="grids">True when a grid count command exists.</param>
    internal void NeededFacts(out bool players, out bool grids)
    {
        players = false;
        grids = false;
        foreach (AutoCommandRuntime runtime in runtimes.Values)
        {
            AutoTrigger trigger = runtime.Config.Trigger;
            players |= trigger == AutoTrigger.PlayerCount;
            grids |= trigger == AutoTrigger.GridCount;
        }
    }

    /// <summary>
    /// Carries the vote forward and starts its command when it passed. A vote whose countdown fails
    /// is ended, so the same failure does not come back every second.
    /// </summary>
    private void TickVote(DateTime now)
    {
        try
        {
            VoteOutcome? outcome = votes.Tick(now);
            if (outcome is { Passed: true, Started: false } rejected)
                log.Warning("Vote for auto command '{0}' passed, but it could not be started", rejected.Name);
        }
        catch
        {
            votes.EndAfterError();
            throw;
        }
    }

    // ----- Configuration / runtimes --------------------------------------

    private void EnsureRuntimes()
    {
        List<AutoCommand> commands = config.AutoCommands ?? NoCommands;
        if (PersistentConfig.ChangeRefusal != null)
            commands = WithIds(commands);
        else if (AssignMissingIds(commands))
            config.NotifyChanged(nameof(PluginConfig.AutoCommands));

        if (ReferenceEquals(runtimeSource, commands) && runtimes.Count == commands.Count)
            SyncRuntimes(commands);
        else
            RebuildRuntimes(commands);
    }

    /// <summary>The same list as before: give each runtime its command and drop the ones that are gone.</summary>
    private void SyncRuntimes(List<AutoCommand> commands)
    {
        currentIds.Clear();
        foreach (AutoCommand command in commands)
        {
            currentIds.Add(command.Id);
            if (runtimes.TryGetValue(command.Id, out AutoCommandRuntime runtime))
                runtime.UpdateConfig(command);
        }

        removedIds.Clear();
        foreach (string id in runtimes.Keys)
        {
            if (!currentIds.Contains(id))
                removedIds.Add(id);
        }

        foreach (string id in removedIds)
        {
            runtimes[id].Cancel();
            runtimes.Remove(id);
        }
    }

    /// <summary>The list was replaced or resized: build the runtimes again, keeping the ones that still match.</summary>
    private void RebuildRuntimes(List<AutoCommand> commands)
    {
        Dictionary<string, AutoCommandRuntime> next = new Dictionary<
            string,
            AutoCommandRuntime
        >(StringComparer.Ordinal);

        foreach (AutoCommand command in commands)
        {
            if (runtimes.TryGetValue(command.Id, out AutoCommandRuntime existing))
            {
                existing.UpdateConfig(command);
                next[command.Id] = existing;
            }
            else
            {
                next[command.Id] = new AutoCommandRuntime(
                    command.Id,
                    command,
                    clock,
                    message => log.Info(message),
                    sessionStarted
                );
            }
        }

        foreach (KeyValuePair<string, AutoCommandRuntime> pair in runtimes)
        {
            if (!next.ContainsKey(pair.Key))
                pair.Value.Cancel();
        }

        runtimes.Clear();
        foreach (KeyValuePair<string, AutoCommandRuntime> pair in next)
            runtimes[pair.Key] = pair.Value;

        runtimeSource = commands;
    }

    /// <summary>
    /// The commands with their missing ids generated in a copy. A managed cluster closes a node whose
    /// settings differ from the ones it gave it, so the ids must not get into the settings.
    /// </summary>
    private List<AutoCommand> WithIds(List<AutoCommand> commands)
    {
        if (!ReferenceEquals(managedSource, commands))
        {
            managedCommands = new List<AutoCommand>(commands);
            AssignMissingIds(managedCommands);
            managedSource = commands;
        }

        return managedCommands;
    }

    private static bool AssignMissingIds(List<AutoCommand> commands)
    {
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        bool changed = false;

        for (int i = 0; i < commands.Count; i++)
        {
            AutoCommand command = commands[i];
            if (string.IsNullOrWhiteSpace(command.Id) || !seen.Add(command.Id))
            {
                command.Id = Guid.NewGuid().ToString("N");
                seen.Add(command.Id);
                commands[i] = command;
                changed = true;
            }
        }

        return changed;
    }

    private TriggerFacts SampleFacts(bool players, bool grids) =>
        new TriggerFacts(
            players ? Utilities.GetOnlinePlayerCount() : 0,
            grids ? MyEntities.GetEntities().OfType<MyCubeGrid>().Count() : 0,
            Math.Min(Sync.ServerSimulationRatio, 1.0)
        );

    private AutoCommandRuntime FindRuntime(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        EnsureRuntimes();
        foreach (AutoCommandRuntime runtime in runtimes.Values)
        {
            if (string.Equals(runtime.Name, name, StringComparison.OrdinalIgnoreCase))
                return runtime;
        }

        return null;
    }

    // ----- Manual control -------------------------------------------------

    /// <summary>Whether the named command has a run going.</summary>
    public bool IsRunning(string name) => FindRuntime(name)?.RunningCount > 0;

    /// <summary>
    /// Starts the auto command with the given name, regardless of trigger. Another run of it may
    /// already be going: a command may have several runs at once, up to its limit of eight.
    /// </summary>
    public bool RunByName(string name) => RunNamed(name, out _) == RunOutcome.Started;

    /// <summary>Starts the named command like <see cref="RunByName"/> and says why it did not start.</summary>
    /// <param name="name">The auto command name.</param>
    /// <param name="problem">For a command that cannot start because of its settings, what is wrong.</param>
    internal RunOutcome RunNamed(string name, out string problem)
    {
        problem = null;
        AutoCommandRuntime runtime = FindRuntime(name);
        if (runtime == null)
            return RunOutcome.NotFound;

        RunOutcome outcome = runtime.StartManual("runauto");
        if (outcome == RunOutcome.BadTime)
            problem = AutoCommandRules.DelayProblem(runtime.Config);
        return outcome;
    }

    /// <summary>
    /// Starts a restart or shutdown sequence unless it is running already: a second request while
    /// the countdown runs does not start a second countdown. False when it did not start.
    /// </summary>
    /// <param name="name">The sequence name.</param>
    internal bool RunSequence(string name) => !IsRunning(name) && RunByName(name);

    /// <summary>Cancels running instances of the named auto command. Returns how many were cancelled.</summary>
    public int CancelByName(string name)
    {
        AutoCommandRuntime runtime = FindRuntime(name);
        if (runtime == null)
            return 0;

        int count = runtime.RunningCount;
        runtime.Cancel();
        return count;
    }

    /// <summary>Cancels one running auto command by 1-based list index.</summary>
    public bool CancelByIndex(int index, out string name)
    {
        name = null;
        List<StepDirector.RunInfo> runs = StepDirector.SnapshotDetails();
        if (index < 1 || index > runs.Count)
            return false;

        StepDirector.RunInfo run = runs[index - 1];
        name = string.IsNullOrEmpty(run.Source) ? "(unnamed)" : run.Source;
        StepDirector.Stop(run.Handle);
        return true;
    }

    // ----- Observation ----------------------------------------------------

    /// <summary>The one snapshot every surface renders.</summary>
    public SchedulerSnapshot Snapshot()
    {
        EnsureRuntimes();
        SchedulerSnapshot snapshot = new SchedulerSnapshot();
        List<StepDirector.RunInfo> runs = StepDirector.SnapshotDetails();

        foreach (AutoCommandRuntime runtime in runtimes.Values.OrderBy(rt => rt.Name, StringComparer.OrdinalIgnoreCase))
        {
            snapshot.Commands.Add(
                new AutoCommandInfo
                {
                    Id = runtime.Id,
                    Name = string.IsNullOrEmpty(runtime.Name) ? "(unnamed)" : runtime.Name,
                    Trigger = runtime.Config.Trigger.ToString(),
                    StepCount = runtime.Config.Steps?.Count ?? 0,
                    RunningCount = runs.Count(run => ReferenceEquals(run.Owner, runtime)),
                    NextRunUtc = runtime.NextRunUtc,
                    LastRunUtc = runtime.LastRunUtc,
                    Problem = runtime.Problem,
                }
            );
        }

        foreach (StepDirector.RunInfo run in runs)
        {
            snapshot.Runs.Add(
                new AutoRunInfo
                {
                    Name = string.IsNullOrEmpty(run.Source) ? "(unnamed)" : run.Source,
                    Step = run.StepIndex,
                    StepCount = run.StepCount,
                    Waiting = run.Waiting,
                    LastStepUtc = run.LastStepUtc,
                }
            );
        }

        return snapshot;
    }

    /// <summary>Human-readable listing of configured and running auto commands.</summary>
    public List<string> Describe()
    {
        SchedulerSnapshot snapshot = Snapshot();
        List<string> lines = new List<string>
        {
            $"Auto commands: {snapshot.Commands.Count} configured, {snapshot.Runs.Count} running",
        };

        foreach (AutoCommandInfo command in snapshot.Commands)
        {
            string details = Inv($"- {command.Name} [{command.Trigger}] {command.StepCount} step(s)");
            if (command.RunningCount > 0)
                details += Inv($", running {command.RunningCount}");
            if (command.NextRunUtc is { } next)
                details += Inv($", next {next.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
            if (command.LastRunUtc is { } last)
                details += Inv($", last {last.ToLocalTime():HH:mm:ss}");
            if (!string.IsNullOrWhiteSpace(command.Problem))
                details += $", blocked: {command.Problem}";
            lines.Add(details);
        }

        if (snapshot.Runs.Count > 0)
        {
            lines.Add("Running auto commands:");
            for (int i = 0; i < snapshot.Runs.Count; i++)
            {
                AutoRunInfo run = snapshot.Runs[i];
                string state = run.Waiting ? ", waiting for shell" : "";
                lines.Add(
                    Inv($"{i + 1}. {run.Name} (step {run.Step + 1}/{run.StepCount}{state})")
                );
            }
        }

        return lines;
    }

    // ----- Votes ----------------------------------------------------------

    /// <summary>Starts a vote on the named vote command, with the caller's own yes in it.</summary>
    /// <param name="voterIdentityId">The identity of the player who starts it.</param>
    /// <param name="voterName">The name of that player.</param>
    /// <param name="name">The vote command name.</param>
    public string StartVote(long voterIdentityId, string voterName, string name) =>
        votes.Start(voterIdentityId, voterName, name);

    public string CastVote(long voterIdentityId, bool yes) =>
        votes.Cast(voterIdentityId, yes);

    public IEnumerable<string> DescribeVotes()
    {
        EnsureRuntimes();
        List<string> names = runtimes
            .Values.Where(runtime => runtime.Config.Trigger == AutoTrigger.Vote)
            .Select(runtime => $"- {runtime.Name}")
            .Where(line => line.Length > 2)
            .ToList();

        if (names.Count == 0)
            return new[] { "No vote commands are configured." };

        names.Insert(0, "Vote commands (start with !ess vote <name>):");
        return names;
    }

    public string CancelVote() => votes.Cancel();

    public IEnumerable<string> DescribeVoteDebug() => votes.Debug(clock());

    public string ResetVoteState() => votes.Reset();

    private VoteTarget? ResolveVoteTarget(string name)
    {
        AutoCommandRuntime runtime = FindRuntime(name);
        if (runtime == null || runtime.Config.Trigger != AutoTrigger.Vote)
            return null;

        // The Interval is how long the vote lasts; blank means the vote length setting.
        TimeSpan? duration = null;
        if (
            TimeText.TryParse(runtime.Config.Interval, out TimeSpan length)
            && length >= TimeSpan.FromSeconds(1)
        )
            duration = length;

        return new VoteTarget(
            runtime.Name,
            runtime.Config.TriggerRatio,
            generation => runtime.StartVoted(generation) == RunOutcome.Started,
            duration,
            runtime.Config.TriggerCount,
            runtime.Problem,
            runtime.RunGeneration
        );
    }

    // ----- Step actions ---------------------------------------------------

    private void ExecuteStep(AutoStep step)
    {
        if (step.Tag is CommandStep configured)
        {
            RunStepAction(configured);
            return;
        }

        Dispatch(step.Command);
    }

    /// <summary>Runs a single step's action on the game thread.</summary>
    internal void RunStepAction(CommandStep step)
    {
        switch (step.Action)
        {
            case StepAction.None:
                return;

            case StepAction.Command:
                Dispatch(step.Command);
                return;

            case StepAction.Announce:
                Announce(step.Command, step.Color);
                return;

            case StepAction.Notify:
                Notify(step.Command, step.NotifyDurationMs, step.NotifyFont, step.Color);
                return;

            case StepAction.Save:
                ServerControl.SaveWorld();
                return;

            case StepAction.ReloadConfig:
                ServerControl.ReloadConfig();
                return;

            case StepAction.Restart:
                ServerControl.SaveAndRestart();
                return;

            case StepAction.Stop:
                ServerControl.SaveAndQuit();
                return;

            case StepAction.RunAuto:
                RunAutoStep(step.Command);
                return;
        }
    }

    private void RunAutoStep(string name)
    {
        switch (RunNamed(name, out string problem))
        {
            case RunOutcome.Started:
                return;
            case RunOutcome.NotFound:
                log.Warning("Auto command step RunAuto: no auto command named '{0}'", name);
                return;
            case RunOutcome.BadTime:
                log.Warning("Auto command step RunAuto: '{0}' was not started: {1}", name, problem);
                return;
            case RunOutcome.NoSteps:
                log.Warning("Auto command step RunAuto: '{0}' has no steps", name);
                return;
            case RunOutcome.NoWorld:
                log.Warning("Auto command step RunAuto: '{0}' was not started because no world is loaded", name);
                return;
            case RunOutcome.TooManyRuns:
                log.Warning(
                    "Auto command step RunAuto: '{0}' already has the most runs it may have going",
                    name
                );
                return;
            default:
                log.Warning("Auto command step RunAuto: '{0}' could not start", name);
                return;
        }
    }

    private void Dispatch(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;

        line = line.Trim();
        if (line[0] != '!')
            line = "!" + line;

        if (dispatcher.Handle(line, serverCaller, responder))
            return;

        // A line of another plugin or of the host ("!PBLimiter ...") is run by the host, as a chat
        // command of the server would be. A line of an Essentials root is not: it was not handled above.
        if (!OwnsRoot(line) && RunOnHost(line))
            return;

        log.Warning("Auto command step: unrecognised command line '{0}'", line);
    }

    private bool OwnsRoot(string line)
    {
        string body = line.TrimStart('!');
        int end = 0;
        while (end < body.Length && !char.IsWhiteSpace(body[end]))
            end++;
        return ownRoots.Contains(body.Substring(0, end));
    }

    private bool RunOnHost(string line)
    {
        try
        {
            return ServerCommands.Execute(line, serverCaller, responder);
        }
        catch (InvalidOperationException e)
        {
            // The host has no chat command support (or none for plugins).
            log.Warning("Auto command step: '{0}' could not be run by the host: {1}", line, e.Message);
            return true;
        }
    }

    private void Announce(string text, string colorText)
    {
        if (string.IsNullOrEmpty(text))
            return;

        Color? color = ParseColor(colorText);
        if (color.HasValue)
            MyVisualScriptLogicProvider.SendChatMessageColored(
                text,
                color.Value,
                "Server",
                0L,
                MyFontEnum.White
            );
        else
            MyVisualScriptLogicProvider.SendChatMessage(text, "Server", 0L, MyFontEnum.White);
    }

    private static void Notify(
        string text,
        int durationMs,
        NotificationFont font,
        string legacyColorText
    )
    {
        if (string.IsNullOrEmpty(text))
            return;

        int duration = durationMs > 0 ? durationMs : 5000;
        MyVisualScriptLogicProvider.ShowNotificationToAll(
            text,
            duration,
            FontFor(font, legacyColorText)
        );
    }

    private static string FontFor(NotificationFont font, string legacyColorText)
    {
        switch (font)
        {
            case NotificationFont.White:
                return MyFontEnum.White;
            case NotificationFont.Red:
                return MyFontEnum.Red;
            case NotificationFont.Green:
                return MyFontEnum.Green;
            case NotificationFont.Blue:
                return MyFontEnum.Blue;
            case NotificationFont.DarkBlue:
                return MyFontEnum.DarkBlue;
            case NotificationFont.Monospace:
                return "Monospace";
        }

        if (string.IsNullOrWhiteSpace(legacyColorText))
            return MyFontEnum.White;

        switch (legacyColorText.Trim().ToLowerInvariant())
        {
            case "red":
                return MyFontEnum.Red;
            case "green":
                return MyFontEnum.Green;
            case "blue":
                return MyFontEnum.Blue;
            default:
                return MyFontEnum.White;
        }
    }

    private static Color? ParseColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = text.Trim();

        string[] parts = text.Split(ColorSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (
            parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)
            && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)
        )
            return new Color(Clamp(r), Clamp(g), Clamp(b));

        switch (text.ToLowerInvariant())
        {
            case "white":
                return Color.White;
            case "black":
                return Color.Black;
            case "red":
                return Color.Red;
            case "green":
                return Color.Green;
            case "blue":
                return Color.Blue;
            case "yellow":
                return Color.Yellow;
            case "cyan":
                return Color.Cyan;
            case "magenta":
                return Color.Magenta;
            case "orange":
                return Color.Orange;
            case "purple":
                return Color.Purple;
            case "pink":
                return Color.Pink;
            case "gray":
            case "grey":
                return Color.Gray;
            default:
                return null;
        }
    }

    private static int Clamp(int value) => Math.Max(0, Math.Min(255, value));
}
