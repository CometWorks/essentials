using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Groups;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.World;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class StoneCommand : EssentialsCommandModule
{
    private static readonly Dictionary<long, DateTime> StoneCooldowns =
        new Dictionary<long, DateTime>();
    private static MyFixedPoint StoneTotalDeleted;

    private static void AddToStoneTotal(MyFixedPoint deleted) => StoneTotalDeleted += deleted;

    [Command("stone", "Remove Stone ore from the controlled or looked-at grid group.")]
    [Permission(MyPromoteLevel.None)]
    public void DeleteStone(bool outputCount = false) => Execute(Context, outputCount);

    internal static void Execute(CommandContext context, bool outputCount)
    {
        if (context.Caller.IsConsole || context.Caller.IdentityId == 0)
        {
            context.Respond("Only players can use !ess stone.");
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (
            StoneCooldowns.TryGetValue(context.Caller.IdentityId, out DateTime expiresAt)
            && expiresAt > now
        )
        {
            int remainingSeconds = (int)Math.Ceiling((expiresAt - now).TotalSeconds);
            context.Respond(Inv($"Command is still on cooldown for {remainingSeconds} seconds."));
            return;
        }

        MyPlayer player = Utilities.GetPlayerByIdentityId(context.Caller.IdentityId);
        if (player == null)
        {
            context.Respond("Player not found.");
            return;
        }

        List<MyCubeGrid> grids;
        if (player.Controller?.ControlledEntity is MyCockpit cockpit)
        {
            grids = new List<MyCubeGrid> { cockpit.CubeGrid };
        }
        else
        {
            if (player.Character == null)
            {
                context.Respond("You have no character or controlled grid.");
                return;
            }

            if (
                !GridGroupFinder
                    .FindLookAtGridGroup(player.Character)
                    .TryPeek(out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group)
            )
            {
                context.Respond("No grid found in your line of sight.");
                return;
            }

            grids = group.Nodes.Select(node => node.NodeData).Where(IsUsableStoneGrid).ToList();
        }

        StoneCooldowns[context.Caller.IdentityId] = now.AddSeconds(
            Plugin.Instance.PluginConfig.StoneCooldownInSeconds
        );

        MyFixedPoint deleted = 0;
        int skippedGrids = 0;
        foreach (MyCubeGrid grid in grids.Where(IsUsableStoneGrid).Distinct())
        {
            if (!IsOwnerOrFactionOwned(grid, context.Caller.IdentityId))
            {
                skippedGrids++;
                continue;
            }

            foreach (
                MyCubeBlock block in grid.GetFatBlocks().Where(block => block?.HasInventory == true)
            )
            {
                for (
                    int inventoryIndex = 0;
                    inventoryIndex < block.InventoryCount;
                    inventoryIndex++
                )
                    deleted += DeleteStoneItems(block.GetInventory(inventoryIndex));
            }
        }

        if (deleted == 0)
            StoneCooldowns.Remove(context.Caller.IdentityId);

        context.Respond(
            $"{deleted} Stone Deleted"
                + (skippedGrids > 0 ? Inv($"; skipped {skippedGrids} unowned grid(s).") : ".")
        );

        AddToStoneTotal(deleted);
        if (outputCount)
            context.Respond($"{StoneTotalDeleted} Stone Deleted in total on this instance.");
    }

    private static MyFixedPoint DeleteStoneItems(MyInventory inventory)
    {
        MyFixedPoint deleted = 0;
        List<MyPhysicalInventoryItem> items = inventory.GetItems();
        for (int i = items.Count - 1; i >= 0; i--)
        {
            MyPhysicalInventoryItem item = items[i];
            if (
                item.Content == null
                || item.Content.TypeId != typeof(MyObjectBuilder_Ore)
                || !string.Equals(item.Content.SubtypeName, "Stone", StringComparison.Ordinal)
            )
                continue;

            deleted += item.Amount;
            inventory.RemoveItemsAt(i, item.Amount, sendEvent: true, spawn: false);
        }

        return deleted;
    }

    private static bool IsUsableStoneGrid(MyCubeGrid grid) =>
        grid != null
        && grid.Projector == null
        && !grid.MarkedForClose
        && !grid.MarkedAsTrash
        && grid.InScene;

    private static bool IsOwnerOrFactionOwned(MyCubeGrid grid, long identityId)
    {
        if (grid.BigOwners.Contains(identityId))
            return true;

        long ownerId = grid.BigOwners.Find(owner => owner != 0);
        if (ownerId == 0)
            return false;

        IMyFaction ownerFaction = MySession.Static.Factions.TryGetPlayerFaction(ownerId);
        IMyFaction playerFaction = MySession.Static.Factions.TryGetPlayerFaction(identityId);
        return ownerFaction != null && ownerFaction == playerFaction;
    }
}
