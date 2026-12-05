using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Serialization;
using PluginSdk.Clustering;
using Sandbox.ModAPI;
using VRage.FileSystem;
using VRageMath;

namespace ServerPlugin;

// Homes by Steam id. A plain server keeps them all in one file of its own. On a cluster a
// player's homes go wherever the player goes: one file per player in the cluster's shared
// storage, read on every use. A player is on one node at a time, so each file has one writer.
// That storage can be a network mount, where a file call takes round trips and a link loss blocks
// it until the mount times out, so on a cluster the files are read and written on a worker and the
// answer comes back on the game thread (SE-2279). A cluster without shared storage has no homes.
internal static class HomeStore
{
    private static readonly object Sync = new object();
    private static HomeStoreData data;

    public const string NoStorage =
        "Homes need the cluster's shared storage, which this server doesn't have.";

    private static string Path =>
        System.IO.Path.Combine(MyFileSystem.UserDataPath, "Essentials.Homes.xml");

    // Null on a plain server and in a cluster without shared storage
    private static string SharedDirectory =>
        EssentialsCluster.SharedDirectory() is string shared
            ? System.IO.Path.Combine(shared, "homes")
            : null;

    // Runs work on a worker in a cluster and in place on a plain server, then then on the game thread
    private static void Io<T>(Func<T> work, Action<T> then)
    {
        if (!PluginCluster.IsClusterProcess)
        {
            then(work());
            return;
        }
        Task.Run(work)
            .ContinueWith(task =>
                MyAPIGateway.Utilities.InvokeOnGameThread(() =>
                {
                    if (task.Status == TaskStatus.RanToCompletion)
                    {
                        then(task.Result);
                        return;
                    }
                    Plugin.Instance?.Log.Warning(
                        task.Exception?.GetBaseException(),
                        "Homes storage failed"
                    );
                    then(default);
                })
            );
    }

    // Null when the cluster has no shared storage: the caller answers NoStorage
    private static bool Available => !EssentialsCluster.NoSharedStorage;

    /// <summary>Adds a home; done gets null, or why not, on the game thread</summary>
    public static void Add(
        ulong steamId,
        string name,
        Vector3D position,
        int maxHomes,
        Action<string> done
    )
    {
        name = NormalizeName(name);
        if (string.IsNullOrWhiteSpace(name))
        {
            done("Usage: !ess home add <name>");
            return;
        }

        Io(
            () =>
            {
                lock (Sync)
                {
                    if (PluginCluster.IsClusterProcess && SharedDirectory == null)
                        return NoStorage;
                    HomePlayerRecord player = GetOrCreatePlayer(steamId);
                    if (player.Homes.Any(home => SameHomeName(home.Name, name)))
                        return $"Home '{name}' already exists.";

                    if (maxHomes >= 0 && player.Homes.Count >= maxHomes)
                        return $"You have the maximum amount of homes ({maxHomes}).";

                    player.Homes.Add(
                        new HomeLocation
                        {
                            Name = name,
                            X = position.X,
                            Y = position.Y,
                            Z = position.Z,
                        }
                    );

                    Save(player);
                    return null;
                }
            },
            error => done(error ?? (Available ? null : NoStorage))
        );
    }

    /// <summary>Removes a home; done gets whether it was there, or NoStorage, on the game thread</summary>
    public static void Remove(ulong steamId, string name, Action<bool, string> done)
    {
        name = NormalizeName(name);
        Io(
            () =>
            {
                lock (Sync)
                {
                    HomePlayerRecord player = FindPlayer(steamId);
                    HomeLocation home = player?.Homes.FirstOrDefault(candidate =>
                        SameHomeName(candidate.Name, name)
                    );
                    if (home == null)
                        return false;

                    player.Homes.Remove(home);
                    Save(player);
                    return true;
                }
            },
            removed => done(removed, Available ? null : NoStorage)
        );
    }

    /// <summary>The player's home names, sorted, or NoStorage, on the game thread</summary>
    public static void List(ulong steamId, Action<IReadOnlyList<string>, string> done)
    {
        Io(
            () =>
            {
                lock (Sync)
                {
                    HomePlayerRecord player = FindPlayer(steamId);
                    return player?.Homes.Select(home => home.Name).OrderBy(name => name).ToList()
                        ?? new List<string>();
                }
            },
            homes => done(homes ?? new List<string>(), Available ? null : NoStorage)
        );
    }

    /// <summary>Where a home is, null when there is no such home, or NoStorage, on the game thread</summary>
    public static void Get(ulong steamId, string name, Action<Vector3D?, string> done)
    {
        name = NormalizeName(name);
        Io(
            () =>
            {
                lock (Sync)
                {
                    HomeLocation home = FindPlayer(steamId)
                        ?.Homes.FirstOrDefault(candidate => SameHomeName(candidate.Name, name));
                    return home == null ? (Vector3D?)null : new Vector3D(home.X, home.Y, home.Z);
                }
            },
            position => done(position, Available ? null : NoStorage)
        );
    }

    private static HomePlayerRecord GetOrCreatePlayer(ulong steamId)
    {
        HomePlayerRecord player = FindPlayer(steamId);
        if (player != null)
            return player;

        player = new HomePlayerRecord { SteamId = steamId };
        if (!PluginCluster.IsClusterProcess)
            data.Players.Add(player);
        return player;
    }

    private static HomePlayerRecord FindPlayer(ulong steamId)
    {
        if (PluginCluster.IsClusterProcess)
            return SharedDirectory is string shared ? LoadShared(shared, steamId) : null;

        EnsureLoaded();
        return data.Players.FirstOrDefault(player => player.SteamId == steamId);
    }

    private static string SharedPath(string shared, ulong steamId) =>
        System.IO.Path.Combine(shared, steamId + ".xml");

    private static HomePlayerRecord LoadShared(string shared, ulong steamId)
    {
        string path = SharedPath(shared, steamId);
        try
        {
            if (!File.Exists(path))
                return null;

            XmlSerializer serializer = new XmlSerializer(typeof(HomePlayerRecord));
            using Stream stream = File.OpenRead(path);
            HomePlayerRecord player = (HomePlayerRecord)serializer.Deserialize(stream);
            player.Homes ??= new List<HomeLocation>();
            return player;
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Failed to load homes: {0}", path);
            return null;
        }
    }

    private static void EnsureLoaded()
    {
        if (data != null)
            return;

        try
        {
            if (File.Exists(Path))
            {
                XmlSerializer serializer = new XmlSerializer(typeof(HomeStoreData));
                using Stream stream = File.OpenRead(Path);
                data = (HomeStoreData)serializer.Deserialize(stream);
                data.Players ??= new List<HomePlayerRecord>();
                foreach (HomePlayerRecord player in data.Players)
                    player.Homes ??= new List<HomeLocation>();
                return;
            }
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Failed to load home store: {0}", Path);
        }

        data = new HomeStoreData();
    }

    private static void Save(HomePlayerRecord player)
    {
        if (!PluginCluster.IsClusterProcess)
            Save();
        else if (SharedDirectory is string shared)
            SaveShared(shared, player);
    }

    // Written under a temporary name and renamed into place: a node reading it never sees half a file
    private static void SaveShared(string shared, HomePlayerRecord player)
    {
        string path = SharedPath(shared, player.SteamId);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(shared);
            XmlSerializer serializer = new XmlSerializer(typeof(HomePlayerRecord));
            using (Stream stream = File.Create(temporary))
                serializer.Serialize(stream, player);
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Failed to save homes: {0}", path);
            try
            {
                File.Delete(temporary);
            }
            catch (IOException) { }
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            XmlSerializer serializer = new XmlSerializer(typeof(HomeStoreData));
            using Stream stream = File.Create(Path);
            serializer.Serialize(stream, data);
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Failed to save home store: {0}", Path);
        }
    }

    private static string NormalizeName(string name) => name?.Trim();

    private static bool SameHomeName(string left, string right) =>
        string.Equals(left, right, StringComparison.InvariantCultureIgnoreCase);
}

[XmlRoot("Homes")]
public sealed class HomeStoreData
{
    public List<HomePlayerRecord> Players { get; set; } = new List<HomePlayerRecord>();
}

[XmlRoot("Player")]
public sealed class HomePlayerRecord
{
    [XmlAttribute]
    public ulong SteamId { get; set; }

    public List<HomeLocation> Homes { get; set; } = new List<HomeLocation>();
}

public sealed class HomeLocation
{
    [XmlAttribute]
    public string Name { get; set; }

    [XmlAttribute]
    public double X { get; set; }

    [XmlAttribute]
    public double Y { get; set; }

    [XmlAttribute]
    public double Z { get; set; }
}
