using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk.Commands;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Shared.Config;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;
using ServerPlugin.Features.Support;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Administration;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class HomeInfoCommands : EssentialsCommandModule
{
    private static readonly Dictionary<ulong, DateTime> HomeCooldowns =
        new Dictionary<ulong, DateTime>();

    [Command("home add", "Save your current position as a home.")]
    [Permission(MyPromoteLevel.None)]
    public string HomeAdd(string homeName)
    {
        if (!HomesEnabled())
            return "Homes are not enabled for this server.";

        if (!TryGetCallerPlayerForHomes(out MyPlayer player, out string error))
            return error;

        int maxHomes = GetHomeLimit();
        var context = Context;
        HomeStore.Add(
            Context.Caller.SteamId,
            homeName,
            player.GetPosition(),
            maxHomes,
            why => context.Respond(why ?? "Home successfully added.")
        );
        return null;
    }

    [Command("home del", "Delete a saved home.")]
    [Permission(MyPromoteLevel.None)]
    public string HomeDel(string homeName)
    {
        if (!HomesEnabled())
            return "Homes are not enabled for this server.";

        if (Context.Caller.IsConsole || Context.Caller.SteamId == 0)
            return "Only players can use homes.";

        var context = Context;
        HomeStore.Remove(
            Context.Caller.SteamId,
            homeName,
            (removed, why) =>
                context.Respond(
                    why
                        ?? (
                            removed
                                ? "Home successfully removed."
                                : "The stated home does not exist."
                        )
                )
        );
        return null;
    }

    [Command("home list", "List your saved homes.")]
    [Permission(MyPromoteLevel.None)]
    public string HomeList()
    {
        if (!HomesEnabled())
            return "Homes are not enabled for this server.";

        if (Context.Caller.IsConsole || Context.Caller.SteamId == 0)
            return "Only players can use homes.";

        var context = Context;
        HomeStore.List(
            Context.Caller.SteamId,
            (homes, why) =>
                context.Respond(
                    why
                        ?? (
                            homes.Count == 0
                                ? "You do not have any homes."
                                : "List of homes: " + string.Join(", ", homes)
                        )
                )
        );
        return null;
    }

    [Command("home goto", "Teleport to a saved home.")]
    [Permission(MyPromoteLevel.None)]
    public string HomeGoto(string homeName)
    {
        if (!HomesEnabled())
            return "Homes are not enabled for this server.";

        if (!TryGetCallerPlayerForHomes(out MyPlayer player, out string error))
            return error;

        if (
            player.Controller?.ControlledEntity is MyCockpit
            || player.Character?.UsingEntity is MyCockpit
        )
            return "You cannot use !ess home while in control of a grid.";

        PluginConfig config = Plugin.Instance?.PluginConfig;
        DateTime now = DateTime.UtcNow;
        if (
            config?.HomeCooldownSeconds > 0
            && HomeCooldowns.TryGetValue(Context.Caller.SteamId, out DateTime until)
            && until > now
        )
        {
            int remaining = (int)Math.Ceiling((until - now).TotalSeconds);
            return Inv($"Home teleport is on cooldown for {remaining} seconds.");
        }

        if (config?.EnableHomeCombatBlock == true && EnemyNearby(player, config.HomeEnemyDistance))
            return "You cannot teleport home while enemies are nearby.";

        ulong steamId = Context.Caller.SteamId;
        long identityId = Context.Caller.IdentityId;
        var context = Context;
        HomeStore.Get(
            steamId,
            homeName,
            (position, why) =>
            {
                if (why != null || position == null)
                {
                    context.Respond(why ?? "The stated home does not exist.");
                    return;
                }

                MyPlayer current = Utilities.GetPlayerByIdentityId(identityId);
                if (current?.Character == null)
                {
                    context.Respond("You need to spawn into a character first.");
                    return;
                }

                if (
                    current.Controller?.ControlledEntity is MyCockpit
                    || current.Character.UsingEntity is MyCockpit
                )
                {
                    context.Respond("You cannot use !ess home while in control of a grid.");
                    return;
                }

                MyVisualScriptLogicProvider.SetPlayersPosition(identityId, position.Value);
                current.Character.Physics?.ClearSpeed();

                if (config?.HomeCooldownSeconds > 0)
                    HomeCooldowns[steamId] = DateTime.UtcNow.AddSeconds(
                        config.HomeCooldownSeconds
                    );

                context.Respond($"Teleported to '{homeName}'.");
            }
        );
        return null;
    }

    private int GetHomeLimit() => HomeLimits.ForPlayer(Context.Caller.SteamId);

    private static bool EnemyNearby(MyPlayer player, int distance)
    {
        if (distance <= 0 || player.Identity == null)
            return false;

        MyFaction playerFaction = MySession.Static.Factions.TryGetPlayerFaction(
            player.Identity.IdentityId
        ) as MyFaction;
        Vector3D position = player.Character?.PositionComp.GetPosition() ?? player.GetPosition();
        double distanceSquared = (double)distance * distance;

        foreach (MyPlayer other in MySession.Static.Players.GetOnlinePlayers())
        {
            if (other.Identity == null || other.Identity.IdentityId == player.Identity.IdentityId)
                continue;
            if (other.Character == null || other.Character.IsDead || other.Character.MarkedForClose)
                continue;
            if (
                Vector3D.DistanceSquared(
                    other.Character.PositionComp.GetPosition(),
                    position
                ) > distanceSquared
            )
                continue;

            MyFaction otherFaction = MySession.Static.Factions.TryGetPlayerFaction(
                other.Identity.IdentityId
            ) as MyFaction;
            if (playerFaction != null && otherFaction != null)
            {
                if (playerFaction.FactionId == otherFaction.FactionId)
                    continue;

                Tuple<MyRelationsBetweenFactions, int> relation =
                    MySession.Static.Factions.GetRelationBetweenFactions(
                        playerFaction.FactionId,
                        otherFaction.FactionId
                    );
                if (relation.Item1 == MyRelationsBetweenFactions.Friends)
                    continue;
            }

            return true;
        }

        return false;
    }

    [Command("admin homes list", "List a player's saved homes.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminHomesList(string playerName)
    {
        if (!TryResolvePlayer(playerName, out PlayerLookup player))
            return $"Player '{playerName}' not found.";

        var context = Context;
        HomeStore.ListWithPositions(
            player.SteamId,
            (homes, why) =>
            {
                if (why != null)
                {
                    context.Respond(why);
                    return;
                }

                context.Respond(
                    homes.Count == 0
                        ? $"Player '{player.DisplayName}' has no homes."
                        : $"Homes of {player.DisplayName} ({player.SteamId}): "
                            + string.Join(
                                ", ",
                                homes.Select(home =>
                                    $"{home.Name}: {CoordinateText.Vector(home.Position)}"
                                )
                            )
                );
            }
        );
        return null;
    }

    [Command("admin homes delete", "Delete one of a player's saved homes.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminHomesDelete(string playerName, string homeName)
    {
        if (!TryResolvePlayer(playerName, out PlayerLookup player))
            return $"Player '{playerName}' not found.";

        string refusal = RankProtection.SteamIdRefusal(
            Context.Caller,
            player.SteamId,
            "delete a home of",
            player.DisplayName
        );
        if (refusal != null)
            return refusal;

        var context = Context;
        HomeStore.Remove(
            player.SteamId,
            homeName,
            (removed, why) =>
                context.Respond(
                    why
                        ?? (
                            removed
                                ? $"Deleted home '{homeName}' of {player.DisplayName}."
                                : $"Player '{player.DisplayName}' has no home named '{homeName}'."
                        )
                )
        );
        return null;
    }

    [Command("admin homes clear", "Delete every saved home of a player.")]
    [Permission(MyPromoteLevel.Admin)]
    public string AdminHomesClear(string playerName)
    {
        if (!TryResolvePlayer(playerName, out PlayerLookup player))
            return $"Player '{playerName}' not found.";

        string refusal = RankProtection.SteamIdRefusal(
            Context.Caller,
            player.SteamId,
            "delete the homes of",
            player.DisplayName
        );
        if (refusal != null)
            return refusal;

        var context = Context;
        HomeStore.List(
            player.SteamId,
            (homes, why) =>
            {
                if (why != null)
                {
                    context.Respond(why);
                    return;
                }

                RemoveNext(player, homes, 0, 0, context);
            }
        );
        return null;
    }

    private static void RemoveNext(
        PlayerLookup player,
        IReadOnlyList<string> homes,
        int index,
        int removed,
        CommandContext context
    )
    {
        if (index >= homes.Count)
        {
            context.Respond(
                Inv($"Deleted {removed} home(s) of {player.DisplayName}.")
            );
            return;
        }

        HomeStore.Remove(
            player.SteamId,
            homes[index],
            (ok, _) => RemoveNext(player, homes, index + 1, removed + (ok ? 1 : 0), context)
        );
    }

    [Command("info list", "List configured info commands.")]
    [Permission(MyPromoteLevel.None)]
    public string InfoList()
    {
        List<string> commands = InfoCommandHandler.ConfiguredNames(Plugin.Instance?.PluginConfig);

        return commands.Count == 0
            ? "No info commands are configured."
            : string.Join(", ", commands);
    }

    private static bool HomesEnabled() => Plugin.Instance?.PluginConfig?.HomesEnabled == true;

    private bool TryGetCallerPlayerForHomes(out MyPlayer player, out string error)
    {
        player = null;
        if (
            Context.Caller.IsConsole
            || Context.Caller.SteamId == 0
            || Context.Caller.IdentityId == 0
        )
        {
            error = "Only players can use homes.";
            return false;
        }

        player = Utilities.GetPlayerByIdentityId(Context.Caller.IdentityId);
        if (player?.Character == null)
        {
            error = "You need to spawn into a character first.";
            return false;
        }

        error = null;
        return true;
    }
}
