using System;
using HarmonyLib;
using Sandbox.Game;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Weapons;
using Shared.Tools;

namespace ServerPlugin;

// The game creates collision cutouts after it has already applied grid damage and impulses.
// Suppressing only their queue entry keeps the collision response in the game's hands.
public static class VoxelDeformationPatch
{
    [ThreadStatic]
    private static int missileExplosionDepth;

    [ThreadStatic]
    private static int meteorDeformationDepth;

    [HarmonyPatch(typeof(MyMissile), "ExecuteExplosion")]
    public static class MissileExplosion
    {
        [HarmonyPrefix]
        [EnsureCode("a4ac6c9e")]
        public static void Prefix() => missileExplosionDepth++;

        // Finalizers also run if the game method throws; a stale thread-local flag would
        // otherwise affect unrelated explosions on this simulation thread.
        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            missileExplosionDepth--;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(MyExplosions), nameof(MyExplosions.AddExplosion))]
    public static class ExplosionQueue
    {
        [HarmonyPrefix]
        [EnsureCode("839dc57e")]
        public static void Prefix(ref MyExplosionInfo explosionInfo)
        {
            var config = Plugin.Instance?.PluginConfig;
            if (
                missileExplosionDepth > 0
                && config?.Enabled == true
                && config.ProtectVoxelsFromMissiles
            )
                explosionInfo.AffectVoxels = false;
        }
    }

    [HarmonyPatch(typeof(MyGridPhysics), nameof(MyGridPhysics.PerformMeteoriteDeformation))]
    public static class MeteorDeformation
    {
        [HarmonyPrefix]
        [EnsureCode("e15f6cc2")]
        public static void Prefix() => meteorDeformationDepth++;

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            meteorDeformationDepth--;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(MyGridPhysics), "EnqueueExplosion")]
    public static class GridCutoutQueue
    {
        [HarmonyPrefix]
        [EnsureCode("b53c0326")]
        public static bool Prefix()
        {
            var config = Plugin.Instance?.PluginConfig;
            if (config?.Enabled != true)
                return true;

            return meteorDeformationDepth > 0
                ? !config.ProtectVoxelsFromMeteors
                : !config.ProtectVoxelsFromGridCollisions;
        }
    }
}
