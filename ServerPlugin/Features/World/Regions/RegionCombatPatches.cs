using HarmonyLib;
using Sandbox;
using Sandbox.Engine.Physics;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Weapons;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Game.ObjectBuilders.Components;
using Shared.Tools;
using VRageMath;

namespace ServerPlugin.Features.World;

public static class RegionCombatPatches
{
    [HarmonyPatch(
        typeof(MySessionComponentSafeZones),
        nameof(MySessionComponentSafeZones.IsActionAllowed),
        typeof(MyEntity),
        typeof(MySafeZoneAction),
        typeof(long),
        typeof(ulong)
    )]
    public static class EntityAction
    {
        [HarmonyPostfix]
        [EnsureCode("6811d65f")]
        public static void Postfix(MyEntity entity, MySafeZoneAction action, ref bool __result)
        {
            if (
                __result
                && action.Includes(MySafeZoneAction.Shooting)
                && entity?.PositionComp != null
            )
                __result = !RegionRuntime.BlocksFiring(entity.PositionComp.WorldAABB);
        }
    }

    [HarmonyPatch(
        typeof(MySessionComponentSafeZones),
        nameof(MySessionComponentSafeZones.IsActionAllowed),
        typeof(BoundingBoxD),
        typeof(MySafeZoneAction),
        typeof(long),
        typeof(ulong)
    )]
    public static class BoundsAction
    {
        [HarmonyPostfix]
        [EnsureCode("e74d4604")]
        public static void Postfix(BoundingBoxD aabb, MySafeZoneAction action, ref bool __result)
        {
            if (__result && action.Includes(MySafeZoneAction.Shooting))
                __result = !RegionRuntime.BlocksFiring(aabb);
        }
    }

    // Also check at discharge: a held trigger or a delayed launcher can move after CanShoot.
    [HarmonyPatch(
        typeof(MyGunBase),
        nameof(MyGunBase.Shoot),
        typeof(Vector3D),
        typeof(Vector3),
        typeof(Vector3),
        typeof(MyEntity),
        typeof(uint?),
        typeof(bool)
    )]
    public static class Discharge
    {
        [HarmonyPrefix]
        [EnsureCode("d25eb732")]
        public static bool Prefix(MyGunBase __instance, Vector3D initialPosition, MyEntity owner)
        {
            // For several fixed guns User.Weapon is the entire grid. The user itself is the block.
            var user = __instance.User;
            MyEntity source = user as MyCubeBlock;
            source ??= user?.Owner as MyCharacter;
            source ??= owner as MyCharacter;
            source ??= user?.Weapon;
            return !RegionRuntime.BlocksFiring(
                source?.PositionComp?.WorldAABB
                    ?? new BoundingBoxD(initialPosition, initialPosition)
            );
        }
    }

    // Vanilla shifts rounds forward at spawn. Include the muzzle-to-spawn segment so a
    // launcher immediately outside a border cannot place ammunition on the protected side.
    // The second hash is the method as the cluster plugin (0.4.x) changes it: it only caps the
    // range, after the origin this reads is set.
    [HarmonyPatch(typeof(MyProjectile), nameof(MyProjectile.Start))]
    public static class BulletSpawn
    {
        [HarmonyPostfix]
        [EnsureCode("d397dff5|cf8bdfeb")]
        public static void Postfix(ref MyProjectile __instance, Vector3D origin)
        {
            if (RegionRuntime.BlocksEntry(origin, __instance.Origin))
                __instance.Remove();
        }
    }

    [HarmonyPatch(typeof(MyMissile), nameof(MyMissile.GetSpawnPoint))]
    public static class MissileSpawn
    {
        [HarmonyPostfix]
        [EnsureCode("36434182")]
        public static void Postfix(Vector3D position, ref Vector3D __result)
        {
            if (RegionRuntime.BlocksEntry(position, __result))
                __result = position;
        }
    }

    [HarmonyPatch(typeof(MyProjectile), "IsThereAnyPossibleHit")]
    public static class BulletBroadphase
    {
        [HarmonyPostfix]
        [EnsureCode("b3ce0b45")]
        public static void Postfix(ref LineD line, ref bool __result)
        {
            if (!__result)
                __result = RegionRuntime.BlocksEntry(line.From, line.To);
        }
    }

    [HarmonyPatch(typeof(MyProjectile), "GetHitEntityAndPosition")]
    public static class BulletCollision
    {
        [HarmonyPostfix]
        [EnsureCode("d894e6fc")]
        public static void Postfix(
            ref MyProjectile __instance,
            LineD line,
            MyHitInfo hitInfoRet,
            ref bool __result
        )
        {
            // Vanilla casts ahead several frames. Stop at its nearer physical hit, including
            // for a narrow zone the line would otherwise pass all the way through in one cast.
            if (!RegionRuntime.BlocksEntry(line.From, __result ? hitInfoRet.Position : line.To))
                return;
            __instance.Remove();
            __result = false;
        }
    }

    [HarmonyPatch(typeof(MyMissile), nameof(MyMissile.UpdateAfterSimulation))]
    public static class MissileMovement
    {
        [HarmonyPrefix]
        [EnsureCode("86b93471")]
        public static bool Prefix(
            MyMissile __instance,
            Vector3D ___m_previousPosition,
            MyEntity ___m_collidedEntity
        )
        {
            if (
                ___m_collidedEntity != null
                || !RegionRuntime.BlocksEntry(
                    ___m_previousPosition,
                    __instance.PositionComp.GetPosition()
                )
            )
                return true;
            RemoveMissile(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(MyMissile), "OnContactStart")]
    public static class MissileContact
    {
        [HarmonyPrefix]
        [EnsureCode("e974e9a9")]
        public static bool Prefix(
            MyMissile __instance,
            ref MyPhysics.MyContactPointEvent value,
            Vector3D ___m_previousPosition,
            MyEntity ___m_collidedEntity
        )
        {
            if (
                ___m_collidedEntity != null
                || !RegionRuntime.BlocksEntry(___m_previousPosition, value.Position)
            )
                return true;
            // Havok owns this callback. Never remove a physics entity until back on the game thread.
            ScheduleRemoval(__instance, __instance.EntityId);
            return false;
        }
    }

    // Railgun slugs trace the remaining travel in the impact tick from the contact
    // point. Keep any nearer exterior blocks in that trace and clip it at the shield.
    [HarmonyPatch]
    public static class MissilePenetration
    {
        [HarmonyTargetMethods]
        public static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(MyMissile), "HitGrid");
            yield return AccessTools.DeclaredMethod(typeof(MyMissile), "HitMultipleGrids");
            yield return AccessTools.DeclaredMethod(typeof(MyMissile), "HitRicochet");
        }

        [HarmonyPrefix]
        [EnsureCode("305103be|5bf03ea9|c9f83249")]
        public static void Prefix(Vector3D? ___m_collisionPoint, ref Vector3D nextPosition)
        {
            if (___m_collisionPoint.HasValue)
                RegionRuntime.ClipPenetration(___m_collisionPoint.Value, ref nextPosition);
        }
    }

    private static void ScheduleRemoval(MyMissile missile, long id) =>
        MySandboxGame.Static.Invoke(
            () =>
            {
                if (missile.EntityId == id)
                    RemoveMissile(missile);
            },
            "Essentials region missile interception"
        );

    private static void RemoveMissile(MyMissile missile)
    {
        if (missile.MarkedForClose || !missile.InScene)
            return;
        // On the supported server build this also sends the launcher removal event to clients.
        missile.MarkForDestroy();
    }
}
