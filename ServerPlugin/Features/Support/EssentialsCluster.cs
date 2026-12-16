using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PluginSdk.Clustering;
using PluginSdk.Storage;
using ServerPlugin.Features.Support;

namespace ServerPlugin;

// Essentials' handle on the Magnetar cluster's plugin services (PluginSdk). On a plain server,
// and in a cluster build without them, there is no client and the callers keep the local view.
internal static class EssentialsCluster
{
    private static string PluginId => ServerIdentity.ClusterPluginId;

    private static PluginClusterClient client;

    /// <summary>The cluster client, or null on a plain server or under another plugin id.</summary>
    public static PluginClusterClient Client()
    {
        if (client != null || !PluginCluster.IsClusterProcess)
            return client;

        return Bind();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static PluginClusterClient Bind()
    {
        try
        {
            client = PluginCluster.ForPlugin(PluginId);
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
        {
            // Loaded under another id (a dev folder with its own manifest id): no cluster views
        }

        return client;
    }

    private static readonly object StorageLock = new object();
    private static string sharedDirectory;
    private static bool noSharedStorage;

    /// <summary>
    /// Essentials' folder in the cluster's shared storage, the same on every node; null on a plain
    /// server, and null with <see cref="NoSharedStorage"/> set in a cluster that has none. The first
    /// call may create the folder, so call it off the game thread in a cluster.
    /// </summary>
    public static string SharedDirectory()
    {
        if (!PluginCluster.IsClusterProcess)
            return null;
        lock (StorageLock)
            return sharedDirectory ?? (noSharedStorage ? null : BindStorage());
    }

    /// <summary>A cluster process without shared storage: what lives there is off, not local</summary>
    public static bool NoSharedStorage
    {
        get
        {
            lock (StorageLock)
                return noSharedStorage;
        }
    }

    /// <summary>The cluster announces its storage service: the shared data is not a directory here</summary>
    public static bool StorageService =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CLUSTER_STORAGE"));

#if PLUGIN_SDK_1_2
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PluginSdk.Storage.SharedStore SharedStore() =>
        PluginStorage.GetSharedStore(PluginId);
#else
    private static bool warnedNoStore;

    /// <summary>
    /// A storage service on a Magnetar without the shared store. The main host's shared directory
    /// would hold homes the other hosts can't see, so homes are off, as without shared storage.
    /// </summary>
    public static IHomeStore NoStoreForTheService()
    {
        if (!warnedNoStore)
            Plugin.Instance?.Log.Warning(
                "This cluster has a storage service, which needs Magnetar 2.4.3.13 or later: homes are off"
            );
        warnedNoStore = true;
        return null;
    }
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string BindStorage()
    {
        try
        {
            sharedDirectory = PluginStorage.GetSharedDirectory(PluginId);
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
        {
            // A per-node copy would split the players' homes between the nodes
            noSharedStorage = true;
            Plugin.Instance?.Log.Warning(
                "No cluster shared storage ({0}): homes are off",
                ex.Message
            );
        }

        return sharedDirectory;
    }

    /// <summary>
    /// Game thread: every player online anywhere in the cluster, or null when this process has no
    /// cluster view (a plain server: use the local players).
    /// </summary>
    public static IReadOnlyList<PluginPlayerInfo> OnlinePlayers() => Client()?.OnlinePlayers();
}
