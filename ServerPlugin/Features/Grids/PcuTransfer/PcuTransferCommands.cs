using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using ServerPlugin.Features.Grids;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Groups;
using VRage.ModAPI;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;
using System.Globalization;

namespace ServerPlugin.Features.Grids;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class PcuTransferCommands : EssentialsCommandModule
{
    private static readonly Dictionary<string, DateTime> PcuTransferConfirmations =
        new Dictionary<string, DateTime>(StringComparer.Ordinal);

    private const int ConfirmationSeconds = 30;

    private void TransferToPlayer(
        string playerName,
        string gridName,
        bool pcu,
        bool ownership,
        bool force
    )
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            Context.Respond("Correct Usage is !ess admin transfer <playerName> [gridName]");
            return;
        }

        MyIdentity author = Utilities.GetIdentityByNameOrIds(playerName) as MyIdentity;
        if (author == null)
        {
            Context.Respond("Player not Found!");
            return;
        }

        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups;
        string confirmGridName = gridName;

        if (string.IsNullOrWhiteSpace(gridName))
        {
            MyCharacter character = GetCallerCharacter(
                "Console has no Character so cannot use this command. Use !ess admin transfer <playerName> <gridname> instead!"
            );
            if (character == null)
                return;

            groups = GridGroupFinder.FindLookAtGridGroup(character);
            confirmGridName = "nogrid_" + pcu + "_" + ownership;
        }
        else
        {
            groups = GridGroupFinder.FindGridGroup(gridName);
        }

        // Every run asks, the confirming one too: the groups were found again above, so an owner or a rank
        // that changed since the question was asked is caught before the confirmation is looked at
        if (ownership && OwnersRefusal(groups) is string refusal)
        {
            Context.Respond(refusal);
            return;
        }

        string confirmationKey =
            Inv($"{PcuTransferPlayerKey()}:{confirmGridName}:{author.IdentityId}:{pcu}:{ownership}:{force}");
        if (!CheckConfirmation(confirmationKey, groups, author, pcu, force))
            return;

        try
        {
            if (
                !PcuTransferCoreInstance.TryGetTransferGroup(
                    groups,
                    author,
                    pcu,
                    force,
                    out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                    out string error
                )
            )
            {
                Context.Respond(error);
                return;
            }

            Context.Respond(StartMessage(author.DisplayName, pcu, ownership));
            Context.Respond(PcuTransferCoreInstance.Transfer(group, author, pcu, ownership));
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Error on transferring ship");
            Context.Respond("Error Transferring Ship!");
        }
    }

    private void TransferToNobody(string gridName, bool pcu, bool ownership)
    {
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups;
        string confirmGridName = gridName;

        if (string.IsNullOrWhiteSpace(gridName))
        {
            MyCharacter character = GetCallerCharacter(
                "Console has no Character so cannot use this command. Use !ess admin transfernobody <gridname> instead!"
            );
            if (character == null)
                return;

            groups = GridGroupFinder.FindLookAtGridGroup(character);
            confirmGridName = "nogrid_" + pcu + "_" + ownership;
        }
        else
        {
            groups = GridGroupFinder.FindGridGroup(gridName);
        }

        // Every run asks, the confirming one too: the groups were found again above, so an owner or a rank
        // that changed since the question was asked is caught before the confirmation is looked at
        if (ownership && OwnersRefusal(groups) is string refusal)
        {
            Context.Respond(refusal);
            return;
        }

        string confirmationKey =
            $"{PcuTransferPlayerKey()}:{confirmGridName}:0:{pcu}:{ownership}:false";
        if (!CheckConfirmationNobody(confirmationKey, groups))
            return;

        try
        {
            if (
                !PcuTransferCoreInstance.TryGetNobodyTransferGroup(
                    groups,
                    out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
                    out string error
                )
            )
            {
                Context.Respond(error);
                return;
            }

            Context.Respond(StartNobodyMessage(pcu, ownership));
            Context.Respond(PcuTransferCoreInstance.TransferNobody(group, pcu, ownership));
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Error on transferring ship");
            Context.Respond("Error Transferring Ship!");
        }
    }

    // Taking a grid from its owners may not land on a player of the same or a higher rank. The caller's
    // own grids, and grids nobody owns, are free to move. Moving only the PCU takes nothing from anyone.
    private string OwnersRefusal(ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups) =>
        RankProtection.IdentitiesRefusal(
            Context.Caller,
            RankProtectionTargets.OwnersOf(
                groups.SelectMany(group => group.Nodes.Select(node => node.NodeData))
            ),
            "take a grid from"
        );

    private bool CheckConfirmation(
        string confirmationKey,
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups,
        MyIdentity author,
        bool pcu,
        bool force
    )
    {
        DateTime now = DateTime.UtcNow;
        if (
            PcuTransferConfirmations.TryGetValue(confirmationKey, out DateTime expiresAt)
            && expiresAt >= now
        )
        {
            PcuTransferConfirmations.Remove(confirmationKey);
            return true;
        }

        if (
            !PcuTransferCoreInstance.TryGetTransferGroup(
                groups,
                author,
                pcu,
                force,
                out _,
                out string error
            )
        )
        {
            Context.Respond(error);
            return false;
        }

        PcuTransferConfirmations[confirmationKey] = now.AddSeconds(ConfirmationSeconds);
        Context.Respond(
            "Are you sure you want to continue? Enter the command again within 30 seconds to confirm."
        );
        return false;
    }

    private bool CheckConfirmationNobody(
        string confirmationKey,
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups
    )
    {
        DateTime now = DateTime.UtcNow;
        if (
            PcuTransferConfirmations.TryGetValue(confirmationKey, out DateTime expiresAt)
            && expiresAt >= now
        )
        {
            PcuTransferConfirmations.Remove(confirmationKey);
            return true;
        }

        if (!PcuTransferCoreInstance.TryGetNobodyTransferGroup(groups, out _, out string error))
        {
            Context.Respond(error);
            return false;
        }

        PcuTransferConfirmations[confirmationKey] = now.AddSeconds(ConfirmationSeconds);
        Context.Respond(
            "Are you sure you want to continue? Enter the command again within 30 seconds to confirm."
        );
        return false;
    }

    private string PcuTransferPlayerKey()
    {
        if (Context.Caller.SteamId != 0)
            return Context.Caller.SteamId.ToString(CultureInfo.InvariantCulture);

        if (Context.Caller.IdentityId != 0)
            return Context.Caller.IdentityId.ToString(CultureInfo.InvariantCulture);

        return "console";
    }

    private static string StartMessage(string playerName, bool pcu, bool ownership)
    {
        if (pcu && ownership)
            return "Start transferring PCU and Ownership to " + playerName + "!";

        if (pcu)
            return "Start transferring PCU to " + playerName + "!";

        return "Start transferring Ownership to " + playerName + "!";
    }

    private static string StartNobodyMessage(bool pcu, bool ownership)
    {
        if (pcu && ownership)
            return "Start transferring PCU and Ownership to nobody!";

        if (pcu)
            return "Start transferring PCU to nobody!";

        return "Start transferring Ownership to nobody!";
    }

    [Command("admin transfer", "Transfers PCU and ownership to a player.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void Transfer(string playerName = null, string gridName = null) =>
        TransferToPlayer(playerName, gridName, pcu: true, ownership: true, force: false);

    [Command("admin forcetransfer", "Transfers PCU and ownership to a player, ignoring limits.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void ForceTransfer(string playerName = null, string gridName = null) =>
        TransferToPlayer(playerName, gridName, pcu: true, ownership: true, force: true);

    [Command("admin transferpcu", "Transfers PCU to a player.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TransferPcu(string playerName = null, string gridName = null) =>
        TransferToPlayer(playerName, gridName, pcu: true, ownership: false, force: false);

    [Command("admin forcetransferpcu", "Transfers PCU to a player, ignoring limits.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void ForceTransferPcu(string playerName = null, string gridName = null) =>
        TransferToPlayer(playerName, gridName, pcu: true, ownership: false, force: true);

    [Command("admin transferowner", "Transfers ownership to a player.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TransferOwner(string playerName = null, string gridName = null) =>
        TransferToPlayer(playerName, gridName, pcu: false, ownership: true, force: false);

    [Command(
        "admin setgridowner",
        "Sets the owner of a grid, found by name or entity id, and of everything attached to it by rotors, hinges and pistons, to any player (online or not) or to 0 for nobody. Grids docked by connectors are not touched."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void SetGridOwner(string grid, string player)
    {
        if (string.IsNullOrWhiteSpace(grid) || string.IsNullOrWhiteSpace(player))
        {
            Context.Respond("Usage: !ess admin setgridowner <grid> <player|0>");
            return;
        }

        if (!Utilities.TryGetEntityByNameOrId(grid, out IMyEntity entity) || !(entity is MyCubeGrid target))
        {
            Context.Respond($"Grid {grid} not found.");
            return;
        }

        long identityId = 0;
        if (player.Trim() != "0")
        {
            IMyIdentity identity = Utilities.GetIdentityByNameOrIds(player);
            if (identity == null)
            {
                Context.Respond($"Player {player} not found.");
                return;
            }

            identityId = identity.IdentityId;
        }

        // The whole ship: the grid and everything attached to it by rotors, hinges and pistons, so no
        // subgrid stays with the old owner. Grids docked by connectors are separate ships.
        List<MyCubeGrid> ship = GridGroupMembers.MechanicalGroupOf(target);
        string refusal = RankProtection.IdentitiesRefusal(
            Context.Caller,
            RankProtectionTargets.OwnersOf(ship),
            "take a grid from"
        );
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        foreach (MyCubeGrid member in ship)
            member.ChangeGridOwnership(identityId, MyOwnershipShareModeEnum.Faction);

        Context.Respond(GridMoveRules.SetOwnerReply(target.DisplayName, ship.Count, identityId));
    }

    [Command("admin transfernobody", "Removes PCU and ownership.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TransferNobody(string gridName = null) =>
        TransferToNobody(gridName, pcu: true, ownership: true);

    [Command("admin transferpcunobody", "Removes PCU.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TransferPcuNobody(string gridName = null) =>
        TransferToNobody(gridName, pcu: true, ownership: false);

    [Command("admin transferownernobody", "Removes ownership.")]
    [Permission(MyPromoteLevel.SpaceMaster)]
    public void TransferOwnerNobody(string gridName = null) =>
        TransferToNobody(gridName, pcu: false, ownership: true);
}
