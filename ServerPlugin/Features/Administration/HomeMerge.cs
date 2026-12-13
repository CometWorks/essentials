using System;
using System.Collections.Generic;
using System.Linq;

namespace ServerPlugin;

/// <summary>A home the merge did not keep because its player is at their home limit.</summary>
public sealed class DroppedHome
{
    public ulong SteamId { get; set; }
    public string Name { get; set; }

    /// <summary>The player's limit when the home was dropped.</summary>
    public int Limit { get; set; }
}

/// <summary>What <see cref="HomeMerge.Apply"/> did.</summary>
public sealed class HomeMergeResult
{
    public int Changed { get; set; }
    public List<DroppedHome> Dropped { get; } = new List<DroppedHome>();
    public List<HomePlayerRecord> Touched { get; } = new List<HomePlayerRecord>();
}

/// <summary>
/// Merges homes and tombstones from Quasar into player records. A home is added or
/// updated only when it is newer than the local copy; a tombstone removes a home only
/// when it is at least as new. A player never ends up above their own limit: a home
/// that does not fit is dropped and reported, so the admin can see which central homes
/// a rank limit kept off this server. The caller saves the touched records.
/// </summary>
internal static class HomeMerge
{
    public static HomeMergeResult Apply(
        Func<ulong, HomePlayerRecord> getOrCreate,
        IEnumerable<HomeExportItem> homes,
        IEnumerable<HomeTombstone> deleted,
        Func<ulong, int> limitFor
    )
    {
        HomeMergeResult result = new HomeMergeResult();
        Dictionary<ulong, HomePlayerRecord> touched = new Dictionary<ulong, HomePlayerRecord>();

        foreach (HomeTombstone tombstone in deleted ?? Array.Empty<HomeTombstone>())
        {
            HomePlayerRecord player = getOrCreate(tombstone.SteamId);
            HomeLocation home = player.Homes.Find(candidate =>
                HomeStore.SameHomeName(candidate.Name, tombstone.Name)
            );
            if (home == null || home.UpdatedUtc > tombstone.RemovedUtc)
                continue;

            player.Homes.Remove(home);
            player.Deleted ??= new List<DeletedHome>();
            player.Deleted.RemoveAll(candidate =>
                HomeStore.SameHomeName(candidate.Name, tombstone.Name)
            );
            player.Deleted.Add(
                new DeletedHome { Name = tombstone.Name, RemovedUtc = tombstone.RemovedUtc }
            );
            touched[tombstone.SteamId] = player;
            result.Changed++;
        }

        foreach (HomeExportItem item in homes ?? Array.Empty<HomeExportItem>())
        {
            HomePlayerRecord player = getOrCreate(item.SteamId);
            DeletedHome tombstone = player.Deleted?.Find(candidate =>
                HomeStore.SameHomeName(candidate.Name, item.Name)
            );
            if (tombstone != null && tombstone.RemovedUtc >= item.UpdatedUtc)
                continue;

            HomeLocation home = player.Homes.Find(candidate =>
                HomeStore.SameHomeName(candidate.Name, item.Name)
            );
            if (home == null)
            {
                int limit = limitFor(item.SteamId);
                if (limit >= 0 && player.Homes.Count >= limit)
                {
                    result.Dropped.Add(
                        new DroppedHome
                        {
                            SteamId = item.SteamId,
                            Name = item.Name,
                            Limit = limit,
                        }
                    );
                    continue;
                }

                player.Homes.Add(
                    new HomeLocation
                    {
                        Name = item.Name,
                        X = item.X,
                        Y = item.Y,
                        Z = item.Z,
                        UpdatedUtc = item.UpdatedUtc,
                    }
                );
                result.Changed++;
            }
            else if (item.UpdatedUtc > home.UpdatedUtc)
            {
                home.X = item.X;
                home.Y = item.Y;
                home.Z = item.Z;
                home.UpdatedUtc = item.UpdatedUtc;
                result.Changed++;
            }

            player.Deleted?.RemoveAll(candidate =>
                HomeStore.SameHomeName(candidate.Name, item.Name)
            );
            touched[item.SteamId] = player;
        }

        foreach (HomePlayerRecord player in touched.Values)
        {
            int limit = limitFor(player.SteamId);
            if (limit >= 0 && player.Homes.Count > limit)
            {
                // A limit lowered after homes were saved: the oldest homes make way.
                foreach (
                    HomeLocation home in player
                        .Homes.OrderBy(candidate => candidate.UpdatedUtc)
                        .Take(player.Homes.Count - limit)
                        .ToList()
                )
                {
                    player.Homes.Remove(home);
                    result.Dropped.Add(
                        new DroppedHome
                        {
                            SteamId = player.SteamId,
                            Name = home.Name,
                            Limit = limit,
                        }
                    );
                }
            }

            result.Touched.Add(player);
        }

        return result;
    }
}
