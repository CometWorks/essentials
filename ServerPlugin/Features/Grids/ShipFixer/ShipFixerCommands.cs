using System;
using System.Collections.Generic;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using ServerPlugin.Features.Grids;
using VRage.Game.ModAPI;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;
using System.Globalization;

namespace ServerPlugin.Features.Grids;

// The ship fixer behind !ess fixship and !ess admin fixship. Cooldowns and
// pending confirmations are shared by the player and admin forms.
internal static class ShipFixerCommands
{
    private static readonly Dictionary<string, DateTime> CommandCooldowns =
        new Dictionary<string, DateTime>(StringComparer.Ordinal);
    private static readonly Dictionary<string, DateTime> ShipFixerConfirmations =
        new Dictionary<string, DateTime>(StringComparer.Ordinal);
    private static readonly ShipFixerCore ShipFixerCoreInstance = new ShipFixerCore();

    // Confirmations of grids found on another cluster node: the id the node answered with
    private static readonly Dictionary<
        string,
        (DateTime ExpiresAt, long GridId)
    > RemoteConfirmations = new Dictionary<string, (DateTime, long)>(StringComparer.Ordinal);

    public static void FixShipPlayer(
        CommandContext context,
        string gridName = null,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        if (!Plugin.Instance.Config.ShipFixerPlayerCommandEnabled)
        {
            context.Respond("This command was disabled for players use!");
            return;
        }

        if (context.Caller.IsConsole || context.Caller.IdentityId == 0)
        {
            context.Respond(
                "Console has no Grids so cannot use this command. Use !ess admin fixship <Gridname> instead!"
            );
            return;
        }

        MyPlayer player = Utilities.GetPlayerByIdentityId(context.Caller.IdentityId);
        if (player == null)
        {
            context.Respond("Player not found.");
            return;
        }

        // Admin mode fixes any grid at once: no owner check, no cooldown, no question. Taking the
        // grid over stays with the rules for players.
        bool adminMode = transferToIdentityId == 0 && InAdminMode(context.Caller);
        if (
            !adminMode
            && !CheckCommandCooldown(ShipFixerPlayerKey(context), out int remainingSeconds)
        )
        {
            Plugin.Instance.Log.Info(
                Inv($"Cooldown for Player {player.DisplayName} still running! {remainingSeconds} seconds remaining!")
            );
            context.Respond(Inv($"Command is still on cooldown for {remainingSeconds} seconds."));
            return;
        }

        // 0: any owner, as in the admin commands
        long playerId = adminMode ? 0 : context.Caller.IdentityId;
        MyCharacter character = null;
        if (string.IsNullOrWhiteSpace(gridName))
        {
            character = player.Character;
            if (character == null)
            {
                context.Respond(
                    "You have no Character currently. Make sure to spawn and be out of cockpit!"
                );
                return;
            }

            gridName = "nogrid";
        }
        // Without a question to answer, a grid of the same name on another node has to be ruled out
        else if (adminMode ? ShipFixerCluster.Routes : OnAnotherNode(playerId, gridName, 0))
        {
            if (transferToIdentityId != 0)
            {
                context.Respond("Ownership transfer is not available across cluster nodes yet.");
                return;
            }

            FixRemote(
                context,
                ShipFixerPlayerKey(context),
                playerId,
                gridName,
                0,
                playerCommand: true,
                adminMode
            );
            return;
        }

        string confirmationKey = ConfirmationKey(context, transferToIdentityId, force);

        if (
            adminMode
                ? !AdminMayGoAhead(context, gridName, character, 0, 0)
                : !CheckConfirmation(context, confirmationKey, playerId, gridName, character, 0)
        )
            return;

        try
        {
            ShipFixerResult result =
                character != null
                    ? ShipFixerCoreInstance.FixShip(
                        character,
                        playerId,
                        UserName(context.Caller),
                        transferToIdentityId,
                        force
                    )
                    : ShipFixerCoreInstance.FixShip(
                        playerId,
                        gridName,
                        UserName(context.Caller),
                        0,
                        transferToIdentityId,
                        force
                    );

            WriteResponse(context, result);

            if (result.IsFixed() && !adminMode)
            {
                Plugin.Instance.Log.Info($"Cooldown for Player {player.DisplayName} started!");
                StartCommandCooldown(ShipFixerPlayerKey(context));
            }
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Error on fixing ship");
            context.Respond("Error on fixing ship.");
        }
    }

    public static void FixShipModeratorByLookOrName(
        CommandContext context,
        string gridName = null,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        if (!string.IsNullOrWhiteSpace(gridName))
        {
            FixShipModeratorByName(context, gridName, transferToIdentityId, force);
            return;
        }

        if (context.Caller.IsConsole)
        {
            context.Respond(
                "Console has no Character so cannot use this command. Use !ess admin fixship <Gridname> instead!"
            );
            return;
        }

        MyPlayer player = Utilities.GetPlayerByIdentityId(context.Caller.IdentityId);
        if (player?.Character is not MyCharacter character)
        {
            context.Respond(
                "You have no Character currently. Make sure to spawn and be out of cockpit!"
            );
            return;
        }

        if (
            !CheckConfirmation(
                context,
                ConfirmationKey(context, transferToIdentityId, force),
                0,
                "nogrid",
                character,
                0,
                transferToIdentityId
            )
        )
            return;

        try
        {
            WriteResponse(
                context,
                ShipFixerCoreInstance.FixShip(
                    character,
                    0,
                    UserName(context.Caller),
                    transferToIdentityId,
                    force
                )
            );
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Error on fixing ship");
            context.Respond("Error on fixing ship.");
        }
    }

    public static void FixShipModeratorById(
        CommandContext context,
        long gridId,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        if (gridId == 0)
        {
            context.Respond("Correct Usage is !ess admin fixship id <EntityID>");
            return;
        }

        if (OnAnotherNode(0, "nogrid", gridId))
        {
            if (transferToIdentityId != 0)
            {
                context.Respond("Ownership transfer is not available across cluster nodes yet.");
                return;
            }

            FixRemote(context, ShipFixerPlayerKey(context), 0, "nogrid", gridId, false);
            return;
        }

        string confirmationKey = ConfirmationKey(context, transferToIdentityId, force);

        if (
            !CheckConfirmation(
                context,
                confirmationKey,
                0,
                "nogrid",
                null,
                gridId,
                transferToIdentityId
            )
        )
            return;

        try
        {
            WriteResponse(
                context,
                ShipFixerCoreInstance.FixShip(
                    0,
                    "nogrid",
                    UserName(context.Caller),
                    gridId,
                    transferToIdentityId,
                    force
                )
            );
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Error on fixing ship");
            context.Respond("Error on fixing ship.");
        }
    }

    private static void FixShipModeratorByName(
        CommandContext context,
        string gridName,
        long transferToIdentityId = 0,
        bool force = false
    )
    {
        if (OnAnotherNode(0, gridName, 0))
        {
            if (transferToIdentityId != 0)
            {
                context.Respond("Ownership transfer is not available across cluster nodes yet.");
                return;
            }

            FixRemote(context, ShipFixerPlayerKey(context), 0, gridName, 0, false);
            return;
        }

        string confirmationKey = ConfirmationKey(context, transferToIdentityId, force);

        if (
            !CheckConfirmation(
                context,
                confirmationKey,
                0,
                gridName,
                null,
                0,
                transferToIdentityId
            )
        )
            return;

        try
        {
            WriteResponse(
                context,
                ShipFixerCoreInstance.FixShip(
                    0,
                    gridName,
                    UserName(context.Caller),
                    0,
                    transferToIdentityId,
                    force
                )
            );
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Error on fixing ship");
            context.Respond("Error on fixing ship.");
        }
    }

    // On a cluster a grid asked for by name or id that this node doesn't own may be on another node
    private static bool OnAnotherNode(long playerId, string gridName, long gridId)
    {
        if (!ShipFixerCluster.Routes)
            return false;

        ShipFixerCore.FindGridGroupsForPlayer(
            gridName,
            playerId,
            out ShipFixerResult result,
            gridId
        );
        return result != ShipFixerResult.OK && result != ShipFixerResult.TooManyGrids;
    }

    // The creative tools of the Alt+F10 admin menu are on. A creative world gives the right to use
    // them to everybody, so the rank that opens the menu is asked for as well.
    private static bool InAdminMode(CommandCaller caller) =>
        caller.PromoteLevel >= MyPromoteLevel.SpaceMaster
        && MySession.Static.CreativeToolsEnabled(caller.SteamId);

    internal static string UserName(CommandCaller caller) =>
        caller.IsConsole ? "Server" : caller.Name;

    // The confirmation and the fix of a grid on another node: every node is asked, the one
    // holding the grid answers, and the fix goes to that grid's id, so it acts only there.
    // Admin mode takes both steps with one command, and leaves no cooldown.
    private static void FixRemote(
        CommandContext context,
        string callerKey,
        long playerId,
        string gridName,
        long gridId,
        bool playerCommand,
        bool adminMode = false
    )
    {
        void Fix(long foundId) =>
            ShipFixerCluster.Request(
                true,
                context.Caller,
                playerId,
                gridName,
                foundId,
                answer =>
                {
                    RespondRemote(context, answer);
                    if (
                        playerCommand
                        && !adminMode
                        && answer?.Result.IsFixed() == true
                    )
                    {
                        StartCommandCooldown(callerKey);
                        ShipFixerCluster.StartCooldownEverywhere(callerKey);
                    }
                }
            );

        string confirmationKey = Inv($"{callerKey}:{gridName}:{gridId}:{playerId}");
        DateTime now = DateTime.UtcNow;
        if (
            !adminMode
            && RemoteConfirmations.TryGetValue(
                confirmationKey,
                out (DateTime ExpiresAt, long GridId) pending
            )
            && pending.ExpiresAt >= now
        )
        {
            RemoteConfirmations.Remove(confirmationKey);
            Fix(pending.GridId);
            return;
        }

        ShipFixerCluster.Request(
            false,
            context.Caller,
            playerId,
            gridName,
            gridId,
            answer =>
            {
                if (answer?.Result != ShipFixerResult.OK)
                {
                    RespondRemote(context, answer);
                    return;
                }

                if (adminMode)
                {
                    Fix(answer.GridId);
                    return;
                }

                RemoteConfirmations[confirmationKey] = (
                    DateTime.UtcNow.AddSeconds(
                        Plugin.Instance.Config.ShipFixerConfirmationInSeconds
                    ),
                    answer.GridId
                );
                context.Respond(
                    Inv($"Are you sure you want to continue? Enter the command again within {Plugin.Instance.Config.ShipFixerConfirmationInSeconds} seconds to confirm fixship on {answer.GridName}.")
                );
            }
        );
    }

    private static void RespondRemote(CommandContext context, ShipFixerCluster.Answer answer)
    {
        if (answer == null)
            context.Respond("The other servers of the cluster did not answer. Try again.");
        else if (answer.Result == ShipFixerResult.Refused)
            context.Respond(answer.Refusal);
        else
            WriteResponse(context, answer.Result);
    }

    private static bool CheckConfirmation(
        CommandContext context,
        string callerKey,
        long playerId,
        string gridName,
        MyCharacter character,
        long id,
        long transferToIdentityId = 0
    )
    {
        string confirmationKey = Inv($"{callerKey}:{gridName}:{id}:{playerId}");
        DateTime now = DateTime.UtcNow;

        if (
            ShipFixerConfirmations.TryGetValue(confirmationKey, out DateTime expiresAt)
            && expiresAt >= now
        )
        {
            ShipFixerConfirmations.Remove(confirmationKey);
            return playerId != 0 || AdminMayGoAhead(context, gridName, character, id, transferToIdentityId);
        }

        List<MyCubeGrid> groups = FindGroups(gridName, playerId, character, id, out ShipFixerResult searchResult);
        if (groups == null || groups.Count == 0 || searchResult != ShipFixerResult.OK)
        {
            WriteResponse(context, searchResult);
            return false;
        }

        if (AdminRefusal(context.Caller, groups, playerId, transferToIdentityId) is string refusal)
        {
            context.Respond(refusal);
            return false;
        }

        ShipFixerResult checkResult = ShipFixerCore.CheckGroups(
            groups,
            out _,
            playerId,
            ejectPlayers: false
        );
        if (checkResult != ShipFixerResult.OK)
        {
            WriteResponse(context, checkResult);
            return false;
        }

        ShipFixerConfirmations[confirmationKey] = now.AddSeconds(
            Plugin.Instance.Config.ShipFixerConfirmationInSeconds
        );
        context.Respond(
            Inv($"Are you sure you want to continue? Enter the command again within {Plugin.Instance.Config.ShipFixerConfirmationInSeconds} seconds to confirm fixship on {groups[0].DisplayName}.")
        );
        return false;
    }

    private static List<MyCubeGrid> FindGroups(
        string gridName,
        long playerId,
        MyCharacter character,
        long id,
        out ShipFixerResult searchResult
    )
    {
        if (id != 0)
            return ShipFixerCore.FindGridGroupsForPlayer(gridName, playerId, out searchResult, id);

        if (character == null)
            return ShipFixerCore.FindGridGroupsForPlayer(gridName, playerId, out searchResult);

        return ShipFixerCore.FindLookAtGridGroup(character, playerId, out searchResult);
    }

    // The admin forms and admin mode (no player id) eject whoever sits in the grid, and a transfer
    // takes the grid from its owners: neither may land on a player of the same or a higher rank.
    // Null when it may.
    internal static string AdminRefusal(
        CommandCaller caller,
        List<MyCubeGrid> groups,
        long playerId,
        long transferToIdentityId
    )
    {
        if (playerId != 0)
            return null;

        return RankProtection.IdentitiesRefusal(
                caller,
                RankProtectionTargets.PeopleAboard(groups),
                "fix a grid occupied by"
            )
            ?? (
                transferToIdentityId == 0
                    ? null
                    : RankProtection.IdentitiesRefusal(
                        caller,
                        RankProtectionTargets.OwnersOf(groups),
                        "transfer a grid owned by"
                    )
            );
    }

    // The confirming run of an admin form looks at the grid again: its owners and occupants, or the
    // caller's rank, may have changed since the question was asked. Admin mode only looks here.
    // When the grid cannot be found any more the fix itself answers, as it always did.
    private static bool AdminMayGoAhead(
        CommandContext context,
        string gridName,
        MyCharacter character,
        long id,
        long transferToIdentityId
    )
    {
        List<MyCubeGrid> groups = FindGroups(gridName, 0, character, id, out ShipFixerResult searchResult);
        if (groups == null || groups.Count == 0 || searchResult != ShipFixerResult.OK)
            return true;

        if (AdminRefusal(context.Caller, groups, 0, transferToIdentityId) is not string refusal)
            return true;

        context.Respond(refusal);
        return false;
    }

    private static bool CheckCommandCooldown(string callerKey, out int remainingSeconds)
    {
        DateTime now = DateTime.UtcNow;
        if (!CommandCooldowns.TryGetValue(callerKey, out DateTime expiresAt) || expiresAt <= now)
        {
            remainingSeconds = 0;
            return true;
        }

        remainingSeconds = (int)Math.Ceiling((expiresAt - now).TotalSeconds);
        return false;
    }

    internal static void StartCommandCooldown(string callerKey) =>
        CommandCooldowns[callerKey] = DateTime.UtcNow.AddSeconds(
            Plugin.Instance.Config.ShipFixerCooldownInSeconds
        );

    // A transfer asks on its own: the answer to a plain fix, or to another transfer, doesn't confirm it
    private static string ConfirmationKey(CommandContext context, long transferToIdentityId, bool force) =>
        ShipFixerPlayerKey(context)
        + (transferToIdentityId != 0 ? Inv($":transfer:{transferToIdentityId}:{force}") : "");

    private static string ShipFixerPlayerKey(CommandContext context)
    {
        if (context.Caller.SteamId != 0)
            return context.Caller.SteamId.ToString(CultureInfo.InvariantCulture);

        if (context.Caller.IdentityId != 0)
            return context.Caller.IdentityId.ToString(CultureInfo.InvariantCulture);

        return "console";
    }

    private static void WriteResponse(CommandContext context, ShipFixerResult result)
    {
        switch (result)
        {
            case ShipFixerResult.TooFewGrids:
                context.Respond("Could not find your Grid, Or Check if ownership is correct");
                break;
            case ShipFixerResult.TooManyGrids:
                context.Respond(
                    "Found multiple Grids with same Name. Rename your grid first to something unique."
                );
                break;
            case ShipFixerResult.UnknownProblem:
                context.Respond("Could not work with found grid for unknown reason.");
                break;
            case ShipFixerResult.OwnedByDifferentPlayer:
                context.Respond("Grid seems to be owned by a different player.");
                break;
            case ShipFixerResult.DifferentOwnerOnConnectedGrid:
                context.Respond("One of the connected grids is owned by a different player.");
                break;
            case ShipFixerResult.GridOccupied:
                context.Respond(
                    "Cockpits or seats are still occupied! Clear them first and try again."
                );
                break;
            case ShipFixerResult.ShipFixed:
                context.Respond("Ship was fixed!");
                break;
            case ShipFixerResult.ShipFixedMoved:
                context.Respond(
                    "Ship was fixed! It was stuck, so it is at a free place nearby now."
                );
                break;
            case ShipFixerResult.ShipFixedStuck:
                context.Respond(
                    "Ship was fixed, but it is still stuck: there is no free place nearby."
                );
                break;
            case ShipFixerResult.ShipFixedLocked:
                context.Respond(
                    "Ship was fixed, but it is still stuck. Unlock its landing gear and connectors, then try again."
                );
                break;
            case ShipFixerResult.GridNotFound:
                context.Respond("Grid not found");
                break;
            case ShipFixerResult.GridMoving:
                context.Respond(
                    "The grid is moving between servers right now. Try again in a few seconds."
                );
                break;
            case ShipFixerResult.TransferLimitsExceeded:
                context.Respond(
                    "The player does not have enough PCU or block limits to take this grid. Fix it without transfer, or free up limits first."
                );
                break;
        }
    }
}

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class ShipFixerModule : EssentialsCommandModule
{
    [Command("fixship", "Cuts and pastes a ship you are looking at or with the given name.")]
    [Permission(MyPromoteLevel.None)]
    public void FixShip(string gridName = null) =>
        ShipFixerCommands.FixShipPlayer(Context, gridName);

    [Command(
        "fixship transfer",
        "Cuts and pastes a ship and transfers ownership and PCU to you. Uses PCU limits."
    )]
    [Permission(MyPromoteLevel.None)]
    public void FixShipTransfer(string gridName = null)
    {
        if (Plugin.Instance?.PluginConfig?.ShipFixerPlayerTransferEnabled != true)
        {
            Context.Respond("Ownership transfer during fixship is disabled on this server.");
            return;
        }

        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
        {
            Context.Respond("Only players can transfer a grid to themselves.");
            return;
        }

        ShipFixerCommands.FixShipPlayer(Context, gridName, Context.Caller.IdentityId);
    }

    [Command("admin fixship", "Cuts and pastes a ship by look target or grid name.")]
    [Permission(MyPromoteLevel.Moderator)]
    public void FixShipMod(string gridName = null) =>
        ShipFixerCommands.FixShipModeratorByLookOrName(Context, gridName);

    [Command("admin fixship id", "Cuts and pastes a ship by entity id.")]
    [Permission(MyPromoteLevel.Moderator)]
    public void FixShipModId(long gridId = 0) =>
        ShipFixerCommands.FixShipModeratorById(Context, gridId);

    [Command("admin fixship transfer", "Fixes a grid and transfers ownership and PCU to a player.")]
    [Permission(MyPromoteLevel.Admin)]
    public void FixShipAdminTransfer(string playerName, string gridName = null)
    {
        if (Plugin.Instance?.PluginConfig?.ShipFixerAdminTransferEnabled != true)
        {
            Context.Respond("Admin ownership transfer during fixship is disabled on this server.");
            return;
        }

        if (Utilities.GetIdentityByNameOrIds(playerName) is not IMyIdentity target)
        {
            Context.Respond($"Player '{playerName}' not found.");
            return;
        }

        ShipFixerCommands.FixShipModeratorByLookOrName(
            Context,
            gridName,
            target.IdentityId,
            force: false
        );
    }

    [Command(
        "admin fixship forcetransfer",
        "Fixes a grid and transfers ownership and PCU to a player, ignoring limits."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void FixShipAdminForceTransfer(string playerName, string gridName = null)
    {
        if (Plugin.Instance?.PluginConfig?.ShipFixerTransferForceEnabled != true)
        {
            Context.Respond("Force transfer is disabled on this server.");
            return;
        }

        if (Utilities.GetIdentityByNameOrIds(playerName) is not IMyIdentity target)
        {
            Context.Respond($"Player '{playerName}' not found.");
            return;
        }

        ShipFixerCommands.FixShipModeratorByLookOrName(
            Context,
            gridName,
            target.IdentityId,
            force: true
        );
    }
}
