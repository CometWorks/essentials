using System;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using HarmonyLib;
using PluginSdk.Commands;
using ServerPlugin.Features.Administration;
using Shared.Config;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>What happens to commands when the permission guard cannot be installed on the host's dispatcher.</summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class CommandLockdownTests : IDisposable
{
    private readonly PluginConfig config = new PluginConfig { EnableCommandPermissions = true };
    private readonly CommandRegistry registry = new CommandRegistry();
    private readonly CommandDispatcher dispatcher;
    private readonly CaptureResponder responder = new CaptureResponder();
    private readonly ICommandRegistrar previousHost = ServerCommands.Registrar;
    private readonly bool wasInstalled = CommandPermissions.IsInstalled;

    public CommandLockdownTests()
    {
        CommandPermissions.ConfigProvider = () => config;
        registry.RegisterModule(typeof(OpenModule), "Essentials.Tests");
        dispatcher = new CommandDispatcher(registry);
        ServerCommands.Registrar = new Host(registry);
        Assert.False(CommandPermissions.TryInstall(null, null));
    }

    public void Dispose()
    {
        // Gives the ranks back and forgets this test's registry.
        CommandPermissions.ResetLockdown();
        ServerCommands.Registrar = previousHost;
        CommandPermissions.IsInstalled = wasInstalled;
        CommandPermissions.ConfigProvider = CommandPermissions.PortsConfig;
    }

    [Theory]
    [InlineData(MyPromoteLevel.None, "!lock open", false)]
    [InlineData(MyPromoteLevel.SpaceMaster, "!lock open", false)]
    [InlineData(MyPromoteLevel.None, "!lock", false)]
    [InlineData(MyPromoteLevel.Admin, "!lock open", true)]
    [InlineData(MyPromoteLevel.Owner, "!lock", true)]
    [InlineData(MyPromoteLevel.Admin, "!lock owner", false)]
    [InlineData(MyPromoteLevel.Owner, "!lock owner", true)]
    public void Only_admins_can_use_commands_without_the_guard(
        MyPromoteLevel rank,
        string line,
        bool runs
    )
    {
        Assert.True(CommandPermissions.UpdateLockdown(null));

        Assert.True(dispatcher.Handle(line, Caller(rank), responder));

        Assert.Equal(runs, responder.Lines.Contains("ran"));
    }

    [Fact]
    public void Commands_added_later_are_covered_by_the_next_update()
    {
        CommandPermissions.UpdateLockdown(null);
        registry.RegisterModule(typeof(LateModule), "Another.Plugin");
        CommandPermissions.UpdateLockdown(null);

        dispatcher.Handle("!late open", Caller(MyPromoteLevel.None), responder);

        Assert.DoesNotContain("ran", responder.Lines);
    }

    [Fact]
    public void Commands_keep_their_ranks_while_the_rules_are_off()
    {
        CommandPermissions.UpdateLockdown(null);
        config.EnableCommandPermissions = false;
        CommandPermissions.UpdateLockdown(null);

        dispatcher.Handle("!lock open", Caller(MyPromoteLevel.None), responder);

        Assert.Contains("ran", responder.Lines);
    }

    [Fact]
    public void Switching_on_stays_on_when_commands_can_be_kept_to_admins()
    {
        using CommandHarness harness = new CommandHarness(typeof(PermissionsCommands));
        harness.Config = config;
        config.EnableCommandPermissions = false;

        CommandHarness.RecordedReply on = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin permissions on")
        );

        Assert.Contains("Only Admins and Owners", on.Text, StringComparison.Ordinal);
        Assert.True(config.EnableCommandPermissions);
    }

    [Fact]
    public void An_unknown_host_is_reported_once()
    {
        ServerCommands.Registrar = null;
        CapturingLogger log = new CapturingLogger();

        Assert.False(CommandPermissions.UpdateLockdown(log));
        Assert.False(CommandPermissions.UpdateLockdown(log));

        Assert.Equal(CapturingLogger.ErrorLevel, Assert.Single(log.Entries).Level);
    }

    [Theory]
    [InlineData(MyPromoteLevel.None, false)]
    [InlineData(MyPromoteLevel.Admin, true)]
    public void A_check_that_fails_refuses_everyone_below_admin(MyPromoteLevel rank, bool runs)
    {
        Harmony harmony = new Harmony("essentials.tests.lockdown." + Guid.NewGuid().ToString("N"));
        CommandPermissions.LevelProvider = () => throw new InvalidOperationException("broken");
        try
        {
            Assert.True(CommandPermissions.TryInstall(harmony, null));

            Assert.True(dispatcher.Handle("!lock open", Caller(rank), responder));
            Assert.False(dispatcher.Handle("hello", Caller(rank), responder));

            Assert.Equal(runs, responder.Lines.Contains("ran"));
        }
        finally
        {
            CommandPermissions.LevelProvider = CommandPermissions.DefaultLevels;
            CommandPermissions.Uninstall(harmony);
        }
    }

    [Fact]
    public void The_guard_can_be_taken_off_again()
    {
        config.PlayerPermissions =
        [
            new CommandPermissionRule
            {
                Subject = "*",
                Command = "*",
                Allowed = false,
                Scope = PermissionScope.Both,
            },
        ];
        Harmony harmony = new Harmony("essentials.tests.lockdown." + Guid.NewGuid().ToString("N"));
        Assert.True(CommandPermissions.TryInstall(harmony, null));

        CommandPermissions.Uninstall(harmony);
        dispatcher.Handle("!lock open", Caller(MyPromoteLevel.None), responder);

        Assert.Contains("ran", responder.Lines);
    }

    [Fact]
    public void Aliases_still_work_with_the_guard_installed()
    {
        Harmony harmony = new Harmony("essentials.tests.lockdown." + Guid.NewGuid().ToString("N"));
        config.EnableCommandPermissions = false;
        try
        {
            Assert.True(CommandPermissions.TryInstall(harmony, null));
            dispatcher.SetAliases([new("!short", "!lock open")]);

            Assert.True(dispatcher.Handle("!short", Caller(MyPromoteLevel.None), responder));

            Assert.Contains("ran", responder.Lines);
        }
        finally
        {
            CommandPermissions.Uninstall(harmony);
        }
    }

    private static CommandCaller Caller(MyPromoteLevel rank) =>
        new CommandCaller(1UL, 1L, "Tester", rank);

    private sealed class CaptureResponder : ICommandResponder
    {
        public System.Collections.Generic.List<string> Lines { get; } = [];

        public void Send(in CommandReply reply, in CommandCaller caller) => Lines.Add(reply.Text);
    }

    private sealed class Host(CommandRegistry registry) : ICommandRegistrar
    {
        private readonly CommandRegistry registry = registry;

        public void Register(Assembly assembly) => registry.RegisterAssembly(assembly);

        public void Register(Assembly assembly, params Type[] moduleTypes) =>
            throw new NotSupportedException();
    }
}

[CommandRoot("lock", "Lock", "Lockdown test commands")]
public sealed class OpenModule : CommandModule
{
    [Command("", "Default command"), Permission(MyPromoteLevel.None)]
    public string Default() => "ran";

    [Command("open", "For everyone"), Permission(MyPromoteLevel.None)]
    public string Open() => "ran";

    [Command("owner", "For owners"), Permission(MyPromoteLevel.Owner)]
    public string Owner() => "ran";
}

[CommandRoot("late", "Late", "Registered later")]
public sealed class LateModule : CommandModule
{
    [Command("open", "For everyone"), Permission(MyPromoteLevel.None)]
    public string Open() => "ran";
}
