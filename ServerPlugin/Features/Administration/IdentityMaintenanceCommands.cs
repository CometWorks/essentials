using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using PluginSdk.Commands;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using Sandbox.Game.World.Generator;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Groups;
using VRage.Network;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRageMath;
using ServerPlugin.Features.Grids;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class IdentityMaintenanceCommands : EssentialsCommandModule
{
    private static readonly FieldInfo GpssField = typeof(MyGpsCollection).GetField(
        "m_playerGpss",
        BindingFlags.NonPublic | BindingFlags.Instance
    );
    private static readonly FieldInfo SeedParamsField = typeof(MyProceduralWorldGenerator).GetField(
        "m_existingObjectsSeeds",
        BindingFlags.NonPublic | BindingFlags.Instance
    );
    private static readonly FieldInfo CamerasField = typeof(MySession).GetField(
        "Cameras",
        BindingFlags.NonPublic | BindingFlags.Instance
    );
    private static readonly FieldInfo EntityCameraSettingsField = CamerasField?.FieldType.GetField(
        "m_entityCameraSettings",
        BindingFlags.NonPublic | BindingFlags.Instance
    );
    private static readonly FieldInfo FactionRelationsField = typeof(MyFactionCollection).GetField(
        "m_relationsBetweenFactions",
        BindingFlags.NonPublic | BindingFlags.Instance
    );
    private static readonly FieldInfo PlayerFactionRelationsField =
        typeof(MyFactionCollection).GetField(
            "m_relationsBetweenPlayersAndFactions",
            BindingFlags.NonPublic | BindingFlags.Instance
        );

    /// <summary>
    /// One group of grids tied together by rotors, hinges and pistons, with who owns its blocks.
    /// The ownership is counted once, so a command over many identities reads each block once.
    /// </summary>
    private sealed class GridGroupSnapshot
    {
        internal GridGroupSnapshot(List<MyCubeGrid> grids, OwnerTally owners)
        {
            Grids = grids;
            Owners = owners;
        }

        internal List<MyCubeGrid> Grids { get; }

        internal OwnerTally Owners { get; }
    }

    [Command(
        "admin identity clean",
        "Reset identities that have not logged on in the given number of days to a brand-new state: grids they mostly own are deleted, and their faction, GPS markers, reputation and credits are cleared. The identities stay."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void IdentityClean(int days, bool includeNpcs = false) =>
        ResetOldIdentities("clean", days, includeNpcs, removeIdentity: false);

    [Command(
        "admin identity purge",
        "Reset identities that have not logged on in the given number of days like identity clean, and remove the identities too."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void IdentityPurge(int days, bool includeNpcs = false) =>
        ResetOldIdentities("purge", days, includeNpcs, removeIdentity: true);

    [Command(
        "admin identity clear",
        "Reset one player's identity to a brand-new state: grids they mostly own are deleted, and their faction, GPS markers, reputation and credits are cleared. The identity stays."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void IdentityClear(string player)
    {
        MyIdentity identity = Utilities.GetIdentityByNameOrIds(player) as MyIdentity;
        if (identity == null)
        {
            Context.Respond($"No identity found for {player}.");
            return;
        }

        string refusal = RankProtection.IdentityRefusal(
            Context.Caller,
            identity.IdentityId,
            "reset the identity of"
        );
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        List<long> ids = new List<long> { identity.IdentityId };
        List<GridGroupSnapshot> groups = SnapshotGroups();
        List<GroupStep> plan = PlanResets(ids, groups);
        string operation = Inv($"identity clear:{identity.IdentityId}");
        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will reset identity '{identity.DisplayName}': {ResetPromptText(plan, groups)}. The identity stays. Run the same command again within 30 seconds to confirm.")
            )
        )
            return;

        int deletedGrids = ResetIdentities(ids, groups, plan, removeIdentity: false);
        int factions = CleanFactionsInternal(1);
        Context.Respond(
            Inv($"Reset identity '{identity.DisplayName}' and deleted {deletedGrids:#,##0} grid(s) they owned, removed {factions:#,##0} empty faction(s).")
                + KeptText(plan)
        );
    }

    /// <summary>
    /// The shared body of clean and purge. Both return an identity to a brand-new state: the
    /// grids it mostly owns are deleted, its blocks on other ships go to that ship's owner, its
    /// offline character is removed, and it leaves its faction and loses its GPS markers,
    /// reputation and credits. A clean keeps the identity; a purge removes it too. Online players
    /// are never touched, non-player identities only when asked for, and a player of the same or
    /// a higher rank than the caller is skipped.
    /// </summary>
    private void ResetOldIdentities(string verb, int days, bool includeNpcs, bool removeIdentity)
    {
        string daysRefusal = IdentitySelection.DaysRefusal(days);
        if (daysRefusal != null)
        {
            Context.Respond(daysRefusal);
            return;
        }

        List<long> ids = FindOldIdentities(days, includeNpcs, out int skipped);
        string skippedText = RankProtection.SkippedText(skipped, "identit(y/ies)");
        if (ids.Count == 0)
        {
            Context.Respond(
                Inv($"No identities found that have been inactive for more than {days} day(s).")
                    + skippedText
            );
            return;
        }

        List<GridGroupSnapshot> groups = SnapshotGroups();
        List<GroupStep> plan = PlanResets(ids, groups);
        string operation = Inv($"identity {verb}:{days}:{includeNpcs}");
        string effect = removeIdentity
            ? "The identities are removed too."
            : "The identities stay.";
        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will reset {ids.Count:#,##0} old identit(y/ies): {ResetPromptText(plan, groups)}. {effect} Run the same command again within 30 seconds to confirm.")
                    + skippedText
            )
        )
            return;

        int deletedGrids = ResetIdentities(ids, groups, plan, removeIdentity);
        int factions = CleanFactionsInternal(1);
        string done = removeIdentity
            ? Inv($"Removed {ids.Count:#,##0} identit(y/ies) and {deletedGrids:#,##0} grid(s) they owned, removed {factions:#,##0} empty faction(s).")
            : Inv($"Reset {ids.Count:#,##0} identit(y/ies) and deleted {deletedGrids:#,##0} grid(s) they owned, removed {factions:#,##0} empty faction(s).");
        Context.Respond(done + KeptText(plan) + skippedText);
        Plugin.Instance?.Log.Info(
            "Identity {0}: {1} identities, {2} grids deleted",
            verb,
            ids.Count,
            deletedGrids
        );
    }

    [Command("admin rep wipe", "Reset reputation relations on the server.")]
    [Permission(MyPromoteLevel.Admin)]
    public void RepWipe(bool removePlayerToFaction = true, bool removeFactionToFaction = true)
    {
        // A player whose rank is the same as or higher than the caller's keeps their reputation
        HashSet<long> protectedIds = RankProtection.ProtectedIdentities(Context.Caller);
        int count = CountReputations(
            removePlayerToFaction,
            removeFactionToFaction,
            protectedIds,
            out int skipped
        );
        string skippedText = RankProtection.SkippedText(
            skipped,
            "reputation relation(s) of players"
        );
        if (count == 0)
        {
            Context.Respond("Wiped 0 reputations." + skippedText);
            return;
        }

        string operation = $"rep wipe:{removePlayerToFaction}:{removeFactionToFaction}";
        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will wipe {count:#,##0} reputation relation(s). Run the same command again within 30 seconds to confirm.")
                    + skippedText
            )
        )
            return;

        int wiped = WipeReputations(removePlayerToFaction, removeFactionToFaction, protectedIds);
        Context.Respond(Inv($"Wiped {wiped:#,##0} reputation relation(s).") + skippedText);
        Plugin.Instance?.Log.Info("Wiped {0} reputation relations", wiped);
    }

    [Command("admin faction clean", "Remove factions with fewer than the given number of valid members.")]
    [Permission(MyPromoteLevel.Admin)]
    public void FactionClean(int memberCount = 1)
    {
        List<MyFaction> factions = WithoutProtectedMembers(
            FindCleanableFactions(memberCount),
            out int skipped
        );
        string skippedText = RankProtection.SkippedText(skipped, "faction(s) with a player");
        if (factions.Count == 0)
        {
            Context.Respond(
                Inv($"No factions found with fewer than {memberCount} valid member(s).")
                    + skippedText
            );
            return;
        }

        string operation = Inv($"faction clean:{memberCount}");
        if (
            !ConfirmMaintenance(
                operation,
                Inv($"This will remove {factions.Count:#,##0} faction(s) with fewer than {memberCount} valid member(s). Run the same command again within 30 seconds to confirm.")
                    + skippedText
            )
        )
            return;

        int count = 0;
        foreach (MyFaction faction in factions)
        {
            RemoveWithMembers(faction);
            count++;
        }

        Context.Respond(
            Inv($"Removed {count:#,##0} faction(s) with fewer than {memberCount} valid member(s).")
                + skippedText
        );
    }

    [Command("admin faction remove", "Remove a faction by tag.")]
    [Permission(MyPromoteLevel.Admin)]
    public void FactionRemove(string tag)
    {
        MyFaction faction = MySession.Static.Factions.TryGetFactionByTag(tag);
        if (faction == null)
        {
            Context.Respond($"{tag} is not a faction on this server.");
            return;
        }

        string refusal = RankProtection.IdentitiesRefusal(
            Context.Caller,
            faction.Members.Keys,
            "remove the faction of"
        );
        if (refusal != null)
        {
            Context.Respond(refusal);
            return;
        }

        string operation = Inv($"faction remove:{faction.FactionId}");
        if (
            !ConfirmMaintenance(
                operation,
                $"This will remove faction {faction.Tag} ({faction.Name}). Run the same command again within 30 seconds to confirm."
            )
        )
            return;

        RemoveWithMembers(faction);
        Context.Respond(
            MySession.Static.Factions.FactionTagExists(tag)
                ? $"{tag} removal failed."
                : $"{tag} removed."
        );
    }

    [Command("admin faction info", "List factions and members.")]
    [Permission(MyPromoteLevel.Admin)]
    public string FactionInfo(string tag = null)
    {
        IEnumerable<MyFaction> factions = MySession.Static.Factions.Select(pair => pair.Value);
        if (!string.IsNullOrWhiteSpace(tag))
            factions = factions.Where(faction =>
                string.Equals(faction.Tag, tag, StringComparison.OrdinalIgnoreCase)
            );

        StringBuilder sb = new StringBuilder();
        foreach (MyFaction faction in factions.OrderBy(faction => faction.Tag, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine(
                Inv($"{faction.Tag} - {faction.Name} - {faction.Members.Count} member(s){(faction.IsEveryoneNpc() ? " - NPC" : "")}")
            );
            foreach (KeyValuePair<long, MyFactionMember> member in faction.Members)
            {
                MyIdentity identity = MySession.Static.Players.TryGetIdentity(member.Key);
                string name = string.IsNullOrWhiteSpace(identity?.DisplayName)
                    ? member.Key.ToString(CultureInfo.InvariantCulture)
                    : identity.DisplayName;
                string role = "Member";
                if (member.Value.IsFounder)
                    role = "Founder";
                else if (member.Value.IsLeader)
                    role = "Leader";
                sb.AppendLine(Inv($"  {name} ({member.Key}) - {role}"));
            }
        }

        return sb.Length == 0 ? "No matching factions found." : sb.ToString();
    }

    [Command(
        "admin sandbox clean",
        "Clean stale identities, factions, GPS/camera/procedural data, and block ownership."
    )]
    [Permission(MyPromoteLevel.Admin)]
    public void SandboxClean()
    {
        if (
            !ConfirmMaintenance(
                "sandbox clean",
                "This will remove stale sandbox data and cannot be previewed exactly. Run the same command again within 30 seconds to confirm."
            )
        )
            return;

        int count = 0;
        MyPlayerCollection players = MySession.Static.Players;

        // Identities that own a block or are online are in use
        HashSet<long> validIdentities = BuildValidIdentitySet();

        // A player whose rank is the same as or higher than the caller's is kept like one in use
        HashSet<long> protectedIds = RankProtection.ProtectedIdentities(Context.Caller);

        List<SandboxIdentity> identities = players
            .GetAllIdentities()
            .OfType<MyIdentity>()
            .Select(identity => new SandboxIdentity(
                identity.IdentityId,
                players.TryGetSteamId(identity.IdentityId),
                identity.DisplayName
            ))
            .ToList();
        List<long> remove = SandboxRules.IdentitiesToRemove(
            identities,
            validIdentities,
            protectedIds,
            out int skipped
        );
        foreach (long identityId in remove)
        {
            LeaveFaction(identityId);

            // Removing an identity leaves its offline character in the world, so it goes first
            RemoveOfflineCharacter(identityId);
            RemoveIdentityRecord(identityId);
            count++;
        }

        count += FixBlockOwnership();
        count += CleanFactionsInternal(1);
        count += CleanupReputations(validIdentities);
        count += CleanupGps(validIdentities);
        count += ClearProceduralSeeds();
        count += ClearCameraSettings();

        Context.Respond(
            Inv($"Removed {count:#,##0} unnecessary sandbox element(s).")
                + RankProtection.SkippedText(skipped, "identit(y/ies)")
        );
        Plugin.Instance?.Log.Info("Sandbox clean removed {0} unnecessary elements", count);
    }

    // The factions none of whose members the caller must leave alone; the others are counted in skipped
    private List<MyFaction> WithoutProtectedMembers(List<MyFaction> factions, out int skipped)
    {
        HashSet<long> protectedIds = RankProtection.ProtectedIdentities(
            Context.Caller,
            factions.SelectMany(faction => faction.Members.Keys)
        );
        List<MyFaction> kept = factions
            .Where(faction => !faction.Members.Keys.Any(member => protectedIds.Contains(member)))
            .ToList();
        skipped = factions.Count - kept.Count;
        return kept;
    }

    /// <summary>
    /// The identities that have not logged in for the days, are not online, are non-players only
    /// when asked for, and that the caller outranks; those the caller does not outrank are
    /// counted in skipped.
    /// </summary>
    private List<long> FindOldIdentities(int days, bool includeNpcs, out int skipped)
    {
        MyPlayerCollection players = MySession.Static.Players;
        List<IdentityRow> rows = players
            .GetAllIdentities()
            .OfType<MyIdentity>()
            .Select(identity => new IdentityRow(
                identity.IdentityId,
                players.TryGetSteamId(identity.IdentityId),
                identity.LastLoginTime,
                IsOnline(players, identity.IdentityId)
            ))
            .ToList();
        return IdentitySelection.Inactive(
            rows,
            IdentitySelection.Cutoff(NowUtc.ToLocalTime(), days),
            includeNpcs,
            RankProtection.ProtectedIdentities(Context.Caller),
            out skipped
        );
    }

    private static bool IsOnline(MyPlayerCollection players, long identityId) =>
        players.TryGetPlayerId(identityId, out MyPlayer.PlayerId playerId)
        && players.TryGetPlayerById(playerId, out MyPlayer _);

    /// <summary>
    /// Every group of grids tied together by rotors, hinges and pistons, with the owners of its
    /// blocks counted once. Deleting grids only ever touches grids with physics (a concealed grid
    /// is not in play); the sandbox clean reads every open grid, so a block on a grid without
    /// physics still counts as owned.
    /// </summary>
    private static List<GridGroupSnapshot> SnapshotGroups(bool everyOpenGrid = false)
    {
        List<GridGroupSnapshot> groups = new List<GridGroupSnapshot>();
        HashSet<long> seen = new HashSet<long>();
        foreach (MyCubeGrid grid in MyEntities.GetEntities().OfType<MyCubeGrid>().ToList())
        {
            if (!ReadsGrid(grid, everyOpenGrid) || seen.Contains(grid.EntityId))
                continue;

            List<MyCubeGrid> nodes = new List<MyCubeGrid>();
            MyCubeGridGroups.Static.Mechanical.GetGroupNodes(grid, nodes);
            List<MyCubeGrid> members = nodes
                .Where(member => ReadsGrid(member, everyOpenGrid))
                .ToList();
            if (members.Count == 0)
                continue;

            OwnerTally owners = new OwnerTally(members.Count);
            foreach (MyCubeGrid member in members)
                seen.Add(member.EntityId);

            // The same owners the cleanup conditions see: one entry per owned block
            foreach (long owner in GridOwnership.BlockOwners(members))
                owners.Add(owner);

            groups.Add(new GridGroupSnapshot(members, owners));
        }

        return groups;
    }

    private static bool ReadsGrid(MyCubeGrid grid, bool everyOpenGrid) =>
        SandboxRules.ReadsGrid(grid.Physics != null, grid.MarkedForClose, grid.Closed, everyOpenGrid);

    /// <summary>What a reset would do to the groups of grids, leaving alone those a protected player co-owns.</summary>
    private List<GroupStep> PlanResets(List<long> identityIds, List<GridGroupSnapshot> groups) =>
        IdentityResetPlanner.Plan(
            identityIds,
            groups.ConvertAll(group => group.Owners),
            RankProtection.ProtectedIdentities(Context.Caller)
        );

    private static string ResetPromptText(List<GroupStep> plan, List<GridGroupSnapshot> groups)
    {
        int deleted = IdentityResetPlanner.GridsDeleted(plan, groups.ConvertAll(group => group.Owners));
        int handedOver = plan.Count(step => step.Fate == GroupFate.HandOver);
        return Inv($"up to {deleted:#,##0} grid(s) they mostly own are deleted, their blocks on {handedOver:#,##0} other ship(s) go to the ship's owner, and they leave their faction and lose their offline character, GPS markers, reputation and credits");
    }

    private static string KeptText(List<GroupStep> plan)
    {
        int kept = IdentityResetPlanner.GroupsKept(plan);
        return kept == 0
            ? string.Empty
            : Inv($" Kept {kept:#,##0} ship(s) that a player of the same or a higher rank owns blocks on.");
    }

    /// <summary>
    /// Carries out a plan and then brings each identity back to a brand-new state. Returns how
    /// many grids were deleted.
    /// </summary>
    private static int ResetIdentities(
        List<long> identityIds,
        List<GridGroupSnapshot> groups,
        List<GroupStep> plan,
        bool removeIdentity
    )
    {
        int deleted = 0;
        foreach (GroupStep step in plan)
        {
            GridGroupSnapshot group = groups[step.GroupIndex];
            if (step.Fate == GroupFate.Delete)
                deleted += DeleteGroup(group);
            else if (step.Fate == GroupFate.HandOver)
                HandOverBlocks(group, step.IdentityId, step.NewOwner);
        }

        foreach (long identityId in identityIds)
            ResetIdentityState(identityId, removeIdentity);

        return deleted;
    }

    private static int DeleteGroup(GridGroupSnapshot group)
    {
        int deleted = 0;
        foreach (MyCubeGrid grid in group.Grids)
        {
            if (grid.MarkedForClose || grid.Closed)
                continue;

            EjectPilots(grid);
            grid.Close();
            deleted++;
        }

        return deleted;
    }

    // The blocks an identity built and owns on a ship somebody else owns go to that owner
    private static void HandOverBlocks(GridGroupSnapshot group, long identityId, long newOwnerId)
    {
        foreach (MyCubeGrid grid in group.Grids)
        {
            if (grid.MarkedForClose || grid.Closed)
                continue;

            MyMultiplayer.RaiseEvent(
                grid,
                target => new Action<long, long>(target.TransferBlocksBuiltByID),
                identityId,
                newOwnerId,
                new EndpointId()
            );

            foreach (MyCubeBlock block in grid.GetFatBlocks().Where(candidate => candidate.OwnerId == identityId).ToList())
            {
                // Ownership can only move to or from nobody, so it goes through 0. The request also reaches clients.
                block.ChangeBlockOwnerRequest(0, MyOwnershipShareModeEnum.Faction);
                block.ChangeBlockOwnerRequest(newOwnerId, MyOwnershipShareModeEnum.Faction);
            }
        }
    }

    /// <summary>
    /// Returns an identity to a brand-new state apart from its grids: its offline character is
    /// removed, it leaves its faction and loses its GPS markers, reputation and credits. With
    /// removeIdentity the identity goes too, together with its Steam id mapping, so a returning
    /// player gets a fresh identity.
    /// </summary>
    private static void ResetIdentityState(long identityId, bool removeIdentity)
    {
        if (MySession.Static.Players.TryGetIdentity(identityId) == null)
            return;

        RemoveOfflineCharacter(identityId);
        LeaveFaction(identityId);

        IMyGpsCollection gps = MyAPIGateway.Session.GPS;
        foreach (IMyGps marker in gps.GetGpsList(identityId).ToList())
            gps.RemoveGps(identityId, marker);

        IDictionary relations = GetDictionaryField(
            MySession.Static.Factions,
            PlayerFactionRelationsField
        );
        List<object> ownRelations = relations
            .Keys.Cast<object>()
            .Where(key =>
                key is MyFactionCollection.MyRelatablePair pair && pair.RelateeId1 == identityId
            )
            .ToList();
        foreach (object key in ownRelations)
            relations.Remove(key);

        long balance = Bank.GetBalance(identityId);
        if (balance > 0)
            Bank.ChangeBalance(identityId, -balance);

        if (removeIdentity)
            RemoveIdentityRecord(identityId);
    }

    /// <summary>
    /// Closes the character an identity left standing in the world. An online player's character
    /// is in use and stays.
    /// </summary>
    private static void RemoveOfflineCharacter(long identityId)
    {
        MyPlayerCollection players = MySession.Static.Players;
        MyCharacter character = players.TryGetIdentity(identityId)?.Character;
        if (character != null && !character.MarkedForClose && !IsOnline(players, identityId))
            character.Close();
    }

    /// <summary>
    /// Removes the identity. The player id is passed too, which also removes the Steam id
    /// mapping, so a returning player gets a fresh identity.
    /// </summary>
    private static void RemoveIdentityRecord(long identityId)
    {
        MyPlayerCollection players = MySession.Static.Players;
        players.TryGetPlayerId(identityId, out MyPlayer.PlayerId playerId);
        players.RemoveIdentity(identityId, playerId);
    }

    /// <summary>
    /// Takes the identity out of its faction. The game removes the faction after its last member
    /// and promotes the next member when the founder leaves.
    /// </summary>
    private static void LeaveFaction(long identityId)
    {
        if (MySession.Static.Factions.GetPlayerFaction(identityId) != null)
            MyVisualScriptLogicProvider.KickPlayerFromFaction(identityId);
    }

    /// <summary>
    /// Kicks everyone and then removes the faction together with its bank account, since removing
    /// it alone leaves its members linked to it in the save.
    /// </summary>
    private static void RemoveWithMembers(MyFaction faction)
    {
        Plugin.Instance?.Log.Info("Removing faction {0} ({1})", faction.Tag, faction.FactionId);

        // Kicking changes the member list, so it goes from a copy
        foreach (
            long member in FactionCleanupRules.KickOrder(faction.Members.Keys.ToList(), faction.FounderId)
        )
        {
            if (MySession.Static.Factions.TryGetFactionById(faction.FactionId) == null)
                break;

            MyFactionCollection.KickMember(faction.FactionId, member);
        }

        if (MySession.Static.Factions.TryGetFactionById(faction.FactionId) != null)
            MyAPIGateway.Session.Factions.RemoveFaction(faction.FactionId);
    }

    /// <summary>
    /// Gives the blocks of identities that no longer exist to the owner of the ship, or to nobody
    /// when none of its owners exists any more. Returns how many blocks it changed.
    /// </summary>
    private static int FixBlockOwnership()
    {
        MyPlayerCollection players = MySession.Static.Players;
        int count = 0;
        foreach (GridGroupSnapshot group in SnapshotGroups(everyOpenGrid: true))
        {
            long owner = SandboxRules.NewOwnerOf(group.Owners, players.HasIdentity);
            MyOwnershipShareModeEnum share =
                owner == 0 ? MyOwnershipShareModeEnum.All : MyOwnershipShareModeEnum.Faction;
            foreach (MyCubeGrid grid in group.Grids)
            {
                foreach (MyCubeBlock block in grid.GetFatBlocks().ToList())
                {
                    if (block.OwnerId == 0 || players.HasIdentity(block.OwnerId))
                        continue;

                    // Ownership can only move to or from nobody, so it goes through 0. The request also reaches clients.
                    block.ChangeBlockOwnerRequest(0, share);
                    if (owner != 0)
                        block.ChangeBlockOwnerRequest(owner, share);

                    count++;
                }
            }
        }

        return count;
    }

    private static List<MyFaction> FindCleanableFactions(int memberCount)
    {
        MyPlayerCollection players = MySession.Static.Players;
        List<MyFaction> factions = new List<MyFaction>();
        foreach (MyFaction faction in MySession.Static.Factions.Select(pair => pair.Value))
        {
            if (
                FactionCleanupRules.NeedsCleaning(
                    faction.IsEveryoneNpc(),
                    faction.AcceptHumans,
                    faction.Members.Keys.ToList(),
                    players.HasIdentity,
                    memberCount
                )
            )
                factions.Add(faction);
        }

        return factions;
    }

    private static int CleanFactionsInternal(int memberCount)
    {
        List<MyFaction> factions = FindCleanableFactions(memberCount);
        foreach (MyFaction faction in factions)
            RemoveWithMembers(faction);

        return factions.Count;
    }

    /// <summary>
    /// The identities in use: those that own a block of any open grid, with or without physics,
    /// and those online.
    /// </summary>
    private static HashSet<long> BuildValidIdentitySet()
    {
        HashSet<long> validIdentities = new HashSet<long>();

        foreach (GridGroupSnapshot group in SnapshotGroups(everyOpenGrid: true))
            validIdentities.UnionWith(group.Owners.Owners);

        foreach (MyPlayer online in MySession.Static.Players.GetOnlinePlayers())
        {
            if (online.Identity != null)
                validIdentities.Add(online.Identity.IdentityId);
        }

        validIdentities.Remove(0);
        return validIdentities;
    }

    private static int CleanupReputations(HashSet<long> validIdentities)
    {
        HashSet<long> valid = new HashSet<long>(validIdentities);
        foreach (
            MyIdentity identity in MySession.Static.Players.GetAllIdentities().OfType<MyIdentity>()
        )
        {
            if (GridOwnership.IsNpcIdentity(identity.IdentityId))
                valid.Add(identity.IdentityId);
        }

        foreach (
            KeyValuePair<long, MyFaction> faction in MySession.Static.Factions.Where(pair =>
                pair.Value.Members.Count > 0
            )
        )
            valid.Add(faction.Key);

        valid.Remove(0);

        int count = 0;
        count += RemoveInvalidRelations(
            GetDictionaryField(MySession.Static.Factions, FactionRelationsField),
            valid
        );
        count += RemoveInvalidRelations(
            GetDictionaryField(MySession.Static.Factions, PlayerFactionRelationsField),
            valid
        );
        return count;
    }

    private static int CountReputations(
        bool removePlayerToFaction,
        bool removeFactionToFaction,
        HashSet<long> protectedIds,
        out int skipped
    )
    {
        skipped = 0;
        int count = 0;
        if (removeFactionToFaction)
            count += GetDictionaryField(MySession.Static.Factions, FactionRelationsField).Count;

        if (removePlayerToFaction)
        {
            IDictionary relations = GetDictionaryField(
                MySession.Static.Factions,
                PlayerFactionRelationsField
            );
            skipped = relations.Keys.Cast<object>().Count(key => InvolvesProtected(key, protectedIds));
            count += relations.Count - skipped;
        }

        return count;
    }

    private static int WipeReputations(
        bool removePlayerToFaction,
        bool removeFactionToFaction,
        HashSet<long> protectedIds
    )
    {
        int count = 0;
        if (removeFactionToFaction)
            count += ClearDictionary(
                GetDictionaryField(MySession.Static.Factions, FactionRelationsField)
            );

        if (removePlayerToFaction)
        {
            IDictionary relations = GetDictionaryField(
                MySession.Static.Factions,
                PlayerFactionRelationsField
            );
            List<object> remove = relations
                .Keys.Cast<object>()
                .Where(key => !InvolvesProtected(key, protectedIds))
                .ToList();
            foreach (object key in remove)
                relations.Remove(key);

            count += remove.Count;
        }

        return count;
    }

    private static bool InvolvesProtected(object key, HashSet<long> protectedIds) =>
        key is MyFactionCollection.MyRelatablePair pair
        && (protectedIds.Contains(pair.RelateeId1) || protectedIds.Contains(pair.RelateeId2));

    private static int ClearDictionary(IDictionary dictionary)
    {
        if (dictionary == null)
            return 0;

        int count = dictionary.Count;
        dictionary.Clear();
        return count;
    }

    private static int RemoveInvalidRelations(IDictionary relations, HashSet<long> validIdentities)
    {
        if (relations == null)
            return 0;

        List<object> remove = new List<object>();
        foreach (DictionaryEntry entry in relations)
        {
            if (entry.Key is not MyFactionCollection.MyRelatablePair pair)
                continue;

            if (
                !validIdentities.Contains(pair.RelateeId1)
                || !validIdentities.Contains(pair.RelateeId2)
            )
                remove.Add(entry.Key);
        }

        foreach (object key in remove)
            relations.Remove(key);

        return remove.Count;
    }

    private static int CleanupGps(HashSet<long> validIdentities)
    {
        IDictionary gpss = GetDictionaryField(MySession.Static.Gpss, GpssField);
        if (gpss == null)
            return 0;

        List<object> remove = new List<object>();
        foreach (object key in gpss.Keys)
        {
            if (key is long identityId && !validIdentities.Contains(identityId))
                remove.Add(key);
        }

        foreach (object key in remove)
            gpss.Remove(key);

        return remove.Count;
    }

    private static int ClearProceduralSeeds()
    {
        MyProceduralWorldGenerator generator =
            MySession.Static.GetComponent<MyProceduralWorldGenerator>();
        return ClearCollectionField(generator, SeedParamsField);
    }

    private static int ClearCameraSettings()
    {
        if (CamerasField == null || EntityCameraSettingsField == null)
            return 0;

        object cameras = CamerasField.GetValue(MySession.Static);
        IDictionary settings = GetDictionaryField(cameras, EntityCameraSettingsField);
        if (settings == null)
            return 0;

        int count = settings.Count;
        settings.Clear();
        return count;
    }

    private static IDictionary GetDictionaryField(object instance, FieldInfo field)
    {
        // A missing field reads as an empty dictionary, so callers have nothing to special-case.
        if (instance == null || field == null)
            return new Hashtable();

        return field.GetValue(instance) as IDictionary ?? new Hashtable();
    }

    private static int ClearCollectionField(object instance, FieldInfo field)
    {
        object collection = instance == null || field == null ? null : field.GetValue(instance);
        if (collection == null)
            return 0;

        PropertyInfo countProperty = collection.GetType().GetProperty("Count");
        MethodInfo clearMethod = collection.GetType().GetMethod("Clear", Type.EmptyTypes);
        if (countProperty == null || clearMethod == null)
            return 0;

        int count = (int)countProperty.GetValue(collection);
        clearMethod.Invoke(collection, null);
        return count;
    }
}
