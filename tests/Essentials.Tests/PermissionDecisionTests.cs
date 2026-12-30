using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PluginSdk.Commands;
using ServerPlugin;
using ServerPlugin.Features.Administration;
using Shared.Config;
using Shared.Tools;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

[Collection(EssentialsStaticsCollection.Name)]
public sealed class PermissionDecisionTests : IDisposable
{
    private readonly PluginConfig config = new PluginConfig
    {
        EnableCommandPermissions = true,
    };

    public PermissionDecisionTests()
    {
        CommandPermissions.ConfigProvider = () => config;
    }

    public void Dispose()
    {
        CommandPermissions.ConfigProvider = () => null;
    }

    [Fact]
    public void Console_and_owner_always_pass()
    {
        config.PlayerPermissions =
        [
            Deny("Server", "*"),
            Deny("Owner", "*"),
        ];

        Assert.True(CommandPermissions.IsAllowed(Console("Server"), "!ess fixship"));
        Assert.True(
            CommandPermissions.IsAllowed(
                new CommandCaller(2, 2, "Owner", MyPromoteLevel.Owner),
                "!ess fixship"
            )
        );
    }

    /// <summary>
    /// The guard replaces the first step of the host's dispatcher, so it accepts only versions of that
    /// method that were read and tested. A Magnetar that changes the method fails here before it
    /// stops the plugin from loading on a server.
    /// </summary>
    [Fact]
    public void The_dispatcher_of_the_referenced_Magnetar_is_a_known_one()
    {
        MethodInfo prefix = typeof(CommandPermissionPatch).GetMethod(nameof(CommandPermissionPatch.Prefix))!;
        MethodInfo verify = typeof(EnsureCode).GetMethod(
            "Verify",
            BindingFlags.NonPublic | BindingFlags.Static,
            null,
            [typeof(MethodInfo)],
            null
        )!;

        var changes = (IEnumerable<CodeChange>)verify.Invoke(null, [prefix])!;

        Assert.Empty(changes.Select(change => change.ToString()));
    }

    [Fact]
    public void A_player_deny_beats_a_role_allow()
    {
        config.PlayerPermissions = [Deny("Tester", "fixship")];
        config.GameRolePermissions = [Allow("None", "*")];

        Assert.False(CommandPermissions.IsAllowed(None("Tester"), "!ess fixship"));
        Assert.True(CommandPermissions.IsAllowed(None("Other"), "!ess fixship"));
    }

    // The host takes both forms of the prefix, so a rule has to hold for both
    [Theory]
    [InlineData("!ess fixship")]
    [InlineData("\uFF01ess fixship")]
    public void A_deny_holds_for_both_forms_of_the_prefix(string line)
    {
        config.PlayerPermissions = [Deny("Tester", "fixship")];

        Assert.False(CommandPermissions.IsAllowed(None("Tester"), line));
        Assert.True(CommandPermissions.IsAllowed(None("Other"), line));
    }

    [Fact]
    public void The_longest_matching_rule_wins()
    {
        config.GameRolePermissions =
        [
            Deny("None", "admin"),
            Allow("None", "admin pcu count"),
        ];

        Assert.False(CommandPermissions.IsAllowed(None("Tester"), "!ess admin fixship"));
        Assert.True(CommandPermissions.IsAllowed(None("Tester"), "!ess admin pcu count"));
    }

    [Fact]
    public void Deny_wins_a_tie()
    {
        config.PlayerPermissions =
        [
            Allow("Tester", "fixship"),
            Deny("Tester", "fixship"),
        ];

        Assert.False(CommandPermissions.IsAllowed(None("Tester"), "!ess fixship"));
    }

    [Fact]
    public void Permissions_are_off_by_default()
    {
        config.EnableCommandPermissions = false;
        config.PlayerPermissions = [Deny("Tester", "*")];

        Assert.True(CommandPermissions.IsAllowed(None("Tester"), "!ess fixship"));
    }

    [Fact]
    public void The_guard_patch_denies_through_the_host_dispatcher()
    {
        config.PlayerPermissions = [Deny("Tester", "test ping")];

        CommandRegistry registry = new CommandRegistry();
        registry.RegisterModule(typeof(TestModule), "Essentials.Tests");
        CommandDispatcher dispatcher = new CommandDispatcher(registry);
        CaptureResponder responder = new CaptureResponder();

        Harmony harmony = new Harmony("essentials.tests." + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(CommandPermissions.TryInstall(harmony, null));
            Assert.True(dispatcher.Handle("!test ping", None("Tester"), responder));
            Assert.Contains(responder.Lines, line => SharedText.ContainsOrdinal(line, "do not have permission"));
            Assert.DoesNotContain("pong", responder.Lines, StringComparer.Ordinal);
        }
        finally
        {
            foreach (MethodBase patched in harmony.GetPatchedMethods().ToList())
                harmony.Unpatch(patched, HarmonyPatchType.All, harmony.Id);
        }
    }

    private static CommandCaller None(string name) =>
        new CommandCaller(1UL, 1L, name, MyPromoteLevel.None);

    private static CommandCaller Console(string name) =>
        new CommandCaller(0UL, 0L, name, MyPromoteLevel.Owner, isConsole: true);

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

    [CommandRoot("test", "Test", "Test commands")]
    public sealed class TestModule : CommandModule
    {
        [Command("ping", "Answer pong.")]
        [Permission(MyPromoteLevel.None)]
        public string Ping() => "pong";
    }

    private sealed class CaptureResponder : ICommandResponder
    {
        public List<string> Lines { get; } = new List<string>();

        public void Send(in CommandReply reply, in CommandCaller caller)
        {
            if (reply.HasContent)
                Lines.Add(reply.Text);
        }
    }
}
