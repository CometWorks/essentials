using Essentials.Tests.Fakes;
using ServerPlugin.Ports;
using Xunit;

namespace Essentials.Tests;

/// <summary>The bank and faction rules that need no game, run against the in-memory fakes.</summary>
public sealed class BankRulesTests
{
    private readonly FakeBank bank = new FakeBank();

    public BankRulesTests()
    {
        bank.Open(1, 1_000).Open(2, 50);
    }

    [Fact]
    public void A_transfer_moves_the_credits_and_leaves_no_error()
    {
        bool done = BankRules.TryTransfer(bank, 1, 2, 400, out string error);

        Assert.True(done);
        Assert.Null(error);
        Assert.Equal(600, bank.GetBalance(1));
        Assert.Equal(450, bank.GetBalance(2));
    }

    [Fact]
    public void A_transfer_of_the_whole_balance_is_allowed()
    {
        Assert.True(BankRules.TryTransfer(bank, 1, 2, 1_000, out _));

        Assert.Equal(0, bank.GetBalance(1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void A_transfer_of_an_amount_that_is_not_positive_is_refused_before_the_bank_is_asked(long amount)
    {
        bool done = BankRules.TryTransfer(bank, 1, 2, amount, out string error);

        Assert.False(done);
        Assert.Equal("Amount must be positive.", error);
        Assert.Equal(0, bank.MutationCount);
    }

    [Theory]
    [InlineData(1, 99)]
    [InlineData(99, 1)]
    [InlineData(98, 99)]
    public void A_transfer_with_a_missing_account_is_refused_before_the_bank_is_asked(long from, long to)
    {
        bool done = BankRules.TryTransfer(bank, from, to, 5, out string error);

        Assert.False(done);
        Assert.Equal("Account cannot be found.", error);
        Assert.Equal(0, bank.MutationCount);
    }

    [Fact]
    public void A_transfer_the_sender_cannot_afford_says_how_short_they_are()
    {
        bool done = BankRules.TryTransfer(bank, 2, 1, 1_234_567, out string error);

        Assert.False(done);
        Assert.Equal("Sorry, but you are short 1,234,517 credits!", error);
        Assert.Equal(0, bank.MutationCount);
    }

    [Fact]
    public void A_transfer_the_bank_refuses_is_reported_and_leaves_the_balances_alone()
    {
        bank.RefuseTransfers = true;

        bool done = BankRules.TryTransfer(bank, 1, 2, 100, out string error);

        Assert.False(done);
        Assert.Equal("The transfer was refused.", error);
        Assert.Single(bank.Transfers);
        Assert.Equal(1_000, bank.GetBalance(1));
        Assert.Equal(50, bank.GetBalance(2));
    }

    [Theory]
    [InlineData(250, 1_250)]
    [InlineData(-250, 750)]
    [InlineData(-1_000, 0)]
    [InlineData(-1_001, 0)]
    [InlineData(-5_000_000, 0)]
    public void A_clamped_change_never_takes_the_balance_below_zero(long delta, long expected)
    {
        BankRules.ChangeBalanceClamped(bank, 1, delta);

        Assert.Equal(expected, bank.GetBalance(1));
    }

    [Theory]
    [InlineData(1_000L, long.MaxValue, long.MaxValue)]
    [InlineData(0L, long.MaxValue, long.MaxValue)]
    [InlineData(long.MaxValue, 1L, long.MaxValue)]
    [InlineData(long.MaxValue, long.MaxValue, long.MaxValue)]
    [InlineData(long.MaxValue - 10, 11L, long.MaxValue)]
    [InlineData(long.MaxValue - 10, 100L, long.MaxValue)]
    [InlineData(long.MaxValue - 10, 10L, long.MaxValue)]
    [InlineData(long.MaxValue - 10, 5L, long.MaxValue - 5)]
    [InlineData(long.MaxValue - 1, 1L, long.MaxValue)]
    [InlineData(long.MaxValue / 2 + 1, long.MaxValue / 2 + 1, long.MaxValue)]
    public void A_clamped_give_stops_at_the_largest_balance_instead_of_wrapping_negative(
        long start,
        long delta,
        long expected
    )
    {
        bank.Open(3, start);

        BankRules.ChangeBalanceClamped(bank, 3, delta);

        Assert.Equal(expected, bank.GetBalance(3));
    }

    [Theory]
    [InlineData(0L, long.MinValue, 0L)]
    [InlineData(0L, long.MinValue + 1, 0L)]
    [InlineData(1_000L, long.MinValue, 0L)]
    [InlineData(1_000L, long.MinValue + 1, 0L)]
    [InlineData(long.MaxValue, long.MinValue, 0L)]
    [InlineData(long.MaxValue, long.MinValue + 1, 0L)]
    [InlineData(long.MaxValue, -long.MaxValue + 1, 1L)]
    [InlineData(long.MaxValue, -1L, long.MaxValue - 1)]
    public void A_clamped_take_of_a_huge_amount_leaves_the_balance_at_zero_or_what_remains(
        long start,
        long delta,
        long expected
    )
    {
        bank.Open(3, start);

        BankRules.ChangeBalanceClamped(bank, 3, delta);

        Assert.Equal(expected, bank.GetBalance(3));
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(1L)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void A_clamped_change_of_an_account_that_does_not_exist_creates_nothing(long delta)
    {
        BankRules.ChangeBalanceClamped(bank, 99, delta);

        Assert.Equal(-1, bank.GetBalance(99));
        Assert.DoesNotContain(99L, bank.Accounts.Keys);
    }

    [Fact]
    public void Two_identities_in_the_same_faction_are_in_the_same_faction()
    {
        FakeFactionDirectory factions = new FakeFactionDirectory()
            .Add(1, "ABC", "Alpha Corp")
            .Add(2, "XYZ", "Xeno Group")
            .AddMember(10, 1)
            .AddMember(11, 1)
            .AddMember(12, 2);

        Assert.True(FactionRules.AreInSameFaction(factions, 10, 11));
        Assert.False(FactionRules.AreInSameFaction(factions, 10, 12));
    }

    [Fact]
    public void An_identity_in_no_faction_is_never_in_the_same_faction_as_anyone()
    {
        FakeFactionDirectory factions = new FakeFactionDirectory()
            .Add(1, "ABC", "Alpha Corp")
            .AddMember(10, 1);

        Assert.False(FactionRules.AreInSameFaction(factions, 10, 99));
        Assert.False(FactionRules.AreInSameFaction(factions, 99, 10));
        Assert.False(FactionRules.AreInSameFaction(factions, 98, 99));
    }

    [Fact]
    public void The_fake_finds_a_faction_by_tag_ignoring_case()
    {
        FakeFactionDirectory factions = new FakeFactionDirectory().Add(1, "ABC", "Alpha Corp");

        Assert.True(factions.TryFindByTag("abc", out FactionRecord found));
        Assert.Equal(new FactionRecord(1, "ABC", "Alpha Corp", isNpc: false), found);
        Assert.False(factions.TryFindByTag("ABCD", out _));
    }
}
