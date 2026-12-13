using System.Collections.Generic;
using ServerPlugin.Ports;

namespace Essentials.Tests.Fakes;

/// <summary>
/// An in-memory bank behind the bank port. It keeps the accounts it was given and answers like
/// the game's banking system does: a balance of -1 for an account that does not exist, a change
/// that is ignored for an account that does not exist or that would go below zero. It records
/// what the commands asked, so a test can assert that a refused command changed nothing.
/// </summary>
internal sealed class FakeBank : IBank
{
    private readonly Dictionary<long, long> accounts = new Dictionary<long, long>();

    /// <summary>The balance a new player account starts with.</summary>
    public long StartingBalance { get; set; } = 50_000;

    /// <summary>When false there is no banking system: every account is missing and nothing changes.</summary>
    public bool Available { get; set; } = true;

    /// <summary>When set, a transfer is recorded but the credits do not move, as when the game refuses it.</summary>
    public bool RefuseTransfers { get; set; }

    /// <summary>Every transfer asked for, in order, whether or not it was refused.</summary>
    public List<TransferCall> Transfers { get; } = new List<TransferCall>();

    /// <summary>Every balance change asked for, in order: the account and the amount.</summary>
    public List<KeyValuePair<long, long>> Changes { get; } = new List<KeyValuePair<long, long>>();

    /// <summary>Every balance set, in order: the account and the balance.</summary>
    public List<KeyValuePair<long, long>> Sets { get; } = new List<KeyValuePair<long, long>>();

    /// <summary>The accounts and their balances.</summary>
    public IReadOnlyDictionary<long, long> Accounts => accounts;

    /// <summary>How many times the bank was asked to change anything: changes, sets and transfers.</summary>
    public int MutationCount => Changes.Count + Sets.Count + Transfers.Count;

    /// <summary>Opens an account with this balance, or replaces the balance of one that exists.</summary>
    public FakeBank Open(long accountId, long balance)
    {
        accounts[accountId] = balance;
        return this;
    }

    public long GetBalance(long accountId) =>
        Available && accounts.TryGetValue(accountId, out long balance) ? balance : -1;

    public void ChangeBalance(long accountId, long delta)
    {
        if (!Available)
            return;

        Changes.Add(new KeyValuePair<long, long>(accountId, delta));
        if (!accounts.TryGetValue(accountId, out long balance) || balance + delta < 0)
            return;

        accounts[accountId] = balance + delta;
    }

    public void SetBalance(long accountId, long balance)
    {
        if (!Available)
            return;

        Sets.Add(new KeyValuePair<long, long>(accountId, balance));
        accounts[accountId] = balance;
    }

    public void Transfer(long fromAccountId, long toAccountId, long amount)
    {
        Transfers.Add(new TransferCall(fromAccountId, toAccountId, amount));
        if (RefuseTransfers || !Available)
            return;

        if (
            !accounts.TryGetValue(fromAccountId, out long fromBalance)
            || !accounts.TryGetValue(toAccountId, out long toBalance)
            || fromBalance < amount
        )
            return;

        accounts[fromAccountId] = fromBalance - amount;
        accounts[toAccountId] = toBalance + amount;
    }

    /// <summary>One transfer the commands asked the bank for.</summary>
    public sealed class TransferCall
    {
        public TransferCall(long from, long to, long amount)
        {
            From = from;
            To = to;
            Amount = amount;
        }

        public long From { get; }

        public long To { get; }

        public long Amount { get; }
    }
}
