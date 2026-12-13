using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Text;
using System;
using PluginSdk.Clustering;
using PluginSdk.Commands;
using PluginSdk;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Voxels;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.GameSystems.BankingAndCurrency;
using Sandbox.Game.GameSystems;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.SessionComponents;
using Sandbox.Game.World.Generator;
using Sandbox.Game.World;
using Sandbox.Game;
using Sandbox.ModAPI;
using Sandbox;
using ServerPlugin.Features.Automation;
using ServerPlugin.Features.Grids;
using ServerPlugin.Features.World;
using ServerPlugin.Ports.Game;
using ServerPlugin.Ports;
using ServerPlugin;
using Shared.Config;
using Shared.Logging;
using VRage.FileSystem;
using VRage.Game.Entity;
using VRage.Game.ModAPI.Interfaces;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.Components;
using VRage.Game.ObjectBuilders.Definitions;
using VRage.Game;
using VRage.Groups;
using VRage.ModAPI;
using VRage.Network;
using VRage.ObjectBuilders.Private;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRage.Voxels;
using VRage;
using VRageMath;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Support;

/// <summary>
/// What the Essentials command classes share: looking up players and grids, the confirmation prompt
/// and the credit helpers. Each feature's commands live in their own class and derive from this one.
/// </summary>
public abstract class EssentialsCommandModule : CommandModule
{
    protected sealed class PlayerLookup
    {
        public ulong SteamId { get; set; }
        public long IdentityId { get; set; }
        public string DisplayName { get; set; }
    }

    /// <summary>The players the server knows. Real in the plugin, in memory in tests.</summary>
    protected static IPlayerDirectory Players => EssentialsPorts.Players;

    /// <summary>The server settings the administration commands change.</summary>
    protected static IServerAdmin Admin => EssentialsPorts.Admin;

    /// <summary>The bank accounts of players and factions. Real in the plugin, in memory in tests.</summary>
    protected static IBank Bank => EssentialsPorts.Bank;

    /// <summary>The factions the server knows. Real in the plugin, in memory in tests.</summary>
    protected static IFactionDirectory Factions => EssentialsPorts.Factions;

    /// <summary>The plugin log; never null.</summary>
    protected static IPluginLogger PluginLog => EssentialsPorts.Logger;

    /// <summary>The current UTC time.</summary>
    protected static DateTime NowUtc => EssentialsPorts.UtcNow();

    /// <summary>What the commands say to players: chat, notifications and mission screens.</summary>
    protected static IPlayerMessenger Messenger => EssentialsPorts.Messenger;

    /// <summary>Saving, reloading, restarting and stopping the server.</summary>
    protected static IServerLifecycle Lifecycle => EssentialsPorts.Lifecycle;

    /// <summary>The auto command executor, or null before the plugin has started.</summary>
    protected static AutoCommandExecutor AutoCommands => EssentialsPorts.AutoCommands();

    /// <summary>
    /// The reply that refuses a harmful command against a player of the same or a higher rank, or
    /// null when the caller may go ahead. The console is never refused. Every command that does
    /// harm to a player (kick, ban, mute, a rank change) asks this before it acts; commands that
    /// undo harm (unban, unmute) do not.
    /// </summary>
    /// <param name="caller">Who runs the command.</param>
    /// <param name="targetLevel">The promote level of the player the command acts on.</param>
    /// <param name="action">The verb for the refusal text, for example kick.</param>
    /// <param name="targetName">The name of the player, for the refusal text.</param>
    internal static string HarmRefusal(
        CommandCaller caller,
        MyPromoteLevel targetLevel,
        string action,
        string targetName
    )
    {
        if (caller.IsConsole || targetLevel < caller.PromoteLevel)
            return null;

        return Inv(
            $"You cannot {action} {targetName}: their rank ({targetLevel}) is the same as or higher than yours ({caller.PromoteLevel})."
        );
    }

    protected static bool TryResolvePlayer(string value, out PlayerLookup lookup)
    {
        lookup = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        IPlayerDirectory directory = Players;
        if (directory.FindOnline(value) is PlayerRecord onlinePlayer && onlinePlayer.SteamId != 0)
        {
            lookup = new PlayerLookup
            {
                SteamId = onlinePlayer.SteamId,
                IdentityId = onlinePlayer.IdentityId,
                DisplayName = onlinePlayer.Name,
            };
            return true;
        }

        if (directory.FindIdentity(value) is PlayerRecord identity)
        {
            if (identity.SteamId == 0)
                return false;

            lookup = new PlayerLookup
            {
                SteamId = identity.SteamId,
                IdentityId = identity.IdentityId,
                DisplayName = identity.Name,
            };
            return true;
        }

        if (
            !ulong.TryParse(
                value,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out ulong parsedSteamId
            )
            || parsedSteamId == 0
        )
            return false;

        bool known = directory.TryGetIdentityOfSteamId(
            parsedSteamId,
            out long identityId,
            out string displayName
        );
        lookup = new PlayerLookup
        {
            SteamId = parsedSteamId,
            IdentityId = known ? identityId : 0,
            DisplayName = known && !string.IsNullOrWhiteSpace(displayName)
                ? displayName
                : parsedSteamId.ToString(CultureInfo.InvariantCulture),
        };
        return true;
    }

    protected static string FormatCredits(long amount) =>
        amount.ToString("#,##0", CultureInfo.InvariantCulture);

    protected static bool TryParsePositiveAmount(
        string inputAmount,
        out long amount,
        out string error
    )
    {
        amount = 0;
        string normalized = AmountText.Normalize(inputAmount);

        if (
            !long.TryParse(
                normalized,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out amount
            )
        )
        {
            error = "Error parsing into number";
            return false;
        }

        if (amount <= 0)
        {
            error = "Amount must be positive.";
            return false;
        }

        error = null;
        return true;
    }

    protected void ChangeFactionBalance(string tag, long amount)
    {
        if (!Factions.TryFindByTag(tag, out FactionRecord faction))
        {
            Context.Respond("Cant find that faction");
            return;
        }

        long before = Bank.GetBalance(faction.FactionId);
        if (before < 0)
        {
            Context.Respond("Faction account cannot be found.");
            return;
        }

        if (before + amount < 0)
        {
            Context.Respond("They cant afford that.");
            Context.Respond($"{faction.Name} Current Balance : {FormatCredits(before)}");
            return;
        }

        Bank.ChangeBalance(faction.FactionId, amount);
        long after = Bank.GetBalance(faction.FactionId);
        Context.Respond($"{faction.Name} FACTION Balance Before Change : {FormatCredits(before)}");
        Context.Respond($"{faction.Name} FACTION Balance After Change : {FormatCredits(after)}");
    }

    protected static IEnumerable<MyCubeGrid> GetConversionGrids(
        MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group
    ) => group.Nodes.Select(node => node.NodeData).Where(IsUsableGrid);

    protected static bool TryGetSingleGroup(
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group> groups,
        out MyGroups<MyCubeGrid, MyGridPhysicalGroupData>.Group group,
        out string error
    )
    {
        if (groups.IsEmpty)
        {
            group = null;
            error = "Could not find the Grid.";
            return false;
        }

        if (groups.Count > 1)
        {
            group = null;
            error = "Found multiple Grids with same Name. Make sure the name is unique.";
            return false;
        }

        if (!groups.TryPeek(out group))
        {
            error = "Could not work with found grid for unknown reason.";
            return false;
        }

        error = null;
        return true;
    }

    protected static long GetGridPrimaryOwner(MyCubeGrid grid)
    {
        if (grid?.BigOwners == null)
            return 0;

        return grid.BigOwners.Find(owner => owner != 0);
    }

    protected static string EntityDisplayName(IMyEntity entity) =>
        string.IsNullOrWhiteSpace(entity?.DisplayName)
            ? entity?.EntityId.ToString(CultureInfo.InvariantCulture) ?? "<null>"
            : entity.DisplayName;

    protected bool TryResolveGrid(string name, out MyCubeGrid grid)
    {
        grid = null;
        if (!TryResolveEntity(name, out IMyEntity entity))
            return false;

        if (entity is MyCubeGrid cubeGrid)
        {
            grid = cubeGrid;
            return true;
        }

        Context.Respond($"Entity '{EntityDisplayName(entity)}' is not a grid.");
        return false;
    }

    protected MyEntity GetCallerControlledEntity()
    {
        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
            return null;

        MyPlayer player = Utilities.GetPlayerByIdentityId(Context.Caller.IdentityId);
        return player?.Controller?.ControlledEntity?.Entity;
    }

    protected static bool TryValidateGridAccess(
        long identityId,
        IEnumerable<MyCubeGrid> grids,
        out int accessibleBlocks,
        out int ownedBlocks,
        out string error
    )
    {
        accessibleBlocks = 0;
        ownedBlocks = 0;
        foreach (MyCubeGrid grid in grids)
        {
            if (!IsUsableGrid(grid))
                continue;

            if (!grid.Editable || !grid.DestructibleBlocks)
            {
                error = $"Grid '{grid.DisplayName}' is admin protected.";
                return false;
            }

            if (MySession.Static.Factions.GetStationByGridId(grid.EntityId) != null)
            {
                error = "Cannot use this command on economy stations.";
                return false;
            }

            foreach (MySlimBlock block in grid.GetBlocks())
            {
                MyCubeBlock fatBlock = block?.FatBlock;
                if (fatBlock == null || fatBlock.OwnerId <= 0 || !fatBlock.IsFunctional)
                    continue;

                ownedBlocks++;
                MyRelationsBetweenPlayerAndBlock relation = fatBlock.GetUserRelationToOwner(
                    identityId
                );
                if (
                    relation == MyRelationsBetweenPlayerAndBlock.Owner
                    || relation == MyRelationsBetweenPlayerAndBlock.FactionShare
                )
                {
                    accessibleBlocks++;
                    continue;
                }

                error =
                    Inv($"Not enough shared ownership on '{grid.DisplayName}'. Accessible owned blocks: {accessibleBlocks:#,##0}/{ownedBlocks:#,##0}.");
                return false;
            }
        }

        if (ownedBlocks == 0)
        {
            error = "No owned functional blocks found.";
            return false;
        }

        error = null;
        return true;
    }

    protected MyCharacter GetCallerCharacter(string consoleMessage)
    {
        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
        {
            Context.Respond(consoleMessage);
            return null;
        }

        MyPlayer player = Utilities.GetPlayerByIdentityId(Context.Caller.IdentityId);
        if (player?.Character is MyCharacter character)
            return character;

        Context.Respond(
            "You have no Character currently. Make sure to spawn and be out of cockpit!"
        );
        return null;
    }

    protected static bool IsUsableGrid(MyCubeGrid grid) =>
        grid != null
        && grid.Projector == null
        && !grid.MarkedForClose
        && !grid.MarkedAsTrash
        && grid.InScene;

    protected bool ConfirmMaintenance(string operation, string prompt)
    {
        string key = MaintenanceCallerKey() + ":" + operation;
        DateTime now = NowUtc;
        if (MaintenanceConfirmationStore.TryConfirm(key, now))
            return true;

        MaintenanceConfirmationStore.Arm(key, now);
        Context.Respond(prompt);
        return false;
    }

    protected static bool TryGetSingleMechanicalGroup(
        ConcurrentBag<MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group> groups,
        out MyGroups<MyCubeGrid, MyGridMechanicalGroupData>.Group group,
        out string error
    )
    {
        if (groups.IsEmpty)
        {
            group = null;
            error = "Could not find the Grid.";
            return false;
        }

        if (groups.Count > 1)
        {
            group = null;
            error = "Found multiple Grids with same Name. Make sure the name is unique.";
            return false;
        }

        if (!groups.TryPeek(out group))
        {
            error = "Could not work with found grid for unknown reason.";
            return false;
        }

        error = null;
        return true;
    }

    protected static bool TryTransferCredits(
        long fromIdentityId,
        long toIdentityId,
        long amount,
        out string error
    ) => BankRules.TryTransfer(Bank, fromIdentityId, toIdentityId, amount, out error);

    private static PcuTransferCore pcuTransferCore;

    // Created on first use, not when the class loads, so loading a command class needs no game types.
    protected static PcuTransferCore PcuTransferCoreInstance =>
        pcuTransferCore ??= new PcuTransferCore();

    protected bool TryResolveEntity(string name, out IMyEntity entity)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            entity = null;
            Context.Respond(
                "Usage: !ess admin entities <find|stop|delete|poweroff|poweron|eject> <name>"
            );
            return false;
        }

        if (Utilities.TryGetEntityByNameOrId(name, out entity))
            return true;

        Context.Respond($"Entity '{name}' not found.");
        return false;
    }

    protected string MaintenanceCallerKey()
    {
        if (Context.Caller.SteamId != 0)
            return Context.Caller.SteamId.ToString(CultureInfo.InvariantCulture);

        if (Context.Caller.IdentityId != 0)
            return Context.Caller.IdentityId.ToString(CultureInfo.InvariantCulture);

        return "console";
    }

    protected static Vector3D? FindFreePlaceNear(Vector3D position, float radius)
    {
        // The ring search keeps clear of asteroids and moves the spot off a planet's surface; the
        // random search around the position, which Sens Essentials used alone, is the fallback.
        MatrixD matrix = MatrixD.CreateWorld(position, Vector3D.Forward, Vector3D.Up);
        return MyEntities.FindFreePlace(ref matrix, Vector3.Up, radius)
            ?? MyEntities.FindFreePlaceCustom(position, radius);
    }

    protected static void EjectPilots(MyCubeGrid grid)
    {
        foreach (MyCockpit cockpit in grid.GetFatBlocks().OfType<MyCockpit>().ToList())
        {
            if (cockpit.Pilot != null)
                cockpit.RemovePilot();
        }
    }
}
