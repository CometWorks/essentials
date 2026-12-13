using Sandbox.Game.World;
using Shared.Config;
using VRage.Game.ModAPI;

namespace ServerPlugin;

/// <summary>How many homes a player may keep: the rank's limit, else the server default.</summary>
internal static class HomeLimits
{
    /// <summary>The limit for a rank. A negative limit means unlimited.</summary>
    public static int ForRank(PluginConfig config, HomeRank rank)
    {
        if (config == null)
            return 3;

        if (config.HomeRankLimits != null)
        {
            foreach (HomeRankLimit limit in config.HomeRankLimits)
            {
                if (limit.Rank == rank)
                    return limit.MaxHomes;
            }
        }

        return config.MaxHomesPerPlayer;
    }

    /// <summary>The limit for a player by Steam id, offline players included.</summary>
    public static int ForPlayer(ulong steamId) =>
        ForRank(
            Plugin.Instance?.PluginConfig,
            ToRank(MySession.Static.GetUserPromoteLevel(steamId))
        );

    public static HomeRank ToRank(MyPromoteLevel level) =>
        level switch
        {
            MyPromoteLevel.Scripter => HomeRank.Scripter,
            MyPromoteLevel.Moderator => HomeRank.Moderator,
            MyPromoteLevel.SpaceMaster => HomeRank.SpaceMaster,
            MyPromoteLevel.Admin => HomeRank.Admin,
            MyPromoteLevel.Owner => HomeRank.Owner,
            _ => HomeRank.None,
        };
}
