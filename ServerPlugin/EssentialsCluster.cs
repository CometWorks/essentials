using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PluginSdk.Clustering;
using PluginSdk.Storage;

namespace ServerPlugin;

// Essentials' handle on the Magnetar cluster's plugin services (PluginSdk). On a plain server,
// and in a cluster build without them, there is no client and the callers keep the local view.
internal static class EssentialsCluster
{
    private const string PluginId = "DF09925B-6D53-41F2-899C-CA6214B5DD6F";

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
    private static SharedStore sharedStore;
    private static bool noSharedStorage;

    /// <summary>
    /// Essentials' shared store (PluginSdk SharedStore), the same data on every node of every host;
    /// null on a plain server, and null with <see cref="NoSharedStorage"/> set in a cluster that has
    /// neither a storage service nor a shared directory. Its calls never block the caller.
    /// </summary>
    public static SharedStore SharedStore()
    {
        if (!PluginCluster.IsClusterProcess)
            return null;
        lock (StorageLock)
            return sharedStore ?? (noSharedStorage ? null : BindStorage());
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static SharedStore BindStorage()
    {
        bool configured =
            PluginStorage.Root != null
            || !string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(PluginStorage.StorageServiceVariable)
            );
        try
        {
            if (configured)
                return sharedStore = PluginStorage.GetSharedStore(PluginId);
            Plugin.Instance?.Log.Warning("No cluster shared storage: homes are off");
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
        {
            Plugin.Instance?.Log.Warning(
                "No cluster shared storage ({0}): homes are off",
                ex.Message
            );
        }
        // A per-node copy would split the players' homes between the nodes
        noSharedStorage = true;
        return null;
    }

    /// <summary>
    /// Game thread: every player online anywhere in the cluster, or null when this process has no
    /// cluster view (a plain server: use the local players).
    /// </summary>
    public static IReadOnlyList<PluginPlayerInfo> OnlinePlayers() => Client()?.OnlinePlayers();
}
