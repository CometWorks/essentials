using HarmonyLib;
using Sandbox.Game.World;
using Shared.Tools;

namespace ServerPlugin.Features.World;

/// <summary>The session hooks that load and save a world's combat regions.</summary>
public static class RegionWorldPatches
{
    /// <summary>Loads the world's regions before the session starts its components.</summary>
    [HarmonyPatch(typeof(MySession), nameof(MySession.BeforeStartComponents))]
    public static class WorldStarting
    {
        /// <summary>Harmony prefix of MySession.BeforeStartComponents.</summary>
        [HarmonyPrefix]
        [EnsureCode("90a2c2f9")]
        public static void Prefix(MySession __instance) => RegionRuntime.OnWorldStarting(__instance);
    }

    /// <summary>Moves the regions file along when the world is saved under another name.</summary>
    [HarmonyPatch(typeof(MySession), nameof(MySession.SaveDataComponents))]
    public static class WorldSaving
    {
        /// <summary>Harmony prefix of MySession.SaveDataComponents.</summary>
        [HarmonyPrefix]
        [EnsureCode("153366bd")]
        public static void Prefix(MySession __instance) => RegionRuntime.OnWorldSaving(__instance);
    }
}
