using System;
using System.Collections.Generic;
using ServerPlugin.Ports;
using VRage.Game.ModAPI;

namespace Essentials.Tests.Fakes;

/// <summary>
/// An in-memory server behind the administration port. It records what the commands did, so a
/// test can assert that a refused command changed nothing.
/// </summary>
internal sealed class FakeServerAdmin : IServerAdmin
{
    /// <summary>Promote levels by Steam id; a Steam id that is not here is None.</summary>
    public Dictionary<ulong, MyPromoteLevel> Levels { get; } = new Dictionary<ulong, MyPromoteLevel>();

    public HashSet<ulong> Reserved { get; } = new HashSet<ulong>();

    public HashSet<ulong> Banned { get; } = new HashSet<ulong>();

    public List<ulong> Kicked { get; } = new List<ulong>();

    public List<ulong> BanCalls { get; } = new List<ulong>();

    public List<ulong> UnbanCalls { get; } = new List<ulong>();

    /// <summary>Every promote level set, in order.</summary>
    public List<KeyValuePair<ulong, MyPromoteLevel>> LevelsSet { get; } =
        new List<KeyValuePair<ulong, MyPromoteLevel>>();

    /// <summary>How many times the dedicated configuration was saved.</summary>
    public int ConfigSaves { get; private set; }

    /// <summary>How many times anything was changed: levels, reserved slots, kicks, bans, the limit.</summary>
    public int MutationCount { get; private set; }

    public bool MultiplayerAvailable { get; set; } = true;

    public int MaxPlayers { get; set; }

    /// <summary>When set, kicking throws it, so a test can see a failing handler.</summary>
    public Exception? KickFailure { get; set; }

    public MyPromoteLevel GetPromoteLevel(ulong steamId) =>
        Levels.TryGetValue(steamId, out MyPromoteLevel level) ? level : MyPromoteLevel.None;

    public void SetPromoteLevel(ulong steamId, MyPromoteLevel level)
    {
        MutationCount++;
        Levels[steamId] = level;
        LevelsSet.Add(new KeyValuePair<ulong, MyPromoteLevel>(steamId, level));
    }

    public bool TryAddReserved(ulong steamId)
    {
        if (!Reserved.Add(steamId))
            return false;

        MutationCount++;
        ConfigSaves++;
        return true;
    }

    public bool TryRemoveReserved(ulong steamId)
    {
        if (!Reserved.Remove(steamId))
            return false;

        MutationCount++;
        ConfigSaves++;
        return true;
    }

    public void Kick(ulong steamId)
    {
        if (KickFailure != null)
            throw KickFailure;

        MutationCount++;
        Kicked.Add(steamId);
    }

    public void SetBanned(ulong steamId, bool banned)
    {
        MutationCount++;
        ConfigSaves++;
        if (banned)
        {
            Banned.Add(steamId);
            BanCalls.Add(steamId);
        }
        else
        {
            Banned.Remove(steamId);
            UnbanCalls.Add(steamId);
        }
    }

    public bool TryGetMaxPlayers(out int maxPlayers)
    {
        maxPlayers = MultiplayerAvailable ? MaxPlayers : 0;
        return MultiplayerAvailable;
    }

    public void SetMaxPlayers(int maxPlayers)
    {
        if (!MultiplayerAvailable)
            return;

        MutationCount++;
        MaxPlayers = maxPlayers;
    }
}
