using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Features.Automation;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Core;
using Shared.Tools;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The auto command verbs (say, broadcast, notify, save, reload, restart, stop, runauto,
/// cancelauto, listauto) and the voting commands, run through the host dispatcher against the
/// fake messenger, the fake server lifecycle and a real executor that has no game behind it.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class AutoCommandsModuleTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string VotingUnavailable = "Voting is not available.";
    private const string NoVote = "No vote is in progress.";
    private const string AutoUnavailable = "Auto commands are not available.";

    private readonly CommandHarness harness = new CommandHarness(typeof(AutoCommandsModule));
    private readonly FakePlayerMessenger messenger = new FakePlayerMessenger();
    private readonly FakeServerLifecycle lifecycle = new FakeServerLifecycle();
    private readonly CapturingLogger log = new CapturingLogger();
    private readonly List<string> executed = new List<string>();
    private AutoCommandExecutor? executor;

    public AutoCommandsModuleTests()
    {
        EssentialsPorts.Messenger = messenger;
        EssentialsPorts.Lifecycle = lifecycle;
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

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private string?[] Lines(CommandCaller caller, string line) =>
        harness.Run(caller, line).Select(reply => reply.Text).ToArray();

    private static AutoCommand Auto(string name, AutoTrigger trigger = AutoTrigger.Disabled) =>
        new AutoCommand
        {
            Name = name,
            Trigger = trigger,
            TriggerRatio = 0.5f,
            Steps = [new CommandStep { Action = StepAction.None }],
        };

    private AutoCommandExecutor UseExecutor(PluginConfig configuration)
    {
        executor?.Dispose();
        harness.Config = configuration;
        AutoCommandExecutor created = new AutoCommandExecutor(configuration, log);

        // The executor installs its own step runner, which reaches the game; the tests record instead.
        StepDirector.StepExecutor = step => executed.Add(step.Command);
        executor = created;
        return created;
    }

    private AutoCommandExecutor UseExecutor(params AutoCommand[] commands) =>
        UseExecutor(new PluginConfig { AutoCommands = commands.ToList() });

    private static List<StepDirector.RunInfo> Runs() => StepDirector.SnapshotDetails();

    // permission levels

    [Fact]
    public void Every_command_has_the_expected_permission_level()
    {
        Dictionary<string, MyPromoteLevel> expected = new Dictionary<string, MyPromoteLevel>(
            StringComparer.Ordinal
        )
        {
            ["admin say"] = MyPromoteLevel.Admin,
            ["admin broadcast"] = MyPromoteLevel.Admin,
            ["admin notify"] = MyPromoteLevel.Admin,
            ["admin save"] = MyPromoteLevel.Admin,
            ["admin reload"] = MyPromoteLevel.Admin,
            ["admin restart"] = MyPromoteLevel.Admin,
            ["admin stop"] = MyPromoteLevel.Admin,
            ["admin runauto"] = MyPromoteLevel.Admin,
            ["admin cancelauto"] = MyPromoteLevel.Admin,
            ["admin cancelautobyindex"] = MyPromoteLevel.Admin,
            ["admin listauto"] = MyPromoteLevel.Admin,
            ["vote yes"] = MyPromoteLevel.None,
            ["vote no"] = MyPromoteLevel.None,
            ["vote list"] = MyPromoteLevel.None,
            ["admin vote cancel"] = MyPromoteLevel.Admin,
            ["admin vote debug"] = MyPromoteLevel.Admin,
            ["admin vote reset"] = MyPromoteLevel.Admin,
            ["vote"] = MyPromoteLevel.None,
        };
        Dictionary<string, MyPromoteLevel> actual = new Dictionary<string, MyPromoteLevel>(
            StringComparer.Ordinal
        );

        foreach (
            MethodInfo method in typeof(AutoCommandsModule).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )
        )
        {
            CommandAttribute? command = method.GetCustomAttribute<CommandAttribute>();
            if (command == null)
                continue;

            PermissionAttribute? permission = method.GetCustomAttribute<PermissionAttribute>();
            Assert.NotNull(permission);
            actual[command.Command] = permission.Level;
        }

        Assert.Equal(expected.Count, actual.Count);
        foreach (KeyValuePair<string, MyPromoteLevel> pair in expected)
        {
            Assert.True(actual.TryGetValue(pair.Key, out MyPromoteLevel level), pair.Key + " is not a command");
            Assert.Equal(pair.Value, level);
        }
    }

    [Theory]
    [InlineData(MyPromoteLevel.None)]
    [InlineData(MyPromoteLevel.Scripter)]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Admin_commands_are_refused_below_Admin_and_change_nothing(MyPromoteLevel level)
    {
        UseExecutor(
            new PluginConfig
            {
                OnRestartSequence = "Morning",
                OnShutdownSequence = "Morning",
                AutoCommands = [Auto("Morning")],
            }
        );

        foreach (
            string line in new[]
            {
                "!ess admin say hello",
                "!ess admin broadcast hello",
                "!ess admin notify hello",
                "!ess admin save",
                "!ess admin reload",
                "!ess admin restart",
                "!ess admin restart now",
                "!ess admin stop",
                "!ess admin stop now",
                "!ess admin runauto Morning",
                "!ess admin cancelauto Morning",
                "!ess admin cancelautobyindex 1",
                "!ess admin listauto",
                "!ess admin vote cancel",
                "!ess admin vote debug",
                "!ess admin vote reset",
            }
        )
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
            Assert.Equal("Essentials", reply.Author);
        }

        Assert.Empty(lifecycle.Calls);
        Assert.Equal(0, messenger.TotalCount);
        Assert.Empty(Runs());
        Assert.Empty(harness.Failures);
    }

    // say, broadcast, notify

    [Fact]
    public void Say_sends_the_joined_words_to_everyone_as_Server()
    {
        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin say Server restarts soon")
        );

        Assert.Equal("Server restarts soon", reply.Text);
        Assert.Equal("White", reply.Font);
        Assert.Equal("Server", reply.Author);
    }

    [Fact]
    public void Broadcast_sends_the_joined_words_to_everyone_as_Server()
    {
        CommandHarness.RecordedReply reply = Assert.Single(
            harness.Run(Callers.Admin, "!ess admin broadcast Event starts now")
        );

        Assert.Equal("Event starts now", reply.Text);
        Assert.Equal("White", reply.Font);
        Assert.Equal("Server", reply.Author);
    }

    [Theory]
    [InlineData("say", "Usage: !ess admin say <message>")]
    [InlineData("broadcast", "Usage: !ess admin broadcast <message>")]
    public void Say_and_broadcast_without_words_give_the_usage(string verb, string usage)
    {
        CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.Admin, "!ess admin " + verb));

        Assert.Equal(usage, reply.Text);
        Assert.Equal("Red", reply.Font);
    }

    [Fact]
    public void Notify_shows_the_message_to_everyone_with_the_default_time_and_font()
    {
        string? text = Reply(Callers.Admin, "!ess admin notify Hello");

        Assert.Equal("Notification sent.", text);
        FakePlayerMessenger.SentNotification sent = Assert.Single(messenger.Notifications);
        Assert.Equal("Hello", sent.Text);
        Assert.Equal(5000, sent.DurationMs);
        Assert.Equal("White", sent.Font);
        Assert.Equal(0L, sent.IdentityId);
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void Notify_passes_the_time_and_font_it_was_given()
    {
        string? text = Reply(Callers.Admin, "!ess admin notify \"Back in five\" 8000 Red");

        Assert.Equal("Notification sent.", text);
        FakePlayerMessenger.SentNotification sent = Assert.Single(messenger.Notifications);
        Assert.Equal("Back in five", sent.Text);
        Assert.Equal(8000, sent.DurationMs);
        Assert.Equal("Red", sent.Font);
        Assert.Equal(0L, sent.IdentityId);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void Notify_with_a_time_that_is_not_positive_uses_five_seconds(string duration)
    {
        string? text = Reply(Callers.Admin, "!ess admin notify Hello " + duration);

        Assert.Equal("Notification sent.", text);
        Assert.Equal(5000, Assert.Single(messenger.Notifications).DurationMs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Notify_with_a_blank_message_gives_the_usage_and_shows_nothing(string? message)
    {
        string text = new AutoCommandsModule().Notify(message);

        Assert.Equal("Usage: !ess admin notify <message> [durationMs] [font]", text);
        Assert.Empty(messenger.Notifications);
    }

    // save, reload

    [Theory]
    [InlineData(true, "World saved.")]
    [InlineData(false, "No world is loaded.")]
    public void Save_reports_whether_the_world_was_saved(bool saved, string expected)
    {
        lifecycle.SaveWorldResult = saved;

        string? text = Reply(Callers.Admin, "!ess admin save");

        Assert.Equal(expected, text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveWorldCall }, lifecycle.Calls);
    }

    [Theory]
    [InlineData(true, "Configuration reloaded.")]
    [InlineData(false, "No world is loaded.")]
    public void Reload_reports_whether_the_configuration_was_reloaded(bool reloaded, string expected)
    {
        lifecycle.ReloadConfigResult = reloaded;

        string? text = Reply(Callers.Admin, "!ess admin reload");

        Assert.Equal(expected, text);
        Assert.Equal(new[] { FakeServerLifecycle.ReloadConfigCall }, lifecycle.Calls);
    }

    [Fact]
    public void Save_and_reload_work_for_an_Owner_and_for_the_console()
    {
        Assert.Equal("World saved.", Reply(Callers.Owner, "!ess admin save"));
        Assert.Equal("Configuration reloaded.", Reply(Callers.Console, "!ess admin reload"));
        Assert.Equal(
            new[] { FakeServerLifecycle.SaveWorldCall, FakeServerLifecycle.ReloadConfigCall },
            lifecycle.Calls
        );
    }

    // restart

    [Fact]
    public void Restart_without_a_configured_sequence_restarts_now()
    {
        UseExecutor(Auto("Morning"));

        string? text = Reply(Callers.Admin, "!ess admin restart");

        Assert.Equal("Restarting the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndRestartCall }, lifecycle.Calls);
        Assert.Empty(Runs());
    }

    [Fact]
    public void Restart_without_an_executor_restarts_now()
    {
        string? text = Reply(Callers.Admin, "!ess admin restart");

        Assert.Equal("Restarting the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndRestartCall }, lifecycle.Calls);
    }

    [Fact]
    public void Restart_runs_the_configured_sequence_instead_of_restarting()
    {
        UseExecutor(new PluginConfig { OnRestartSequence = "Countdown", AutoCommands = [Auto("Countdown")] });

        string? text = Reply(Callers.Admin, "!ess admin restart");

        Assert.Equal("Restart sequence 'Countdown' started.", text);
        Assert.Empty(lifecycle.Calls);
        Assert.Equal("Countdown", Assert.Single(Runs()).Source);
    }

    [Theory]
    [InlineData(false, "now")]
    [InlineData(false, "NOW")]
    [InlineData(true, "")]
    public void Restart_now_and_the_console_skip_the_configured_sequence(bool console, string mode)
    {
        UseExecutor(new PluginConfig { OnRestartSequence = "Countdown", AutoCommands = [Auto("Countdown")] });
        CommandCaller caller = console ? Callers.Console : Callers.Admin;

        string? text = Reply(caller, ("!ess admin restart " + mode).TrimEnd());

        Assert.Equal("Restarting the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndRestartCall }, lifecycle.Calls);
        Assert.Empty(Runs());
    }

    [Fact]
    public void Restart_restarts_now_when_the_configured_sequence_does_not_exist()
    {
        UseExecutor(new PluginConfig { OnRestartSequence = "Missing", AutoCommands = [Auto("Countdown")] });

        string? text = Reply(Callers.Admin, "!ess admin restart");

        Assert.Equal("Restarting the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndRestartCall }, lifecycle.Calls);
    }

    [Fact]
    public void Restart_restarts_now_when_the_sequence_cannot_start_because_no_world_is_loaded()
    {
        UseExecutor(new PluginConfig { OnRestartSequence = "Countdown", AutoCommands = [Auto("Countdown")] });
        WorldSession.End();

        string? text = Reply(Callers.Admin, "!ess admin restart");

        Assert.Equal("Restarting the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndRestartCall }, lifecycle.Calls);
    }

    // stop

    [Fact]
    public void Stop_without_a_configured_sequence_stops_now()
    {
        UseExecutor(Auto("Morning"));

        string? text = Reply(Callers.Admin, "!ess admin stop");

        Assert.Equal("Stopping the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndQuitCall }, lifecycle.Calls);
        Assert.Empty(Runs());
    }

    [Fact]
    public void Stop_without_an_executor_stops_now()
    {
        string? text = Reply(Callers.Admin, "!ess admin stop");

        Assert.Equal("Stopping the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndQuitCall }, lifecycle.Calls);
    }

    [Fact]
    public void Stop_runs_the_configured_sequence_instead_of_stopping()
    {
        UseExecutor(new PluginConfig { OnShutdownSequence = "Shutdown", AutoCommands = [Auto("Shutdown")] });

        string? text = Reply(Callers.Admin, "!ess admin stop");

        Assert.Equal("Shutdown sequence 'Shutdown' started.", text);
        Assert.Empty(lifecycle.Calls);
        Assert.Equal("Shutdown", Assert.Single(Runs()).Source);
    }

    [Theory]
    [InlineData(false, "now")]
    [InlineData(false, "Now")]
    [InlineData(true, "")]
    public void Stop_now_and_the_console_skip_the_configured_sequence(bool console, string mode)
    {
        UseExecutor(new PluginConfig { OnShutdownSequence = "Shutdown", AutoCommands = [Auto("Shutdown")] });
        CommandCaller caller = console ? Callers.Console : Callers.Admin;

        string? text = Reply(caller, ("!ess admin stop " + mode).TrimEnd());

        Assert.Equal("Stopping the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndQuitCall }, lifecycle.Calls);
        Assert.Empty(Runs());
    }

    [Fact]
    public void Stop_stops_now_when_the_configured_sequence_does_not_exist()
    {
        UseExecutor(new PluginConfig { OnShutdownSequence = "Missing", AutoCommands = [Auto("Shutdown")] });

        string? text = Reply(Callers.Admin, "!ess admin stop");

        Assert.Equal("Stopping the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndQuitCall }, lifecycle.Calls);
    }

    [Fact]
    public void Restart_and_stop_use_their_own_sequence_names()
    {
        UseExecutor(
            new PluginConfig
            {
                OnRestartSequence = "Countdown",
                OnShutdownSequence = "Shutdown",
                AutoCommands = [Auto("Countdown"), Auto("Shutdown")],
            }
        );

        Assert.Equal("Shutdown sequence 'Shutdown' started.", Reply(Callers.Admin, "!ess admin stop"));
        Assert.Equal("Shutdown", Assert.Single(Runs()).Source);
    }

    // runauto

    [Fact]
    public void Runauto_without_a_name_gives_the_usage()
    {
        UseExecutor(Auto("Morning"));

        Assert.Equal("Usage: !ess admin runauto <name>", Reply(Callers.Admin, "!ess admin runauto"));
        Assert.Empty(Runs());
    }

    [Fact]
    public void Runauto_without_an_executor_gives_the_usage()
    {
        Assert.Equal("Usage: !ess admin runauto <name>", Reply(Callers.Admin, "!ess admin runauto Morning"));
    }

    [Fact]
    public void Runauto_starts_the_named_auto_command()
    {
        UseExecutor(Auto("Morning"));

        string? text = Reply(Callers.Admin, "!ess admin runauto morning");

        Assert.Equal("Auto command 'morning' started.", text);
        StepDirector.RunInfo run = Assert.Single(Runs());
        Assert.Equal("Morning", run.Source);
    }

    [Fact]
    public void Runauto_joins_the_words_of_a_name_with_spaces()
    {
        UseExecutor(Auto("Night Watch"));

        string? text = Reply(Callers.Admin, "!ess admin runauto Night Watch");

        Assert.Equal("Auto command 'Night Watch' started.", text);
        Assert.Equal("Night Watch", Assert.Single(Runs()).Source);
    }

    [Fact]
    public void Runauto_of_an_unknown_name_says_so_and_starts_nothing()
    {
        UseExecutor(Auto("Morning"));

        Assert.Equal("No auto command named 'Evening'.", Reply(Callers.Admin, "!ess admin runauto Evening"));
        Assert.Empty(Runs());
    }

    [Fact]
    public void Runauto_of_a_command_that_is_already_running_starts_another_copy()
    {
        UseExecutor(Auto("Morning"));
        Reply(Callers.Admin, "!ess admin runauto Morning");

        string? text = Reply(Callers.Admin, "!ess admin runauto Morning");

        Assert.Equal("Auto command 'Morning' started.", text);
        Assert.Equal(2, Runs().Count);
        Assert.DoesNotContain(
            log.Entries,
            candidate => SharedText.ContainsOrdinal(candidate.Message, "is already running")
        );
    }

    [Fact]
    public void Runauto_starts_up_to_eight_copies_and_then_says_so()
    {
        UseExecutor(Auto("Morning"));

        for (int copy = 1; copy <= 8; copy++)
            Assert.Equal("Auto command 'Morning' started.", Reply(Callers.Admin, "!ess admin runauto Morning"));

        Assert.Equal(
            "Auto command 'Morning' already has 8 runs going.",
            Reply(Callers.Admin, "!ess admin runauto Morning")
        );
        Assert.Equal(8, Runs().Count);
    }

    [Fact]
    public void Runauto_starts_again_once_a_copy_has_ended()
    {
        UseExecutor(Auto("Morning"));
        for (int copy = 1; copy <= 8; copy++)
            Reply(Callers.Admin, "!ess admin runauto Morning");

        for (int pass = 0; pass < 4; pass++)
            StepDirector.Update();
        Assert.Empty(Runs());

        Assert.Equal("Auto command 'Morning' started.", Reply(Callers.Admin, "!ess admin runauto Morning"));
    }

    [Fact]
    public void Runauto_refuses_a_command_with_a_step_delay_that_is_not_a_time()
    {
        AutoCommand countdown = Auto("Countdown");
        countdown.Steps =
        [
            new CommandStep { Action = StepAction.Command, Command = "!say five", Delay = "00:5:00x" },
            new CommandStep { Action = StepAction.Command, Command = "!restart" },
        ];
        UseExecutor(countdown);

        Assert.Equal(
            "Auto command 'Countdown' was not started: step 1 has a delay that is not a time.",
            Reply(Callers.Admin, "!ess admin runauto Countdown")
        );
        Assert.Empty(Runs());
    }

    [Fact]
    public void Restart_does_not_start_a_second_countdown_while_the_sequence_runs()
    {
        UseExecutor(new PluginConfig { OnRestartSequence = "Countdown", AutoCommands = [Auto("Countdown")] });
        Reply(Callers.Admin, "!ess admin restart");

        string? text = Reply(Callers.Admin, "!ess admin restart");

        Assert.Equal("Restarting the server...", text);
        Assert.Equal(new[] { FakeServerLifecycle.SaveAndRestartCall }, lifecycle.Calls);
        Assert.Single(Runs());
    }

    [Fact]
    public void Runauto_cannot_start_a_command_without_steps_and_says_so()
    {
        AutoCommand empty = Auto("Empty");
        empty.Steps = new List<CommandStep>();
        UseExecutor(empty);

        Assert.Equal(
            "Auto command 'Empty' was not started: it has no steps.",
            Reply(Callers.Admin, "!ess admin runauto Empty")
        );
        Assert.Empty(Runs());
    }

    [Fact]
    public void Runauto_cannot_start_when_no_world_is_loaded_and_says_so()
    {
        UseExecutor(Auto("Morning"));
        WorldSession.End();

        Assert.Equal(
            "Auto command 'Morning' was not started: no world is loaded.",
            Reply(Callers.Admin, "!ess admin runauto Morning")
        );
        Assert.Empty(Runs());
    }

    [Fact]
    public void Runauto_of_a_command_with_a_list_of_steps_that_is_missing_says_it_has_no_steps()
    {
        AutoCommand missing = Auto("Missing");
        missing.Steps = null!;
        UseExecutor(missing);

        Assert.Equal(
            "Auto command 'Missing' was not started: it has no steps.",
            Reply(Callers.Admin, "!ess admin runauto Missing")
        );
    }

    [Fact]
    public void A_started_run_executes_its_steps_when_the_step_director_runs()
    {
        AutoCommand twoSteps = Auto("Morning");
        twoSteps.Steps =
        [
            new CommandStep { Action = StepAction.Command, Command = "!first" },
            new CommandStep { Action = StepAction.Command, Command = "!second" },
        ];
        UseExecutor(twoSteps);
        Reply(Callers.Admin, "!ess admin runauto Morning");

        for (int pass = 0; pass < 4; pass++)
            StepDirector.Update();

        Assert.Equal(new[] { "!first", "!second" }, executed);
        Assert.Empty(Runs());
    }

    // cancelauto

    [Fact]
    public void Cancelauto_without_a_name_gives_the_usage()
    {
        UseExecutor(Auto("Morning"));

        Assert.Equal("Usage: !ess admin cancelauto <name>", Reply(Callers.Admin, "!ess admin cancelauto"));
    }

    [Fact]
    public void Cancelauto_without_an_executor_gives_the_usage()
    {
        Assert.Equal("Usage: !ess admin cancelauto <name>", Reply(Callers.Admin, "!ess admin cancelauto Morning"));
    }

    [Fact]
    public void Cancelauto_stops_the_running_instances_of_a_command()
    {
        AutoCommand slow = Auto("Morning");
        slow.Steps =
        [
            new CommandStep { Action = StepAction.None, Delay = "00:10:00" },
            new CommandStep { Action = StepAction.None },
        ];
        UseExecutor(slow);
        Reply(Callers.Admin, "!ess admin runauto Morning");
        Assert.Single(Runs());

        string? text = Reply(Callers.Admin, "!ess admin cancelauto Morning");

        Assert.Equal("Cancelled 1 instance(s) of 'Morning'.", text);
        Assert.Empty(Runs());
    }

    [Theory]
    [InlineData("Morning")]
    [InlineData("Unknown")]
    public void Cancelauto_of_a_command_that_is_not_running_says_so(string name)
    {
        UseExecutor(Auto("Morning"));

        Assert.Equal(
            "No running auto command named '" + name + "'.",
            Reply(Callers.Admin, "!ess admin cancelauto " + name)
        );
    }

    [Fact]
    public void Cancelauto_of_a_timed_command_that_is_not_running_still_restarts_its_interval()
    {
        AutoCommand timed = Auto("Morning", AutoTrigger.Timed);
        timed.Interval = "01:00:00";
        AutoCommandExecutor created = UseExecutor(timed);
        Assert.Null(Assert.Single(created.Snapshot().Commands).NextRunUtc);
        DateTime before = DateTime.UtcNow;

        Assert.Equal(
            "No running auto command named 'Morning'.",
            Reply(Callers.Admin, "!ess admin cancelauto Morning")
        );

        DateTime? next = Assert.Single(created.Snapshot().Commands).NextRunUtc;
        Assert.NotNull(next);
        Assert.True(next.Value >= before.AddHours(1));
    }

    // cancelautobyindex

    [Fact]
    public void Cancelautobyindex_without_an_executor_says_so_whatever_the_index()
    {
        Assert.Equal(AutoUnavailable, Reply(Callers.Admin, "!ess admin cancelautobyindex 1"));
        Assert.Equal(AutoUnavailable, Reply(Callers.Admin, "!ess admin cancelautobyindex"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" 0")]
    [InlineData(" -3")]
    public void Cancelautobyindex_with_an_index_below_one_gives_the_usage(string argument)
    {
        UseExecutor(Auto("Morning"));
        Reply(Callers.Admin, "!ess admin runauto Morning");

        Assert.Equal(
            "Usage: !ess admin cancelautobyindex <index>",
            Reply(Callers.Admin, "!ess admin cancelautobyindex" + argument)
        );
        Assert.Single(Runs());
    }

    [Fact]
    public void Cancelautobyindex_cancels_the_run_at_that_position()
    {
        UseExecutor(Auto("Morning"));
        Reply(Callers.Admin, "!ess admin runauto Morning");

        string? text = Reply(Callers.Admin, "!ess admin cancelautobyindex 1");

        Assert.Equal("Auto command 'Morning' cancelled.", text);
        Assert.Empty(Runs());
    }

    [Fact]
    public void Cancelautobyindex_past_the_last_run_says_it_is_out_of_range()
    {
        UseExecutor(Auto("Morning"));
        Reply(Callers.Admin, "!ess admin runauto Morning");

        Assert.Equal("2 is out of range.", Reply(Callers.Admin, "!ess admin cancelautobyindex 2"));
        Assert.Single(Runs());
    }

    // listauto

    [Fact]
    public void Listauto_without_an_executor_says_so()
    {
        Assert.Equal(new string?[] { AutoUnavailable }, Lines(Callers.Admin, "!ess admin listauto"));
    }

    [Fact]
    public void Listauto_describes_the_configured_commands_in_name_order()
    {
        AutoCommand timed = Auto("Tick", AutoTrigger.Timed);
        UseExecutor(Auto("Morning"), timed, Auto("Evening", AutoTrigger.Vote));

        Assert.Equal(
            new string?[]
            {
                "Auto commands: 3 configured, 0 running",
                "- Evening [Vote] 1 step(s)",
                "- Morning [Disabled] 1 step(s)",
                "- Tick [Timed] 1 step(s), blocked: interval is not a time",
            },
            Lines(Callers.Admin, "!ess admin listauto")
        );
    }

    [Fact]
    public void Listauto_counts_the_runs_that_are_going()
    {
        UseExecutor(Auto("Morning"));
        Reply(Callers.Admin, "!ess admin runauto Morning");

        string?[] lines = Lines(Callers.Admin, "!ess admin listauto");

        Assert.Equal("Auto commands: 1 configured, 1 running", lines[0]);
        Assert.Equal("Running auto commands:", lines[lines.Length - 2]);
        Assert.Equal("1. Morning (step 1/1)", lines[lines.Length - 1]);
    }

    // votes

    [Fact]
    public void Vote_commands_without_an_executor_say_voting_is_not_available()
    {
        foreach (
            string line in new[]
            {
                "!ess vote",
                "!ess vote Night",
                "!ess vote yes",
                "!ess vote no",
                "!ess vote list",
                "!ess admin vote cancel",
                "!ess admin vote debug",
                "!ess admin vote reset",
            }
        )
        {
            Assert.Equal(VotingUnavailable, Reply(Callers.Admin, line));
        }
    }

    [Fact]
    public void Players_without_a_rank_can_use_the_vote_commands()
    {
        UseExecutor(Auto("Night", AutoTrigger.Vote));

        Assert.Equal(NoVote, Reply(Callers.None, "!ess vote yes"));
        Assert.Equal(NoVote, Reply(Callers.None, "!ess vote no"));
        Assert.Equal("No vote command named 'Party'.", Reply(Callers.None, "!ess vote Party"));
        Assert.Equal(
            "Usage: !ess vote <name> | yes | no | list",
            Reply(Callers.None, "!ess vote")
        );
        Assert.Equal(
            new string?[] { "Vote commands (start with !ess vote <name>):", "- Night" },
            Lines(Callers.None, "!ess vote list")
        );
    }

    [Fact]
    public void Vote_only_starts_commands_whose_trigger_is_Vote()
    {
        UseExecutor(Auto("Morning"));

        Assert.Equal("No vote command named 'Morning'.", Reply(Callers.None, "!ess vote Morning"));
    }

    [Fact]
    public void Vote_list_without_vote_commands_says_so()
    {
        UseExecutor(Auto("Morning"));

        Assert.Equal("No vote commands are configured.", Reply(Callers.None, "!ess vote list"));
    }

    [Fact]
    public void Vote_cancel_and_reset_report_the_state_of_the_vote()
    {
        UseExecutor(Auto("Night", AutoTrigger.Vote));

        Assert.Equal(NoVote, Reply(Callers.Admin, "!ess admin vote cancel"));
        Assert.Equal("Vote state reset.", Reply(Callers.Admin, "!ess admin vote reset"));
        Assert.Equal(0, messenger.TotalCount);
    }

    [Fact]
    public void Vote_debug_lists_the_empty_state()
    {
        UseExecutor(Auto("Night", AutoTrigger.Vote));

        Assert.Equal(
            new string?[]
            {
                "Voting state:",
                "Current vote: (none)",
                "Ends at: (none)",
                "Votes: 0 yes of 0 online (0% yes)",
                "Last vote: (none)",
                "Last result: none",
                "Last yes percent: 0%",
            },
            Lines(Callers.Admin, "!ess admin vote debug")
        );
    }

    [Fact]
    public void No_command_of_the_module_raises_an_error_in_the_host()
    {
        UseExecutor(Auto("Morning"));

        Reply(Callers.Admin, "!ess admin runauto Morning");
        Reply(Callers.Admin, "!ess admin cancelauto Morning");
        Reply(Callers.Admin, "!ess admin save");
        Reply(Callers.None, "!ess vote yes");

        Assert.Empty(harness.Failures);
    }
}
