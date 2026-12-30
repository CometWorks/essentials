using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using Shared.Config;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>The !ess admin permissions commands, run through the host dispatcher against fakes.</summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class PermissionsCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string NotLoaded = "Configuration is not loaded.";

    private readonly CommandHarness harness = new CommandHarness(typeof(PermissionsCommands));

    private readonly bool wasInstalled = CommandPermissions.IsInstalled;

    public PermissionsCommandsTests()
    {
        CommandPermissions.IsInstalled = true;
        harness
            .Players.AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester");
    }

    public void Dispose()
    {
        CommandPermissions.IsInstalled = wasInstalled;
        harness.Dispose();
    }

    [Fact]
    public void Switching_on_stays_off_when_nothing_can_enforce_the_rules()
    {
        CommandPermissions.IsInstalled = false;
        harness.Config = new PluginConfig { EnableCommandPermissions = false };
        ICommandRegistrar previousHost = ServerCommands.Registrar;
        ServerCommands.Registrar = null; // No command table to keep to Admins either.
        try
        {
            CommandHarness.RecordedReply on = Assert.Single(
                harness.Run(Callers.Admin, "!ess admin permissions on")
            );

            Assert.Contains("are off", on.Text, StringComparison.Ordinal);
            Assert.Contains("cannot be enforced", on.Text, StringComparison.Ordinal);
            Assert.False(harness.Config.EnableCommandPermissions);
        }
        finally
        {
            CommandPermissions.ResetLockdown();
            ServerCommands.Registrar = previousHost;
        }
    }

    [Fact]
    public void Overview_reports_the_state_and_the_rule_counts()
    {
        harness.Config = new PluginConfig
        {
            EnableCommandPermissions = false,
            PlayerPermissions = [Deny("Tester", "fixship")],
            GameRolePermissions = [Allow("None", "*"), Deny("Scripter", "admin")],
        };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions")
        );

        Assert.Equal(
            "Command permissions are off. 1 player rule(s), 2 game-role rule(s), 0 Discord-role rule(s).",
            reply.Text
        );
    }

    [Theory]
    [InlineData("!ess admin permissions")]
    [InlineData("!ess admin permissions on")]
    [InlineData("!ess admin permissions off")]
    public void An_unloaded_configuration_is_reported(string line)
    {
        harness.Config = null;

        CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.Admin, line));

        Assert.Equal(NotLoaded, reply.Text);
    }

    [Fact]
    public void List_with_an_unloaded_configuration_prints_nothing()
    {
        harness.Config = null;

        Assert.Empty(harness.Run(Callers.Admin, "!ess admin permissions list"));
        Assert.True(harness.LastHandled);
    }

    [Fact]
    public void On_and_off_flip_the_switch()
    {
        PluginConfig config = new PluginConfig { EnableCommandPermissions = false };
        harness.Config = config;

        CommandHarness.RecordedReply on = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions on")
        );
        Assert.Equal("Command permissions are now on.", on.Text);
        Assert.True(config.EnableCommandPermissions);

        CommandHarness.RecordedReply off = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions off")
        );
        Assert.Equal("Command permissions are now off.", off.Text);
        Assert.False(config.EnableCommandPermissions);
    }

    [Fact]
    public void A_deny_rule_takes_effect_when_the_command_switches_permissions_on()
    {
        harness.Config = new PluginConfig
        {
            EnableCommandPermissions = false,
            PlayerPermissions = [Deny("Tester", "fixship")],
        };
        CommandCaller tester = new CommandCaller(
            Callers.TesterSteamId,
            Callers.TesterIdentityId,
            "Tester",
            MyPromoteLevel.None
        );

        Assert.True(CommandPermissions.IsAllowed(tester, "!ess fixship"));

        harness.Run(Callers.Admin, "!ess admin permissions on");
        Assert.False(CommandPermissions.IsAllowed(tester, "!ess fixship"));

        harness.Run(Callers.Admin, "!ess admin permissions off");
        Assert.True(CommandPermissions.IsAllowed(tester, "!ess fixship"));
    }

    [Theory]
    [InlineData(MyPromoteLevel.Moderator, true)]
    [InlineData(MyPromoteLevel.Moderator, false)]
    [InlineData(MyPromoteLevel.SpaceMaster, true)]
    [InlineData(MyPromoteLevel.SpaceMaster, false)]
    [InlineData(MyPromoteLevel.None, true)]
    [InlineData(MyPromoteLevel.None, false)]
    public void Below_Admin_the_switch_commands_are_refused_and_change_nothing(
        MyPromoteLevel level,
        bool turnOn
    )
    {
        PluginConfig config = new PluginConfig { EnableCommandPermissions = !turnOn };
        harness.Config = config;
        string line = turnOn ? "!ess admin permissions on" : "!ess admin permissions off";

        CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

        Assert.Equal(NoPermission, reply.Text);
        Assert.Equal("Red", reply.Font);
        Assert.Equal("Essentials", reply.Author);
        Assert.Equal(!turnOn, config.EnableCommandPermissions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_and_console_can_switch_permissions(bool console)
    {
        PluginConfig config = new PluginConfig { EnableCommandPermissions = false };
        harness.Config = config;
        CommandCaller caller = console ? Callers.Console : Callers.Owner;

        CommandHarness.RecordedReply on = Assert.Single(
            harness.Run(caller, "!ess admin permissions on")
        );
        Assert.Equal("Command permissions are now on.", on.Text);
        Assert.True(config.EnableCommandPermissions);

        CommandHarness.RecordedReply off = Assert.Single(
            harness.Run(caller, "!ess admin permissions off")
        );
        Assert.Equal("Command permissions are now off.", off.Text);
        Assert.False(config.EnableCommandPermissions);
    }

    [Fact]
    public void List_prints_one_line_per_rule()
    {
        harness.Config = new PluginConfig
        {
            PlayerPermissions = [Deny("Tester", "fixship")],
            GameRolePermissions = [Allow("None", "*")],
        };

        IReadOnlyList<CommandHarness.RecordedReply> replies = harness.Run(
            Callers.Admin,
            "!ess admin permissions list"
        );

        Assert.Equal(
            new[] { "Player 'Tester': deny 'fixship' [Both]", "Game role 'None': allow '*' [Both]" },
            replies.Select(reply => reply.Text).ToArray()
        );
    }

    [Fact]
    public void List_without_rules_says_so()
    {
        harness.Config = new PluginConfig();

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions list")
        );

        Assert.Equal("No command permission rules are configured.", reply.Text);
    }

    [Fact]
    public void Check_explains_a_denial_for_an_online_player()
    {
        harness.Config = new PluginConfig
        {
            EnableCommandPermissions = true,
            PlayerPermissions = [Deny("Tester", "fixship")],
        };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions check Tester fixship")
        );

        Assert.Equal("'fixship' is denied for Tester.", reply.Text);
    }

    [Fact]
    public void Check_says_so_when_permissions_are_off()
    {
        harness.Config = new PluginConfig
        {
            EnableCommandPermissions = false,
            PlayerPermissions = [Deny("Tester", "fixship")],
        };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions check Tester fixship")
        );

        Assert.Equal("Permissions are off; 'fixship' is allowed.", reply.Text);
    }

    [Fact]
    public void Check_for_a_player_who_is_not_online_says_so()
    {
        harness.Config = new PluginConfig { EnableCommandPermissions = true };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions check Ghost fixship")
        );

        Assert.Equal("Player 'Ghost' is not online.", reply.Text);
    }

    [Fact]
    public void Check_for_an_offline_identity_says_not_online()
    {
        harness.Players.AddOffline(76561198000000004UL, 204, "Sleeper");
        harness.Config = new PluginConfig { EnableCommandPermissions = true };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions check Sleeper fixship")
        );

        Assert.Equal("Player 'Sleeper' is not online.", reply.Text);
    }

    [Fact]
    public void Check_uses_the_promote_level_the_server_holds()
    {
        harness.Admin.Levels[Callers.BobSteamId] = MyPromoteLevel.Owner;
        harness.Config = new PluginConfig
        {
            EnableCommandPermissions = true,
            PlayerPermissions = [Deny("Bob", "fixship")],
        };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions check Bob fixship")
        );

        Assert.Equal("'fixship' is allowed for Bob.", reply.Text);
    }

    [Fact]
    public void Check_accepts_an_identity_id()
    {
        harness.Config = new PluginConfig
        {
            EnableCommandPermissions = true,
            GameRolePermissions = [Deny("None", "fixship")],
        };

        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions check 202 fixship")
        );

        Assert.Equal("'fixship' is denied for Bob.", reply.Text);
    }

    [Fact]
    public void Every_command_of_the_class_needs_Admin()
    {
        MethodInfo[] commands = typeof(PermissionsCommands)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttribute<CommandAttribute>() != null)
            .ToArray();

        Assert.NotEmpty(commands);
        foreach (MethodInfo command in commands)
        {
            PermissionAttribute? permission = command.GetCustomAttribute<PermissionAttribute>();
            Assert.NotNull(permission);
            Assert.Equal(MyPromoteLevel.Admin, permission.Level);
        }
    }

    private static CommandPermissionRule Deny(string subject, string command) =>
        new CommandPermissionRule
        {
            Subject = subject,
            Command = command,
            Allowed = false,
            Scope = PermissionScope.Both,
        };

    private static CommandPermissionRule Allow(string subject, string command) =>
        new CommandPermissionRule
        {
            Subject = subject,
            Command = command,
            Allowed = true,
            Scope = PermissionScope.Both,
        };
}
