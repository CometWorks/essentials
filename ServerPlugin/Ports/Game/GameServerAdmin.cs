using Sandbox;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.World;
using VRage.Game.ModAPI;

namespace ServerPlugin.Ports.Game;

/// <summary>
/// The real server administration: the game session, the multiplayer layer and the dedicated
/// configuration behind <see cref="IServerAdmin"/>. It holds no state and creating it touches
/// nothing; the game is only used when a method runs.
/// </summary>
internal sealed class GameServerAdmin : IServerAdmin
{
    public MyPromoteLevel GetPromoteLevel(ulong steamId) =>
        MySession.Static.GetUserPromoteLevel(steamId);

    public void SetPromoteLevel(ulong steamId, MyPromoteLevel level) =>
        MySession.Static.SetUserPromoteLevel(steamId, level);

    public bool TryAddReserved(ulong steamId)
    {
        if (MySandboxGame.ConfigDedicated.Reserved.Contains(steamId))
            return false;

        MySandboxGame.ConfigDedicated.Reserved.Add(steamId);
        MySandboxGame.ConfigDedicated.Save();
        return true;
    }

    public bool TryRemoveReserved(ulong steamId)
    {
        if (!MySandboxGame.ConfigDedicated.Reserved.Remove(steamId))
            return false;

        MySandboxGame.ConfigDedicated.Save();
        return true;
    }

    public void Kick(ulong steamId) => MyMultiplayer.Static?.KickClient(steamId);

    public void SetBanned(ulong steamId, bool banned)
    {
        MyMultiplayer.Static?.BanClient(steamId, banned);
        MySandboxGame.ConfigDedicated.Save();
    }

    public bool TryGetMaxPlayers(out int maxPlayers)
    {
        if (MyMultiplayer.Static == null)
        {
            maxPlayers = 0;
            return false;
        }

        maxPlayers = MyMultiplayer.Static.MemberLimit;
        return true;
    }

    public void SetMaxPlayers(int maxPlayers)
    {
        if (MyMultiplayer.Static != null)
            MyMultiplayer.Static.MemberLimit = maxPlayers;
    }
}
