using static ServerPlugin.InvariantText;

namespace ServerPlugin.Ports;

/// <summary>
/// The rules around the bank that need no game: what a transfer checks before and after the game
/// moves the credits, and how a balance change is kept from going below zero. The real bank and
/// the in-memory fake the tests use both run this code.
/// </summary>
public static class BankRules
{
    /// <summary>
    /// Moves credits between two accounts. Refuses an amount that is not positive, an account
    /// that does not exist, a sender who cannot afford it and a receiver whose balance would pass
    /// the largest value a long holds, before the bank is asked; refuses when the bank was asked
    /// but the sender's balance did not drop by the amount.
    /// </summary>
    /// <param name="bank">The bank to move the credits in.</param>
    /// <param name="fromAccountId">The account that pays.</param>
    /// <param name="toAccountId">The account that receives.</param>
    /// <param name="amount">How many credits.</param>
    /// <param name="error">Why the transfer was refused, or null when it went through.</param>
    /// <param name="receiverName">The name of the receiver for the overflow refusal, or null.</param>
    public static bool TryTransfer(
        IBank bank,
        long fromAccountId,
        long toAccountId,
        long amount,
        out string error,
        string receiverName = null
    )
    {
        if (amount <= 0)
        {
            error = "Amount must be positive.";
            return false;
        }

        long fromBalance = bank.GetBalance(fromAccountId);
        long toBalance = bank.GetBalance(toAccountId);
        if (fromBalance < 0 || toBalance < 0)
        {
            error = "Account cannot be found.";
            return false;
        }

        long finalFromBalance = fromBalance - amount;
        if (finalFromBalance < 0)
        {
            error = Inv($"Sorry, but you are short {-finalFromBalance:#,##0} credits!");
            return false;
        }

        // The game does not check the upper end, and a balance past it wraps to a negative number
        if (toBalance > long.MaxValue - amount)
        {
            error = Inv($"{receiverName ?? "That account"} cannot hold that many credits.");
            return false;
        }

        bank.Transfer(fromAccountId, toAccountId, amount);
        if (bank.GetBalance(fromAccountId) != finalFromBalance)
        {
            error = "The transfer was refused.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Changes a balance by the amount, but never below zero and never past the largest balance a
    /// long holds: a take larger than the balance leaves the account at zero, and a give that
    /// would pass the largest value leaves the account at it, instead of wrapping around. An
    /// account that does not exist is left alone, and the bank is not asked for a change of zero.
    /// </summary>
    /// <param name="bank">The bank to change the balance in.</param>
    /// <param name="accountId">The account to change.</param>
    /// <param name="delta">How much to add; negative to take.</param>
    /// <returns>
    /// What the balance really changed by, read back from the bank: less than the wish when it
    /// was clamped, zero when the account does not exist or the bank did not move it.
    /// </returns>
    public static long ChangeBalanceClamped(IBank bank, long accountId, long delta)
    {
        long balance = bank.GetBalance(accountId);
        if (balance < 0)
            return 0;

        if (delta > 0 && balance > long.MaxValue - delta)
            delta = long.MaxValue - balance;
        else if (delta < 0 && balance < long.MinValue - delta)
            delta = -balance;
        else if (balance + delta < 0)
            delta = -balance;

        if (delta == 0)
            return 0;

        bank.ChangeBalance(accountId, delta);
        return bank.GetBalance(accountId) - balance;
    }
}
