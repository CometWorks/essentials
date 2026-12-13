using System;
using System.Collections.Generic;
using Essentials.Tests.Fakes;
using ServerPlugin.Features.Administration;
using ServerPlugin.Ports;
using ServerPlugin.Ports.Game;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The messenger, lifecycle, auto command and legacy config providers of the ports: they start on
/// the real game, a test can replace each one, and Reset puts every one back.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class MessengerAndLifecyclePortsTests : IDisposable
{
    public MessengerAndLifecyclePortsTests() => EssentialsPorts.Reset();

    public void Dispose() => EssentialsPorts.Reset();

    [Fact]
    public void The_ports_start_on_the_real_game()
    {
        Assert.IsType<GamePlayerMessenger>(EssentialsPorts.Messenger);
        Assert.IsType<GameServerLifecycle>(EssentialsPorts.Lifecycle);
    }

    [Fact]
    public void Reset_puts_the_replaced_ports_back_on_the_real_game()
    {
        EssentialsPorts.Messenger = new FakePlayerMessenger();
        EssentialsPorts.Lifecycle = new FakeServerLifecycle();
        EssentialsPorts.AutoCommands = () => null;
        EssentialsPorts.LegacyConfigSources = () => new[] { "legacy.cfg" };
        Assert.IsType<FakePlayerMessenger>(EssentialsPorts.Messenger);
        Assert.IsType<FakeServerLifecycle>(EssentialsPorts.Lifecycle);
        Assert.Equal(new[] { "legacy.cfg" }, EssentialsPorts.LegacyConfigSources());

        EssentialsPorts.Reset();

        Assert.IsType<GamePlayerMessenger>(EssentialsPorts.Messenger);
        Assert.IsType<GameServerLifecycle>(EssentialsPorts.Lifecycle);

        // Not called: the real lookup reads the server's folders.
        Func<IReadOnlyList<string>> real = ConfigImporter.FindLegacySources;
        Assert.Equal(real, EssentialsPorts.LegacyConfigSources);
    }

    [Fact]
    public void Without_a_running_plugin_the_default_auto_command_provider_gives_none()
    {
        EssentialsPorts.Reset();

        Assert.Null(EssentialsPorts.AutoCommands());
    }

    [Fact]
    public void A_port_cannot_be_set_to_nothing()
    {
        Assert.Throws<ArgumentNullException>(() => { EssentialsPorts.Messenger = null; });
        Assert.Throws<ArgumentNullException>(() => { EssentialsPorts.Lifecycle = null; });
        Assert.Throws<ArgumentNullException>(() => { EssentialsPorts.AutoCommands = null; });
        Assert.Throws<ArgumentNullException>(() => { EssentialsPorts.LegacyConfigSources = null; });
        Assert.IsType<GamePlayerMessenger>(EssentialsPorts.Messenger);
    }

    [Fact]
    public void The_real_lifecycle_reports_false_until_the_host_binds_it()
    {
        IServerLifecycle lifecycle = new GameServerLifecycle();

        Assert.False(lifecycle.SaveWorld());
        Assert.False(lifecycle.ReloadConfig());
    }

    [Fact]
    public void The_fake_messenger_records_each_kind_in_order_and_the_mission_screen_answer_is_settable()
    {
        FakePlayerMessenger messenger = new FakePlayerMessenger();
        IPlayerMessenger port = messenger;

        port.SendChat(0L, "hello", "Server", "White");
        port.ShowNotification("note", 3000, "Red", 202L);
        bool opened = port.ShowMissionScreen(202L, "Title", "Objective", "Body");
        messenger.MissionScreenAvailable = false;
        bool unavailable = port.ShowMissionScreen(203L, "Other", "Objective", "Body");

        Assert.True(opened);
        Assert.False(unavailable);
        Assert.Equal(4, messenger.TotalCount);
        FakePlayerMessenger.SentChat chat = Assert.Single(messenger.Chats);
        Assert.Equal(0L, chat.IdentityId);
        Assert.Equal("hello", chat.Text);
        Assert.Equal("Server", chat.Author);
        Assert.Equal("White", chat.Font);
        FakePlayerMessenger.SentNotification note = Assert.Single(messenger.Notifications);
        Assert.Equal("note", note.Text);
        Assert.Equal(3000, note.DurationMs);
        Assert.Equal("Red", note.Font);
        Assert.Equal(202L, note.IdentityId);
        Assert.Equal(2, messenger.MissionScreens.Count);
        Assert.Equal("Title", messenger.MissionScreens[0].Title);
        Assert.Equal("Other", messenger.MissionScreens[1].Title);
    }
}
