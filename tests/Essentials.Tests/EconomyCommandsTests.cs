using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin.Features.World;
using ServerPlugin.Ports;
using Shared.Config;
using Shared.Tools;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The economy commands (pay, top, check, give, take, set, reset, the eco aliases and the account
/// half of the wallet commands) run through the host dispatcher against the fake player
/// directory, the fake bank and the fake faction list. The deposit and withdraw commands need a
/// character and its inventories, so they are not run here.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class EconomyCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string PrivateBalances =
        "Balances are private on this server. You can check your own with !ess econ check <your name>.";
    private const string MustBePositive = "Amount must be positive.";
    private const string NotANumber = "Error parsing into number";
    private const string NoPlayer = "Player cannot be found!";
    private const string NoAccount = "Account cannot be found.";
    private const string NotNegative = "Amount cannot be negative.";
    private const string NoFaction = "Cant find that faction";

    private const ulong SleeperSteamId = 76561198000000004UL;
    private const long SleeperIdentityId = 204;
    private const long TraderIdentityId = 900;
    private const long GhostyIdentityId = 250;

    private readonly CommandHarness harness = new CommandHarness(
        typeof(EconomyCommands),
        typeof(EconomyWalletCommands)
    );

    // The commands tell players about their account on screen; this keeps those out of the game
    private readonly FakePlayerMessenger messenger = new FakePlayerMessenger();

    public EconomyCommandsTests()
    {
        EssentialsPorts.Messenger = messenger;
        CommandCaller boss = Callers.Admin;
        CommandCaller pleb = Callers.None;
        harness
            .Players.AddOnline(boss.SteamId, boss.IdentityId, "Boss")
            .AddOnline(pleb.SteamId, pleb.IdentityId, "Pleb")
            .AddOnline(Callers.BobSteamId, Callers.BobIdentityId, "Bob")
            .AddOnline(Callers.TesterSteamId, Callers.TesterIdentityId, "Tester")
            .AddOffline(SleeperSteamId, SleeperIdentityId, "Sleeper")
            .AddNpc(TraderIdentityId, "Trader");

        harness
            .Bank.Open(boss.IdentityId, 100)
            .Open(pleb.IdentityId, 1_000)
            .Open(Callers.BobIdentityId, 5_000)
            .Open(Callers.TesterIdentityId, 12_000)
            .Open(SleeperIdentityId, 300)
            .Open(TraderIdentityId, 777)
            .Open(1, 2_500)
            .Open(2, 50)
            .Open(3, 640);

        harness
            .Factions.Add(1, "ABC", "Alpha Corp")
            .Add(2, "XYZ", "Xeno Group")
            .Add(3, "MIN", "Miners", isNpc: true);
    }

    public void Dispose() => harness.Dispose();

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    private string[] Replies(CommandCaller caller, string line) =>
        harness.Run(caller, line).Select(reply => reply.Text ?? string.Empty).ToArray();

    private long Balance(long accountId) => harness.Bank.GetBalance(accountId);

    private CommandCaller Served(MyPromoteLevel level)
    {
        CommandCaller caller = Callers.At(level);
        harness.Admin.Levels[caller.SteamId] = level;
        return caller;
    }

    private void MakeBalancesPrivate() => harness.Config = new PluginConfig { PublicBalances = false };

    private static string Lines(params string[] lines) =>
        string.Concat(lines.Select(line => line + Environment.NewLine));

    // pay

    [Fact]
    public void Pay_moves_the_credits_and_says_so()
    {
        string? text = Reply(Callers.None, "!ess econ pay Bob 250");

        Assert.Equal("Sent 250 credits to Bob.", text);
        Assert.Equal(750, Balance(Callers.None.IdentityId));
        Assert.Equal(5_250, Balance(Callers.BobIdentityId));
        FakeBank.TransferCall transfer = Assert.Single(harness.Bank.Transfers);
        Assert.Equal(Callers.None.IdentityId, transfer.From);
        Assert.Equal(Callers.BobIdentityId, transfer.To);
        Assert.Equal(250, transfer.Amount);
    }

    [Theory]
    [InlineData("bob")]
    [InlineData("202")]
    public void Pay_finds_the_recipient_by_name_ignoring_case_or_by_identity_id(string recipient)
    {
        string? text = Reply(Callers.None, "!ess econ pay " + recipient + " 10");

        Assert.Equal("Sent 10 credits to Bob.", text);
        Assert.Equal(5_010, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Pay_reaches_a_player_online_on_another_cluster_node()
    {
        harness.Players.SetCluster(
            new[] { new PlayerRecord(76561198000000070UL, 300, "Remote", isOnline: true, isNpc: false) }
        );
        harness.Bank.Open(300, 10);

        string? text = Reply(Callers.None, "!ess econ pay Remote 5");

        Assert.Equal("Sent 5 credits to Remote.", text);
        Assert.Equal(15, Balance(300));
        Assert.Equal(995, Balance(Callers.None.IdentityId));
    }

    [Fact]
    public void Pay_to_yourself_is_refused()
    {
        string? text = Reply(Callers.None, "!ess econ pay Pleb 5");

        Assert.Equal("You cannot pay yourself!", text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Pay_more_than_you_have_says_how_short_you_are_and_moves_nothing()
    {
        string? text = Reply(Callers.None, "!ess econ pay Bob 1500");

        Assert.Equal("Sorry, but you are short 500 credits!", text);
        Assert.Equal(1_000, Balance(Callers.None.IdentityId));
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("Ghost")]
    [InlineData("Sleeper")]
    public void Pay_to_a_player_who_is_not_online_or_unknown_says_so(string recipient)
    {
        string? text = Reply(Callers.None, "!ess econ pay " + recipient + " 5");

        Assert.Equal("Player is not online or cannot be found!", text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("0")]
    public void Pay_refuses_an_amount_that_is_not_positive(string amount)
    {
        string? text = Reply(Callers.None, "!ess econ pay Bob " + amount);

        Assert.Equal(MustBePositive, text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("0")]
    public void Pay_and_eco_pay_refuse_an_amount_that_is_not_positive_with_the_same_text(string amount)
    {
        string? econ = Reply(Callers.None, "!ess econ pay Bob " + amount);
        string? eco = Reply(Callers.None, "!ess eco pay player Bob " + amount);

        Assert.Equal(MustBePositive, econ);
        Assert.Equal(econ, eco);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Pay_refuses_an_amount_that_is_not_positive_before_it_looks_at_the_recipient()
    {
        Assert.Equal(MustBePositive, Reply(Callers.None, "!ess econ pay Ghost 0"));
        Assert.Equal(MustBePositive, Reply(Callers.Console, "!ess econ pay Bob 0"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Pay_from_the_console_is_refused()
    {
        string? text = Reply(Callers.Console, "!ess econ pay Bob 5");

        Assert.Equal("Console cannot execute this command", text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Pay_to_an_account_that_does_not_exist_is_refused()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.None, "!ess econ pay Ghosty 5");

        Assert.Equal("Account cannot be found.", text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Pay_from_an_account_that_does_not_exist_is_refused()
    {
        string? text = Reply(Callers.Moderator, "!ess econ pay Bob 5");

        Assert.Equal("Account cannot be found.", text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Pay_says_the_transfer_was_refused_when_the_bank_does_not_move_the_credits()
    {
        harness.Bank.RefuseTransfers = true;

        string? text = Reply(Callers.None, "!ess econ pay Bob 100");

        Assert.Equal("The transfer was refused.", text);
        Assert.Equal(1_000, Balance(Callers.None.IdentityId));
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Single(harness.Bank.Transfers);
    }

    // eco pay

    [Theory]
    [InlineData("1000")]
    [InlineData("1,000")]
    [InlineData("1.000")]
    public void Eco_pay_reads_the_amount_with_or_without_thousands_separators(string amount)
    {
        string? text = Reply(Callers.None, "!ess eco pay player Bob " + amount);

        Assert.Equal("Sent 1,000 credits to Bob.", text);
        Assert.Equal(0, Balance(Callers.None.IdentityId));
        Assert.Equal(6_000, Balance(Callers.BobIdentityId));
    }

    [Theory]
    [InlineData("faction")]
    [InlineData("FACTION")]
    public void Eco_pay_to_a_faction_pays_its_account_and_reads_the_tag_ignoring_case(string type)
    {
        string? text = Reply(Callers.None, "!ess eco pay " + type + " abc 100");

        Assert.Equal("Sent 100 credits to Alpha Corp.", text);
        Assert.Equal(2_600, Balance(1));
        Assert.Equal(900, Balance(Callers.None.IdentityId));
    }

    [Fact]
    public void Eco_pay_to_a_player_who_is_offline_still_works()
    {
        string? text = Reply(Callers.None, "!ess eco pay player Sleeper 5");

        Assert.Equal("Sent 5 credits to Sleeper.", text);
        Assert.Equal(305, Balance(SleeperIdentityId));
    }

    [Theory]
    [InlineData("player Ghost 5", "Cant find that player")]
    [InlineData("faction GHO 5", NoFaction)]
    [InlineData("guild ABC 5", "Incorrect usage, example: !ess eco pay player <player> <amount> or !ess eco pay faction <tag> <amount>")]
    [InlineData("player Bob abc", NotANumber)]
    [InlineData("player Bob 5k", NotANumber)]
    [InlineData("player Bob -5", MustBePositive)]
    [InlineData("player Bob -1,000", MustBePositive)]
    [InlineData("player Bob 0", MustBePositive)]
    [InlineData("player Pleb 5", "You cannot pay yourself!")]
    [InlineData("player Bob 2,000", "Sorry, but you are short 1,000 credits!")]
    public void Eco_pay_refuses_what_it_cannot_do_and_moves_nothing(string arguments, string expected)
    {
        string? text = Reply(Callers.None, "!ess eco pay " + arguments);

        Assert.Equal(expected, text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Eco_pay_to_a_faction_without_an_account_is_refused()
    {
        harness.Factions.Add(4, "NOA", "No Account");

        string? text = Reply(Callers.None, "!ess eco pay faction NOA 5");

        Assert.Equal("Account cannot be found.", text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Eco_pay_from_the_console_is_refused_after_the_amount_is_read()
    {
        Assert.Equal("Only players can use this command", Reply(Callers.Console, "!ess eco pay player Bob 5"));
        Assert.Equal(NotANumber, Reply(Callers.Console, "!ess eco pay player Bob abc"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Eco_pay_says_the_transfer_was_refused_when_the_bank_does_not_move_the_credits()
    {
        harness.Bank.RefuseTransfers = true;

        string? text = Reply(Callers.None, "!ess eco pay faction ABC 100");

        Assert.Equal("The transfer was refused.", text);
        Assert.Equal(2_500, Balance(1));
    }

    // top

    [Fact]
    public void Top_lists_the_real_players_highest_first()
    {
        string? text = Reply(Callers.None, "!ess econ top");

        Assert.Equal(
            Lines(
                "Summary of balances across the server",
                "Player: Tester - Balance: 12,000",
                "Player: Bob - Balance: 5,000",
                "Player: Pleb - Balance: 1,000",
                "Player: Sleeper - Balance: 300",
                "Player: Boss - Balance: 100"
            ),
            text
        );
    }

    [Fact]
    public void Top_can_leave_out_the_players_who_are_offline()
    {
        string? text = Reply(Callers.None, "!ess econ top true");

        Assert.Equal(
            Lines(
                "Summary of balances across the server",
                "Player: Tester - Balance: 12,000",
                "Player: Bob - Balance: 5,000",
                "Player: Pleb - Balance: 1,000",
                "Player: Boss - Balance: 100"
            ),
            text
        );
    }

    [Fact]
    public void Top_can_include_the_non_player_identities()
    {
        string? text = Reply(Callers.None, "!ess econ top false false");

        Assert.Equal(
            Lines(
                "Summary of balances across the server",
                "Player: Tester - Balance: 12,000",
                "Player: Bob - Balance: 5,000",
                "Player: Pleb - Balance: 1,000",
                "Player: Trader - Balance: 777",
                "Player: Sleeper - Balance: 300",
                "Player: Boss - Balance: 100"
            ),
            text
        );
    }

    [Fact]
    public void Top_puts_players_with_the_same_balance_in_name_order_ignoring_case()
    {
        harness.Bank.Open(Callers.BobIdentityId, 1_000);
        harness.Players.AddOnline(76561198000000060UL, 260, "alice");
        harness.Bank.Open(260, 1_000);

        string? text = Reply(Callers.None, "!ess econ top");

        Assert.Equal(
            Lines(
                "Summary of balances across the server",
                "Player: Tester - Balance: 12,000",
                "Player: alice - Balance: 1,000",
                "Player: Bob - Balance: 1,000",
                "Player: Pleb - Balance: 1,000",
                "Player: Sleeper - Balance: 300",
                "Player: Boss - Balance: 100"
            ),
            text
        );
    }

    [Fact]
    public void Top_is_open_to_everyone_when_balances_are_public_and_when_there_is_no_configuration()
    {
        Assert.StartsWith("Summary of balances", Reply(Callers.None, "!ess econ top"), StringComparison.Ordinal);

        harness.Config = null;

        Assert.StartsWith("Summary of balances", Reply(Callers.None, "!ess econ top"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MyPromoteLevel.None, false)]
    [InlineData(MyPromoteLevel.Scripter, false)]
    [InlineData(MyPromoteLevel.Moderator, false)]
    [InlineData(MyPromoteLevel.SpaceMaster, false)]
    [InlineData(MyPromoteLevel.Admin, true)]
    [InlineData(MyPromoteLevel.Owner, true)]
    public void Top_with_private_balances_is_for_Admin_and_up(MyPromoteLevel level, bool allowed)
    {
        MakeBalancesPrivate();

        string? text = Reply(Served(level), "!ess econ top");

        if (allowed)
            Assert.StartsWith("Summary of balances", text, StringComparison.Ordinal);
        else
            Assert.Equal(PrivateBalances, text);
    }

    [Fact]
    public void Top_with_private_balances_is_open_to_the_console()
    {
        MakeBalancesPrivate();

        string? text = Reply(Callers.Console, "!ess econ top");

        Assert.StartsWith("Summary of balances", text, StringComparison.Ordinal);
    }

    // check

    [Theory]
    [InlineData("Bob")]
    [InlineData("202")]
    [InlineData("76561198000000002")]
    public void Check_finds_a_player_by_name_identity_id_or_steam_id(string player)
    {
        string? text = Reply(Callers.None, "!ess econ check " + player);

        Assert.Equal("Bob's balance is 5,000 credits", text);
    }

    [Fact]
    public void Check_reports_an_offline_player_too()
    {
        Assert.Equal("Sleeper's balance is 300 credits", Reply(Callers.None, "!ess econ check Sleeper"));
    }

    [Fact]
    public void Check_of_an_unknown_player_says_so()
    {
        Assert.Equal(NoPlayer, Reply(Callers.None, "!ess econ check Ghost"));
    }

    [Fact]
    public void Check_of_a_player_without_an_account_says_the_account_cannot_be_found()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        Assert.Equal(NoAccount, Reply(Callers.None, "!ess econ check Ghosty"));
        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin eco balance player Ghosty"));
    }

    [Fact]
    public void Check_of_your_own_missing_account_says_the_account_cannot_be_found()
    {
        CommandCaller moderator = Callers.Moderator;
        harness.Players.AddOnline(moderator.SteamId, moderator.IdentityId, "Mod");

        Assert.Equal(NoAccount, Reply(moderator, "!ess econ check Mod"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("Pleb")]
    [InlineData("pleb")]
    [InlineData("113")]
    [InlineData("76561198000000013")]
    public void Check_of_yourself_always_works_even_when_balances_are_private(string yourself)
    {
        MakeBalancesPrivate();

        string? text = Reply(Callers.None, "!ess econ check " + yourself);

        Assert.Equal("Pleb's balance is 1,000 credits", text);
    }

    [Theory]
    [InlineData("Bob")]
    [InlineData("202")]
    [InlineData("76561198000000002")]
    [InlineData("Sleeper")]
    [InlineData("Trader")]
    public void Check_of_someone_else_is_refused_when_balances_are_private(string other)
    {
        MakeBalancesPrivate();

        string? text = Reply(Callers.None, "!ess econ check " + other);

        Assert.Equal(PrivateBalances, text);
    }

    [Theory]
    [InlineData(MyPromoteLevel.Moderator, false)]
    [InlineData(MyPromoteLevel.SpaceMaster, false)]
    [InlineData(MyPromoteLevel.Admin, true)]
    [InlineData(MyPromoteLevel.Owner, true)]
    public void Check_of_someone_else_with_private_balances_is_for_Admin_and_up(MyPromoteLevel level, bool allowed)
    {
        MakeBalancesPrivate();

        string? text = Reply(Served(level), "!ess econ check Bob");

        Assert.Equal(allowed ? "Bob's balance is 5,000 credits" : PrivateBalances, text);
    }

    [Fact]
    public void Check_with_private_balances_is_open_to_the_console()
    {
        MakeBalancesPrivate();

        Assert.Equal("Bob's balance is 5,000 credits", Reply(Callers.Console, "!ess econ check Bob"));
    }

    [Fact]
    public void Check_with_private_balances_answers_the_same_for_a_name_that_exists_and_one_that_does_not()
    {
        MakeBalancesPrivate();

        string? unknown = Reply(Callers.None, "!ess econ check Ghost");
        string? known = Reply(Callers.None, "!ess econ check Bob");

        Assert.Equal(PrivateBalances, unknown);
        Assert.Equal(known, unknown);
    }

    [Theory]
    [InlineData(MyPromoteLevel.Moderator, false)]
    [InlineData(MyPromoteLevel.Admin, true)]
    public void Check_of_an_unknown_name_with_private_balances_is_only_answered_to_Admin_and_up(
        MyPromoteLevel level,
        bool mayLearn
    )
    {
        MakeBalancesPrivate();

        string? text = Reply(Served(level), "!ess econ check Ghost");

        Assert.Equal(mayLearn ? NoPlayer : PrivateBalances, text);
    }

    [Fact]
    public void Check_of_an_unknown_name_with_private_balances_is_answered_to_the_console()
    {
        MakeBalancesPrivate();

        Assert.Equal(NoPlayer, Reply(Callers.Console, "!ess econ check Ghost"));
    }

    [Fact]
    public void Top_leaves_out_identities_without_an_account()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.None, "!ess econ top");

        Assert.DoesNotContain("Ghosty", text, StringComparison.Ordinal);
        Assert.DoesNotContain("-1", text, StringComparison.Ordinal);
        Assert.StartsWith("Summary of balances", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Eco_top_with_a_limit_counts_only_identities_with_an_account()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin eco top 6");

        Assert.DoesNotContain("Ghosty", text, StringComparison.Ordinal);
        Assert.Equal(6, text!.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Take_total_saturates_instead_of_wrapping_to_a_negative_number()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue);
        harness.Bank.Open(Callers.TesterIdentityId, long.MaxValue);

        string? text = Reply(Callers.Admin, "!ess admin econ take * 9223372036854775807");

        Assert.Equal("9,223,372,036,854,775,807 credits taken from 5 account(s)", text);
    }

    [Fact]
    public void Set_to_the_amount_an_account_already_holds_counts_it_and_changes_and_tells_nobody()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ set Bob 5000");

        Assert.Equal("Balance(s) set to 5,000 on 1 accounts", text);
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
        Assert.Empty(messenger.Notifications);
    }

    [Fact]
    public void Set_to_everyone_notifies_only_the_accounts_that_changed()
    {
        Reply(Callers.Admin, "!ess admin econ set * 5000");

        Assert.DoesNotContain(messenger.Notifications, sent => sent.IdentityId == Callers.BobIdentityId);
        Assert.Contains(messenger.Notifications, sent => sent.IdentityId == Callers.TesterIdentityId);
    }

    // private balances: no path for a player to read another player's balance

    [Fact]
    public void With_private_balances_nothing_a_player_can_run_shows_another_accounts_balance()
    {
        MakeBalancesPrivate();
        CommandCaller player = Callers.None;
        string[] lines =
        {
            "!ess econ top",
            "!ess econ top true false",
            "!ess econ check Tester",
            "!ess econ check 203",
            "!ess econ check Trader",
            "!ess econ pay Tester 5000",
            "!ess econ pay Bob 5",
            "!ess eco",
            "!ess eco pay player Tester 5",
            "!ess eco pay faction ABC 5",
            "!ess eco pay faction XYZ 5",
            "!ess admin eco balance player Bob",
            "!ess admin eco balance faction ABC",
            "!ess admin eco top",
            "!ess admin eco top 10 true",
            "!ess admin econ debug account Bob",
            "!ess admin econ debug account ABC",
        };
        string[] othersBalances = { "12,000", "5,000", "2,500", "777", "640", "300", "50,000" };

        foreach (string line in lines)
        {
            foreach (CommandHarness.RecordedReply reply in harness.Run(player, line))
            {
                string text = reply.Text ?? string.Empty;
                foreach (string balance in othersBalances)
                {
                    Assert.False(
                        SharedText.ContainsOrdinal(text, balance),
                        line + " showed " + balance + ": " + text
                    );
                }
            }
        }
    }

    [Fact]
    public void The_commands_a_player_can_run_are_exactly_the_ones_this_test_knows()
    {
        string[] playerLevel = CommandLevels()
            .Where(entry => entry.EndsWith(": None", StringComparison.Ordinal))
            .ToArray();

        string[] expected =
        {
            "eco: None",
            "eco deposit: None",
            "eco pay: None",
            "eco withdraw: None",
            "econ check: None",
            "econ pay: None",
            "econ top: None",
        };
        Assert.Equal(expected.OrderBy(entry => entry, StringComparer.Ordinal).ToArray(), playerLevel);
    }

    // give, take, set, reset

    [Theory]
    [InlineData("Bob")]
    [InlineData("202")]
    [InlineData("76561198000000002")]
    public void Give_adds_to_the_account_of_a_player_found_by_name_or_ids(string player)
    {
        string? text = Reply(Callers.Admin, "!ess admin econ give " + player + " 500");

        Assert.Equal("500 credits given to 1 account(s)", text);
        Assert.Equal(5_500, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Take_removes_from_the_account()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ take Bob 1200");

        Assert.Equal("1,200 credits taken from 1 account(s)", text);
        Assert.Equal(3_800, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Take_more_than_the_balance_leaves_the_account_at_zero()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ take Bob 999999");

        Assert.Equal("5,000 credits taken from 1 account(s)", text);
        Assert.Equal(0, Balance(Callers.BobIdentityId));
        KeyValuePair<long, long> change = Assert.Single(harness.Bank.Changes);
        Assert.Equal(-5_000, change.Value);
    }

    [Theory]
    [InlineData("give", "-5")]
    [InlineData("give", "0")]
    [InlineData("take", "-5")]
    [InlineData("take", "0")]
    [InlineData("take", "-9223372036854775807")]
    public void Give_and_take_refuse_an_amount_that_is_not_positive(string verb, string amount)
    {
        string? text = Reply(Callers.Admin, "!ess admin econ " + verb + " Bob " + amount);

        Assert.Equal(MustBePositive, text);
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("give * -5 false false")]
    [InlineData("take * -5 false false")]
    [InlineData("give * 0 false false")]
    [InlineData("take * 0 false false")]
    [InlineData("give * -5")]
    [InlineData("take * -5")]
    public void Give_and_take_to_everyone_refuse_an_amount_that_is_not_positive_before_touching_any_account(string line)
    {
        string? text = Reply(Callers.Admin, "!ess admin econ " + line);

        Assert.Equal(MustBePositive, text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("give")]
    [InlineData("take")]
    public void Give_and_take_for_an_unknown_player_change_nothing(string verb)
    {
        string? text = Reply(Callers.Admin, "!ess admin econ " + verb + " Ghost 5");

        Assert.Equal(NoPlayer, text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Give_leaves_the_non_player_identities_alone_unless_asked()
    {
        Assert.Equal("5 credits given to 0 account(s)", Reply(Callers.Admin, "!ess admin econ give Trader 5"));
        Assert.Equal(777, Balance(TraderIdentityId));

        Assert.Equal("5 credits given to 1 account(s)", Reply(Callers.Admin, "!ess admin econ give Trader 5 false false"));
        Assert.Equal(782, Balance(TraderIdentityId));
    }

    [Fact]
    public void Give_can_be_limited_to_players_who_are_online()
    {
        Assert.Equal("5 credits given to 0 account(s)", Reply(Callers.Admin, "!ess admin econ give Sleeper 5 true"));
        Assert.Equal(300, Balance(SleeperIdentityId));

        Assert.Equal("5 credits given to 1 account(s)", Reply(Callers.Admin, "!ess admin econ give Sleeper 5 false"));
        Assert.Equal(305, Balance(SleeperIdentityId));
    }

    [Fact]
    public void Give_with_a_star_reaches_every_real_player_by_default()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ give * 50");

        Assert.Equal("50 credits given to 5 account(s)", text);
        Assert.Equal(150, Balance(Callers.Admin.IdentityId));
        Assert.Equal(5_050, Balance(Callers.BobIdentityId));
        Assert.Equal(350, Balance(SleeperIdentityId));
        Assert.Equal(777, Balance(TraderIdentityId));
    }

    [Fact]
    public void Give_with_a_star_can_be_limited_to_players_online()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ give * 50 true");

        Assert.Equal("50 credits given to 4 account(s)", text);
        Assert.Equal(300, Balance(SleeperIdentityId));
        Assert.Equal(5_050, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Take_with_a_star_and_no_filters_reaches_every_identity_and_clamps_each_at_zero()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ take * 1000 false false");

        Assert.Equal("4,177 credits taken from 6 account(s)", text);
        Assert.Equal(0, Balance(Callers.Admin.IdentityId));
        Assert.Equal(0, Balance(SleeperIdentityId));
        Assert.Equal(0, Balance(TraderIdentityId));
        Assert.Equal(4_000, Balance(Callers.BobIdentityId));
        Assert.Equal(11_000, Balance(Callers.TesterIdentityId));
    }

    [Theory]
    [InlineData("give")]
    [InlineData("take")]
    public void Give_and_take_for_a_player_with_no_account_say_the_account_cannot_be_found(string verb)
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin econ " + verb + " Ghosty 5");

        Assert.Equal(NoAccount, text);
        Assert.Equal(-1, Balance(GhostyIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("give")]
    [InlineData("take")]
    public void Give_and_take_to_everyone_count_only_the_accounts_that_exist(string verb)
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin econ " + verb + " * 50 false false");

        Assert.Equal(
            verb == "give"
                ? "50 credits given to 6 account(s)"
                : "300 credits taken from 6 account(s)",
            text
        );
        Assert.Equal(-1, Balance(GhostyIdentityId));
        Assert.DoesNotContain(harness.Bank.Changes, change => change.Key == GhostyIdentityId);
        Assert.Equal(6, harness.Bank.Changes.Count);
    }

    [Theory]
    [InlineData("give")]
    [InlineData("take")]
    public void Give_and_take_to_everyone_say_so_when_no_account_exists_at_all(string verb)
    {
        harness.Bank.Available = false;

        string? text = Reply(Callers.Admin, "!ess admin econ " + verb + " * 50");

        Assert.Equal(NoAccount, text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Eco_give_and_take_for_a_player_with_no_account_say_the_account_cannot_be_found()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin eco give player Ghosty 5"));
        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin eco take player Ghosty 5"));
        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin eco giveplayer Ghosty 5"));
        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin eco takeplayer Ghosty 5"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Give_to_an_account_at_the_largest_balance_keeps_it_there()
    {
        harness.Bank.Open(Callers.BobIdentityId, long.MaxValue - 10);

        string? text = Reply(Callers.Admin, "!ess admin econ give Bob 1000");

        Assert.Equal("1,000 credits given to 1 account(s), 1 of them capped at the largest possible balance", text);
        Assert.Equal(long.MaxValue, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Set_makes_the_balance_exactly_the_amount()
    {
        Assert.Equal("Balance(s) set to 42 on 1 accounts", Reply(Callers.Admin, "!ess admin econ set Bob 42"));
        Assert.Equal(42, Balance(Callers.BobIdentityId));

        Assert.Equal("Balance(s) set to 90,000 on 1 accounts", Reply(Callers.Admin, "!ess admin econ set Bob 90000"));
        Assert.Equal(90_000, Balance(Callers.BobIdentityId));

        Assert.Equal("Balance(s) set to 0 on 1 accounts", Reply(Callers.Admin, "!ess admin econ set Bob 0"));
        Assert.Equal(0, Balance(Callers.BobIdentityId));
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("-1")]
    [InlineData("-9223372036854775807")]
    public void Set_refuses_a_negative_amount_and_touches_no_account(string amount)
    {
        string? text = Reply(Callers.Admin, "!ess admin econ set Bob " + amount);

        Assert.Equal(NotNegative, text);
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Set_to_everyone_refuses_a_negative_amount_before_touching_any_account()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ set * -5 false false");

        Assert.Equal(NotNegative, text);
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Equal(777, Balance(TraderIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Set_refuses_a_negative_amount_before_it_looks_for_the_player()
    {
        Assert.Equal(NotNegative, Reply(Callers.Admin, "!ess admin econ set Ghost -5"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Set_to_zero_is_allowed_and_empties_the_account()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ set Bob 0");

        Assert.Equal("Balance(s) set to 0 on 1 accounts", text);
        Assert.Equal(0, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Set_to_zero_for_everyone_empties_every_real_player_account()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ set * 0");

        Assert.Equal("Balance(s) set to 0 on 5 accounts", text);
        Assert.Equal(0, Balance(Callers.TesterIdentityId));
        Assert.Equal(0, Balance(Callers.Admin.IdentityId));
        Assert.Equal(777, Balance(TraderIdentityId));
    }

    [Fact]
    public void Set_with_a_star_sets_every_real_player()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ set * 7");

        Assert.Equal("Balance(s) set to 7 on 5 accounts", text);
        Assert.Equal(7, Balance(Callers.BobIdentityId));
        Assert.Equal(7, Balance(Callers.TesterIdentityId));
        Assert.Equal(777, Balance(TraderIdentityId));
    }

    [Theory]
    [InlineData("set Ghosty 5")]
    [InlineData("set Ghosty 0")]
    [InlineData("reset Ghosty")]
    public void Set_and_reset_for_a_player_with_no_account_say_the_account_cannot_be_found(string line)
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin econ " + line);

        Assert.Equal(NoAccount, text);
        Assert.Equal(-1, Balance(GhostyIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Set_to_everyone_counts_only_the_accounts_that_exist()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin econ set * 7");

        Assert.Equal("Balance(s) set to 7 on 5 accounts", text);
        Assert.Equal(-1, Balance(GhostyIdentityId));
        Assert.Equal(7, Balance(Callers.BobIdentityId));
        Assert.DoesNotContain(harness.Bank.Changes, change => change.Key == GhostyIdentityId);
    }

    [Fact]
    public void Reset_to_everyone_resets_the_accounts_that_exist_and_counts_only_them()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin econ reset *");

        Assert.Equal("Balance(s) set to 50,000 on 5 accounts", text);
        Assert.Equal(50_000, Balance(Callers.BobIdentityId));
        Assert.Equal(-1, Balance(GhostyIdentityId));
    }

    [Fact]
    public void Set_and_reset_to_everyone_say_so_when_no_account_exists_at_all()
    {
        harness.Bank.Available = false;

        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin econ set * 7"));
        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess admin econ reset *"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Set_for_a_player_the_filters_leave_out_keeps_the_zero_accounts_reply()
    {
        Assert.Equal(
            "Balance(s) set to 5 on 0 accounts",
            Reply(Callers.Admin, "!ess admin econ set Trader 5")
        );
        Assert.Equal(777, Balance(TraderIdentityId));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Set_for_an_unknown_player_changes_nothing()
    {
        Assert.Equal(NoPlayer, Reply(Callers.Admin, "!ess admin econ set Ghost 5"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Reset_sets_the_balance_to_the_starting_balance_of_the_world()
    {
        harness.Bank.StartingBalance = 25_000;

        string? text = Reply(Callers.Admin, "!ess admin econ reset Bob");

        Assert.Equal("Balance(s) set to 25,000 on 1 accounts", text);
        Assert.Equal(25_000, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Reset_for_an_unknown_player_changes_nothing()
    {
        Assert.Equal(NoPlayer, Reply(Callers.Admin, "!ess admin econ reset Ghost"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("!ess admin econ give Bob 5")]
    [InlineData("!ess admin econ take Bob 5")]
    [InlineData("!ess admin econ set Bob 5")]
    [InlineData("!ess admin econ reset Bob")]
    [InlineData("!ess admin eco give player Bob 5")]
    [InlineData("!ess admin eco take faction ABC 5")]
    [InlineData("!ess admin eco giveplayer Bob 5")]
    [InlineData("!ess admin eco takeplayer Bob 5")]
    [InlineData("!ess admin eco resetplayer Bob")]
    [InlineData("!ess admin eco resetfac ABC")]
    [InlineData("!ess admin eco givefac ABC 5")]
    [InlineData("!ess admin eco takefac ABC 5")]
    [InlineData("!ess admin eco resetbalances")]
    [InlineData("!ess admin eco resetplayers")]
    [InlineData("!ess admin eco resetfactions")]
    [InlineData("!ess admin econ sync all")]
    [InlineData("!ess admin econ sync player Bob")]
    [InlineData("!ess admin TestEconSync")]
    public void The_commands_that_change_accounts_are_refused_below_Admin(string line)
    {
        foreach (MyPromoteLevel level in new[] { MyPromoteLevel.None, MyPromoteLevel.Moderator, MyPromoteLevel.SpaceMaster })
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
        }

        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("!ess admin eco balance player Bob")]
    [InlineData("!ess admin eco balance faction ABC")]
    [InlineData("!ess admin eco top")]
    [InlineData("!ess admin econ debug account Bob")]
    public void The_commands_that_read_other_accounts_are_refused_below_Admin(string line)
    {
        foreach (MyPromoteLevel level in new[] { MyPromoteLevel.None, MyPromoteLevel.Moderator, MyPromoteLevel.SpaceMaster })
            Assert.Equal(NoPermission, Reply(Callers.At(level), line));
    }

    // the eco aliases

    [Fact]
    public void Eco_lists_the_alias_commands_for_everyone()
    {
        string? text = Reply(Callers.None, "!ess eco");

        Assert.StartsWith("Economy commands:\n!ess admin eco balance player <player>", text, StringComparison.Ordinal);
        Assert.EndsWith(
            "\nNative aliases: !ess econ top/check/pay, !ess admin econ give/take/set/reset",
            text,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("player Bob 1,000", "1,000 credits given to 1 account(s)", 6_000)]
    [InlineData("PLAYER Bob 1.000", "1,000 credits given to 1 account(s)", 6_000)]
    [InlineData("player 202 25", "25 credits given to 1 account(s)", 5_025)]
    public void Eco_give_to_a_player_reads_the_amount_and_gives(string arguments, string expected, long balance)
    {
        string? text = Reply(Callers.Admin, "!ess admin eco give " + arguments);

        Assert.Equal(expected, text);
        Assert.Equal(balance, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Eco_give_to_everyone_uses_the_default_filters()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco give player * 5");

        Assert.Equal("5 credits given to 5 account(s)", text);
        Assert.Equal(777, Balance(TraderIdentityId));
    }

    [Fact]
    public void Eco_take_from_a_player_reads_the_amount_and_takes()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco take player Bob 1,000");

        Assert.Equal("1,000 credits taken from 1 account(s)", text);
        Assert.Equal(4_000, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Eco_give_to_a_faction_reports_the_balance_before_and_after()
    {
        string[] replies = Replies(Callers.Admin, "!ess admin eco give faction abc 2,500");

        Assert.Equal(
            new[] { "Alpha Corp FACTION Balance Before Change : 2,500", "Alpha Corp FACTION Balance After Change : 5,000" },
            replies
        );
        Assert.Equal(5_000, Balance(1));
    }

    [Fact]
    public void Eco_take_from_a_faction_reports_the_balance_before_and_after()
    {
        string[] replies = Replies(Callers.Admin, "!ess admin eco take faction ABC 100");

        Assert.Equal(
            new[] { "Alpha Corp FACTION Balance Before Change : 2,500", "Alpha Corp FACTION Balance After Change : 2,400" },
            replies
        );
    }

    [Fact]
    public void Eco_take_more_than_a_faction_has_is_refused_and_shows_its_balance()
    {
        string[] replies = Replies(Callers.Admin, "!ess admin eco take faction XYZ 100");

        Assert.Equal(new[] { "They cant afford that.", "Xeno Group Current Balance : 50" }, replies);
        Assert.Equal(50, Balance(2));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Eco_give_to_a_faction_without_an_account_is_refused()
    {
        harness.Factions.Add(4, "NOA", "No Account");

        string[] replies = Replies(Callers.Admin, "!ess admin eco give faction NOA 5");

        Assert.Equal(new[] { "Faction account cannot be found." }, replies);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("give")]
    [InlineData("take")]
    public void Eco_give_and_take_to_an_unknown_faction_say_so(string verb)
    {
        string[] replies = Replies(Callers.Admin, "!ess admin eco " + verb + " faction GHO 5");

        Assert.Equal(new[] { NoFaction }, replies);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("give", "player Bob abc", NotANumber)]
    [InlineData("give", "player Bob 5k", NotANumber)]
    [InlineData("give", "player Bob -5", MustBePositive)]
    [InlineData("give", "player Bob -1,000", MustBePositive)]
    [InlineData("give", "player Bob 0", MustBePositive)]
    [InlineData("give", "faction ABC -5", MustBePositive)]
    [InlineData("take", "player Bob -5", MustBePositive)]
    [InlineData("take", "player Bob 0", MustBePositive)]
    [InlineData("take", "faction ABC -5", MustBePositive)]
    [InlineData("take", "faction ABC abc", NotANumber)]
    [InlineData("give", "guild ABC 5", "Incorrect usage, example: !ess admin eco give player <player|*> <amount> or !ess admin eco give faction <tag> <amount>")]
    [InlineData("take", "guild ABC 5", "Incorrect usage, example: !ess admin eco take player <player|*> <amount> or !ess admin eco take faction <tag> <amount>")]
    public void Eco_give_and_take_refuse_a_bad_amount_or_type_and_change_nothing(string verb, string arguments, string expected)
    {
        string[] replies = Replies(Callers.Admin, "!ess admin eco " + verb + " " + arguments);

        Assert.Equal(new[] { expected }, replies);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Theory]
    [InlineData("giveplayer", "Bob 5", "5 credits given to 1 account(s)", 5_005)]
    [InlineData("takeplayer", "Bob 5", "5 credits taken from 1 account(s)", 4_995)]
    public void Eco_giveplayer_and_takeplayer_change_one_account(string verb, string arguments, string expected, long balance)
    {
        string? text = Reply(Callers.Admin, "!ess admin eco " + verb + " " + arguments);

        Assert.Equal(expected, text);
        Assert.Equal(balance, Balance(Callers.BobIdentityId));
    }

    [Theory]
    [InlineData("giveplayer", "-20")]
    [InlineData("giveplayer", "0")]
    [InlineData("takeplayer", "-20")]
    [InlineData("takeplayer", "0")]
    public void Eco_giveplayer_and_takeplayer_refuse_an_amount_that_is_not_positive(string verb, string amount)
    {
        string? text = Reply(Callers.Admin, "!ess admin eco " + verb + " Bob " + amount);

        Assert.Equal(MustBePositive, text);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Eco_balance_shows_a_player_or_a_faction()
    {
        Assert.Equal("Bob's balance is 5,000 credits", Reply(Callers.Admin, "!ess admin eco balance player Bob"));
        Assert.Equal("Alpha Corp Faction Balance : 2,500", Reply(Callers.Admin, "!ess admin eco balance faction abc"));
    }

    [Fact]
    public void Eco_balance_of_something_that_does_not_exist_says_so()
    {
        Assert.Equal(NoPlayer, Reply(Callers.Admin, "!ess admin eco balance player Ghost"));
        Assert.Equal(NoFaction, Reply(Callers.Admin, "!ess admin eco balance faction GHO"));
        Assert.Equal(
            "Incorrect usage, example: !ess admin eco balance player <player> or !ess admin eco balance faction <tag>",
            Reply(Callers.Admin, "!ess admin eco balance guild ABC")
        );
    }

    [Fact]
    public void Eco_top_lists_the_highest_players_up_to_the_limit()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco top 2");

        Assert.Equal(
            Lines("Top 2 player balances", "Player: Tester - Balance: 12,000", "Player: Bob - Balance: 5,000"),
            text
        );
    }

    [Fact]
    public void Eco_top_without_a_limit_lists_up_to_thirty_players()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco top");

        Assert.StartsWith("Top 30 player balances" + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.Equal(6, text!.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Eco_top_for_factions_lists_every_faction_highest_first_up_to_the_limit()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco top 2 true");

        Assert.Equal(
            Lines("Top 2 faction balances", "Alpha Corp - ABC - Balance: 2,500", "Miners - MIN - Balance: 640"),
            text
        );
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    public void Eco_top_refuses_a_limit_that_is_not_positive(string limit)
    {
        Assert.Equal("Limit must be greater than 0.", Reply(Callers.Admin, "!ess admin eco top " + limit));
    }

    // the account half of the wallet commands

    [Fact]
    public void TestEconSync_refreshes_the_callers_own_account_and_keeps_the_balance()
    {
        string? text = Reply(Callers.Admin, "!ess admin TestEconSync");

        Assert.Equal("Refreshed your balance account.", text);
        KeyValuePair<long, long> set = Assert.Single(harness.Bank.Sets);
        Assert.Equal(Callers.Admin.IdentityId, set.Key);
        Assert.Equal(100, set.Value);
    }

    [Fact]
    public void TestEconSync_without_an_account_says_so()
    {
        Assert.Equal("Account cannot be found.", Reply(Callers.Owner, "!ess admin TestEconSync"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void TestEconSync_from_the_console_is_refused()
    {
        Assert.Equal("Only players can use this command.", Reply(Callers.Console, "!ess admin TestEconSync"));
    }

    [Fact]
    public void Econ_sync_all_refreshes_every_real_player_account_and_keeps_the_balances()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ sync all");

        Assert.Equal("Refreshed 5 local balance account(s).", text);
        Assert.Equal(5, harness.Bank.Sets.Count);
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
        Assert.Equal(777, Balance(TraderIdentityId));
    }

    [Fact]
    public void Econ_sync_all_skips_players_without_an_account()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        string? text = Reply(Callers.Admin, "!ess admin econ sync all");

        Assert.Equal("Refreshed 5 local balance account(s).", text);
        Assert.Equal(-1, Balance(GhostyIdentityId));
    }

    [Fact]
    public void Econ_sync_player_refreshes_one_account()
    {
        string? text = Reply(Callers.Admin, "!ess admin econ sync player Bob");

        Assert.Equal("Refreshed balance account for Bob.", text);
        KeyValuePair<long, long> set = Assert.Single(harness.Bank.Sets);
        Assert.Equal(Callers.BobIdentityId, set.Key);
        Assert.Equal(5_000, set.Value);
    }

    [Fact]
    public void Econ_sync_player_for_an_unknown_player_or_a_missing_account_says_so()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        Assert.Equal("Could not find that player.", Reply(Callers.Admin, "!ess admin econ sync player Ghost"));
        Assert.Equal("Account cannot be found.", Reply(Callers.Admin, "!ess admin econ sync player Ghosty"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Econ_debug_account_shows_a_faction_by_tag_first_and_then_a_player()
    {
        Assert.Equal("Alpha Corp (1) balance: 2,500", Reply(Callers.Admin, "!ess admin econ debug account abc"));
        Assert.Equal("Bob (202) balance: 5,000", Reply(Callers.Admin, "!ess admin econ debug account Bob"));
    }

    [Fact]
    public void Econ_debug_account_says_when_there_is_no_account_or_nobody_by_that_name()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        Assert.Equal("Ghosty (250) account not found.", Reply(Callers.Admin, "!ess admin econ debug account Ghosty"));
        Assert.Equal(
            "Could not find that player or faction.",
            Reply(Callers.Admin, "!ess admin econ debug account Ghost")
        );
    }

    [Fact]
    public void Resetplayers_sets_every_real_player_account_to_the_starting_balance()
    {
        harness.Bank.StartingBalance = 25_000;

        string? text = Reply(Callers.Admin, "!ess admin eco resetplayers");

        Assert.Equal("5 player balance(s) reset.", text);
        Assert.Equal(25_000, Balance(Callers.BobIdentityId));
        Assert.Equal(25_000, Balance(SleeperIdentityId));
        Assert.Equal(25_000, Balance(Callers.Admin.IdentityId));
        Assert.Equal(777, Balance(TraderIdentityId));
        Assert.Equal(2_500, Balance(1));
    }

    [Fact]
    public void Resetfactions_sets_every_faction_account_to_zero_and_opens_missing_ones()
    {
        harness.Factions.Add(4, "NOA", "No Account");

        string? text = Reply(Callers.Admin, "!ess admin eco resetfactions");

        Assert.Equal("4 faction balance(s) reset.", text);
        Assert.Equal(0, Balance(1));
        Assert.Equal(0, Balance(2));
        Assert.Equal(0, Balance(3));
        Assert.Equal(0, Balance(4));
        Assert.Equal(5_000, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Resetbalances_resets_the_players_and_the_factions()
    {
        harness.Bank.StartingBalance = 25_000;

        string? text = Reply(Callers.Admin, "!ess admin eco resetbalances");

        Assert.Equal("8 balance(s) reset.", text);
        Assert.Equal(25_000, Balance(Callers.TesterIdentityId));
        Assert.Equal(0, Balance(2));
    }

    [Fact]
    public void Resetplayer_sets_the_account_to_zero_and_reports_before_and_after()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco resetplayer Bob");

        Assert.Equal("Bob balance before change: 5,000\nBob balance after change: 0", text);
        Assert.Equal(0, Balance(Callers.BobIdentityId));
    }

    [Fact]
    public void Resetplayer_for_an_unknown_player_or_a_missing_account_says_so()
    {
        harness.Players.AddOnline(76561198000000050UL, GhostyIdentityId, "Ghosty");

        Assert.Equal("Could not find that player.", Reply(Callers.Admin, "!ess admin eco resetplayer Ghost"));
        Assert.Equal("Account cannot be found.", Reply(Callers.Admin, "!ess admin eco resetplayer Ghosty"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Resetfac_sets_the_faction_account_to_zero_and_reports_before_and_after()
    {
        string? text = Reply(Callers.Admin, "!ess admin eco resetfac abc");

        Assert.Equal(
            "Alpha Corp faction balance before change: 2,500\nAlpha Corp faction balance after change: 0",
            text
        );
        Assert.Equal(0, Balance(1));
    }

    [Fact]
    public void Resetfac_for_an_unknown_faction_or_a_missing_account_says_so()
    {
        harness.Factions.Add(4, "NOA", "No Account");

        Assert.Equal("Error faction not found.", Reply(Callers.Admin, "!ess admin eco resetfac GHO"));
        Assert.Equal("Faction account cannot be found.", Reply(Callers.Admin, "!ess admin eco resetfac NOA"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Givefac_and_takefac_change_a_faction_account_and_read_the_amount_with_separators()
    {
        string[] given = Replies(Callers.Admin, "!ess admin eco givefac ABC 7,500");
        string[] taken = Replies(Callers.Admin, "!ess admin eco takefac ABC 1.000");

        Assert.Equal(
            new[] { "Alpha Corp FACTION Balance Before Change : 2,500", "Alpha Corp FACTION Balance After Change : 10,000" },
            given
        );
        Assert.Equal(
            new[] { "Alpha Corp FACTION Balance Before Change : 10,000", "Alpha Corp FACTION Balance After Change : 9,000" },
            taken
        );
    }

    [Theory]
    [InlineData("givefac", "ABC -5", MustBePositive)]
    [InlineData("givefac", "ABC 0", MustBePositive)]
    [InlineData("givefac", "ABC abc", NotANumber)]
    [InlineData("takefac", "ABC -5", MustBePositive)]
    [InlineData("takefac", "ABC 5k", NotANumber)]
    [InlineData("givefac", "GHO 5", NoFaction)]
    [InlineData("takefac", "GHO 5", NoFaction)]
    public void Givefac_and_takefac_refuse_what_they_cannot_do_and_change_nothing(string verb, string arguments, string expected)
    {
        string[] replies = Replies(Callers.Admin, "!ess admin eco " + verb + " " + arguments);

        Assert.Equal(new[] { expected }, replies);
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    [Fact]
    public void Withdrawall_is_disabled()
    {
        Assert.Equal("Command disabled. Withdraw with an amount.", Reply(Callers.Admin, "!ess admin eco withdrawall"));
    }

    // no banking system

    [Fact]
    public void Without_a_banking_system_the_commands_report_missing_accounts_and_change_nothing()
    {
        harness.Bank.Available = false;

        Assert.Equal(NoAccount, Reply(Callers.Admin, "!ess econ check Bob"));
        Assert.Equal("Account cannot be found.", Reply(Callers.None, "!ess econ pay Bob 5"));
        Assert.Equal("Refreshed 0 local balance account(s).", Reply(Callers.Admin, "!ess admin econ sync all"));
        Assert.Equal("0 player balance(s) reset.", Reply(Callers.Admin, "!ess admin eco resetplayers"));
        Assert.Equal(0, harness.Bank.MutationCount);
    }

    // permissions

    [Fact]
    public void Every_economy_command_has_the_level_listed_here()
    {
        string[] expected =
        {
            "admin econ give: Admin",
            "admin econ take: Admin",
            "admin econ set: Admin",
            "admin econ reset: Admin",
            "econ top: None",
            "econ check: None",
            "econ pay: None",
            "eco: None",
            "admin eco balance: Admin",
            "admin eco top: Admin",
            "admin eco give: Admin",
            "admin eco take: Admin",
            "eco pay: None",
            "admin eco giveplayer: Admin",
            "admin eco takeplayer: Admin",
            "admin TestEconSync: Admin",
            "admin fulleconsync: Admin",
            "admin FullEconSync: Admin",
            "admin SingleEconSync: Admin",
            "admin singleeconsync: Admin",
            "admin econ debug account: Admin",
            "admin econ sync all: Admin",
            "admin econ sync player: Admin",
            "admin eco resetbalances: Admin",
            "admin eco resetplayers: Admin",
            "admin eco resetfactions: Admin",
            "admin eco resetplayer: Admin",
            "admin eco resetfac: Admin",
            "admin eco givefac: Admin",
            "admin eco takefac: Admin",
            "eco deposit: None",
            "eco withdraw: None",
            "admin eco withdrawall: Admin",
        };

        Assert.Equal(expected.OrderBy(entry => entry, StringComparer.Ordinal).ToArray(), CommandLevels());
    }

    [Fact]
    public void Every_economy_command_has_a_Permission_attribute()
    {
        foreach (Type type in new[] { typeof(EconomyCommands), typeof(EconomyWalletCommands) })
        {
            foreach (MethodInfo method in CommandMethods(type))
            {
                Assert.True(
                    method.GetCustomAttribute<PermissionAttribute>(false) != null,
                    method.Name + " has no Permission attribute and would default to Admin silently."
                );
            }
        }
    }

    private static IEnumerable<MethodInfo> CommandMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttribute<CommandAttribute>(false) != null);

    /// <summary>"command path: Level" for every command of both economy classes, sorted.</summary>
    private static string[] CommandLevels() =>
        new[] { typeof(EconomyCommands), typeof(EconomyWalletCommands) }
            .SelectMany(CommandMethods)
            .Select(method =>
                method.GetCustomAttribute<CommandAttribute>(false)!.Command
                + ": "
                + method.GetCustomAttribute<PermissionAttribute>(false)!.Level.ToString()
            )
            .OrderBy(entry => entry, StringComparer.Ordinal)
            .ToArray();

}
