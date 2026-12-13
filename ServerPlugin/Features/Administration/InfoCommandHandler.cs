using System;
using System.Collections.Generic;
using System.Linq;
using PluginSdk;
using Sandbox.Game;
using ServerPlugin.Features.Administration;
using Shared.Config;
using VRage.Game;

namespace ServerPlugin;

internal static class InfoCommandHandler
{
    public static List<string> ConfiguredNames(PluginConfig config)
    {
        List<string> names = (config?.InfoCommands ?? new List<InfoCommand>())
            .Where(InfoCommandRules.HasResponse)
            .Select(command => InfoCommandRules.ConfiguredName(command.Command))
            .Where(name => name != null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names.ConvertAll(name => "!" + name);
    }

    /// <summary>
    /// Answers a chat line that asks for an info command. True when it did, so the line stays
    /// out of chat; false when the line is not an info command or no player sent it.
    /// </summary>
    /// <param name="text">The chat line.</param>
    /// <param name="identityId">The identity of the player who sent it, or 0.</param>
    public static bool TryHandle(string text, long identityId)
    {
        string name = InfoCommandRules.RequestedName(text);
        return name != null && TryShow(name, identityId);
    }

    /// <summary>
    /// Answers the player with the info command of this name. True when there is one, whether
    /// or not answering worked; false when the name is not an info command or there is no player.
    /// </summary>
    /// <param name="name">The name without the leading !, in any case.</param>
    /// <param name="identityId">The identity of the player to answer, or 0.</param>
    public static bool TryShow(string name, long identityId)
    {
        if (identityId == 0)
            return false;

        List<InfoCommand> commands = Plugin.Instance?.PluginConfig?.InfoCommands;
        if (!InfoCommandRules.TryFind(commands, name, out InfoCommand command))
            return false;

        try
        {
            Respond(command, identityId, name);
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Info command '{0}' failed.", name);
            try
            {
                SendChat("Info command failed. Please tell a server admin.", identityId);
            }
            catch (Exception chatEx)
            {
                // The chat transport may be the failing operation; note it and carry on.
                Plugin.Instance?.Log.Debug(chatEx, "Info command failure notice was not sent.");
            }
        }

        return true;
    }

    private static void Respond(InfoCommand command, long identityId, string name)
    {
        if (!string.IsNullOrWhiteSpace(command.ChatResponse))
            SendChat(command.ChatResponse, identityId);

        if (!string.IsNullOrWhiteSpace(command.NotificationResponse))
            MyVisualScriptLogicProvider.ShowNotification(
                command.NotificationResponse,
                command.NotificationDurationMs > 0 ? command.NotificationDurationMs : 5000,
                MyFontEnum.White,
                identityId
            );

        if (
            !string.IsNullOrWhiteSpace(command.DialogResponse)
            && !MissionScreens.ShowToPlayer(
                identityId,
                "Information",
                null,
                "!" + name,
                command.DialogResponse,
                "Close"
            )
        )
            SendChat(command.DialogResponse, identityId);

        if (string.IsNullOrWhiteSpace(command.URL))
            return;

        if (
            !Uri.TryCreate(command.URL.Trim(), UriKind.Absolute, out Uri url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
        )
        {
            SendChat("This info command has an invalid URL.", identityId);
            return;
        }

        // The chat line shows the address as it is; the overlay opens it through Steam's link
        // filter unless the game whitelists it
        SendChat(url.AbsoluteUri, identityId);
        MyVisualScriptLogicProvider.OpenSteamOverlay(
            MotdFeature.OverlayUrl(url.AbsoluteUri),
            identityId
        );
    }

    private static void SendChat(string message, long identityId) =>
        MyVisualScriptLogicProvider.SendChatMessage(
            message,
            Plugin.Name,
            identityId,
            MyFontEnum.White
        );
}
