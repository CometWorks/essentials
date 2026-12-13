using PluginSdk.Commands;
using VRage.Game.ModAPI;

namespace Essentials.Tests;

/// <summary>The callers the command tests run as, and the fake players they act on.</summary>
internal static class Callers
{
    public const ulong AdminSteamId = 76561198000000001UL;
    public const ulong BobSteamId = 76561198000000002UL;
    public const ulong TesterSteamId = 76561198000000003UL;
    public const long BobIdentityId = 202;
    public const long TesterIdentityId = 203;

    public static CommandCaller Admin => new CommandCaller(AdminSteamId, 101, "Boss", MyPromoteLevel.Admin);

    public static CommandCaller Owner => new CommandCaller(76561198000000010UL, 110, "Chief", MyPromoteLevel.Owner);

    public static CommandCaller SpaceMaster => new CommandCaller(76561198000000011UL, 111, "Sam", MyPromoteLevel.SpaceMaster);

    public static CommandCaller Moderator => new CommandCaller(76561198000000012UL, 112, "Mod", MyPromoteLevel.Moderator);

    public static CommandCaller None => new CommandCaller(76561198000000013UL, 113, "Pleb", MyPromoteLevel.None);

    public static CommandCaller Console => new CommandCaller(0UL, 0L, "Server", MyPromoteLevel.Owner, isConsole: true);

    /// <summary>A player caller at the given level, or the console.</summary>
    public static CommandCaller At(MyPromoteLevel level, bool isConsole = false) =>
        isConsole
            ? Console
            : new CommandCaller(76561198000000020UL + (ulong)level, 120 + (long)level, "Caller" + level.ToString(), level);
}
