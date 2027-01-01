using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using PluginSdk.Commands;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Tools;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Command permission rules. The master switch is off by default; when it is on, a
/// command is allowed unless a matching rule denies it. Player rules and game-role
/// rules compete on equal terms: the rule with the longest matching command path wins,
/// and Deny wins ties, whichever kind of rule it is. Console
/// callers and Owners always pass, so a bad rule cannot lock the owner out.
/// <para>
/// A rule that allows a command gives it to the player even above their rank, as in Sens
/// Essentials. The host still checks the command's own rank, so the guard runs such a
/// command with a caller at exactly the rank that one command needs (never above Admin),
/// through the host's own dispatcher, and for that one command line only. See
/// <see cref="CommandPermissionPatch"/>.
/// </para>
/// </summary>
public static class CommandPermissions
{
    private static readonly char[] Whitespace = { ' ', '\t' };

    public const string Root = "ess";

    /// <summary>
    /// The highest rank an allow rule can lend for one command. Owner stays out of reach, because
    /// an Owner caller passes the rank checks that protect other players and the grant of ranks.
    /// </summary>
    internal const MyPromoteLevel MaxLentLevel = MyPromoteLevel.Admin;

    private static CommandLevelTable defaultLevels;
    private static readonly DenialLog Denials = new DenialLog();

    /// <summary>
    /// Where the live config comes from. It follows <see cref="EssentialsPorts.Config"/> unless a
    /// test replaces it; the plugin leaves the default.
    /// </summary>
    internal static Func<PluginConfig> ConfigProvider { get; set; } = PortsConfig;

    /// <summary>
    /// Where the rank each Essentials command needs comes from. It reads the plugin's own command
    /// attributes unless a test replaces it; the plugin leaves the default.
    /// </summary>
    internal static Func<CommandLevelTable> LevelProvider { get; set; } = DefaultLevels;

    /// <summary>The default config provider: whatever the Essentials ports currently supply.</summary>
    internal static PluginConfig PortsConfig() => EssentialsPorts.Config();

    /// <summary>The command table of this assembly, built once.</summary>
    internal static CommandLevelTable DefaultLevels()
    {
        CommandLevelTable table = defaultLevels;
        if (table != null)
            return table;

        try
        {
            table = CommandLevelTable.FromAssembly(typeof(CommandPermissions).Assembly, Root);
        }
        catch (Exception e)
        {
            // Without the table an allow rule cannot lend a rank; deny rules still work.
            Plugin.Instance?.Log.Warning(
                e,
                "The command table could not be read; allow rules cannot lend a rank"
            );
            table = CommandLevelTable.Empty;
        }

        defaultLevels = table;
        return table;
    }

    public static bool IsEnabled => CurrentConfig()?.EnableCommandPermissions == true;

    private static PluginConfig CurrentConfig() => GuardSelfCheck.Rules ?? ConfigProvider();

    /// <summary>
    /// Installs the guard on the host's command dispatcher and tries it out there. Failure is logged as
    /// an error and the plugin keeps running without the guard, so a host update cannot make Essentials
    /// unload; <see cref="UpdateLockdown"/> then takes over.
    /// </summary>
    public static bool TryInstall(Harmony harmony, Shared.Logging.IPluginLogger log)
    {
        IsInstalled = false;
        try
        {
            MethodInfo target = AccessTools.Method(
                typeof(CommandDispatcher),
                nameof(CommandDispatcher.Handle)
            );
            MethodInfo prefix = AccessTools.Method(
                typeof(CommandPermissionPatch),
                nameof(CommandPermissionPatch.Prefix)
            );
            if (target == null || prefix == null)
                throw new MissingMethodException("CommandDispatcher.Handle or its prefix was not found.");

            // The prefix reads its arguments by position and lets a line through when they do not
            // look as expected, so a host that changed the method would switch every rule off without
            // a sound. Refuse to install instead and say why.
            ParameterInfo[] parameters = target.GetParameters();
            if (
                target.ReturnType != typeof(bool)
                || parameters.Length != 3
                || parameters[0].ParameterType != typeof(string)
                || parameters[1].ParameterType != typeof(CommandCaller).MakeByRefType()
                || parameters[2].ParameterType != typeof(ICommandResponder)
            )
                throw new MissingMethodException(
                    "CommandDispatcher.Handle no longer has the shape (string, in CommandCaller, ICommandResponder) returning bool."
                );

            harmony.Patch(
                target,
                prefix: new HarmonyMethod(prefix),
                transpiler: new HarmonyMethod(
                    AccessTools.Method(
                        typeof(CommandPermissionPatch),
                        nameof(CommandPermissionPatch.ReadVolatileFieldsByReflection)
                    )
                )
            );
            IsInstalled = true;
            GuardSelfCheck.Run();
            return true;
        }
        catch (Exception e)
        {
            try
            {
                Uninstall(harmony);
            }
            catch (Exception failure)
            {
                log?.Error(failure, "The command permission guard could not be taken off again");
            }

            IsInstalled = false;
            log?.Error(
                e,
                "Command permission guard could not be installed; permission rules are NOT enforced. While they are switched on, only Admins and Owners can use commands"
            );
            return false;
        }
    }

    /// <summary>
    /// Takes the guard off the host's dispatcher. The transpiler stays, because it changes nothing the
    /// dispatcher does and Harmony 3.0.0-rc.11 cannot restore the method without it.
    /// </summary>
    internal static void Uninstall(Harmony harmony)
    {
        if (!IsInstalled)
            return;

        harmony.Unpatch(
            AccessTools.Method(typeof(CommandDispatcher), nameof(CommandDispatcher.Handle)),
            AccessTools.Method(
                typeof(CommandPermissionPatch),
                nameof(CommandPermissionPatch.Prefix)
            )
        );
        IsInstalled = false;
    }

    /// <summary>Whether the guard is on the host's dispatcher, so the rules are enforced.</summary>
    internal static bool IsInstalled { get; set; }

    private static CommandLockdown lockdown;
    private static bool lockdownFailed;

    internal static void ResetLockdown()
    {
        lockdown?.Release();
        lockdown = null;
        lockdownFailed = false;
    }

    /// <summary>
    /// Without the guard, keeps every command to Admins for as long as the rules are switched on.
    /// Runs every frame, because the switch can change and other plugins can add commands at any time.
    /// Returns false when players could run commands without the rules.
    /// </summary>
    internal static bool UpdateLockdown(Shared.Logging.IPluginLogger log)
    {
        if (IsInstalled)
            return true;

        try
        {
            if (IsEnabled)
                (lockdown ??= CommandLockdown.OfHost()).Apply();
            else
                lockdown?.Release();
            lockdownFailed = false;
            return true;
        }
        catch (Exception e)
        {
            if (!lockdownFailed)
                log?.Error(
                    e,
                    "Commands could not be limited to Admins; other plugins' commands run without permission rules"
                );
            lockdownFailed = true;
            return false;
        }
    }

    /// <summary>
    /// Whether the caller may run <paramref name="commandLine"/>. Unknown or
    /// unparseable lines return true; the dispatcher reports those itself. A line
    /// that a rule allows is allowed here, whatever the caller's rank: the host
    /// still checks the rank, which <see cref="Decide"/> deals with.
    /// </summary>
    public static bool IsAllowed(
        in CommandCaller caller,
        string commandLine,
        CommandDispatcher dispatcher = null
    ) => Evaluate(caller, commandLine, out _, dispatcher) != RuleOutcome.Deny;

    /// <summary>
    /// What the rules say about <paramref name="commandLine"/> for the caller: nothing, allow
    /// or deny. Console callers, Owners, a disabled master switch, unparseable lines and the
    /// permissions commands themselves (for Admins) always report no rule.
    /// <para>
    /// The rules judge the command that an alias of <paramref name="dispatcher"/> stands for. A rule that
    /// denies the alias by its own name counts as well.
    /// </para>
    /// </summary>
    internal static RuleOutcome Evaluate(
        in CommandCaller caller,
        string commandLine,
        out string[] path,
        CommandDispatcher dispatcher = null
    )
    {
        string expanded = CommandAliases.Expand(dispatcher, commandLine);
        RuleOutcome outcome = EvaluateLine(caller, expanded, out path, out _);
        if (
            !ReferenceEquals(expanded, commandLine)
            && EvaluateLine(caller, commandLine, out _, out int specificity) == RuleOutcome.Deny
            && specificity > 0
        )
            return RuleOutcome.Deny;

        return outcome;
    }

    private static RuleOutcome EvaluateLine(
        in CommandCaller caller,
        string commandLine,
        out string[] path,
        out int specificity
    )
    {
        specificity = -1;
        path = Array.Empty<string>();
        if (!IsEnabled || caller.IsConsole || caller.PromoteLevel == MyPromoteLevel.Owner)
            return RuleOutcome.NoRule;

        // The host runs a line only when its first character is the command prefix; every other chat
        // line is plain chat, whatever words it holds, and no rule applies to it.
        if (string.IsNullOrEmpty(commandLine) || !IsCommandPrefix(commandLine[0]))
            return RuleOutcome.NoRule;

        if (!TryGetPath(commandLine, out path))
            return RuleOutcome.NoRule;

        // The permissions commands themselves stay available to Admins, so an
        // accidental deny rule can always be inspected and removed in game.
        if (
            caller.PromoteLevel >= MyPromoteLevel.Admin
            && path.Length >= 2
            && path[0].Equals("admin", StringComparison.OrdinalIgnoreCase)
            && path[1].Equals("permissions", StringComparison.OrdinalIgnoreCase)
        )
            return RuleOutcome.NoRule;

        PluginConfig config = CurrentConfig();
        if (config == null)
            return RuleOutcome.NoRule;

        RuleMatch best = RuleMatch.None;
        string playerKey = caller.Name ?? "";
        string steamKey = caller.SteamId.ToString(CultureInfo.InvariantCulture);
        foreach (CommandPermissionRule rule in config.PlayerPermissions ?? new List<CommandPermissionRule>())
        {
            if (!IsGameScope(rule))
                continue;
            if (
                !MatchesSubject(rule.Subject, playerKey)
                && !MatchesSubject(rule.Subject, steamKey)
            )
                continue;
            best = Better(best, rule, path);
        }

        string roleKey = caller.PromoteLevel.ToString();
        foreach (CommandPermissionRule rule in config.GameRolePermissions ?? new List<CommandPermissionRule>())
        {
            if (!IsGameScope(rule) || !MatchesSubject(rule.Subject, roleKey))
                continue;
            best = Better(best, rule, path);
        }

        specificity = best.Rank;
        if (best.Rank < 0)
            return RuleOutcome.NoRule;

        return best.Denied ? RuleOutcome.Deny : RuleOutcome.Allow;
    }

    /// <summary>
    /// What the guard does with a chat line: let the host run it as it is, refuse it, or run it
    /// with the caller lent the rank that the one command needs. The decision is pure: it reads
    /// the config and the command table only.
    /// <para>
    /// A rank is lent only when a rule allows the line, the line is an Essentials command the
    /// table knows, and the caller's own rank is below the one the command needs. It is capped at
    /// <see cref="MaxLentLevel"/>; a command above that is left to the host, which refuses it.
    /// </para>
    /// </summary>
    internal static GuardAction Decide(
        in CommandCaller caller,
        string commandLine,
        CommandLevelTable levels,
        CommandDispatcher dispatcher = null
    )
    {
        RuleOutcome outcome = Evaluate(caller, commandLine, out string[] path, dispatcher);
        if (outcome == RuleOutcome.Deny)
            return GuardAction.Refuse;

        if (outcome != RuleOutcome.Allow || levels == null)
            return GuardAction.Run;

        // Only the Essentials root has a table. A line for another root is left to the host.
        if (
            !TryTokenize(CommandAliases.Expand(dispatcher, commandLine), out List<string> tokens)
            || !IsRoot(tokens[0])
        )
            return GuardAction.Run;

        if (!levels.TryResolve(path, out MyPromoteLevel required))
            return GuardAction.Run;

        if (caller.PromoteLevel >= required || required > MaxLentLevel)
            return GuardAction.Run;

        return GuardAction.RunAs(required);
    }

    /// <summary>
    /// The command path without its leading "!" and without the Essentials
    /// root, so rules read like the documented "admin fixship" form. Words are split the way
    /// the host splits a chat line, so quotes and backslashes cannot hide a word from a rule.
    /// </summary>
    public static bool TryGetPath(string commandLine, out string[] path)
    {
        path = Array.Empty<string>();
        if (!TryTokenize(commandLine, out List<string> tokens))
            return false;

        // !help is the host's built-in listing and is never restricted.
        if (tokens[0].Equals("help", StringComparison.OrdinalIgnoreCase))
            return false;

        int start = IsRoot(tokens[0]) ? 1 : 0;
        if (start >= tokens.Count)
        {
            path = Array.Empty<string>();
            return true;
        }

        // A bare "ess help" and "ess help <command>" are the host's help paths,
        // not feature commands.
        if (start == 1 && tokens[1].Equals("help", StringComparison.OrdinalIgnoreCase))
            return false;

        path = tokens.Skip(start).ToArray();
        return true;
    }

    // The host takes the full-width form as well, which Chinese and Japanese input methods type.
    internal static bool IsCommandPrefix(char c) => c == '!' || c == '\uFF01';

    private static bool IsRoot(string word) => word.Equals(Root, StringComparison.OrdinalIgnoreCase);

    private static bool TryTokenize(string commandLine, out List<string> tokens)
    {
        tokens = null;
        if (string.IsNullOrWhiteSpace(commandLine))
            return false;

        string line = commandLine.Trim();
        if (IsCommandPrefix(line[0]))
            line = line.Substring(1);

        tokens = TokenizeLikeHost(line);
        return tokens.Count > 0;
    }

    /// <summary>
    /// Splits a command line into words exactly as the host's dispatcher does: double quotes group
    /// words, a backslash escapes the next character, and only spaces and tabs separate words.
    /// </summary>
    internal static List<string> TokenizeLikeHost(string input)
    {
        List<string> tokens = new List<string>();
        if (string.IsNullOrEmpty(input))
            return tokens;

        StringBuilder word = new StringBuilder();
        bool inToken = false;
        bool inQuotes = false;
        bool escape = false;

        foreach (char c in input)
        {
            if (escape)
            {
                word.Append(c);
                inToken = true;
                escape = false;
                continue;
            }

            if (c == '\\')
            {
                escape = true;
                continue;
            }

            if (c == '"')
            {
                inQuotes = !inQuotes;
                inToken = true;
                continue;
            }

            if (!inQuotes && (c == ' ' || c == '\t'))
            {
                if (inToken)
                {
                    tokens.Add(word.ToString());
                    word.Clear();
                    inToken = false;
                }

                continue;
            }

            word.Append(c);
            inToken = true;
        }

        if (inToken)
            tokens.Add(word.ToString());

        return tokens;
    }

    /// <summary>True when a rule's command path matches the command path.</summary>
    public static bool MatchesCommand(string ruleCommand, string[] path)
    {
        if (string.IsNullOrWhiteSpace(ruleCommand))
            return false;

        string[] rule = ruleCommand
            .Trim()
            .TrimStart('!')
            .Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);

        if (rule.Length == 0)
            return false;

        if (rule[0] == "*")
            return true;

        if (rule.Length > path.Length)
            return false;

        for (int i = 0; i < rule.Length; i++)
        {
            if (rule[i] == "*")
                return true;
            if (!rule[i].Equals(path[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>Number of concrete tokens in a rule, used to rank matches.</summary>
    public static int Specificity(string ruleCommand)
    {
        if (string.IsNullOrWhiteSpace(ruleCommand))
            return 0;

        return ruleCommand
            .Trim()
            .TrimStart('!')
            .Split(Whitespace, StringSplitOptions.RemoveEmptyEntries)
            .Count(token => token != "*");
    }

    private static bool IsGameScope(CommandPermissionRule rule) =>
        rule.Scope == PermissionScope.Game || rule.Scope == PermissionScope.Both;

    private static bool MatchesSubject(string subject, string candidate)
    {
        if (string.IsNullOrWhiteSpace(subject))
            return false;

        return subject.Trim().Equals(candidate ?? "", StringComparison.OrdinalIgnoreCase);
    }

    private static RuleMatch Better(RuleMatch best, CommandPermissionRule rule, string[] path)
    {
        if (!MatchesCommand(rule.Command, path))
            return best;

        int specificity = Specificity(rule.Command);
        if (specificity > best.Rank)
            return new RuleMatch(!rule.Allowed, specificity);
        if (specificity == best.Rank && !rule.Allowed)
            return new RuleMatch(true, specificity);

        return best;
    }

    /// <summary>Describes the effective decision for one caller and command.</summary>
    public static string Explain(
        in CommandCaller caller,
        string commandLine,
        CommandDispatcher dispatcher = null
    )
    {
        if (!TryGetPath(CommandAliases.Expand(dispatcher, commandLine), out string[] path))
            return "That line is not a restrictable command.";

        string command = path.Length == 0 ? "(root)" : JoinWith(' ', path);
        if (!IsEnabled)
            return $"Permissions are off; '{command}' is allowed.";

        GuardAction action = Decide(caller, commandLine, LevelProvider(), dispatcher);
        switch (action.Kind)
        {
            case GuardKind.Refuse:
                return $"'{command}' is denied for {caller.Name}.";
            case GuardKind.RunAs:
                return $"'{command}' is allowed for {caller.Name} by a rule, above their rank: it runs with the {action.Level} rank for that command only.";
            default:
                return $"'{command}' is allowed for {caller.Name}.";
        }
    }

    /// <summary>
    /// Logs that a rule denied the caller a command, as Sens Essentials does. A player who keeps
    /// typing it is logged once per ten seconds, and the arguments never reach the log: the line
    /// names the command only.
    /// </summary>
    internal static void LogDenied(in CommandCaller caller, string commandLine, CommandLevelTable levels)
    {
        if (GuardSelfCheck.Rules != null)
            return;

        string command = DeniedCommandName(commandLine, levels);
        if (!Denials.ShouldLog(caller.SteamId, command, EssentialsPorts.UtcNow()))
            return;

        EssentialsPorts.Logger.Info(
            "{0} was denied command '{1}' by a command permission rule",
            caller.Name,
            command
        );
    }

    private static string DeniedCommandName(string commandLine, CommandLevelTable levels)
    {
        if (!TryGetPath(commandLine, out string[] path) || path.Length == 0)
            return "(root)";

        return levels != null && levels.TryResolve(path, out _, out string resolved)
            ? resolved
            : path[0];
    }

    private readonly struct RuleMatch
    {
        public static readonly RuleMatch None = new RuleMatch(false, -1);

        public RuleMatch(bool denied, int rank)
        {
            Denied = denied;
            Rank = rank;
        }

        public bool Denied { get; }
        public int Rank { get; }
    }
}

/// <summary>Remembers when a player was last logged as denied a command, so a repeat is not logged again at once.</summary>
internal sealed class DenialLog
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private const int MaxTracked = 256;

    private readonly object sync = new object();
    private readonly Dictionary<string, DateTime> last = new Dictionary<string, DateTime>(
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>True when this denial should be logged now; the player and command are then remembered.</summary>
    public bool ShouldLog(ulong steamId, string command, DateTime now)
    {
        string key = steamId.ToString(CultureInfo.InvariantCulture) + " " + command;
        lock (sync)
        {
            if (last.TryGetValue(key, out DateTime before) && now >= before && now - before < Interval)
                return false;

            if (last.Count >= MaxTracked)
                last.Clear();

            last[key] = now;
            return true;
        }
    }
}

/// <summary>What the rules say about one command line for one caller.</summary>
internal enum RuleOutcome
{
    /// <summary>No rule applies; the host's rank check alone decides.</summary>
    NoRule,

    /// <summary>The most specific matching rule allows the command.</summary>
    Allow,

    /// <summary>The most specific matching rule denies the command, or a deny ties an allow.</summary>
    Deny,
}

/// <summary>What the guard does with a chat line.</summary>
internal enum GuardKind
{
    /// <summary>Let the host run it unchanged.</summary>
    Run,

    /// <summary>Answer with a refusal and do not run it.</summary>
    Refuse,

    /// <summary>Run it through the host with the caller lent the rank the command needs.</summary>
    RunAs,
}

/// <summary>The guard's decision for one chat line; <see cref="Level"/> is only meaningful for <see cref="GuardKind.RunAs"/>.</summary>
internal readonly struct GuardAction
{
    public static readonly GuardAction Run = new GuardAction(GuardKind.Run, MyPromoteLevel.None);
    public static readonly GuardAction Refuse = new GuardAction(GuardKind.Refuse, MyPromoteLevel.None);

    private GuardAction(GuardKind kind, MyPromoteLevel level)
    {
        Kind = kind;
        Level = level;
    }

    public GuardKind Kind { get; }

    /// <summary>The rank lent to the caller for the one command.</summary>
    public MyPromoteLevel Level { get; }

    public static GuardAction RunAs(MyPromoteLevel level) => new GuardAction(GuardKind.RunAs, level);
}

/// <summary>
/// The rank each Essentials command needs, read from the command attributes the host reads, so the
/// guard knows what rank an allow rule has to lend without asking the host's internals. Paths are
/// the words after the root, for example "admin kick". A module without a Permission attribute
/// needs Admin, as in the host. A root-level default command (an empty path) is not listed: a rule
/// never lends a rank for it.
/// </summary>
internal sealed class CommandLevelTable
{
    private static readonly char[] Space = { ' ' };
    private readonly Dictionary<string, MyPromoteLevel> levels = new Dictionary<string, MyPromoteLevel>(
        StringComparer.OrdinalIgnoreCase
    );

    /// <summary>A table with no commands.</summary>
    public static CommandLevelTable Empty { get; } = new CommandLevelTable();

    /// <summary>How many commands the table holds.</summary>
    public int Count => levels.Count;

    /// <summary>Every command path in the table.</summary>
    public IEnumerable<string> Paths => levels.Keys;

    /// <summary>Reads the command modules of <paramref name="assembly"/> that use the root.</summary>
    public static CommandLevelTable FromAssembly(Assembly assembly, string root) =>
        FromTypes(assembly.GetTypes(), root);

    /// <summary>Reads the given command modules that use the root.</summary>
    public static CommandLevelTable FromTypes(IEnumerable<Type> types, string root)
    {
        CommandLevelTable table = new CommandLevelTable();
        foreach (Type type in types)
        {
            if (type.IsAbstract || !typeof(CommandModule).IsAssignableFrom(type))
                continue;

            CommandRootAttribute rootAttribute = type.GetCustomAttribute<CommandRootAttribute>(false);
            if (
                rootAttribute == null
                || !string.Equals(rootAttribute.Prefix?.Trim(), root, StringComparison.OrdinalIgnoreCase)
            )
                continue;

            foreach (
                MethodInfo method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
                )
            )
            {
                CommandAttribute command = method.GetCustomAttribute<CommandAttribute>(false);
                if (command == null || string.IsNullOrEmpty(command.Command))
                    continue;

                string[] path = command.Command.Split(Space, StringSplitOptions.RemoveEmptyEntries);
                if (path.Length == 0)
                    continue;

                // The host registers the last command of a path, so the last one wins here too.
                table.levels[JoinWith(' ', path)] =
                    method.GetCustomAttribute<PermissionAttribute>(false)?.Level ?? MyPromoteLevel.Admin;
            }
        }

        return table;
    }

    /// <summary>
    /// The rank of the command a line reaches, found as the host finds it: the longest command
    /// path that starts the words. The words after it are the command's arguments.
    /// </summary>
    public bool TryResolve(IReadOnlyList<string> words, out MyPromoteLevel level) =>
        TryResolve(words, out level, out _);

    /// <summary>
    /// The command a line reaches as <see cref="TryResolve(IReadOnlyList{string}, out MyPromoteLevel)"/>
    /// finds it, with the path of that command: its words, without the arguments after them.
    /// </summary>
    public bool TryResolve(IReadOnlyList<string> words, out MyPromoteLevel level, out string path)
    {
        level = MyPromoteLevel.None;
        path = null;
        StringBuilder key = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0)
                key.Append(' ');
            key.Append(words[i]);
            string candidate = key.ToString();
            if (levels.TryGetValue(candidate, out MyPromoteLevel known))
            {
                level = known;
                path = candidate;
            }
        }

        return path != null;
    }

    /// <summary>True when some command path starts with the given words, or the words start a command path.</summary>
    public bool Covers(IReadOnlyList<string> words)
    {
        if (words.Count == 0)
            return false;

        string joined = JoinWith(' ', words);
        foreach (string path in levels.Keys)
        {
            if (
                path.Equals(joined, StringComparison.OrdinalIgnoreCase)
                || StartsWithWords(path, joined)
                || StartsWithWords(joined, path)
            )
                return true;
        }

        return false;
    }

    private static bool StartsWithWords(string text, string words) =>
        text.Length > words.Length
        && text[words.Length] == ' '
        && text.StartsWith(words, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Stops a chat command before the host dispatcher runs it when a permission rule
/// denies it, and lets one that a rule allows run above the caller's rank. It is installed by
/// <see cref="CommandPermissions.TryInstall"/> rather than by
/// PatchAll, so a Magnetar change that moves this method cannot stop the plugin
/// from loading; <see cref="CommandLockdown"/> then keeps commands to Admins and the failure is logged.
/// <para>
/// The host checks a command's own rank after this prefix runs, and it keeps the command table
/// to itself, so an allow rule cannot be made to pass that check from outside it. Instead, for an
/// allowed command that the caller's rank does not reach, the prefix calls the host's dispatcher
/// again with the same line, responder, name, Steam id and identity, and a caller whose rank is
/// the one the command needs, then skips the original call. That second call is the only one that
/// runs with the lent rank: the prefix remembers it in a per-thread marker that matches only that
/// caller and that exact line, and that is cleared as soon as the second call enters the prefix. A
/// command that runs from inside it goes through the guard like any other line.
/// </para>
/// </summary>
internal static class CommandPermissionPatch
{
    [ThreadStatic]
    private static LentRun pending;

    // No EnsureCode here, because Magnetar changes this method often. GuardSelfCheck tries the guard out instead.
    public static bool Prefix(CommandDispatcher __instance, object[] __args, ref bool __result)
    {
        try
        {
            if (__instance == null || __args == null || __args.Length < 3)
                return true;
            if (!(__args[0] is string message) || !(__args[1] is CommandCaller caller))
                return true;

            // The second, lent call: let the host run it as it is.
            LentRun lent = pending;
            if (lent != null && lent.Matches(caller, message))
            {
                pending = null;
                return true;
            }

            // With the master switch off the guard does nothing, and does not even read the command table.
            if (!CommandPermissions.IsEnabled)
                return true;

            CommandLevelTable levels =
                GuardSelfCheck.Rules == null
                    ? CommandPermissions.LevelProvider()
                    : CommandPermissions.DefaultLevels();
            GuardAction action = CommandPermissions.Decide(caller, message, levels, __instance);
            if (action.Kind == GuardKind.Run)
                return true;

            ICommandResponder responder = __args[2] as ICommandResponder;
            if (action.Kind == GuardKind.Refuse)
            {
                CommandPermissions.LogDenied(
                    caller,
                    CommandAliases.Expand(__instance, message),
                    levels
                );
                responder?.Send(
                    CommandReply.Error("You do not have permission to use that command.")
                        .WithAuthor("Essentials"),
                    caller
                );

                __result = true;
                return false;
            }

            if (responder == null)
                return true;

            __result = RunLent(__instance, message, caller, action.Level, responder);
            return false;
        }
        catch (Exception e)
        {
            if (
                !(__args?.Length >= 2 && __args[1] is CommandCaller caller)
                || CommandLockdown.Passes(caller)
            )
            {
                Plugin.Instance?.Log.Warning(
                    e,
                    "Command permission check failed; allowing the command"
                );
                return true;
            }

            Plugin.Instance?.Log.Warning(
                e,
                "Command permission check failed; refusing the command"
            );
            __result =
                __args[0] is string { Length: > 0 } line
                && CommandPermissions.IsCommandPrefix(line[0]);
            return !__result;
        }
    }

    /// <summary>
    /// Harmony 3.0.0-rc.11 throws a NullReferenceException when it copies code that reads a volatile array
    /// field, as the host's dispatcher does with its aliases. Those reads go through
    /// <see cref="ReadField"/> instead, which Harmony 2 accepts as well.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReadVolatileFieldsByReflection(
        IEnumerable<CodeInstruction> code
    )
    {
        List<CodeInstruction> result = new List<CodeInstruction>();
        foreach (CodeInstruction instruction in code)
        {
            if (
                instruction.opcode != OpCodes.Ldfld
                || !(instruction.operand is FieldInfo field)
                || field.DeclaringType != typeof(CommandDispatcher)
                || !field.FieldType.IsArray
                || !field.GetRequiredCustomModifiers().Contains(typeof(IsVolatile))
            )
            {
                result.Add(instruction);
                continue;
            }

            CodeInstruction name = new CodeInstruction(OpCodes.Ldstr, field.Name)
                .MoveLabelsFrom(instruction)
                .MoveBlocksFrom(instruction);
            if (result.Count > 0 && result[result.Count - 1].opcode == OpCodes.Volatile)
            {
                CodeInstruction prefix = result[result.Count - 1];
                name.MoveLabelsFrom(prefix).MoveBlocksFrom(prefix);
                result.RemoveAt(result.Count - 1);
            }

            result.Add(name);
            result.Add(CodeInstruction.Call(typeof(CommandPermissionPatch), nameof(ReadField)));
            result.Add(new CodeInstruction(OpCodes.Castclass, field.FieldType));
        }

        return result;
    }

    internal static object ReadField(CommandDispatcher dispatcher, string name) =>
        AccessTools.Field(typeof(CommandDispatcher), name).GetValue(dispatcher);

    private static bool RunLent(
        CommandDispatcher dispatcher,
        string message,
        CommandCaller caller,
        MyPromoteLevel level,
        ICommandResponder responder
    )
    {
        CommandCaller lentCaller = new CommandCaller(
            caller.SteamId,
            caller.IdentityId,
            caller.Name,
            level
        );
        LentRun previous = pending;
        pending = new LentRun(lentCaller, message);
        try
        {
            if (GuardSelfCheck.Rules == null)
                Plugin.Instance?.Log.Info(
                    "{0} ({1}) runs '{2}' above their rank because a permission rule allows it; lent rank {3} for this command only",
                    caller.Name,
                    caller.SteamId,
                    message,
                    level
                );
            return dispatcher.Handle(message, lentCaller, responder);
        }
        catch (Exception e)
        {
            // The line ran, or started to: it must not run again through the original call.
            Plugin.Instance?.Log.Warning(e, "A command run above its caller's rank by a permission rule failed");
            return true;
        }
        finally
        {
            pending = previous;
        }
    }

    /// <summary>The one nested call that is allowed to run with a lent rank.</summary>
    private sealed class LentRun
    {
        private readonly ulong steamId;
        private readonly long identityId;
        private readonly MyPromoteLevel level;
        private readonly string message;

        public LentRun(CommandCaller caller, string message)
        {
            steamId = caller.SteamId;
            identityId = caller.IdentityId;
            level = caller.PromoteLevel;
            this.message = message;
        }

        public bool Matches(CommandCaller caller, string line) =>
            !caller.IsConsole
            && caller.SteamId == steamId
            && caller.IdentityId == identityId
            && caller.PromoteLevel == level
            && string.Equals(line, message, StringComparison.Ordinal);
    }
}

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class PermissionsCommands : CommandModule
{
    [Command("admin permissions", "Show whether command permissions are enabled and how many rules exist.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Overview()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            return "Configuration is not loaded.";

        string state = config.EnableCommandPermissions ? "on" : "off";
        return Inv(
            $"Command permissions are {state}. {config.PlayerPermissions?.Count ?? 0} player rule(s), {config.GameRolePermissions?.Count ?? 0} game-role rule(s), {config.DiscordRolePermissions?.Count ?? 0} Discord-role rule(s)."
        );
    }

    [Command("admin permissions on", "Enable command permission enforcement.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Enable()
    {
        if (EssentialsPorts.Config() is not PluginConfig config)
            return "Configuration is not loaded.";

        if (PersistentConfig.ChangeRefusal is string refusal)
            return refusal;

        config.EnableCommandPermissions = true;
        if (CommandPermissions.IsInstalled)
            return "Command permissions are now on.";
        if (CommandPermissions.UpdateLockdown(EssentialsPorts.Log()))
            return "Command permissions are now on, but the rules cannot be enforced on this server. Only Admins and Owners can use commands. See the server log.";

        // Left on, the next start would register no Essentials commands, not even the one that turns this off.
        config.EnableCommandPermissions = false;
        return "Command permissions are off, because they cannot be enforced on this server. See the server log.";
    }

    [Command("admin permissions off", "Disable command permission enforcement.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Disable()
    {
        if (EssentialsPorts.Config() is not PluginConfig config)
            return "Configuration is not loaded.";

        if (PersistentConfig.ChangeRefusal is string refusal)
            return refusal;

        config.EnableCommandPermissions = false;
        return "Command permissions are now off.";
    }

    [Command("admin permissions list", "List the configured command permission rules.")]
    [Permission(MyPromoteLevel.Admin)]
    public IEnumerable<string> List()
    {
        PluginConfig config = EssentialsPorts.Config();
        if (config == null)
            yield break;

        List<string> lines = new List<string>();
        AddRules(lines, "Player", config.PlayerPermissions);
        AddRules(lines, "Game role", config.GameRolePermissions);
        AddRules(lines, "Discord role", config.DiscordRolePermissions);

        if (lines.Count == 0)
            lines.Add("No command permission rules are configured.");

        foreach (string line in lines)
            yield return line;
    }

    [Command("admin permissions check", "Check whether a player may run a command.")]
    [Permission(MyPromoteLevel.Admin)]
    public string Check(string playerName, string command)
    {
        if (EssentialsPorts.Players.FindOnline(playerName) is not PlayerRecord player)
            return $"Player '{playerName}' is not online.";

        CommandCaller caller = new CommandCaller(
            player.SteamId,
            player.IdentityId,
            player.Name,
            EssentialsPorts.Admin.GetPromoteLevel(player.SteamId)
        );

        return CommandPermissions.Explain(
            caller,
            "!" + command.TrimStart('!'),
            CommandAliases.HostDispatcher()
        );
    }

    private static void AddRules(
        List<string> lines,
        string kind,
        List<CommandPermissionRule> rules
    )
    {
        if (rules == null)
            return;

        foreach (CommandPermissionRule rule in rules)
        {
            lines.Add(
                $"{kind} '{rule.Subject}': {(rule.Allowed ? "allow" : "deny")} "
                    + $"'{rule.Command}' [{rule.Scope}]"
            );
        }
    }
}
