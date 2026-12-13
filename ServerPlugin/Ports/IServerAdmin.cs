using VRage.Game.ModAPI;

namespace ServerPlugin.Ports;

/// <summary>
/// What the administration commands change on the server: promote levels, reserved slots,
/// kicks, bans and the player limit. The plugin backs it with the game and the dedicated
/// configuration; tests back it with an in-memory fake.
/// </summary>
public interface IServerAdmin
{
    MyPromoteLevel GetPromoteLevel(ulong steamId);

    void SetPromoteLevel(ulong steamId, MyPromoteLevel level);

    /// <summary>Adds the Steam id to the reserved slots and saves the dedicated configuration. False when it was already there.</summary>
    bool TryAddReserved(ulong steamId);

    /// <summary>Removes the Steam id from the reserved slots and saves the dedicated configuration. False when it was not there.</summary>
    bool TryRemoveReserved(ulong steamId);

    void Kick(ulong steamId);

    /// <summary>Bans or unbans the Steam id, then saves the dedicated configuration.</summary>
    void SetBanned(ulong steamId, bool banned);

    /// <summary>The player limit. False when multiplayer is not available.</summary>
    bool TryGetMaxPlayers(out int maxPlayers);

    void SetMaxPlayers(int maxPlayers);
}
