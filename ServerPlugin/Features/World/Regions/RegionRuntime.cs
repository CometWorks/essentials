using System;
using PluginSdk.Clustering;
using Sandbox.Game.World;
using VRageMath;

namespace ServerPlugin.Features.World;

internal static class RegionRuntime
{
    private static volatile RegionStore store;
    private static volatile bool loadFailed;
    public static RegionStore Store => loadFailed ? null : store;

    public static string Unavailable
    {
        get
        {
            if (PluginCluster.IsClusterProcess)
                return "Regions currently require a standalone world.";
            if (loadFailed)
                return "Could not load this world's regions. See the server log before editing.";
            return "Regions are unavailable until the world has loaded.";
        }
    }

    // Called by the world patches (RegionWorldPatches) before the session starts its components.
    internal static void OnWorldStarting(MySession session)
    {
        Reset();
        if (PluginCluster.IsClusterProcess)
            return;
        try
        {
            store = new RegionStore(session.CurrentPath);
        }
        catch (Exception error)
        {
            loadFailed = true;
            Plugin.Instance?.Log.Critical(
                error,
                "Cannot read world regions. Vanilla firing is blocked until the file is repaired and the world reloaded."
            );
        }
    }

    // Called by the world patches before the session saves its components.
    internal static void OnWorldSaving(MySession session)
    {
        var current = store;
        if (current == null)
            return;
        try
        {
            current.FollowSave(session.CurrentPath);
            loadFailed = false;
        }
        catch (Exception error)
        {
            // Keep the source snapshot for a retry, but never accept edits against
            // the template or allow combat under the wrong destination's policy.
            loadFailed = true;
            Plugin.Instance?.Log.Critical(error, "Cannot save regions in the destination world.");
        }
    }

    public static void Reset()
    {
        RegionIndicators.Reset();
        store = null;
        loadFailed = false;
    }

    // Queries read an immutable snapshot without I/O or entity scans.
    private static readonly CombatRegion[] NoRegions = Array.Empty<CombatRegion>();

    internal static CombatRegion[] Active => TryGetActive(out CombatRegion[] regions) ? regions : NoRegions;

    // False while the feature is off or its store is not ready; then only a load error blocks.
    private static bool TryGetActive(out CombatRegion[] regions)
    {
        regions = NoRegions;
        if (Plugin.Instance?.PluginConfig?.Enabled != true)
            return false;

        CombatRegion[] snapshot = Store?.Snapshot;
        if (snapshot == null)
            return false;

        regions = snapshot;
        return true;
    }
    private static bool BlockOnLoadError =>
        loadFailed && Plugin.Instance?.PluginConfig?.Enabled == true;

    public static bool BlocksFiring(BoundingBoxD bounds)
    {
        if (!TryGetActive(out CombatRegion[] regions))
            return BlockOnLoadError;
        foreach (var region in regions)
            if (region.Rules.Includes(RegionRules.Firing) && region.Intersects(bounds))
                return true;
        return false;
    }

    public static bool BlocksEntry(Vector3D from, Vector3D to)
    {
        if (!TryGetActive(out CombatRegion[] regions))
            return BlockOnLoadError;
        foreach (var region in regions)
            if (region.Rules.Includes(RegionRules.Incoming) && region.Entry(from, to).HasValue)
                return true;
        return false;
    }

    public static void ClipPenetration(Vector3D from, ref Vector3D to)
    {
        if (!TryGetActive(out CombatRegion[] regions))
            return;
        double first = 1;
        foreach (var region in regions)
        {
            if (!region.Rules.Includes(RegionRules.Incoming))
                continue;
            double? entry = region.Entry(from, to);
            if (entry.HasValue)
                first = Math.Min(first, entry.Value);
        }
        if (first < 1)
            to = from + (to - from) * first;
    }
}
