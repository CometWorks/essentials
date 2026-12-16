using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.World;

/// <summary>
/// The replies of the economy commands that depend on what really happened to the accounts, as
/// plain text builders so the wording is checked without a game.
/// </summary>
internal static class EconomyText
{
    /// <summary>
    /// The reply of a give: the amount asked for, how many accounts were changed, and how many of
    /// those stopped at the largest balance an account can hold.
    /// </summary>
    /// <param name="amount">The credits asked for.</param>
    /// <param name="accounts">How many accounts were changed.</param>
    /// <param name="capped">How many of them got less than the amount.</param>
    internal static string GiveReply(long amount, int accounts, int capped)
    {
        string text = Inv($"{amount:#,##0} credits given to {accounts:#,##0} account(s)");
        return capped > 0
            ? text + Inv($", {capped:#,##0} of them capped at the largest possible balance")
            : text;
    }

    /// <summary>
    /// The reply of a take: the credits really taken in all, which is less than asked for when an
    /// account held less, and how many accounts lost credits.
    /// </summary>
    /// <param name="total">The credits taken from every account together.</param>
    /// <param name="accounts">How many accounts lost credits.</param>
    internal static string TakeReply(long total, int accounts) =>
        Inv($"{total:#,##0} credits taken from {accounts:#,##0} account(s)");
}
