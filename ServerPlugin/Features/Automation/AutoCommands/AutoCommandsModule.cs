using System;
using System.Collections.Generic;
using PluginSdk.Commands;
using ServerPlugin.Features.Automation;
using VRage.Game.ModAPI;
using VRageMath;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Automation;

// Admin verbs the auto-command sequences (and admins in chat) rely on, plus the
// player-facing voting commands. These resolve under the !ess prefix like the rest
// of the plugin's commands.
[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class AutoCommandsModule : EssentialsCommandModule
{
    [Command("admin say", "Broadcast a plain chat message to all players.")]
    [Permission(MyPromoteLevel.Admin)]
    public CommandReply Say(params string[] words)
    {
        string text = JoinWith(' ', words);
        return string.IsNullOrWhiteSpace(text)
            ? CommandReply.Error("Usage: !ess admin say <message>")
            : CommandReply.Announce(text).WithAuthor("Server");
    }

    [Command("admin broadcast", "Broadcast a highlighted chat message to all players.")]
    [Permission(MyPromoteLevel.Admin)]
    public CommandReply Broadcast(params string[] words)
    {
        string text = JoinWith(' ', words);
        return string.IsNullOrWhiteSpace(text)
            ? CommandReply.Error("Usage: !ess admin broadcast <message>")
            : CommandReply.Announce(text, Color.Yellow).WithAuthor("Server");
    }

    [Command("admin notify", "Show a HUD notification to all players.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Notify(string message, int durationMs = 5000, string font = "White")
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Usage: !ess admin notify <message> [durationMs] [font]";

        Messenger.ShowNotification(message, durationMs > 0 ? durationMs : 5000, font, 0L);
        return "Notification sent.";
    }

    [Command("admin save", "Save the world.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Save() => Lifecycle.SaveWorld() ? "World saved." : "No world is loaded.";

    [Command("admin reload", "Save the world and reload the dedicated server config.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Reload() =>
        Lifecycle.ReloadConfig() ? "Configuration reloaded." : "No world is loaded.";

    [Command("admin restart", "Run the configured restart sequence, or restart now with 'now'.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Restart(string mode = null)
    {
        AutoCommandExecutor executor = AutoCommands;
        bool immediate =
            Context.Caller.IsConsole
            || string.Equals(mode, "now", StringComparison.OrdinalIgnoreCase)
            || executor == null
            || string.IsNullOrWhiteSpace(executor.RestartSequenceName);

        if (!immediate && executor.RunSequence(executor.RestartSequenceName))
            return $"Restart sequence '{executor.RestartSequenceName}' started.";

        Lifecycle.SaveAndRestart();
        return "Restarting the server...";
    }

    [Command("admin stop", "Run the configured shutdown sequence, or stop now with 'now'.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Stop(string mode = null)
    {
        AutoCommandExecutor executor = AutoCommands;
        bool immediate =
            Context.Caller.IsConsole
            || string.Equals(mode, "now", StringComparison.OrdinalIgnoreCase)
            || executor == null
            || string.IsNullOrWhiteSpace(executor.ShutdownSequenceName);

        if (!immediate && executor.RunSequence(executor.ShutdownSequenceName))
            return $"Shutdown sequence '{executor.ShutdownSequenceName}' started.";

        Lifecycle.SaveAndQuit();
        return "Stopping the server...";
    }

    [Command("admin runauto", "Run a configured auto command by name.")]
    [Permission(MyPromoteLevel.Admin)]
    public string RunAuto(params string[] name)
    {
        AutoCommandExecutor executor = AutoCommands;
        string target = JoinWith(' ', name);
        if (executor == null || string.IsNullOrWhiteSpace(target))
            return "Usage: !ess admin runauto <name>";

        // Another run may be going: a command may have several runs at once, up to its limit.
        switch (executor.RunNamed(target, out string problem))
        {
            case RunOutcome.Started:
                return $"Auto command '{target}' started.";
            case RunOutcome.TooManyRuns:
                return Inv(
                    $"Auto command '{target}' already has {AutoCommandRuntime.MaxRuns} runs going."
                );
            case RunOutcome.BadTime:
                return $"Auto command '{target}' was not started: {problem}.";
            case RunOutcome.NoSteps:
                return $"Auto command '{target}' was not started: it has no steps.";
            case RunOutcome.NoWorld:
                return $"Auto command '{target}' was not started: no world is loaded.";
            case RunOutcome.NotStarted:
                return $"Auto command '{target}' was not started.";
            default:
                return $"No auto command named '{target}'.";
        }
    }

    [Command("admin cancelauto", "Cancel a running auto command by name.")]
    [Permission(MyPromoteLevel.Admin)]
    public string CancelAuto(params string[] name)
    {
        AutoCommandExecutor executor = AutoCommands;
        string target = JoinWith(' ', name);
        if (executor == null || string.IsNullOrWhiteSpace(target))
            return "Usage: !ess admin cancelauto <name>";

        int cancelled = executor.CancelByName(target);
        return cancelled > 0
            ? Inv($"Cancelled {cancelled} instance(s) of '{target}'.")
            : $"No running auto command named '{target}'.";
    }

    [Command("admin cancelautobyindex", "Cancel a running auto command by list index.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminCancelAutoByIndex(int index = 0)
    {
        AutoCommandExecutor executor = AutoCommands;
        if (executor == null)
            return "Auto commands are not available.";

        if (index < 1)
            return "Usage: !ess admin cancelautobyindex <index>";

        return executor.CancelByIndex(index, out string name)
            ? $"Auto command '{name}' cancelled."
            : Inv($"{index} is out of range.");
    }

    [Command("admin listauto", "List configured and running auto commands.")]
    [Permission(MyPromoteLevel.Admin)]
    public List<string> ListAuto() =>
        AutoCommands?.Describe() ?? new List<string> { "Auto commands are not available." };

    private const string InGameOnly = "This is an in-game command.";

    [Command("vote yes", "Vote yes on the current vote.")]
    [Permission(MyPromoteLevel.None)]
    public string VoteYes() =>
        Context.Caller.IsConsole
            ? InGameOnly
            : AutoCommands?.CastVote(Context.Caller.IdentityId, true) ?? "Voting is not available.";

    [Command("vote no", "Take back your yes vote on the current vote.")]
    [Permission(MyPromoteLevel.None)]
    public string VoteNo() =>
        Context.Caller.IsConsole
            ? InGameOnly
            : AutoCommands?.CastVote(Context.Caller.IdentityId, false) ?? "Voting is not available.";

    [Command("vote list", "List the configured vote commands.")]
    [Permission(MyPromoteLevel.None)]
    public IEnumerable<string> VoteList() =>
        AutoCommands?.DescribeVotes() ?? new[] { "Voting is not available." };

    [Command("admin vote cancel", "Cancel the current vote.")]
    [Permission(MyPromoteLevel.Admin)]
    public string VoteCancel() =>
        AutoCommands?.CancelVote() ?? "Voting is not available.";

    [Command("admin vote debug", "Show vote state for admins.")]
    [Permission(MyPromoteLevel.Admin)]
    public IEnumerable<string> VoteDebug() =>
        AutoCommands?.DescribeVoteDebug() ?? new[] { "Voting is not available." };

    [Command("admin vote reset", "Reset current and previous vote state.")]
    [Permission(MyPromoteLevel.Admin)]
    public string VoteReset() =>
        AutoCommands?.ResetVoteState() ?? "Voting is not available.";

    [Command("vote", "Start a vote for a configured vote command.")]
    [Permission(MyPromoteLevel.None)]
    public string Vote(params string[] name)
    {
        AutoCommandExecutor executor = AutoCommands;
        if (executor == null)
            return "Voting is not available.";

        if (Context.Caller.IsConsole)
            return InGameOnly;

        string target = JoinWith(' ', name);
        return string.IsNullOrWhiteSpace(target)
            ? "Usage: !ess vote <name> | yes | no | list"
            : executor.StartVote(Context.Caller.IdentityId, Context.Caller.Name, target);
    }
}
