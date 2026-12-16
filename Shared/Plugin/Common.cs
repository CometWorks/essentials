using System;
using System.IO;
using Shared.Config;
using Shared.Logging;
using Shared.Patches;

namespace Shared.Plugin;

public static class Common
{
    public static ICommonPlugin Plugin { get; private set; }
    public static IPluginLogger Logger { get; private set; }
    public static IPluginConfig Config { get; private set; }

    public static string GameVersion { get; private set; }
    public static string DataDir { get; private set; }

    public static void SetPlugin<TPlugin>(TPlugin plugin, string gameVersion, string storageDir)
        where TPlugin : class, ICommonPlugin
    {
        Plugin = plugin;
        Logger = plugin.Log;
        Config = plugin.Config;

        GameVersion = gameVersion;
        DataDir = Path.Combine(storageDir, "Essentials");

        PatchHelpers.Configure();
    }
}
