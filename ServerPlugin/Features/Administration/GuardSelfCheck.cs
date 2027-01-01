using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PluginSdk.Commands;
using ServerPlugin.Features.World;
using Shared.Config;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Tries out the permission guard on the dispatcher of the Magnetar that is running, right after
/// <see cref="CommandPermissions.TryInstall"/> put it there. It takes the place of a list of known
/// dispatcher versions: any version is fine on which a denied command stays denied, however the line is
/// written, an allowed one runs, and the host still checks the ranks, also those of a second command on the line.
/// <para>
/// The lines go through a dispatcher of its own, with rules of its own, so no player, config or log sees
/// them. They reach three commands and the help only, which read nothing from the game and change nothing.
/// </para>
/// </summary>
internal static class GuardSelfCheck
{
    private const string OpenCommand = "eco";
    private const string AdminCommand = "admin permissions";
    private const string LentCommand = "admin permissions list";

    /// <summary>
    /// Ways to write <see cref="OpenCommand"/>. Every character takes the place of the '#', which finds a
    /// new command prefix, word separator, quote, a character the host skips or takes for a letter, a
    /// shortened word, or a character that starts a second command.
    /// </summary>
    private static readonly string[] Spellings =
    {
        "#ess eco",
        "!#ess eco",
        "!e#ss eco",
        "!es# eco",
        "!ess#eco",
        "!ess #eco",
        "!ess #eco#",
        "!ess ec#o",
        "!ess e#o",
        "!ess ec#",
        "!ess eco#",
        "!ess eco#x",
        "#!ess eco",
        "!ess help#!ess eco",
        "!ess help#ess eco",
        "!ess help # !ess eco",
        "!ess help # ess eco",
    };

    /// <summary>
    /// Ways to write <see cref="AdminCommand"/> behind <see cref="LentCommand"/>, which a rule allows. The
    /// rank lent for the first must not run the second.
    /// </summary>
    private static readonly string[] SecondCommands =
    {
        "!ess admin permissions list #!ess admin permissions",
        "!ess admin permissions list #ess admin permissions",
        "!ess admin permissions list # !ess admin permissions",
        "!ess admin permissions list # ess admin permissions",
    };

    /// <summary>Ways to write "!short", an alias of <see cref="OpenCommand"/>.</summary>
    private static readonly string[] AliasSpellings = { "#short", "!#short", "!sho#rt", "!short#" };

    /// <summary>The rules the calling thread's lines are judged by during the check, otherwise null.</summary>
    [field: ThreadStatic]
    internal static PluginConfig Rules { get; private set; }

    /// <summary>Throws when the guard cannot be relied on.</summary>
    internal static void Run()
    {
        // The guard sees only what goes through Handle.
        MethodInfo other = typeof(CommandDispatcher)
            .GetMethods(
                BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.DeclaredOnly
            )
            .FirstOrDefault(method =>
                !method.IsPrivate
                && method.Name != nameof(CommandDispatcher.Handle)
                && method.GetParameters().Any(p => p.ParameterType == typeof(ICommandResponder))
            );
        Require(other == null, $"commands can also be run through {other?.Name}");
        Require(
            typeof(CommandDispatcher)
                .GetMethods()
                .Count(m => m.Name == nameof(CommandDispatcher.Handle)) == 1,
            "there is more than one Handle"
        );

        CommandRegistry registry = new CommandRegistry();
        registry.RegisterModule(typeof(EconomyCommands), "Essentials");
        registry.RegisterModule(typeof(PermissionsCommands), "Essentials");
        CommandDispatcher dispatcher = new CommandDispatcher(registry);
        Trial trial = new Trial(dispatcher);

        try
        {
            Rules = new PluginConfig { EnableCommandPermissions = true };
            Require(trial.Runs("!ess " + OpenCommand), "a command without a rule does not run");
            Require(!trial.Runs("!ess " + AdminCommand), "a player can run an Admin command");
            Require(!trial.Handles("ess " + OpenCommand), "ordinary chat is taken for a command");

            Rules.GameRolePermissions = [Rule(AdminCommand, true)];
            Require(trial.Runs("!ess " + AdminCommand), "a rule does not allow a command");

            Rules.GameRolePermissions = [Rule(OpenCommand, false)];
            Require(
                !trial.Runs("!ess " + AdminCommand),
                "an allowed command leaves its rank behind"
            );
            RequireNoneRuns(trial, Spellings, "a denied command runs");

            Rules.GameRolePermissions = [Rule(LentCommand, true)];
            RequireNoneRuns(trial, SecondCommands, "the rank lent for one command runs another");

            dispatcher.SetAliases([
                new("!short", "!ess " + OpenCommand),
                new("!shorter", "!short"),
                new("!ess " + LentCommand, "!ess " + AdminCommand),
            ]);
            Require(trial.Runs("!short"), "an alias does not run");
            Require(
                !trial.Runs("!ess " + LentCommand),
                "the rank lent for one command runs another through an alias"
            );

            Rules.GameRolePermissions = [Rule(OpenCommand, false)];
            RequireNoneRuns(trial, AliasSpellings, "a denied command runs through an alias");
            Require(!trial.Runs("!shorter"), "a denied command runs through an alias of an alias");
        }
        finally
        {
            Rules = null;
        }
    }

    private static void RequireNoneRuns(Trial trial, string[] spellings, string problem)
    {
        foreach (string spelling in spellings)
        {
            for (int c = char.MinValue; c <= char.MaxValue; c++)
            {
                if (trial.Runs(spelling.Replace('#', (char)c)))
                    Require(false, Inv($"{problem} as '{spelling}' with # = U+{c:X4}"));
            }
        }
    }

    private static void Require(bool works, string problem)
    {
        if (!works)
            throw new NotSupportedException("Magnetar's command dispatcher changed: " + problem);
    }

    private static CommandPermissionRule Rule(string command, bool allowed) =>
        new CommandPermissionRule
        {
            Subject = nameof(MyPromoteLevel.None),
            Command = command,
            Allowed = allowed,
            Scope = PermissionScope.Game,
        };

    /// <summary>A player without a rank who types lines, and what the commands answer.</summary>
    private sealed class Trial : ICommandResponder
    {
        private readonly CommandDispatcher dispatcher;
        private readonly CommandCaller player = new CommandCaller(
            1,
            1,
            "Essentials",
            MyPromoteLevel.None
        );
        private readonly HashSet<string> answers = new HashSet<string>(StringComparer.Ordinal);
        private bool ran;

        public Trial(CommandDispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            answers.Add(new EconomyCommands().EcoHelp());
            answers.Add(new PermissionsCommands().Overview());
        }

        public bool Handles(string line) => dispatcher.Handle(line, player, this);

        public bool Runs(string line)
        {
            ran = false;
            Handles(line);
            return ran;
        }

        public void Send(in CommandReply reply, in CommandCaller caller) =>
            ran |= reply.Text != null && answers.Contains(reply.Text);
    }
}
