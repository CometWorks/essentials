namespace ServerPlugin.Ports;

/// <summary>
/// The game's banking system as the economy commands need it: accounts by owner id (an identity
/// id for a player, a faction id for a faction) and their balances. The plugin backs it with the
/// game; tests back it with an in-memory fake. The checks around a transfer (amount, accounts,
/// funds, the refusal check afterwards) are not part of the port: they live in
/// <see cref="BankRules"/> so both backings share them.
/// </summary>
public interface IBank
{
    /// <summary>The balance of the account, or -1 when it has no account (or no banking system).</summary>
    long GetBalance(long accountId);

    /// <summary>
    /// Adds the amount to the balance of an existing account; a negative amount takes it away.
    /// Does nothing when there is no such account, or when the balance would go below zero.
    /// </summary>
    void ChangeBalance(long accountId, long delta);

    /// <summary>
    /// Gives the owner a fresh account holding exactly this balance, replacing any account it
    /// had. Does nothing when there is no banking system.
    /// </summary>
    void SetBalance(long accountId, long balance);

    /// <summary>
    /// Moves credits through the game's server transfer request, which also tells the clients.
    /// The game can refuse; the caller reads the balances afterwards to find out.
    /// </summary>
    void Transfer(long fromAccountId, long toAccountId, long amount);

    /// <summary>The balance a new player account starts with.</summary>
    long StartingBalance { get; }
}
