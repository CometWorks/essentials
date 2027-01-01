using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using PluginSdk;
using PluginSdk.Commands;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using ServerPlugin.Features.Automation;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Support;
using Shared.Config;
using Shared.Core;
using Shared.Logging;
using Shared.Patches;
using Shared.Plugin;
using VRage.FileSystem;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.GameServices;
using VRage.Plugins;
using VRageMath;
using ServerPlugin.Features.Grids;
using ServerPlugin.Features.World;
// Define assembly version when compiled by Magnetar
#if !LOCAL_BUILD

[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

#endif

namespace ServerPlugin;

// ReSharper disable once UnusedType.Global
public sealed partial class Plugin : IPlugin, ICommonPlugin
{
    public static string Name => ServerIdentity.Name;
    public static Plugin Instance { get; private set; }

    public long Tick { get; private set; }
    private bool failed;

    public IPluginLogger Log => Logger;
    private static readonly IPluginLogger Logger = new PluginLogger(Name);
    private readonly FeatureGuard featureGuard = new FeatureGuard(Logger);

    public IPluginConfig Config => config?.Data;

    // Discovered by the Quasar agent, which scans public instance properties for the first
    // whose declared type is assignable to PluginSdk.Config.PluginConfig. The Config property
    // above is typed as the IPluginConfig interface (required by ICommonPlugin) and is NOT
    // assignable to PluginSdk's PluginConfig, so it is skipped. This concrete-typed property
    // makes the config visible; the "PluginConfig" name also gives it priority.
    public PluginConfig PluginConfig => config?.Data;

    /// <summary>Writes the current config to disk immediately, as the Quasar UI does after an apply.</summary>
    public void SaveConfigNow() => config?.SaveNow();

    private PersistentConfig<PluginConfig> config;
    private Harmony harmony;

    // Timed/triggered server command sequences. Null until Init has run.
    public AutoCommandExecutor AutoCommands { get; private set; }
    private CleanupLookNotifications cleanupLookNotifications;
    private static MyMultiplayerBase sessionMultiplayer;

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
    public void Init(object gameInstance)
    {
#if DEBUG
        // Allow the debugger some time to connect once the plugin assembly is loaded
        Thread.Sleep(100);
#endif

        Instance = this;

        Log.Info("Loading");

        var configPath = PluginPaths.ConfigFile;
        PluginPaths.MigrateLegacyFiles(Log);
        ConfigImporter.TryAutoImport(Log);
        config?.Dispose();
        config = PersistentConfig.Load<PluginConfig>(Log, configPath);
        DiscordLogRelay.Init();

        var gameVersion = MyFinalBuildConstants.APP_VERSION_STRING.ToString();
        Common.SetPlugin(this, gameVersion, PluginPaths.DataDir);

        // Before the commands exist: without the guard, and with no way to keep them to Admins, players must not get them.
        harmony = new Harmony(Name);
        CommandPermissions.TryInstall(harmony, Log);
        if (CommandPermissions.UpdateLockdown(Log))
            ServerCommands.Register(Assembly.GetExecutingAssembly());
        else
            Log.Error(
                "Essentials commands are not available, because their permission rules cannot be enforced"
            );
        CommandPermissions.UpdateLockdown(Log);

        AutoCommands?.Dispose();
        AutoCommands = new AutoCommandExecutor(config.Data, Log);
        cleanupLookNotifications = new CleanupLookNotifications(config.Data);
        MotdFeature.Init();
        ServerControl.Terminating += OnTerminating;
        MySession.AfterLoading += OnSessionLoaded;
        MySession.OnUnloading += OnSessionUnloading;
        Sandbox.Game.World.MySession.OnUnloading += RegionRuntime.Reset;

        if (!PatchHelpers.HarmonyPatchAll(Log, harmony))
        {
            failed = true;
            return;
        }

        Log.Debug("Successfully loaded");
    }

    public void Dispose()
    {
        try
        {
            AutoCommands?.Dispose();
            MySession.AfterLoading -= OnSessionLoaded;
            MySession.OnUnloading -= OnSessionUnloading;
            OnSessionUnloading();
            ServerControl.Terminating -= OnTerminating;
            Sandbox.Game.World.MySession.OnUnloading -= RegionRuntime.Reset;
            RegionRuntime.Reset();
            ShipFixerCluster.Dispose();
            ClusterCommands.Dispose();
            config?.Dispose();
            // IMPORTANT: Do NOT call harmony.UnpatchAll() here! It may break other plugins.
            // Only the patches this plugin's own Harmony id applied are removed.
            UnpatchOwn();
        }
        catch (Exception ex)
        {
            Log.Critical(ex, "Dispose failed");
        }

        // Last, so what the shutdown itself logs goes out with the rest.
        DiscordLogRelay.Shutdown();
        Instance = null;
    }

    private void UnpatchOwn()
    {
        if (harmony == null)
            return;

        CommandPermissions.Uninstall(harmony);
        foreach (MethodBase patched in harmony.GetPatchedMethods().ToList())
        {
            if (patched.DeclaringType != typeof(CommandDispatcher))
                harmony.Unpatch(patched, HarmonyPatchType.All, harmony.Id);
        }
    }

    private static void OnSessionLoaded()
    {
        try
        {
            WorldSession.Begin();
            MotdFeature.Clear();
            BackpacksFeature.Hook();
            SuitRefillFeature.Clear();
            ReplicationRefresh.Clear();

            sessionMultiplayer = MyMultiplayer.Static;
            if (sessionMultiplayer != null)
            {
                sessionMultiplayer.ClientJoined += OnClientJoined;
                sessionMultiplayer.ClientLeft += OnClientLeft;
            }

            if (Plugin.Instance?.PluginConfig?.StopShipsOnStart == true)
                StopShips();
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.Warning(e, "Session start feature setup failed");
        }
    }

    private static void OnSessionUnloading()
    {
        try
        {
            WorldSession.End();
            if (sessionMultiplayer != null)
            {
                sessionMultiplayer.ClientJoined -= OnClientJoined;
                sessionMultiplayer.ClientLeft -= OnClientLeft;
                sessionMultiplayer = null;
            }

            BackpacksFeature.Unhook();
            BackpacksFeature.Clear();
            SuitRefillFeature.Clear();
            ReplicationRefresh.Clear();
            MotdFeature.Clear();
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.Warning(e, "Session stop feature cleanup failed");
        }
    }

    private static void OnClientJoined(ulong steamId, string name) =>
        MotdFeature.OnClientJoined(steamId);

    private static void OnClientLeft(ulong steamId, MyChatMemberStateChangeEnum change) =>
        MotdFeature.OnClientLeft(steamId);

    private static void StopShips()
    {
        foreach (MyEntity entity in MyEntities.GetEntities())
            entity.Physics?.SetSpeeds(Vector3.Zero, Vector3.Zero);
    }

    private void OnTerminating(ServerTerminationKind kind)
    {
        // The countdown/warning sequences run from the !ess restart / !ess stop commands.
        // This only observes admin-driven termination (e.g. the host's own commands) for the log.
        Log.Info("Server {0} requested by admin", kind);
    }

    public void Update()
    {
        CommandPermissions.UpdateLockdown(Log);

        if (failed)
            return;

        CustomUpdate();
        Tick++;
    }

    // Each feature runs on its own: one that throws is logged and tried again next frame.
    private void CustomUpdate()
    {
        featureGuard.Run("Patch updates", PatchHelpers.PatchUpdates);
        featureGuard.Run("MOTD", MotdFeature.Update);
        featureGuard.Run("Backpacks", BackpacksFeature.Update);
        featureGuard.Run("Suit refill", SuitRefillFeature.Update);
        // The game sets Ready ten frames after the world has loaded, and clears it while a world loads
        // or unloads; the sequences only run in between.
        if (MySession.Static?.Ready == true)
            featureGuard.Run("Auto commands", static executor => executor?.Update(), AutoCommands);
        featureGuard.Run("Cleanup notifications", static look => look?.Update(), cleanupLookNotifications);
        featureGuard.Run("Region indicators", RegionIndicators.Update, Tick);
        featureGuard.Run("Replication refresh", ReplicationRefresh.Update, Tick);
        featureGuard.Run("Ship fixer cluster", ShipFixerCluster.Update, Tick);
        featureGuard.Run("Cluster commands", ClusterCommands.Update, Tick);
    }
}
