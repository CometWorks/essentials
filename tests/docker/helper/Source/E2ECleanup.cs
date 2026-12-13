using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Game.Entities;
using Sandbox.Game.GameSystems.BankingAndCurrency;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using VRage.Game.Entity;
using VRageMath;

namespace E2EHelper;

/// <summary>
/// Safe zones the helper makes, and the removal of everything it made or found. Identities can
/// be removed: MyPlayerCollection.RemoveIdentity exists and also drops the bank account of the
/// identity, so nothing the helper creates outlives "clear".
/// </summary>
internal static class E2ECleanup
{
    public static JsonObject CreateSafeZone(string name, Vector3D position, double radius)
    {
        E2EWorld.RequireSession();
        if (string.IsNullOrWhiteSpace(name))
            throw new E2EFailure("the safe zone needs a name");
        if (radius < MySafeZone.MIN_RADIUS || radius > MySafeZone.MAX_RADIUS)
            throw new E2EFailure("the radius must be between 10 and 500");
        if (MyEntities.EntityExists(name))
            throw new E2EFailure("an entity named " + name + " exists");

        // The game's own factory for safe zones (admin screen and safe zone block): a sphere that
        // is enabled, with an empty whitelist, so every player and grid is subject to it.
        MyEntity zone =
            MySessionComponentSafeZones.CrateSafeZone(
                MatrixD.CreateWorld(position),
                MySafeZoneShape.Sphere,
                MySafeZoneAccess.Whitelist,
                null,
                null,
                (float)radius,
                enable: true,
                name: name
            ) ?? throw new E2EFailure("the game did not create the safe zone");
        E2EState.SafeZones.Add(zone.EntityId);
        return JsonObject
            .Ok()
            .Int("entityId", zone.EntityId)
            .Str("name", name)
            .Vec("position", position)
            .Dbl("radius", radius)
            .Bool("enabled", true);
    }

    public static JsonObject DumpSafeZones()
    {
        E2EWorld.RequireSession();
        IEnumerable<JsonObject> rows = MySessionComponentSafeZones
            .SafeZones.OrderBy(zone => zone.EntityId)
            .Select(DescribeSafeZone);
        return JsonObject.Ok().Objects("safezones", rows);
    }

    // A sphere reports its radius. A box has no radius: it reports half of its longest edge.
    private static JsonObject DescribeSafeZone(MySafeZone zone)
    {
        double radius =
            zone.Shape == MySafeZoneShape.Sphere
                ? zone.Radius
                : Math.Max(zone.Size.X, Math.Max(zone.Size.Y, zone.Size.Z)) / 2.0;
        return new JsonObject()
            .Int("entityId", zone.EntityId)
            .Str("name", zone.DisplayName)
            .Vec("position", zone.PositionComp.GetPosition())
            .Dbl("radius", radius)
            .Bool("enabled", zone.Enabled)
            .Str("shape", zone.Shape.ToString());
    }

    public static JsonObject Clear()
    {
        E2EWorld.RequireSession();
        int grids = CloseAll(E2EGrids.LiveGrids());
        int floating = CloseAll(LiveOf<MyFloatingObject>()) + CloseAll(LiveOf<MyInventoryBagEntity>());
        int zones = RemoveSafeZones();
        int accounts = 0;
        int factions = RemoveFactions(ref accounts);
        int identities = RemoveIdentities(ref accounts);
        return JsonObject
            .Ok()
            .Int("removedGrids", grids)
            .Int("removedOther", floating + zones + factions + identities)
            .Int("removedFloating", floating)
            .Int("removedSafeZones", zones)
            .Int("removedFactions", factions)
            .Int("removedIdentities", identities)
            .Int("removedAccounts", accounts);
    }

    /// <summary>"clear", then drops whatever bookkeeping it could not act on.</summary>
    public static JsonObject Reset()
    {
        JsonObject cleared = Clear();
        return cleared.Int("forgotten", E2EState.Forget());
    }

    private static List<T> LiveOf<T>()
        where T : MyEntity =>
        MyEntities.GetEntities().OfType<T>().Where(e => !e.MarkedForClose && !e.Closed).ToList();

    private static int CloseAll<T>(List<T> entities)
        where T : MyEntity
    {
        foreach (T entity in entities)
            entity.Close();
        return entities.Count;
    }

    private static int RemoveSafeZones()
    {
        int count = 0;
        foreach (long id in E2EState.SafeZones.ToList())
        {
            E2EState.SafeZones.Remove(id);
            if (!MyEntities.TryGetEntityById(id, out MyEntity zone) || zone.MarkedForClose)
                continue;
            zone.Close();
            count++;
        }

        return count;
    }

    private static int RemoveFactions(ref int accounts)
    {
        int count = 0;
        foreach (long id in E2EState.Factions.ToList())
        {
            E2EState.Factions.Remove(id);
            if (MySession.Static.Factions.TryGetFactionById(id) is not MyFaction faction)
                continue;
            if (RemoveFaction(faction, ref accounts))
                count++;
        }

        return count;
    }

    // The game removes the account of a removed faction itself. It keeps the player to faction
    // mapping of the members, so that is cleared here.
    private static bool RemoveFaction(MyFaction faction, ref int accounts)
    {
        long id = faction.FactionId;
        List<long> members = faction.Members.Keys.ToList();
        if (HasAccount(id))
            accounts++;
        MyFactionCollection.RemoveFaction(id);
        foreach (long member in members)
            MySession.Static.Factions.ClearPlayersFactionMapping(member);
        MyBankingSystem.Static?.RemoveAccount(id);
        bool gone = MySession.Static.Factions.TryGetFactionById(id) == null;
        if (!gone)
            E2EPlugin.Log.Warning("clear could not remove the faction " + faction.Tag);
        return gone;
    }

    private static int RemoveIdentities(ref int accounts)
    {
        int count = 0;
        foreach (long id in E2EState.Identities.ToList())
        {
            E2EState.Identities.Remove(id);
            if (!MySession.Static.Players.HasIdentity(id))
                continue;
            if (HasAccount(id))
                accounts++;
            MySession.Static.Factions.GetPlayerFaction(id)?.KickMember(id);
            MySession.Static.Players.RemoveIdentity(id);
            if (!MySession.Static.Players.HasIdentity(id))
                count++;
        }

        return count;
    }

    private static bool HasAccount(long ownerId) =>
        MyBankingSystem.Static != null
        && MyBankingSystem.Static.TryGetAccountInfo(ownerId, out MyAccountInfo _);
}
