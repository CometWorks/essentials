using System;
using System.Collections.Generic;
using System.Globalization;
using PluginSdk.Commands;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.World;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using VRage.Game;
using VRage.Game.ModAPI;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class AdminServerCommands : EssentialsCommandModule
{
    [Command("admin", "List admin commands available to you.")]
    [Permission(MyPromoteLevel.Moderator)]
    public List<string> AdminOverview() => DescribeAdminCommands();

    [Command("admin help", "List admin commands available to you.")]
    [Permission(MyPromoteLevel.Moderator)]
    public List<string> AdminHelp() => DescribeAdminCommands();

    private List<string> DescribeAdminCommands() =>
        AdminOverviewText.Describe(Context.Caller.PromoteLevel);

    private const string MultiplayerUnavailable = "Multiplayer is not available.";
    private const int MinimumMaxPlayers = 2;

    [Command("admin playercount", "Get or set the max player count.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminPlayerCount(int count = -1)
    {
        if (!Admin.TryGetMaxPlayers(out int maxPlayers))
            return MultiplayerUnavailable;

        if (count != -1)
        {
            // The game raises any limit below 2 to 2, so a typo such as 0 would quietly cap the server at two.
            if (count < MinimumMaxPlayers)
                return "The max player count must be at least 2.";

            Admin.SetMaxPlayers(count);
            if (!Admin.TryGetMaxPlayers(out maxPlayers))
                return MultiplayerUnavailable;
        }

        return Inv($"Max player count: {maxPlayers}. Current online players: {Players.OnlinePlayers().Count}.");
    }

    [Command("admin setrank", "Set a player's promote level.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminSetRank(string playerNameOrId, string rank)
    {
        if (!TryResolvePlayer(playerNameOrId, out PlayerLookup player))
            return $"Player '{playerNameOrId}' not found or ID is invalid.";

        if (!TryParseGrantableRank(rank, out MyPromoteLevel promoteLevel))
            return $"Invalid rank '{rank}'. Valid ranks: None, Scripter, Moderator, SpaceMaster, Admin.";

        // Owners are set in the server config. HarmRefusal lets the console through, so the rule
        // is stated here for every caller, console and auto commands included.
        MyPromoteLevel currentLevel = Admin.GetPromoteLevel(player.SteamId);
        if (currentLevel > MyPromoteLevel.Admin)
            return OwnerRankRefusal;

        string refusal =
            HarmRefusal(Context.Caller, currentLevel, "change the rank of", player.DisplayName)
            ?? GrantRefusal(Context.Caller, promoteLevel);
        if (refusal != null)
            return refusal;

        Admin.SetPromoteLevel(player.SteamId, promoteLevel);
        PluginLog.Info(
            "Set promote level for {0} ({1}) to {2}",
            player.DisplayName,
            player.SteamId,
            promoteLevel
        );
        return $"Player '{player.DisplayName}' promoted to '{promoteLevel}'.";
    }

    /// <summary>
    /// The reply that refuses a rank change which would give the player a rank the caller does not
    /// outrank, or null when it may go ahead. The console and the Owner are never refused; the Owner
    /// can still only grant up to Admin, which the rank parsing enforces.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="grantedLevel">The rank the command would give.</param>
    internal static string GrantRefusal(CommandCaller caller, MyPromoteLevel grantedLevel)
    {
        if (
            caller.IsConsole
            || caller.PromoteLevel == MyPromoteLevel.Owner
            || grantedLevel < caller.PromoteLevel
        )
            return null;

        return Inv(
            $"You cannot grant rank {grantedLevel}: it is the same as or higher than yours ({caller.PromoteLevel})."
        );
    }

    internal const string OwnerRankRefusal = "The rank of an Owner cannot be changed with this command.";

    // Enum.TryParse takes numbers ("1" is Scripter, "-3" is nothing defined) and comma lists
    // ("Scripter,Moderator" is SpaceMaster), so a level is only accepted when the text is the
    // name of one defined level, no higher than Admin.
    private static bool TryParseGrantableRank(string rank, out MyPromoteLevel promoteLevel)
    {
        promoteLevel = MyPromoteLevel.None;
        if (string.IsNullOrWhiteSpace(rank))
            return false;

        if (!Enum.TryParse(rank, true, out MyPromoteLevel parsed))
            return false;

        if (
            !Enum.IsDefined(typeof(MyPromoteLevel), parsed)
            || parsed > MyPromoteLevel.Admin
            || !string.Equals(parsed.ToString(), rank.Trim(), StringComparison.OrdinalIgnoreCase)
        )
            return false;

        promoteLevel = parsed;
        return true;
    }

    [Command("admin reserve", "Add a player to the reserved slots list.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminReserve(string playerNameOrId)
    {
        if (!TryResolvePlayer(playerNameOrId, out PlayerLookup player))
            return $"Player '{playerNameOrId}' not found or ID is invalid.";

        if (!Admin.TryAddReserved(player.SteamId))
            return Inv($"ID {player.SteamId} is already reserved.");

        PluginLog.Info("Reserved slot for {0} ({1})", player.DisplayName, player.SteamId);
        return Inv($"ID {player.SteamId} added to reserved slots.");
    }

    [Command("admin unreserve", "Remove a player from the reserved slots list.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminUnreserve(string playerNameOrId)
    {
        if (!TryResolvePlayer(playerNameOrId, out PlayerLookup player))
            return $"Player '{playerNameOrId}' not found or ID is invalid.";

        if (!Admin.TryRemoveReserved(player.SteamId))
            return Inv($"ID {player.SteamId} is already unreserved.");

        PluginLog.Info("Unreserved slot for {0} ({1})", player.DisplayName, player.SteamId);
        return Inv($"ID {player.SteamId} removed from reserved slots.");
    }

    [Command("admin give", "Give an item to a player, or to every online player with '*'. The type may be typed with or without MyObjectBuilder_.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminGive(string playerName, string itemType, string itemSubtype, int quantity)
    {
        if (quantity <= 0)
            return "Quantity must be greater than zero.";

        // The type may be typed with or without MyObjectBuilder_, and the item must exist
        MyDefinitionId definitionId = default;
        if (
            !GiveItemRules.TryResolve(
                itemType,
                itemSubtype,
                (fullType, subtype) =>
                    MyDefinitionId.TryParse(fullType, subtype, out definitionId)
                    && !definitionId.TypeId.IsNull
                    && MyDefinitionManager.Static.TryGetPhysicalItemDefinition(definitionId, out _),
                out _
            )
        )
            return "Invalid item type or subtype.";

        string message = Inv($"You have been given {quantity:#,##0} {itemSubtype} {itemType}");
        if (string.Equals(playerName, "*", StringComparison.OrdinalIgnoreCase))
        {
            int given = 0;
            int withoutCharacter = 0;
            foreach (MyPlayer player in Utilities.GetOnlinePlayers())
            {
                if (player.Identity == null || player.Identity.IdentityId == 0)
                    continue;

                // A player without a character has no inventory, and the game skips them silently
                if (player.Character == null)
                {
                    withoutCharacter++;
                    continue;
                }

                GiveTo(player.Identity.IdentityId, definitionId, quantity, message);
                given++;
            }

            return GiveItemRules.EveryoneReply(given, withoutCharacter);
        }

        if (
            Utilities.GetPlayerByNameOrId(playerName) is not MyPlayer target
            || target.Identity == null
            || target.Identity.IdentityId == 0
        )
            return "Player not found.";

        if (target.Character == null)
            return GiveItemRules.NoCharacterReply(target.DisplayName);

        GiveTo(target.Identity.IdentityId, definitionId, quantity, message);
        return "Item(s) given.";
    }

    private static void GiveTo(long identityId, MyDefinitionId definitionId, int quantity, string message)
    {
        MyVisualScriptLogicProvider.AddToPlayersInventory(identityId, definitionId, quantity);
        MyVisualScriptLogicProvider.ShowNotification(message, 5000, MyFontEnum.Blue, identityId);
    }

    [Command("admin kick", "Kick a player from the game.")]
    [Permission(MyPromoteLevel.Moderator)]
    public string Kick(string playerName)
    {
        // Only a player who is connected can be kicked: an offline identity or an unknown Steam id
        // resolves as a player but there is no one to remove.
        if (!TryResolvePlayer(playerName, out PlayerLookup player) || !IsOnline(player.SteamId))
            return "Player not found.";

        string refusal = HarmRefusal(
            Context.Caller,
            Admin.GetPromoteLevel(player.SteamId),
            "kick",
            player.DisplayName
        );
        if (refusal != null)
            return refusal;

        Admin.Kick(player.SteamId);
        PluginLog.Info("Kicked {0} ({1})", player.DisplayName, player.SteamId);
        return $"Player '{player.DisplayName}' kicked.";
    }

    private static bool IsOnline(ulong steamId)
    {
        foreach (PlayerRecord online in Players.OnlinePlayers())
        {
            if (online.SteamId == steamId)
                return true;
        }

        return false;
    }

    [Command("admin ban", "Ban a player from the game.")]
    [Permission(MyPromoteLevel.Moderator)]
    public string Ban(string nameOrSteamId) => SetBanState(nameOrSteamId, banned: true);

    [Command("admin unban", "Unban a player from the game.")]
    [Permission(MyPromoteLevel.Moderator)]
    public string Unban(string nameOrSteamId) => SetBanState(nameOrSteamId, banned: false);

    private string SetBanState(string nameOrSteamId, bool banned)
    {
        ulong steamId;
        string displayName;
        if (TryResolvePlayer(nameOrSteamId, out PlayerLookup player))
        {
            steamId = player.SteamId;
            displayName = player.DisplayName;
        }
        else if (
            ulong.TryParse(
                nameOrSteamId,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out ulong parsedSteamId
            )
            && parsedSteamId != 0
        )
        {
            steamId = parsedSteamId;
            displayName = steamId.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            return $"Player '{nameOrSteamId}' not found.";
        }

        if (banned)
        {
            string refusal = HarmRefusal(
                Context.Caller,
                Admin.GetPromoteLevel(steamId),
                "ban",
                displayName
            );
            if (refusal != null)
                return refusal;
        }

        Admin.SetBanned(steamId, banned);
        PluginLog.Info(
            "{0} {1} ({2})",
            banned ? "Banned" : "Unbanned",
            displayName,
            steamId
        );
        return banned
            ? $"Player {displayName} banned. ({steamId})"
            : $"Player {displayName} unbanned. ({steamId})";
    }
}
