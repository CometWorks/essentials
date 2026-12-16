using PluginSdk;
using Sandbox.Game;

namespace ServerPlugin.Ports.Game;

/// <summary>
/// The real chat, notification and mission-screen calls behind <see cref="IPlayerMessenger"/>.
/// It holds no state and creating it touches nothing; the game is only used when a method runs.
/// </summary>
internal sealed class GamePlayerMessenger : IPlayerMessenger
{
    public void SendChat(long identityId, string text, string author, string font) =>
        MyVisualScriptLogicProvider.SendChatMessage(text, author, identityId, font);

    public void ShowNotification(string text, int durationMs, string font, long identityId)
    {
        if (identityId == 0)
            MyVisualScriptLogicProvider.ShowNotificationToAll(text, durationMs, font);
        else
            MyVisualScriptLogicProvider.ShowNotification(text, durationMs, font, identityId);
    }

    public bool ShowMissionScreen(long identityId, string title, string objective, string body) =>
        MissionScreens.ShowToPlayer(identityId, title, null, objective, body, "Close");
}
