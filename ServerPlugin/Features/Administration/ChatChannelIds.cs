namespace ServerPlugin;

/// <summary>
/// Chat channel numbers carried by ChatMsg.Channel. The game's own enum lives in the client
/// GUI namespace, which a dedicated server does not initialise, so the plugin keeps the numbers it
/// reacts to here instead of referencing that type.
/// </summary>
internal static class ChatChannelIds
{
    /// <summary>Global chat.</summary>
    public const byte Global = 0;

    /// <summary>Faction chat.</summary>
    public const byte Faction = 2;

    /// <summary>Private (whisper) chat.</summary>
    public const byte Private = 3;

    /// <summary>True for the player-to-player channels the plugin moderates and reads commands from.</summary>
    public static bool IsPlayerChannel(byte channel) =>
        channel == Global || channel == Faction || channel == Private;
}
