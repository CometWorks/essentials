using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PluginSdk.Commands;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.World;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class EconomyCommands : EssentialsCommandModule
{
    private const string NoAccountText = "Account cannot be found.";
    private const string PrivateBalancesText =
        "Balances are private on this server. You can check your own with !ess econ check <your name>.";
    private const int NotificationMilliseconds = 10_000;
    private const string NotificationFont = "Blue";

    [Command("admin econ give", "Add credits to a player's account. Use '*' to affect all players.")]
    [Permission(MyPromoteLevel.Admin)]
    public void Give(string player, long amount, bool onlyOnline = false, bool excludeNpcs = true)
    {
        if (amount <= 0)
        {
            Context.Respond("Amount must be positive.");
            return;
        }

        if (!TryFindPlayers(player, onlyOnline, excludeNpcs, out List<PlayerRecord> found))
        {
            Context.Respond("Player cannot be found!");
            return;
        }

        int accounts = 0;
        int changedIdentities = 0;
        int cappedIdentities = 0;
        foreach (PlayerRecord identity in found)
        {
            if (Bank.GetBalance(identity.IdentityId) < 0)
                continue;

            accounts++;

            // Less than asked for when the balance would pass the largest possible one; 0 when it is there already
            long applied = ChangeBalance(identity.IdentityId, amount);
            if (applied < amount)
                cappedIdentities++;

            if (applied <= 0)
                continue;

            changedIdentities++;
            NotifyPlayer(identity, Inv($"{applied:#,##0} credits have been added to your virtual account"));
        }

        if (found.Count > 0 && accounts == 0)
        {
            Context.Respond(NoAccountText);
            return;
        }

        Context.Respond(
            EconomyText.GiveReply(amount, changedIdentities, cappedIdentities)
        );
    }

    [Command("admin econ take", "Take credits from a player's account. Use '*' to affect all players.")]
    [Permission(MyPromoteLevel.Admin)]
    public void Take(string player, long amount, bool onlyOnline = false, bool excludeNpcs = true)
    {
        if (amount <= 0)
        {
            Context.Respond("Amount must be positive.");
            return;
        }

        if (!TryFindPlayers(player, onlyOnline, excludeNpcs, out List<PlayerRecord> found))
        {
            Context.Respond("Player cannot be found!");
            return;
        }

        int changedIdentities = 0;
        int accounts = 0;
        long total = 0;
        foreach (PlayerRecord identity in found)
        {
            if (Bank.GetBalance(identity.IdentityId) < 0)
                continue;

            accounts++;

            // An account cannot go below zero, so this can be less than was asked for
            long taken = -ChangeBalance(identity.IdentityId, -amount);
            if (taken <= 0)
                continue;

            // Saturates, so the reply never shows a negative total
            total = taken > long.MaxValue - total ? long.MaxValue : total + taken;
            changedIdentities++;
            NotifyPlayer(identity, Inv($"{taken:#,##0} credits have been taken from your virtual account"));
        }

        if (found.Count > 0 && accounts == 0)
        {
            Context.Respond(NoAccountText);
            return;
        }

        Context.Respond(EconomyText.TakeReply(total, changedIdentities));
    }

    [Command("admin econ set", "Set a player's account balance. Use '*' to affect all players.")]
    [Permission(MyPromoteLevel.Admin)]
    public void Set(string player, long amount, bool onlyOnline = false, bool excludeNpcs = true)
    {
        if (amount < 0)
        {
            Context.Respond("Amount cannot be negative.");
            return;
        }

        if (!TryFindPlayers(player, onlyOnline, excludeNpcs, out List<PlayerRecord> found))
        {
            Context.Respond("Player cannot be found!");
            return;
        }

        int accounts = 0;
        int changedIdentities = 0;
        foreach (PlayerRecord identity in found)
        {
            long balance = Bank.GetBalance(identity.IdentityId);
            if (balance < 0)
                continue;

            accounts++;

            // Counted when the balance now is the amount: changed here, or already there
            if (balance != amount)
            {
                if (ChangeBalance(identity.IdentityId, amount - balance) == 0)
                    continue;

                NotifyPlayer(identity, Inv($"Your balance has been set to {amount:#,##0} credits!"));
            }

            changedIdentities++;
        }

        if (found.Count > 0 && accounts == 0)
        {
            Context.Respond(NoAccountText);
            return;
        }

        Context.Respond(Inv($"Balance(s) set to {amount:#,##0} on {changedIdentities:#,##0} accounts"));
    }

    [Command(
        "admin econ reset",
        "Reset credits in a player's account to the world's starting balance. Use '*' to affect all players."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void Reset(string player, bool onlyOnline = false, bool excludeNpcs = true) =>
        Set(player, Bank.StartingBalance, onlyOnline, excludeNpcs);

    [Command("econ top", "Return player balances sorted highest to lowest.")]
    [Permission(MyPromoteLevel.None)]
    public string Top(bool onlyOnline = false, bool excludeNpcs = true)
    {
        if (!CanSeeOtherBalances())
            return PrivateBalancesText;

        return BuildPlayerBalanceReport(
            "Summary of balances across the server",
            null,
            onlyOnline,
            excludeNpcs
        );
    }

    [Command("econ check", "Check a player's balance.")]
    [Permission(MyPromoteLevel.None)]
    public string Check(string player)
    {
        // The privacy check comes first and says the same for a name that exists and one that does
        // not, so a player who may not see others' balances cannot use the reply to learn names
        if (Players.FindIdentity(player) is PlayerRecord identity)
        {
            if (identity.IdentityId != Context.Caller.IdentityId && !CanSeeOtherBalances())
                return PrivateBalancesText;

            long balance = Bank.GetBalance(identity.IdentityId);
            if (balance < 0)
                return NoAccountText;

            return Inv($"{identity.Name}'s balance is {balance:#,##0} credits");
        }

        return CanSeeOtherBalances() ? "Player cannot be found!" : PrivateBalancesText;
    }

    private bool CanSeeOtherBalances()
    {
        if (EssentialsPorts.Config()?.PublicBalances != false)
            return true;

        // The caller's rank as the dispatcher read it. Asking the game again would
        // give the same answer to a real chat line; it would not for a caller the
        // host hands over with an explicit rank, such as a test or the Quasar page.
        return Context.Caller.IsConsole
            || Context.Caller.PromoteLevel >= MyPromoteLevel.Admin;
    }

    [Command("econ pay", "Pay another online player from your account.")]
    [Permission(MyPromoteLevel.None)]
    public string Pay(string player, long amount)
    {
        if (amount <= 0)
            return "Amount must be positive.";

        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
            return "Console cannot execute this command";

        long toIdentityId;
        string targetName;
        bool onThisNode;
        if (Players.FindOnline(player) is PlayerRecord target)
        {
            toIdentityId = target.IdentityId;
            targetName = target.Name;
            onThisNode = true;
        }
        // On a cluster the recipient may be online on another node; the bank is cluster-wide
        else if (Players.FindCluster(player) is PlayerRecord remote)
        {
            toIdentityId = remote.IdentityId;
            targetName = remote.Name;
            onThisNode = false;
        }
        else
            return "Player is not online or cannot be found!";

        long fromIdentityId = Context.Caller.IdentityId;

        if (fromIdentityId == toIdentityId)
            return "You cannot pay yourself!";

        if (!TransferTo(fromIdentityId, toIdentityId, amount, targetName, out string error))
            return error;

        if (onThisNode)
            NotifyReceived(toIdentityId, amount);

        return Inv($"Sent {amount:#,##0} credits to {targetName}.");
    }

    [Command("eco", "List economy alias commands.")]
    [Permission(MyPromoteLevel.None)]
    public string EcoHelp()
    {
        return string.Join(
            "\n",
            "Economy commands:",
            "!ess admin eco balance player <player>",
            "!ess admin eco balance faction <tag>",
            "!ess admin eco top [limit] [factions]",
            "!ess admin eco give player <player|*> <amount>",
            "!ess admin eco give faction <tag> <amount>",
            "!ess admin eco take player <player|*> <amount>",
            "!ess admin eco take faction <tag> <amount>",
            "!ess eco pay player <player> <amount>",
            "!ess eco pay faction <tag> <amount>",
            "!ess eco deposit [playerOwnedOnly]",
            "!ess eco withdraw <amount>",
            "!ess admin eco resetplayer <player>",
            "!ess admin eco resetfac <tag>",
            "Native aliases: !ess econ top/check/pay, !ess admin econ give/take/set/reset"
        );
    }

    [Command("admin eco balance", "Show a player or faction balance.")]
    [Permission(MyPromoteLevel.Admin)]
    public string EcoBalance(string type, string target)
    {
        switch (NormalizeEcoType(type))
        {
            case "player":
                return Check(target);
            case "faction":
                return Factions.TryFindByTag(target, out FactionRecord faction)
                    ? $"{faction.Name} Faction Balance : {FormatCredits(Bank.GetBalance(faction.FactionId))}"
                    : "Cant find that faction";
            default:
                return "Incorrect usage, example: !ess admin eco balance player <player> or !ess admin eco balance faction <tag>";
        }
    }

    [Command("admin eco top", "Return top player or faction balances.")]
    [Permission(MyPromoteLevel.Admin)]
    public string EcoTop(int limit = 30, bool factions = false)
    {
        if (limit <= 0)
            return "Limit must be greater than 0.";

        return factions
            ? BuildFactionBalanceReport(Inv($"Top {limit:#,##0} faction balances"), limit)
            : BuildPlayerBalanceReport(
                Inv($"Top {limit:#,##0} player balances"),
                limit,
                onlyOnline: false,
                excludeNpcs: true
            );
    }

    [Command("admin eco give", "Economy alias for econ give, with faction support.")]
    [Permission(MyPromoteLevel.Admin)]
    public void EcoGive(string type, string recipient, string inputAmount)
    {
        if (!TryParsePositiveAmount(inputAmount, out long amount, out string error))
        {
            Context.Respond(error);
            return;
        }

        switch (NormalizeEcoType(type))
        {
            case "player":
                Give(recipient, amount);
                return;
            case "faction":
                ChangeFactionBalance(recipient, amount);
                return;
            default:
                Context.Respond(
                    "Incorrect usage, example: !ess admin eco give player <player|*> <amount> or !ess admin eco give faction <tag> <amount>"
                );
                return;
        }
    }

    [Command("admin eco take", "Economy alias for econ take, with faction support.")]
    [Permission(MyPromoteLevel.Admin)]
    public void EcoTake(string type, string recipient, string inputAmount)
    {
        if (!TryParsePositiveAmount(inputAmount, out long amount, out string error))
        {
            Context.Respond(error);
            return;
        }

        switch (NormalizeEcoType(type))
        {
            case "player":
                Take(recipient, amount);
                return;
            case "faction":
                ChangeFactionBalance(recipient, -amount);
                return;
            default:
                Context.Respond(
                    "Incorrect usage, example: !ess admin eco take player <player|*> <amount> or !ess admin eco take faction <tag> <amount>"
                );
                return;
        }
    }

    [Command("eco pay", "Economy alias for econ pay, with faction support.")]
    [Permission(MyPromoteLevel.None)]
    public string EcoPay(string type, string recipient, string inputAmount)
    {
        if (!TryParsePositiveAmount(inputAmount, out long amount, out string error))
            return error;

        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
            return "Only players can use this command";

        long targetId;
        string targetName;
        bool notifyTarget = false;
        switch (NormalizeEcoType(type))
        {
            case "player":
                if (Players.FindIdentity(recipient) is not PlayerRecord identity)
                    return "Cant find that player";

                targetId = identity.IdentityId;
                targetName = identity.Name;
                notifyTarget = identity.IsOnline && !identity.IsNpc;
                break;
            case "faction":
                if (!Factions.TryFindByTag(recipient, out FactionRecord faction))
                    return "Cant find that faction";

                targetId = faction.FactionId;
                targetName = faction.Name;
                break;
            default:
                return "Incorrect usage, example: !ess eco pay player <player> <amount> or !ess eco pay faction <tag> <amount>";
        }

        if (targetId == Context.Caller.IdentityId)
            return "You cannot pay yourself!";

        if (!TransferTo(Context.Caller.IdentityId, targetId, amount, targetName, out error))
            return error;

        if (notifyTarget)
            NotifyReceived(targetId, amount);

        return $"Sent {FormatCredits(amount)} credits to {targetName}.";
    }

    [Command("admin eco giveplayer", "Economy alias for econ give.")]
    [Permission(MyPromoteLevel.Admin)]
    public void EcoGivePlayer(string playerNameOrId, long amount) => Give(playerNameOrId, amount);

    [Command("admin eco takeplayer", "Economy alias for econ take.")]
    [Permission(MyPromoteLevel.Admin)]
    public void EcoTakePlayer(string playerNameOrId, long amount) => Take(playerNameOrId, amount);

    private static long ChangeBalance(long identityId, long amount) =>
        BankRules.ChangeBalanceClamped(Bank, identityId, amount);

    private static bool TransferTo(
        long fromAccountId,
        long toAccountId,
        long amount,
        string receiverName,
        out string error
    ) => BankRules.TryTransfer(Bank, fromAccountId, toAccountId, amount, out error, receiverName);

    /// <summary>The caller's name for the receiver's notification.</summary>
    private void NotifyReceived(long receiverIdentityId, long amount)
    {
        string sender = string.IsNullOrWhiteSpace(Context.Caller.Name)
            ? Players.NameOf(Context.Caller.IdentityId)
            : Context.Caller.Name;
        NotifyIdentity(
            receiverIdentityId,
            Inv($"You have received {amount:#,##0} credits from {sender}!")
        );
    }

    /// <summary>Tells a real player who is online what happened to their account.</summary>
    private static void NotifyPlayer(PlayerRecord identity, string text)
    {
        if (identity.IsOnline && !identity.IsNpc)
            NotifyIdentity(identity.IdentityId, text);
    }

    // A failed notification must not undo or hide a balance change that already happened
    private static void NotifyIdentity(long identityId, string text)
    {
        if (identityId == 0)
            return;

        try
        {
            Messenger.ShowNotification(text, NotificationMilliseconds, NotificationFont, identityId);
        }
        catch (Exception ex)
        {
            PluginLog.Warning(ex, "Could not notify identity {0} about their account.", identityId);
        }
    }

    private static string BuildPlayerBalanceReport(
        string header,
        int? limit,
        bool onlyOnline,
        bool excludeNpcs
    )
    {
        TryFindPlayers("*", onlyOnline, excludeNpcs, out List<PlayerRecord> found);

        Dictionary<long, KeyValuePair<string, long>> balances =
            new Dictionary<long, KeyValuePair<string, long>>();
        foreach (PlayerRecord identity in found)
        {
            // An identity with no account has no balance to show
            long balance = Bank.GetBalance(identity.IdentityId);
            if (balance < 0)
                continue;

            balances[identity.IdentityId] = new KeyValuePair<string, long>(identity.Name, balance);
        }

        IEnumerable<KeyValuePair<string, long>> sorted = balances
            .Values.OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase);
        if (limit.HasValue)
            sorted = sorted.Take(limit.Value);

        StringBuilder data = new StringBuilder();
        data.AppendLine(header);
        foreach (KeyValuePair<string, long> value in sorted)
            data.AppendLine(Inv($"Player: {value.Key} - Balance: {FormatCredits(value.Value)}"));

        return data.ToString();
    }

    private static string BuildFactionBalanceReport(string header, int limit)
    {
        StringBuilder data = new StringBuilder();
        data.AppendLine(header);

        foreach (
            FactionRecord faction in Factions
                .All()
                .OrderByDescending(faction => Bank.GetBalance(faction.FactionId))
                .ThenBy(faction => faction.Tag, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
        )
        {
            data.AppendLine(
                Inv($"{faction.Name} - {faction.Tag} - Balance: {FormatCredits(Bank.GetBalance(faction.FactionId))}")
            );
        }

        return data.ToString();
    }

    private static string NormalizeEcoType(string type) =>
        (type ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// The identities a command acts on: the one the text names, or every identity for '*',
    /// narrowed to the ones online and without the non-player ones when asked. False when the
    /// text names nobody.
    /// </summary>
    private static bool TryFindPlayers(
        string playerName,
        bool onlyOnline,
        bool excludeNpcs,
        out List<PlayerRecord> found
    )
    {
        List<PlayerRecord> relevant = new List<PlayerRecord>();

        if (!string.Equals(playerName, "*", StringComparison.Ordinal))
        {
            if (Players.FindIdentity(playerName) is not PlayerRecord identity)
            {
                found = relevant;
                return false;
            }

            relevant.Add(identity);
        }
        else
        {
            relevant.AddRange(Players.Identities());
        }

        IEnumerable<PlayerRecord> toCheck = relevant;

        if (onlyOnline)
            toCheck = toCheck.Where(identity => identity.IsOnline);

        if (excludeNpcs)
            toCheck = toCheck.Where(identity => !identity.IsNpc);

        found = toCheck.ToList();
        return true;
    }
}
