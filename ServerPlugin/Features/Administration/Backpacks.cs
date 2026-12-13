using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using ServerPlugin;
using VRage.Game.Entity;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// Per-player backpack limit. Empty bags and the oldest bags over the limit are removed after
/// 30 seconds, including bags saved with the world.
/// </summary>
internal static class BackpacksFeature
{
    private static readonly TimeSpan RemoveDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
    private static readonly Dictionary<long, List<MyInventoryBagEntity>> BagsByOwner =
        new Dictionary<long, List<MyInventoryBagEntity>>();
    private static readonly List<MyInventoryBagEntity> NewBags = new List<MyInventoryBagEntity>();
    private static readonly Queue<(MyInventoryBagEntity Bag, DateTime RemoveAt)> Removal =
        new Queue<(MyInventoryBagEntity, DateTime)>();
    private static DateTime nextCheck;

    public static void Hook()
    {
        MyEntities.OnEntityAdd += OnEntityAdded;
        NewBags.AddRange(MyEntities.GetEntities().OfType<MyInventoryBagEntity>());
    }

    public static void Unhook()
    {
        MyEntities.OnEntityAdd -= OnEntityAdded;
    }

    public static void Clear()
    {
        BagsByOwner.Clear();
        NewBags.Clear();
        Removal.Clear();
    }

    private static void OnEntityAdded(MyEntity entity)
    {
        if (entity is MyInventoryBagEntity bag)
            NewBags.Add(bag);
    }

    public static void Update()
    {
        if (DateTime.UtcNow < nextCheck)
            return;
        nextCheck = DateTime.UtcNow + CheckInterval;

        if (MySession.Static?.Ready != true)
            return;

        try
        {
            Process();
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.Warning(e, "Backpack cleanup failed");
            Clear();
        }
    }

    private static void Process()
    {
        int limit = Plugin.Instance?.PluginConfig?.BackpackLimit ?? 3;
        if (limit < 0)
        {
            Clear();
            return;
        }

        foreach (MyInventoryBagEntity bag in NewBags)
        {
            if (limit == 0)
            {
                Schedule(bag);
                continue;
            }

            if (bag.OwnerIdentityId == 0)
                continue;

            Register(bag, limit);
        }

        NewBags.Clear();

        foreach (List<MyInventoryBagEntity> bags in BagsByOwner.Values)
        {
            for (int i = bags.Count - 1; i >= 0; i--)
            {
                MyInventoryBagEntity bag = bags[i];
                if (bag.MarkedForClose || bag.Closed)
                {
                    bags.RemoveAt(i);
                    continue;
                }

                if (bag.GetInventory()?.GetItemsCount() > 0)
                    continue;

                Schedule(bag);
                bags.RemoveAt(i);
            }

            while (bags.Count > limit)
            {
                MyInventoryBagEntity bag = bags[0];
                bags.RemoveAt(0);
                Schedule(bag);
            }
        }

        while (Removal.Count > 0 && DateTime.UtcNow >= Removal.Peek().RemoveAt)
        {
            MyInventoryBagEntity bag = Removal.Dequeue().Bag;
            if (!bag.MarkedForClose && !bag.Closed)
                bag.Close();
        }
    }

    private static void Register(MyInventoryBagEntity bag, int limit)
    {
        if (!BagsByOwner.TryGetValue(bag.OwnerIdentityId, out List<MyInventoryBagEntity> bags))
        {
            bags = new List<MyInventoryBagEntity>(limit);
            BagsByOwner[bag.OwnerIdentityId] = bags;
        }

        bags.Add(bag);
    }

    private static void Schedule(MyInventoryBagEntity bag)
    {
        if (bag != null && !bag.MarkedForClose && !bag.Closed)
            Removal.Enqueue((bag, DateTime.UtcNow + RemoveDelay));
    }
}
