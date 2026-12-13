using System;
using System.Collections.Generic;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin;
using ServerPlugin.Ports;
using Shared.Config;

namespace Essentials.Tests;

/// <summary>
/// Runs command lines through the host's own registry and dispatcher against the fake ports.
/// Creating it points the Essentials ports at the fakes it exposes; disposing it puts them back
/// and clears any chat mute the commands left behind. Tests that use it belong in the
/// EssentialsStatics collection, because the ports are process-wide.
/// </summary>
internal sealed class CommandHarness : IDisposable
{
    private readonly CommandDispatcher dispatcher;
    private readonly RecordingResponder responder = new RecordingResponder();
    private readonly TestLogger logger = new TestLogger();

    /// <summary>Registers the module types under their command roots and installs the fakes.</summary>
    public CommandHarness(params Type[] modules)
    {
        CommandRegistry registry = new CommandRegistry();
        foreach (Type module in modules)
            registry.RegisterModule(module, "Essentials.Tests");

        dispatcher = new CommandDispatcher(
            registry,
            (message, exception) => Failures.Add(new CommandFailure(message, exception))
        );

        EssentialsPorts.Reset();
        EssentialsPorts.Players = Players;
        EssentialsPorts.Admin = Admin;
        EssentialsPorts.Bank = Bank;
        EssentialsPorts.Factions = Factions;
        EssentialsPorts.Config = () => Config;
        EssentialsPorts.Log = () => logger;
    }

    public FakePlayerDirectory Players { get; } = new FakePlayerDirectory();

    public FakeServerAdmin Admin { get; } = new FakeServerAdmin();

    public FakeBank Bank { get; } = new FakeBank();

    public FakeFactionDirectory Factions { get; } = new FakeFactionDirectory();

    /// <summary>The configuration the plugin reports; set it to null to see an unloaded plugin.</summary>
    public PluginConfig? Config { get; set; } = new PluginConfig();

    /// <summary>What the host's error callback received, in order.</summary>
    public List<CommandFailure> Failures { get; } = new List<CommandFailure>();

    /// <summary>Whether the last line was recognised as a command line.</summary>
    public bool LastHandled { get; private set; }

    /// <summary>Runs a command line as the caller and returns every reply it produced, in order.</summary>
    public IReadOnlyList<RecordedReply> Run(CommandCaller caller, string line)
    {
        responder.Replies.Clear();
        LastHandled = dispatcher.Handle(line, caller, responder);
        return responder.Replies.ToArray();
    }

    public void Dispose()
    {
        foreach (PlayerRecord record in Players.Identities())
            ChatMuteService.Unmute(record.SteamId);

        EssentialsPorts.Reset();
    }

    /// <summary>One reply the dispatcher sent to the responder.</summary>
    public sealed class RecordedReply
    {
        public RecordedReply(string? text, string? font, string? author)
        {
            Text = text;
            Font = font;
            Author = author;
        }

        public string? Text { get; }

        public string? Font { get; }

        public string? Author { get; }
    }

    /// <summary>One call of the host's error callback.</summary>
    public sealed class CommandFailure
    {
        public CommandFailure(string message, Exception exception)
        {
            Message = message;
            Exception = exception;
        }

        public string Message { get; }

        public Exception Exception { get; }
    }

    private sealed class RecordingResponder : ICommandResponder
    {
        public List<RecordedReply> Replies { get; } = new List<RecordedReply>();

        public void Send(in CommandReply reply, in CommandCaller caller)
        {
            if (reply.HasContent)
                Replies.Add(new RecordedReply(reply.Text, reply.Font, reply.Author));
        }
    }
}
