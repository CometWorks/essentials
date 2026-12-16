namespace ServerPlugin.Ports;

/// <summary>
/// What the commands say to players: chat lines, HUD notifications and mission-screen popups.
/// The plugin backs it with the game; tests back it with an in-memory recorder, so a command can
/// be checked for what it sent without a game or a client.
/// </summary>
public interface IPlayerMessenger
{
    /// <summary>Sends a chat line. Identity id 0 sends it to everyone.</summary>
    /// <param name="identityId">The identity that receives the line, or 0 for everyone.</param>
    /// <param name="text">The chat text.</param>
    /// <param name="author">The sender name shown in chat.</param>
    /// <param name="font">The chat font name, for example White or Red.</param>
    void SendChat(long identityId, string text, string author, string font);

    /// <summary>Shows a HUD notification. Identity id 0 shows it to everyone.</summary>
    /// <param name="text">The notification text.</param>
    /// <param name="durationMs">How long it stays on screen, in milliseconds.</param>
    /// <param name="font">The notification font name, for example White or Red.</param>
    /// <param name="identityId">The identity that sees it, or 0 for everyone.</param>
    void ShowNotification(string text, int durationMs, string font, long identityId);

    /// <summary>
    /// Opens a mission-screen popup on the player's client. False when the host cannot send it,
    /// so the caller can fall back to chat.
    /// </summary>
    /// <param name="identityId">The identity that sees the popup.</param>
    /// <param name="title">The popup title.</param>
    /// <param name="objective">The line shown as the current objective.</param>
    /// <param name="body">The popup text.</param>
    bool ShowMissionScreen(long identityId, string title, string objective, string body);
}
