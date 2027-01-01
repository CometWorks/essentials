using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using HarmonyLib;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using Shared.Config;
using Shared.Tools;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Allow rules: a rule that allows a command gives it to the player above their rank, as in Sens
/// Essentials, and nothing more. The decisions are checked as pure functions and through the
/// host's own dispatcher with the guard installed, where the rank check of the host is the one that
/// has to be passed.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class PermissionAllowTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";

    private static readonly CommandLevelTable Levels = CommandLevelTable.FromTypes(
        new[] { typeof(LentModule), typeof(OtherRootModule) },
        CommandPermissions.Root
    );

    private readonly PluginConfig config = new PluginConfig { EnableCommandPermissions = true };
    private readonly Harmony harmony = new Harmony("essentials.tests.allow." + Guid.NewGuid().ToString("N"));
    private readonly CommandDispatcher dispatcher;
    private readonly CaptureResponder responder = new CaptureResponder();

    public PermissionAllowTests()
    {
        CommandPermissions.ConfigProvider = () => config;
        CommandPermissions.LevelProvider = () => Levels;
        LentModule.Runs = 0;
        LentModule.OtherRuns = 0;

        CommandRegistry registry = new CommandRegistry();
        registry.RegisterModule(typeof(LentModule), "Essentials.Tests");
        registry.RegisterModule(typeof(OtherRootModule), "Essentials.Tests");
        dispatcher = new CommandDispatcher(registry);

        Assert.True(CommandPermissions.TryInstall(harmony, null));
    }

    public void Dispose()
    {
        CommandPermissions.Uninstall(harmony);

        ServerPlugin.Ports.EssentialsPorts.Reset();
        CommandPermissions.ConfigProvider = CommandPermissions.PortsConfig;
        CommandPermissions.LevelProvider = CommandPermissions.DefaultLevels;
    }

    // ----- the decision, as a pure function ---------------------------------------------

    [Fact]
    public void An_allow_rule_above_the_rank_lends_the_rank_of_that_command()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        GuardAction action = CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels);

        Assert.Equal(GuardKind.RunAs, action.Kind);
        Assert.Equal(MyPromoteLevel.Admin, action.Level);
    }

    [Fact]
    public void An_allow_rule_for_a_prefix_lends_the_rank_of_the_command_it_reaches()
    {
        config.PlayerPermissions = [Allow("Tester", "admin")];

        Assert.Equal(MyPromoteLevel.Admin, CommandPermissions.Decide(None("Tester"), "!ess admin probe deep x", Levels).Level);
        Assert.Equal(MyPromoteLevel.Moderator, CommandPermissions.Decide(None("Tester"), "!ess admin mod", Levels).Level);
    }

    [Fact]
    public void A_command_the_rank_already_reaches_is_left_to_the_host()
    {
        config.PlayerPermissions = [Allow("Boss", "admin probe")];

        GuardAction action = CommandPermissions.Decide(
            new CommandCaller(2UL, 2L, "Boss", MyPromoteLevel.Admin),
            "!ess admin probe",
            Levels
        );

        Assert.Equal(GuardKind.Run, action.Kind);
    }

    [Fact]
    public void A_deny_rule_refuses_and_never_lends()
    {
        config.PlayerPermissions = [Deny("Tester", "admin probe")];

        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Kind);
    }

    [Fact]
    public void Deny_wins_a_tie_with_an_allow()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe"), Deny("Tester", "admin probe")];

        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Kind);
    }

    [Fact]
    public void The_most_specific_rule_wins_whichever_way_round()
    {
        config.PlayerPermissions = [Deny("Tester", "admin"), Allow("Tester", "admin probe")];
        Assert.Equal(GuardKind.RunAs, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Kind);
        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess admin other", Levels).Kind);

        config.PlayerPermissions = [Allow("Tester", "admin"), Deny("Tester", "admin probe")];
        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Kind);
        Assert.Equal(GuardKind.RunAs, CommandPermissions.Decide(None("Tester"), "!ess admin other", Levels).Kind);
    }

    [Fact]
    public void A_player_rule_and_a_role_rule_compete_by_specificity()
    {
        config.GameRolePermissions = [Allow("None", "admin")];
        config.PlayerPermissions = [Deny("Tester", "admin probe")];

        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Kind);
        Assert.Equal(GuardKind.RunAs, CommandPermissions.Decide(None("Tester"), "!ess admin other", Levels).Kind);
        Assert.Equal(GuardKind.RunAs, CommandPermissions.Decide(None("Other"), "!ess admin probe", Levels).Kind);
    }

    [Fact]
    public void A_rule_of_a_player_does_not_reach_another_player()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        Assert.Equal(GuardKind.Run, CommandPermissions.Decide(None("Someone"), "!ess admin probe", Levels).Kind);
    }

    [Fact]
    public void A_rule_can_name_the_player_by_steam_id()
    {
        config.PlayerPermissions = [Allow("1", "admin probe")];

        Assert.Equal(GuardKind.RunAs, CommandPermissions.Decide(None("Renamed"), "!ess admin probe", Levels).Kind);
    }

    [Fact]
    public void The_master_switch_off_changes_nothing()
    {
        config.EnableCommandPermissions = false;
        config.PlayerPermissions = [Allow("Tester", "admin probe"), Deny("Tester", "open")];

        Assert.Equal(GuardKind.Run, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Kind);
        Assert.Equal(GuardKind.Run, CommandPermissions.Decide(None("Tester"), "!ess open", Levels).Kind);
    }

    [Fact]
    public void The_console_and_owners_are_never_touched()
    {
        config.PlayerPermissions = [Deny("Chief", "*"), Allow("Chief", "*")];

        Assert.Equal(
            GuardKind.Run,
            CommandPermissions.Decide(
                new CommandCaller(0UL, 0L, "Server", MyPromoteLevel.None, isConsole: true),
                "!ess admin probe",
                Levels
            ).Kind
        );
        Assert.Equal(
            GuardKind.Run,
            CommandPermissions.Decide(
                new CommandCaller(3UL, 3L, "Chief", MyPromoteLevel.Owner),
                "!ess admin probe",
                Levels
            ).Kind
        );
    }

    [Fact]
    public void The_lent_rank_never_reaches_owner()
    {
        config.PlayerPermissions = [Allow("Tester", "*")];

        Assert.Equal(GuardKind.Run, CommandPermissions.Decide(None("Tester"), "!ess admin owneronly", Levels).Kind);
        Assert.Equal(MyPromoteLevel.Admin, CommandPermissions.Decide(None("Tester"), "!ess admin probe", Levels).Level);
    }

    [Theory]
    [InlineData("!other thing")]
    [InlineData("!ess nosuchcommand")]
    [InlineData("!ess help admin probe")]
    [InlineData("!help")]
    [InlineData("!ess")]
    public void Only_a_known_essentials_command_gets_a_rank(string line)
    {
        config.PlayerPermissions = [Allow("Tester", "*")];

        Assert.Equal(GuardKind.Run, CommandPermissions.Decide(None("Tester"), line, Levels).Kind);
    }

    [Fact]
    public void The_permissions_commands_stay_available_to_admins_whatever_the_rules_say()
    {
        config.PlayerPermissions = [Deny("Boss", "*")];

        Assert.Equal(
            GuardKind.Run,
            CommandPermissions.Decide(
                new CommandCaller(2UL, 2L, "Boss", MyPromoteLevel.Admin),
                "!ess admin permissions off",
                Levels
            ).Kind
        );
    }

    [Fact]
    public void Quotes_and_backslashes_cannot_hide_a_command_from_a_rule()
    {
        config.PlayerPermissions = [Deny("Tester", "admin probe")];

        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess \"admin\" probe", Levels).Kind);
        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess adm\\in probe", Levels).Kind);
        Assert.Equal(GuardKind.Refuse, CommandPermissions.Decide(None("Tester"), "!ess  admin\tprobe", Levels).Kind);
        Assert.True(CommandPermissions.TryGetPath("!ess fixship \"My Ship\"", out string[] path));
        Assert.Equal(new[] { "fixship", "My Ship" }, path);
    }

    [Theory]
    [InlineData("admin probe")]
    [InlineData("ess admin probe")]
    [InlineData(" !ess admin probe")]
    [InlineData("hello !ess admin probe")]
    public void Plain_chat_is_never_restricted_or_given_a_rank(string line)
    {
        config.PlayerPermissions = [Deny("Tester", "admin probe"), Allow("Tester", "admin other")];

        Assert.True(CommandPermissions.IsAllowed(None("Tester"), line));
        Assert.Equal(GuardKind.Run, CommandPermissions.Decide(None("Tester"), line, Levels).Kind);
    }

    [Fact]
    public void Explain_says_when_a_rule_lends_a_rank()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        string text = CommandPermissions.Explain(None("Tester"), "!ess admin probe");

        Assert.Contains("allowed for Tester by a rule", text, StringComparison.Ordinal);
        Assert.Contains("Admin rank", text, StringComparison.Ordinal);
        Assert.Equal(
            "'admin other' is allowed for Tester.",
            CommandPermissions.Explain(new CommandCaller(1UL, 1L, "Tester", MyPromoteLevel.Admin), "!ess admin other")
        );
    }

    // ----- through the host's dispatcher ------------------------------------------------

    [Fact]
    public void Without_a_rule_the_host_refuses_a_command_above_the_rank()
    {
        Assert.True(dispatcher.Handle("!ess admin probe", None("Tester"), responder));

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
    }

    [Fact]
    public void An_allow_rule_runs_the_command_with_exactly_the_rank_that_command_needs()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        Assert.True(dispatcher.Handle("!ess admin probe", None("Tester"), responder));

        Assert.Equal(new[] { "probe as Admin Tester 1 1" }, responder.Lines.ToArray());
        Assert.Equal(1, LentModule.Runs);
    }

    [Fact]
    public void A_moderator_command_gets_the_moderator_rank_and_no_more()
    {
        config.PlayerPermissions = [Allow("Tester", "admin mod")];

        Assert.True(dispatcher.Handle("!ess admin mod", None("Tester"), responder));

        Assert.Equal(new[] { "mod as Moderator" }, responder.Lines.ToArray());
    }

    [Fact]
    public void An_allow_rule_lends_nothing_for_another_command()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        dispatcher.Handle("!ess admin other", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
        Assert.Equal(0, LentModule.OtherRuns);
    }

    [Fact]
    public void The_rank_is_lent_for_that_one_line_only()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        dispatcher.Handle("!ess admin probe", None("Tester"), responder);
        dispatcher.Handle("!ess admin other", None("Tester"), responder);
        dispatcher.Handle("!ess admin probe", None("Tester"), responder);

        Assert.Equal(
            new[] { "probe as Admin Tester 1 1", NoPermission, "probe as Admin Tester 1 1" },
            responder.Lines.ToArray()
        );
        Assert.Equal(2, LentModule.Runs);
        Assert.Equal(0, LentModule.OtherRuns);
    }

    [Fact]
    public void A_deny_rule_blocks_the_command_even_when_an_allow_rule_covers_more()
    {
        config.PlayerPermissions = [Allow("Tester", "admin"), Deny("Tester", "admin probe")];

        dispatcher.Handle("!ess admin probe", None("Tester"), responder);
        dispatcher.Handle("!ess admin other", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission, "other" }, responder.Lines.ToArray());
        Assert.Equal(0, LentModule.Runs);
    }

    [Fact]
    public void With_the_master_switch_off_the_host_decides_alone()
    {
        config.EnableCommandPermissions = false;
        config.PlayerPermissions = [Allow("Tester", "admin probe")];

        dispatcher.Handle("!ess admin probe", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
        Assert.Equal(0, LentModule.Runs);
    }

    [Fact]
    public void A_caller_who_already_has_the_rank_keeps_it()
    {
        config.PlayerPermissions = [Allow("Boss", "admin probe")];

        dispatcher.Handle("!ess admin probe", new CommandCaller(2UL, 2L, "Boss", MyPromoteLevel.Owner), responder);
        dispatcher.Handle("!ess admin probe", new CommandCaller(2UL, 2L, "Boss", MyPromoteLevel.Admin), responder);

        Assert.Equal(
            new[] { "probe as Owner Boss 2 2", "probe as Admin Boss 2 2" },
            responder.Lines.ToArray()
        );
    }

    [Fact]
    public void A_game_role_allow_rule_lends_the_command_to_the_whole_role()
    {
        config.GameRolePermissions = [Allow("None", "admin probe")];

        dispatcher.Handle("!ess admin probe", None("Tester"), responder);
        dispatcher.Handle("!ess admin probe", new CommandCaller(9UL, 9L, "Scripter", MyPromoteLevel.Scripter), responder);

        Assert.Equal(
            new[] { "probe as Admin Tester 1 1", NoPermission },
            responder.Lines.ToArray()
        );
    }

    [Fact]
    public void The_lent_rank_does_not_reach_a_command_that_needs_owner()
    {
        config.PlayerPermissions = [Allow("Tester", "*")];

        dispatcher.Handle("!ess admin owneronly", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
    }

    [Fact]
    public void A_quoted_word_cannot_get_a_denied_command_past_the_guard()
    {
        config.PlayerPermissions = [Deny("Tester", "admin probe")];

        dispatcher.Handle("!ess \"admin\" probe", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
        Assert.Equal(0, LentModule.Runs);
    }

    // ----- chat aliases -----------------------------------------------------------------

    [Theory]
    [InlineData("!quick")]
    [InlineData("\uFF01QUICK")]
    [InlineData("!\"quick\" \"a b\"")]
    public void A_rule_that_denies_a_command_denies_its_alias(string line)
    {
        dispatcher.SetAliases([new("!quick", "!ess open")]);
        dispatcher.Handle("!quick", None("Tester"), responder);
        Assert.Equal(new[] { "open" }, responder.Lines.ToArray());
        config.PlayerPermissions = [Deny("Tester", "open")];

        Assert.True(dispatcher.Handle(line, None("Tester"), responder));

        Assert.Equal(new[] { "open", NoPermission }, responder.Lines.ToArray());
    }

    [Fact]
    public void An_allow_rule_lends_the_rank_through_an_alias_and_for_that_command_only()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];
        dispatcher.SetAliases([new("!quick", "!ess admin probe"), new("!other", "!ess admin other")]);

        dispatcher.Handle("!quick", None("Tester"), responder);
        dispatcher.Handle("!other", None("Tester"), responder);

        Assert.Equal(
            new[] { "probe as Admin Tester 1 1", NoPermission },
            responder.Lines.ToArray()
        );
        Assert.Equal(0, LentModule.OtherRuns);
    }

    [Fact]
    public void An_alias_in_the_place_of_an_allowed_command_gets_no_rank()
    {
        config.PlayerPermissions = [Allow("Tester", "admin probe")];
        dispatcher.SetAliases([new("!ess admin probe", "!ess admin other")]);

        dispatcher.Handle("!ess admin probe", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
        Assert.Equal(0, LentModule.OtherRuns);
    }

    /// <summary>The words of the alias and those typed after it make up the command together.</summary>
    [Fact]
    public void The_words_after_an_alias_count()
    {
        config.PlayerPermissions = [Allow("Tester", "admin"), Deny("Tester", "admin probe")];
        dispatcher.SetAliases([new("!a", "!ess admin")]);

        dispatcher.Handle("!a probe", None("Tester"), responder);
        dispatcher.Handle("!a other", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission, "other" }, responder.Lines.ToArray());
    }

    /// <summary>Servers have such rules, because the alias needed one of its own before.</summary>
    [Fact]
    public void A_rule_can_still_deny_the_alias_by_its_name()
    {
        config.PlayerPermissions = [Deny("Tester", "quick")];
        dispatcher.SetAliases([new("!quick", "!ess open")]);

        dispatcher.Handle("!quick", None("Tester"), responder);
        dispatcher.Handle("!ess open", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission, "open" }, responder.Lines.ToArray());
    }

    [Fact]
    public void An_allowed_command_runs_through_its_alias_when_everything_else_is_denied()
    {
        config.PlayerPermissions = [Deny("Tester", "*"), Allow("Tester", "open")];
        dispatcher.SetAliases([new("!quick", "!ess open")]);

        dispatcher.Handle("!quick", None("Tester"), responder);

        Assert.Equal(new[] { "open" }, responder.Lines.ToArray());
    }

    /// <summary>The host replaces one alias per line.</summary>
    [Fact]
    public void An_alias_of_an_alias_does_not_reach_the_command()
    {
        config.PlayerPermissions = [Deny("Tester", "open")];
        dispatcher.SetAliases([new("!quick", "!ess open"), new("!quicker", "!quick")]);

        dispatcher.Handle("!quicker", None("Tester"), responder);

        Assert.DoesNotContain("open", responder.Lines);
    }

    [Fact]
    public void The_permission_check_explains_the_command_behind_an_alias()
    {
        config.PlayerPermissions = [Deny("Tester", "open")];
        dispatcher.SetAliases([new("!quick", "!ess open")]);

        Assert.False(CommandPermissions.IsAllowed(None("Tester"), "!quick", dispatcher));
        Assert.Equal("'open' is denied for Tester.", CommandPermissions.Explain(None("Tester"), "!quick", dispatcher));
    }

    [Fact]
    public void A_command_of_another_root_is_left_to_the_host()
    {
        config.PlayerPermissions = [Allow("Tester", "*")];

        dispatcher.Handle("!zed boss", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
    }

    [Fact]
    public void Install_fails_loudly_and_returns_false()
    {
        CapturingLogger log = new CapturingLogger();

        bool installed = CommandPermissions.TryInstall(null, log);

        Assert.False(installed);
        CapturingLogger.Entry entry = Assert.Single(log.Entries);
        Assert.Equal(CapturingLogger.ErrorLevel, entry.Level);
        Assert.Contains("NOT enforced", entry.Message, StringComparison.Ordinal);
    }

    // ----- the table of ranks -----------------------------------------------------------

    [Fact]
    public void The_table_resolves_the_longest_command_as_the_host_does()
    {
        Assert.True(Levels.TryResolve(new[] { "admin", "probe", "deep", "extra" }, out MyPromoteLevel deep));
        Assert.Equal(MyPromoteLevel.Admin, deep);
        Assert.True(Levels.TryResolve(new[] { "ADMIN", "MOD", "arg" }, out MyPromoteLevel moderator));
        Assert.Equal(MyPromoteLevel.Moderator, moderator);
        Assert.True(Levels.TryResolve(new[] { "open" }, out MyPromoteLevel open));
        Assert.Equal(MyPromoteLevel.None, open);
        Assert.False(Levels.TryResolve(new[] { "admin" }, out _));
        Assert.False(Levels.TryResolve(new[] { "nothing" }, out _));
    }

    [Fact]
    public void A_command_without_a_permission_attribute_needs_admin_and_other_roots_are_left_out()
    {
        Assert.True(Levels.TryResolve(new[] { "unmarked" }, out MyPromoteLevel level));
        Assert.Equal(MyPromoteLevel.Admin, level);
        Assert.DoesNotContain("boss", Levels.Paths, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_table_of_this_plugin_knows_its_admin_commands_at_their_ranks()
    {
        CommandLevelTable own = CommandLevelTable.FromAssembly(typeof(CommandPermissions).Assembly, CommandPermissions.Root);

        Assert.True(own.TryResolve(new[] { "admin", "kick", "Bob" }, out MyPromoteLevel kick));
        Assert.Equal(MyPromoteLevel.Moderator, kick);
        Assert.True(own.TryResolve(new[] { "fixship" }, out MyPromoteLevel fixship));
        Assert.Equal(MyPromoteLevel.None, fixship);
        Assert.True(own.Count > 100, "expected the whole command surface, found " + own.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Covers_matches_a_command_or_a_prefix_of_one()
    {
        Assert.True(Levels.Covers(new[] { "admin" }));
        Assert.True(Levels.Covers(new[] { "admin", "probe" }));
        Assert.True(Levels.Covers(new[] { "admin", "probe", "deep" }));
        Assert.False(Levels.Covers(new[] { "adm" }));
        Assert.False(Levels.Covers(new[] { "admin", "nothing" }));
        Assert.False(Levels.Covers(Array.Empty<string>()));
    }

    // ----- the log line for a denied command ------------------------------------------------

    private static DateTime denialClock = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static CapturingLogger UseLog()
    {
        denialClock = denialClock.AddHours(1);
        CapturingLogger log = new CapturingLogger();
        ServerPlugin.Ports.EssentialsPorts.Log = () => log;
        ServerPlugin.Ports.EssentialsPorts.UtcNow = () => denialClock;
        return log;
    }

    [Fact]
    public void A_command_a_rule_denies_is_logged_by_name_without_its_arguments()
    {
        CapturingLogger log = UseLog();
        config.PlayerPermissions = [Deny("Tester", "admin probe")];

        dispatcher.Handle("!ess admin probe secret words", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
        CapturingLogger.Entry entry = Assert.Single(log.Entries);
        Assert.Equal(CapturingLogger.InfoLevel, entry.Level);
        Assert.Equal("{0} was denied command '{1}' by a command permission rule", entry.Message);
        Assert.Equal(new object[] { "Tester", "admin probe" }, entry.Data);
    }

    [Fact]
    public void A_player_who_keeps_typing_a_denied_command_is_logged_once_in_ten_seconds()
    {
        CapturingLogger log = UseLog();
        config.PlayerPermissions = [Deny("Tester", "admin probe")];

        for (int i = 0; i < 5; i++)
            dispatcher.Handle("!ess admin probe", None("Tester"), responder);
        Assert.Single(log.Entries);

        denialClock = denialClock.AddSeconds(10);
        dispatcher.Handle("!ess admin probe", None("Tester"), responder);
        Assert.Equal(2, log.Entries.Count);

        dispatcher.Handle("!ess admin other", None("Tester"), responder);
        Assert.Equal(2, log.Entries.Count);
    }

    [Fact]
    public void A_refusal_by_the_hosts_rank_check_is_not_logged_as_a_rule_denial()
    {
        CapturingLogger log = UseLog();

        dispatcher.Handle("!ess admin probe", None("Tester"), responder);

        Assert.Equal(new[] { NoPermission }, responder.Lines.ToArray());
        Assert.Empty(log.Entries);
    }

    // ----- helpers ------------------------------------------------------------------------

    private static CommandCaller None(string name) => new CommandCaller(1UL, 1L, name, MyPromoteLevel.None);

    private static CommandPermissionRule Allow(string subject, string command) =>
        new CommandPermissionRule
        {
            Subject = subject,
            Command = command,
            Allowed = true,
            Scope = PermissionScope.Both,
        };

    private static CommandPermissionRule Deny(string subject, string command) =>
        new CommandPermissionRule
        {
            Subject = subject,
            Command = command,
            Allowed = false,
            Scope = PermissionScope.Both,
        };

    [CommandRoot("ess", "Essentials", "Test commands")]
    public sealed class LentModule : CommandModule
    {
        // Every command runs on a new object; these tell a test which command really ran.
        public static int Runs { get; set; }
        public static int OtherRuns { get; set; }

        [Command("open", "Open to everyone.")]
        [Permission(MyPromoteLevel.None)]
        public string Open() => "open";

        [Command("admin probe", "Reports who runs it and with which rank.")]
        [Permission(MyPromoteLevel.Admin)]
        public string Probe()
        {
            Runs++;
            CommandCaller caller = Context.Caller;
            return "probe as " + caller.PromoteLevel + " " + caller.Name + " " + caller.SteamId + " " + caller.IdentityId;
        }

        [Command("admin probe deep", "A command below another one.")]
        [Permission(MyPromoteLevel.Admin)]
        public string Deep(string argument = "") => "deep " + argument;

        [Command("admin other", "Another admin command.")]
        [Permission(MyPromoteLevel.Admin)]
        public string Other()
        {
            OtherRuns++;
            return "other";
        }

        [Command("admin mod", "A moderator command.")]
        [Permission(MyPromoteLevel.Moderator)]
        public string Moderate() => "mod as " + Context.Caller.PromoteLevel;

        [Command("admin owneronly", "Needs Owner.")]
        [Permission(MyPromoteLevel.Owner)]
        public string OwnerOnly() => "owner stuff";

        [Command("unmarked", "Has no Permission attribute, so it needs Admin.")]
        public string Unmarked() => "unmarked";
    }

    [CommandRoot("zed", "Zed", "Another root")]
    public sealed class OtherRootModule : CommandModule
    {
        [Command("boss", "Needs Admin.")]
        [Permission(MyPromoteLevel.Admin)]
        public string Boss() => "boss";
    }

    private sealed class CaptureResponder : ICommandResponder
    {
        public List<string> Lines { get; } = new List<string>();

        public void Send(in CommandReply reply, in CommandCaller caller)
        {
            if (reply.HasContent)
                Lines.Add(reply.Text ?? "");
        }
    }
}
