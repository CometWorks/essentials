using Essentials.Tests.Fakes;
using ServerPlugin.Ports;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The limits the bank rules keep that need no game: a transfer is refused when the receiver could
/// not hold the credits, and a clamped change says what it really changed.
/// </summary>
public sealed class BankRulesLimitTests
{
    private readonly FakeBank bank = new FakeBank();

    public BankRulesLimitTests()
    {
        bank.Open(1, 1_000).Open(2, long.MaxValue - 100);
    }

    [Fact]
    public void A_transfer_the_receiver_cannot_hold_is_refused_before_the_bank_is_asked()
    {
        bool done = BankRules.TryTransfer(bank, 1, 2, 101, out string error);

        Assert.False(done);
        Assert.Equal("That account cannot hold that many credits.", error);
        Assert.Equal(0, bank.MutationCount);
        Assert.Equal(1_000, bank.GetBalance(1));
        Assert.Equal(long.MaxValue - 100, bank.GetBalance(2));
    }

    [Fact]
    public void The_refusal_names_the_receiver_when_the_caller_knows_the_name()
    {
        bool done = BankRules.TryTransfer(bank, 1, 2, 101, out string error, "Bob");

        Assert.False(done);
        Assert.Equal("Bob cannot hold that many credits.", error);
    }

    [Fact]
    public void A_transfer_that_fills_the_receiver_exactly_goes_through()
    {
        bool done = BankRules.TryTransfer(bank, 1, 2, 100, out string error);

        Assert.True(done);
        Assert.Null(error);
        Assert.Equal(long.MaxValue, bank.GetBalance(2));
        Assert.Equal(900, bank.GetBalance(1));
    }

    [Fact]
    public void A_sender_who_is_short_is_told_so_before_the_receivers_room_is_checked()
    {
        bank.Open(2, long.MaxValue);

        bool done = BankRules.TryTransfer(bank, 1, 2, 5_000, out string error);

        Assert.False(done);
        Assert.Equal("Sorry, but you are short 4,000 credits!", error);
    }

    [Theory]
    [InlineData(250L, 250L, 1_250L)]
    [InlineData(-250L, -250L, 750L)]
    [InlineData(-5_000L, -1_000L, 0L)]
    public void A_clamped_change_returns_what_the_balance_really_changed_by(
        long delta,
        long expectedChange,
        long expectedBalance
    )
    {
        long changed = BankRules.ChangeBalanceClamped(bank, 1, delta);

        Assert.Equal(expectedChange, changed);
        Assert.Equal(expectedBalance, bank.GetBalance(1));
    }

    [Fact]
    public void A_clamped_give_returns_the_room_that_was_left()
    {
        long changed = BankRules.ChangeBalanceClamped(bank, 2, 1_000);

        Assert.Equal(100, changed);
        Assert.Equal(long.MaxValue, bank.GetBalance(2));
    }

    [Fact]
    public void A_clamped_change_that_would_change_nothing_does_not_ask_the_bank()
    {
        bank.Open(3, 0).Open(4, long.MaxValue);

        Assert.Equal(0, BankRules.ChangeBalanceClamped(bank, 3, -50));
        Assert.Equal(0, BankRules.ChangeBalanceClamped(bank, 4, 50));
        Assert.Equal(0, BankRules.ChangeBalanceClamped(bank, 1, 0));
        Assert.Empty(bank.Changes);
    }

    [Fact]
    public void A_clamped_change_of_an_account_that_does_not_exist_returns_zero_and_does_not_ask_the_bank()
    {
        long changed = BankRules.ChangeBalanceClamped(bank, 99, 500);

        Assert.Equal(0, changed);
        Assert.Empty(bank.Changes);
        Assert.Equal(-1, bank.GetBalance(99));
    }

    [Fact]
    public void A_clamped_change_the_bank_does_not_make_returns_zero()
    {
        bank.Available = false;

        Assert.Equal(0, BankRules.ChangeBalanceClamped(bank, 1, 500));
    }
}
