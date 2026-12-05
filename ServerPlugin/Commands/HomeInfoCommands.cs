using System;
using System.Collections.Generic;
using PluginSdk.Commands;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using VRage.Game.ModAPI;
using VRageMath;

namespace ServerPlugin.Commands;

public sealed partial class EssentialsModule
{
    // A reply that comes later, from a callback on the game thread
    private Action<string> Replier()
    {
        var context = Context;
        return text => context.Respond(text);
    }

    [Command("home add", "Save your current position as a home.")]
    [Permission(MyPromoteLevel.None)]
    public string HomeAdd(string homeName)
    {
        if (!HomesEnabled())
            return "Homes are not enabled for this server.";

        if (!TryGetCallerPlayerForHomes(out MyPlayer player, out string error))
            return error;

        int maxHomes = Plugin.Instance?.PluginConfig?.MaxHomesPerPlayer ?? 3;
        var reply = Replier();
        HomeStore.Add(
            Context.Caller.SteamId,
            homeName,
            player.GetPosition(),
            maxHomes,
            why => reply(why ?? "Home successfully added.")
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

        var reply = Replier();
        HomeStore.Remove(
            Context.Caller.SteamId,
            homeName,
            (removed, why) =>
                reply(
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

        var reply = Replier();
        HomeStore.List(
            Context.Caller.SteamId,
            (homes, why) =>
                reply(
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

        if (InSeat(player))
            return "You cannot use !ess home while in control of a grid.";

        var reply = Replier();
        var steamId = Context.Caller.SteamId;
        var identityId = Context.Caller.IdentityId;
        HomeStore.Get(
            steamId,
            homeName,
            (position, why) =>
            {
                if (why != null || position == null)
                {
                    reply(why ?? "The stated home does not exist.");
                    return;
                }
                // The player may have moved on while the home was read
                player = Utilities.GetPlayerByIdentityId(identityId);
                if (player?.Character == null)
                {
                    reply("You need to spawn into a character first.");
                    return;
                }
                if (InSeat(player))
                {
                    reply("You cannot use !ess home while in control of a grid.");
                    return;
                }
                MyVisualScriptLogicProvider.SetPlayersPosition(identityId, position.Value);
                player.Character?.Physics?.ClearSpeed();
                reply($"Teleported to '{homeName}'.");
            }
        );
        return null;
    }

    private static bool InSeat(MyPlayer player) =>
        player.Controller?.ControlledEntity is MyCockpit
        || player.Character?.UsingEntity is MyCockpit;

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
