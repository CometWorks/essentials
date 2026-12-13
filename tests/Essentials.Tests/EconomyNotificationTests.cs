using System;
using System.Collections.Generic;
using System.Linq;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Features.World;
using ServerPlugin.Ports;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What the economy commands do for the player whose account they change: the notification on
/// screen, the credits that were really taken, the accounts a give stopped at the largest balance,
/// the starting balance of the world and the payment a receiver cannot hold. They run through the
/// host dispatcher against the fake bank, the fake player list and the recording messenger.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class EconomyNotificationTests : IDisposable
{
    private const ulong SleeperSteamId = 76561198000000004UL;
    private const long SleeperIdentityId = 204;
    private const long TraderIdentityId = 900;
    private const string Blue = "Blue";
    private const int TenSeconds = 10_000;

    private readonly CommandHarness harness = new CommandHarness(
        typeof(EconomyCommands),
        typeof(EconomyWalletCommands)
    );

    private readonly FakePlayerMessenger messenger = new FakePlayerMessenger();

    public EconomyNotificationTests()
    {
        EssentialsPorts.Messenger = messenger;
        harness
            .Players.AddOnline(Callers.AdminSteamId, Callers.Admin.IdentityId, "Boss")
            .AddOnline(Callers.None.SteamId, Callers.None.IdentityId, "Pleb")
            .AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOffline(SleeperSteamId, SleeperIdentityId, "Sleeper")
            .AddNpc(TraderIdentityId, "Trader");
        harness
            .Bank.Open(Callers.Admin.IdentityId, 100)
            .Open(Callers.None.IdentityId, 1_000)
            .Open(Callers.BobIdentityId, 5_000)
            .Open(SleeperIdentityId, 300)
            .Open(TraderIdentityId, 777);
        harness.Factions.Add(1, "ABC", "Alpha Corp");
        harness.Bank.Open(1, 2_500);
    }

    public void Dispose() => harness.Dispose();

    private string[] Replies(CommandCaller caller, string line) =>
        harness.Run(caller, line).Select(reply => reply.Text ?? string.Empty).ToArray();

    private string Reply(CommandCaller caller, string line) =>
        Assert.Single(Replies(caller, line));

    private long Balance(long accountId) => harness.Bank.GetBalance(accountId);

    private FakePlayerMessenger.SentNotification OnlyNotification() =>
        Assert.Single(messenger.Notifications);

    // reset

    [Fact]
    public void Reset_uses_the_starting_balance_of_the_world()
    {
        harness.Bank.StartingBalance = 12_345;

        string text = Reply(Callers.Admin, "!ess admin econ reset Bob");

        Assert.Equal("Balance(s) set to 12,345 on 1 accounts", text);
        Assert.Equal(12_345, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Reset_tells_the_player_the_new_balance()
    {
        harness.Bank.StartingBalance = 12_345;

        Reply(Callers.Admin, "!ess admin econ reset Bob");

        FakePlayerMessenger.SentNotification sent = OnlyNotification();
        Assert.Equal("Your balance has been set to 12,345 credits!", sent.Text);
        Assert.Equal(Callers.BobIdentityId, sent.IdentityId);
        Assert.Equal(TenSeconds, sent.DurationMs);
        Assert.Equal(Blue, sent.Font);
    }

    // take

    [Fact]
    public void Take_reports_what_was_really_taken_when_the_account_held_less()
    {
        string text = Reply(Callers.Admin, "!ess admin econ take Sleeper 1000");

        Assert.Equal("300 credits taken from 1 account(s)", text);
        Assert.Equal(0, Balance(SleeperIdentityId));
    }

    [Fact]
    public void Take_from_everyone_adds_up_what_each_account_really_gave()
    {
        // Boss 100, Pleb 1,000, Bob 5,000, Sleeper 300 (offline) and Trader 777 (not a player)
        string text = Reply(Callers.Admin, "!ess admin econ take * 1000 false false");

        Assert.Equal("3,177 credits taken from 5 account(s)", text);
    }

    [Fact]
    public void Take_from_an_empty_account_takes_nothing_and_says_so_without_a_notification()
    {
        harness.Bank.Open(Callers.BobIdentityId, 0);

        string text = Reply(Callers.Admin, "!ess admin econ take Bob 50");

        Assert.Equal("0 credits taken from 0 account(s)", text);
        Assert.Empty(messenger.Notifications);
        Assert.Empty(harness.Bank.Changes);
    }

    [Fact]
    public void Take_tells_the_player_how_much_was_taken_not_how_much_was_asked_for()
    {
        Reply(Callers.Admin, "!ess admin econ take Boss 500");

        FakePlayerMessenger.SentNotification sent = OnlyNotification();
        Assert.Equal("100 credits have been taken from your virtual account", sent.Text);
        Assert.Equal(Callers.Admin.IdentityId, sent.IdentityId);
        Assert.Equal(TenSeconds, sent.DurationMs);
        Assert.Equal(Blue, sent.Font);
    }

    // give

    [Fact]
    public void Give_says_how_many_accounts_stopped_at_the_largest_balance()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue - 10);

        string text = Reply(Callers.Admin, "!ess admin econ give * 100");

        Assert.Equal(
            "100 credits given to 4 account(s), 1 of them capped at the largest possible balance",
            text
        );
        Assert.Equal(long.MaxValue, Balance(Callers.BobIdentityId));
        Assert.Equal(1_100, Balance(Callers.None.IdentityId));
    }

    [Fact]
    public void Give_does_not_mention_a_cap_when_no_account_was_capped()
    {
        string text = Reply(Callers.Admin, "!ess admin econ give Bob 100");

        Assert.Equal("100 credits given to 1 account(s)", text);
    }

    [Fact]
    public void Give_to_an_account_already_at_the_largest_balance_counts_it_as_capped_but_not_as_given_and_tells_nobody()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue);

        string text = Reply(Callers.Admin, "!ess admin econ give Bob 100");

        Assert.Equal(
            "100 credits given to 0 account(s), 1 of them capped at the largest possible balance",
            text
        );
        Assert.Empty(messenger.Notifications);
        Assert.Empty(harness.Bank.Changes);
    }

    [Fact]
    public void Give_tells_the_player_how_much_they_really_got()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue - 10);

        Reply(Callers.Admin, "!ess admin econ give Bob 100");

        Assert.Equal(
            "10 credits have been added to your virtual account",
            OnlyNotification().Text
        );
    }

    [Fact]
    public void Give_tells_each_player_who_is_online_and_nobody_else()
    {
        Reply(Callers.Admin, "!ess admin econ give * 10 false false");

        // Boss, Pleb and Bob are online players; Sleeper is offline and Trader is not a player
        Assert.Equal(
            new long[] { Callers.Admin.IdentityId, Callers.None.IdentityId, Callers.BobIdentityId },
            messenger.Notifications.Select(sent => sent.IdentityId).ToArray()
        );
        Assert.All(
            messenger.Notifications,
            sent => Assert.Equal("10 credits have been added to your virtual account", sent.Text)
        );
        Assert.Empty(messenger.Chats);
    }

    [Fact]
    public void Set_tells_the_player_the_new_balance()
    {
        Reply(Callers.Admin, "!ess admin econ set Bob 42");

        FakePlayerMessenger.SentNotification sent = OnlyNotification();
        Assert.Equal("Your balance has been set to 42 credits!", sent.Text);
        Assert.Equal(Callers.BobIdentityId, sent.IdentityId);
    }

    [Fact]
    public void A_refused_command_tells_nobody()
    {
        Reply(Callers.Admin, "!ess admin econ give Bob -5");
        Reply(Callers.Admin, "!ess admin econ take Ghost 5");
        Reply(Callers.Admin, "!ess admin econ set Bob -1");

        Assert.Empty(messenger.Notifications);
    }

    [Fact]
    public void A_failing_notification_does_not_undo_or_hide_the_balance_change()
    {
        EssentialsPorts.Messenger = new ThrowingMessenger();

        string text = Reply(Callers.Admin, "!ess admin econ give Bob 100");

        Assert.Equal("100 credits given to 1 account(s)", text);
        Assert.Equal(5_100, Balance(Callers.BobIdentityId));
        Assert.Empty(harness.Failures);
    }

    // pay

    [Fact]
    public void Pay_tells_the_receiver_who_paid_and_how_much()
    {
        string text = Reply(Callers.None, "!ess econ pay Bob 250");

        Assert.Equal("Sent 250 credits to Bob.", text);
        FakePlayerMessenger.SentNotification sent = OnlyNotification();
        Assert.Equal("You have received 250 credits from Pleb!", sent.Text);
        Assert.Equal(Callers.BobIdentityId, sent.IdentityId);
        Assert.Equal(TenSeconds, sent.DurationMs);
        Assert.Equal(Blue, sent.Font);
    }

    [Fact]
    public void Pay_the_receiver_cannot_hold_is_refused_and_moves_nothing()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue - 100);

        string text = Reply(Callers.None, "!ess econ pay Bob 101");

        Assert.Equal("Bob cannot hold that many credits.", text);
        Assert.Equal(1_000, Balance(Callers.None.IdentityId));
        Assert.Equal(long.MaxValue - 100, Balance(Callers.BobIdentityId));
        Assert.Empty(harness.Bank.Transfers);
        Assert.Empty(messenger.Notifications);
    }

    [Fact]
    public void Pay_that_exactly_fills_the_receiver_is_allowed()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue - 100);

        string text = Reply(Callers.None, "!ess econ pay Bob 100");

        Assert.Equal("Sent 100 credits to Bob.", text);
        Assert.Equal(long.MaxValue, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Pay_checks_the_senders_funds_before_the_receivers_room()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue);

        string text = Reply(Callers.None, "!ess econ pay Bob 5000");

        Assert.Equal("Sorry, but you are short 4,000 credits!", text);
    }

    [Fact]
    public void Eco_pay_to_an_online_player_tells_them_and_to_an_offline_player_does_not()
    {
        Assert.Equal("Sent 10 credits to Bob.", Reply(Callers.None, "!ess eco pay player Bob 10"));
        Assert.Equal(
            "Sent 10 credits to Sleeper.",
            Reply(Callers.None, "!ess eco pay player Sleeper 10")
        );

        FakePlayerMessenger.SentNotification sent = OnlyNotification();
        Assert.Equal(Callers.BobIdentityId, sent.IdentityId);
        Assert.Equal("You have received 10 credits from Pleb!", sent.Text);
    }

    [Fact]
    public void Eco_pay_to_a_faction_tells_nobody()
    {
        Assert.Equal("Sent 10 credits to Alpha Corp.", Reply(Callers.None, "!ess eco pay faction ABC 10"));

        Assert.Empty(messenger.Notifications);
    }

    [Fact]
    public void Eco_pay_the_receiver_cannot_hold_is_refused_with_the_receivers_name()
    {
        harness.Bank.Open(1, long.MaxValue - 5);

        string text = Reply(Callers.None, "!ess eco pay faction ABC 6");

        Assert.Equal("Alpha Corp cannot hold that many credits.", text);
        Assert.Equal(1_000, Balance(Callers.None.IdentityId));
    }

    [Fact]
    public void Pay_to_a_player_on_another_cluster_node_is_not_announced_on_this_one()
    {
        harness.Players.SetCluster(
            new[] { new PlayerRecord(76561198000000070UL, 300, "Remote", isOnline: true, isNpc: false) }
        );
        harness.Bank.Open(300, 10);

        Assert.Equal("Sent 5 credits to Remote.", Reply(Callers.None, "!ess econ pay Remote 5"));

        Assert.Empty(messenger.Notifications);
    }

    /// <summary>A messenger whose every call fails, as when the game cannot reach the player.</summary>
    private sealed class ThrowingMessenger : IPlayerMessenger
    {
        public void SendChat(long identityId, string text, string author, string font) =>
            throw new InvalidOperationException("no chat");

        public void ShowNotification(string text, int durationMs, string font, long identityId) =>
            throw new InvalidOperationException("no notification");

        public bool ShowMissionScreen(long identityId, string title, string objective, string body) =>
            throw new InvalidOperationException("no mission screen");
    }
}
