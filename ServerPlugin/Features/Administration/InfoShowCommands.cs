using PluginSdk.Commands;
using ServerPlugin.Features.Support;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Administration;

[CommandRoot("ess", "Essentials", "Essentials server commands")]
public sealed class InfoShowCommands : EssentialsCommandModule
{
    // The chat line !<name> is answered by the chat hook; this form works wherever a name is
    // taken by another command or the hook cannot see the line.
    [Command("info", "Show a configured info command by name, for example !ess info rules.")]
    [Permission(MyPromoteLevel.None)]
    public void Info(string name)
    {
        if (Context.Caller.IsConsole || Context.Caller.IdentityId == 0)
        {
            Context.Respond("Info commands can only be shown to a player in-game.");
            return;
        }

        string typed = InfoCommandRules.TypedName(name);
        if (!InfoCommandHandler.TryShow(typed, Context.Caller.IdentityId))
            Context.Respond($"No info command named '{typed}'. Use !ess info list to see them.");
    }
}
