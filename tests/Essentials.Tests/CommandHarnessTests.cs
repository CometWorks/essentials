using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Ports;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>The command harness itself: a command goes through the host dispatcher and the ports are put back.</summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class CommandHarnessTests
{
    [Fact]
    public void A_command_runs_through_the_host_dispatcher_and_answers_the_caller()
    {
        using CommandHarness harness = new CommandHarness(typeof(HarnessModule));

        CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.None, "!harness ping"));

        Assert.True(harness.LastHandled);
        Assert.Equal("pong", reply.Text);
        Assert.Equal("White", reply.Font);
        // Magnetar signs replies with the module title since 2.4.3.20, before that with the prefix
        Assert.Equal("Harness", reply.Author, ignoreCase: true);
        Assert.Empty(harness.Failures);
    }

    [Fact]
    public void A_line_for_no_registered_command_is_not_handled()
    {
        using CommandHarness harness = new CommandHarness(typeof(HarnessModule));

        Assert.Empty(harness.Run(Callers.None, "!nothing here"));
        Assert.False(harness.LastHandled);
    }

    [Fact]
    public void An_unknown_subcommand_gets_the_hosts_error_reply()
    {
        using CommandHarness harness = new CommandHarness(typeof(HarnessModule));

        CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.None, "!harness nope"));

        Assert.Equal("Unknown command. Try !harness help", reply.Text);
        Assert.Equal("Red", reply.Font);
        Assert.Equal("Harness", reply.Author);
    }

    [Fact]
    public void Disposing_the_harness_puts_the_real_ports_back()
    {
        FakeServerAdmin fake;
        using (CommandHarness harness = new CommandHarness(typeof(HarnessModule)))
        {
            fake = harness.Admin;
            Assert.Same(fake, EssentialsPorts.Admin);
            Assert.Same(harness.Players, EssentialsPorts.Players);
        }

        Assert.NotSame(fake, EssentialsPorts.Admin);
        Assert.IsNotType<FakePlayerDirectory>(EssentialsPorts.Players);
    }

    [Fact]
    public void The_logger_is_never_null_even_without_a_plugin()
    {
        EssentialsPorts.Reset();
        EssentialsPorts.Log = () => null;
        try
        {
            Assert.NotNull(EssentialsPorts.Logger);
            EssentialsPorts.Logger.Info("nothing is listening");
        }
        finally
        {
            EssentialsPorts.Reset();
        }
    }

    [CommandRoot("harness", "Harness", "Commands that only the harness tests use")]
    public sealed class HarnessModule : CommandModule
    {
        [Command("ping", "Answers pong.")]
        [Permission(MyPromoteLevel.None)]
        public string Ping() => "pong";
    }
}
