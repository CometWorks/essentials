using System;
using System.Linq;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The private message commands (msg and whis) and the info command, run through the host
/// dispatcher against the fake player list and the recording messenger: the receiver gets a red
/// chat line from the sender's name, the console may send as Server, a muted player may not, and
/// a message to a player on another cluster node is not tested because it needs the cluster.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class WhisperCommandsTests : IDisposable
{
    private readonly CommandHarness harness = new CommandHarness(
        typeof(PlayerAdminCommands),
        typeof(InfoShowCommands)
    );

    private readonly FakePlayerMessenger messenger = new FakePlayerMessenger();

    public WhisperCommandsTests()
    {
        EssentialsPorts.Messenger = messenger;
        harness
            .Players.AddOnline(Callers.None.SteamId, Callers.None.IdentityId, "Pleb")
            .AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOffline(76561198000000004UL, 204, "Sleeper")
            .AddNpc(900, "Trader");
    }

    public void Dispose() => harness.Dispose();

    private string[] Replies(CommandCaller caller, string line) =>
        harness.Run(caller, line).Select(reply => reply.Text ?? string.Empty).ToArray();

    [Theory]
    [InlineData("msg")]
    [InlineData("whis")]
    public void The_receiver_gets_a_red_chat_line_from_the_senders_name(string verb)
    {
        string[] replies = Replies(Callers.None, "!ess " + verb + " Bob hello there friend");

        Assert.Empty(replies);
        FakePlayerMessenger.SentChat received = messenger.Chats[0];
        Assert.Equal(Callers.BobIdentityId, received.IdentityId);
        Assert.Equal("hello there friend", received.Text);
        Assert.Equal("Pleb", received.Author);
        Assert.Equal("Red", received.Font);
    }

    [Fact]
    public void The_sender_sees_who_the_message_went_to()
    {
        Replies(Callers.None, "!ess msg Bob hi");

        Assert.Equal(2, messenger.Chats.Count);
        FakePlayerMessenger.SentChat echo = messenger.Chats[1];
        Assert.Equal(Callers.None.IdentityId, echo.IdentityId);
        Assert.Equal("hi", echo.Text);
        Assert.Equal("PM to Bob", echo.Author);
    }

    [Fact]
    public void The_receiver_is_found_by_name_in_any_case_or_by_identity_id()
    {
        Replies(Callers.None, "!ess msg bob one");
        Replies(Callers.None, "!ess msg 202 two");

        Assert.Equal(
            new[] { "one", "two" },
            messenger.Chats.Where(chat => chat.Author == "Pleb").Select(chat => chat.Text).ToArray()
        );
    }

    [Fact]
    public void A_quoted_name_with_a_space_keeps_the_whole_message()
    {
        harness.Players.AddOnline(76561198000000050UL, 250, "Big Bob");

        Replies(Callers.None, "!ess msg \"Big Bob\" see you at the base");

        FakePlayerMessenger.SentChat received = messenger.Chats[0];
        Assert.Equal(250, received.IdentityId);
        Assert.Equal("see you at the base", received.Text);
    }

    [Fact]
    public void The_console_may_send_a_message_as_Server_and_is_told_it_went()
    {
        string[] replies = Replies(Callers.Console, "!ess msg Bob maintenance in five minutes");

        Assert.Equal(new[] { "Message sent to Bob." }, replies);
        FakePlayerMessenger.SentChat received = Assert.Single(messenger.Chats);
        Assert.Equal(Callers.BobIdentityId, received.IdentityId);
        Assert.Equal("Server", received.Author);
        Assert.Equal("Red", received.Font);
        Assert.Equal("maintenance in five minutes", received.Text);
    }

    [Fact]
    public void A_muted_player_cannot_send_a_message()
    {
        ChatMuteService.Mute(Callers.None.SteamId, Callers.None.IdentityId, "Pleb", null);

        string[] replies = Replies(Callers.None, "!ess msg Bob hello");

        Assert.Equal(new[] { "You are muted in chat." }, replies);
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void A_muted_player_can_still_receive_one()
    {
        ChatMuteService.Mute(Callers.BobSteamId, Callers.BobIdentityId, "Bob", null);

        Replies(Callers.None, "!ess msg Bob hello");

        Assert.Equal(Callers.BobIdentityId, messenger.Chats[0].IdentityId);
    }

    [Theory]
    [InlineData("Ghost")]
    [InlineData("Sleeper")]
    [InlineData("Trader")]
    public void A_player_who_is_not_online_is_not_found(string target)
    {
        string[] replies = Replies(Callers.None, "!ess msg " + target + " hello");

        Assert.Equal(new[] { "Could not find online player " + target + "." }, replies);
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void A_message_without_words_says_how_to_use_the_command()
    {
        string[] replies = Replies(Callers.None, "!ess msg Bob");

        string reply = Assert.Single(replies);
        Assert.StartsWith("Usage", reply);
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void A_sender_without_an_identity_cannot_send_a_message()
    {
        CommandCaller nobody = new CommandCaller(0UL, 0L, "Nobody", VRage.Game.ModAPI.MyPromoteLevel.None);

        string[] replies = Replies(nobody, "!ess msg Bob hello");

        Assert.Equal(new[] { "Only players can use this command." }, replies);
        Assert.Empty(messenger.Chats);
    }

    // the info command, for the part that needs no game

    [Fact]
    public void The_info_command_is_for_players_in_game()
    {
        string[] replies = Replies(Callers.Console, "!ess info rules");

        Assert.Equal(new[] { "Info commands can only be shown to a player in-game." }, replies);
    }
}
