using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml.Serialization;
using PluginSdk.Clustering;
using Sandbox.ModAPI;
using ServerPlugin.Features.Support;
using Shared.Tools;
using VRage.FileSystem;
using VRageMath;

namespace ServerPlugin;

// Homes by Steam id, through an IHomeStore. A plain server keeps them all in one file of its own.
// On a cluster a player's homes go wherever the player goes: one record per player in the
// cluster's shared storage, read on every use. That storage can be a network mount, where a file
// call takes round trips and a link loss blocks it until the mount times out, so on a cluster the
// records are read and written on a worker and the answer comes back on the game thread (SE-2279).
// A cluster without shared storage has no homes.
internal static class HomeStore
{
    public const string NoStorage =
        "Homes need the cluster's shared storage, which this server doesn't have.";

    // Retries of a write that lost a race with another process writing the same record
    private const int Attempts = 5;

    private static IHomeStore store;

    // The store, or null in a cluster without shared storage; may create the shared folder
    private static IHomeStore Store()
    {
        if (store != null)
            return store;
        if (!PluginCluster.IsClusterProcess)
            return store = new LocalHomeStore();
        // A cluster on several hosts has a storage service, reached through the Plugin SDK's shared
        // store (contract 1.2). A cluster without it keeps the shared directory, as before.
        if (EssentialsCluster.StorageService)
#if PLUGIN_SDK_1_2
            return store = ServiceHomeStore.Create();
#else
            return EssentialsCluster.NoStoreForTheService();
#endif
        return EssentialsCluster.SharedDirectory() is string shared
            ? store = new SharedHomeStore(System.IO.Path.Combine(shared, "homes"))
            : null;
    }

    // Runs work on a worker in a cluster and in place on a plain server, then then on the game
    // thread. Work gets the store, null in a cluster without shared storage.
    private static void Io<T>(Func<IHomeStore, Task<T>> work, Action<T, string> then)
    {
        Task<T> task;
        if (!PluginCluster.IsClusterProcess)
        {
            try
            {
                task = work(Store());
            }
            catch (Exception exception)
            {
                task = Task.FromException<T>(exception);
            }
        }
        else
            task = Task.Run(() => Store() is IHomeStore shared ? work(shared) : null);

        if (task.IsCompleted)
            Deliver(task, then);
        else
            _ = task.ContinueWith(
                done => MyAPIGateway.Utilities.InvokeOnGameThread(() => Deliver(done, then)),
                TaskScheduler.Default
            );
    }

    private static void Deliver<T>(Task<T> task, Action<T, string> then)
    {
        if (task.Status == TaskStatus.RanToCompletion)
        {
            then(task.Result, EssentialsCluster.NoSharedStorage ? NoStorage : null);
            return;
        }
        if (EssentialsCluster.NoSharedStorage)
        {
            then(default, NoStorage);
            return;
        }
        Plugin.Instance?.Log.Warning(task.Exception?.GetBaseException(), "Homes storage failed");
        then(default, "Homes are not available right now, try again in a moment.");
    }

    // Reads the player's record, changes it and writes it back over the version it read. The
    // change returns null to write, or why not; Changed's text is the answer.
    private static async Task<string> Change(
        IHomeStore homes,
        ulong steamId,
        Func<HomePlayerRecord, string> change
    )
    {
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            var (record, version) = await homes.Read(steamId);
            record ??= new HomePlayerRecord { SteamId = steamId };
            string why = change(record);
            if (why != null)
                return why;
            if (await homes.Replace(record, version))
                return null;
        }
        return "Homes are busy, try again in a moment.";
    }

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
            homes =>
                Change(
                    homes,
                    steamId,
                    player =>
                    {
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
                                UpdatedUtc = DateTime.UtcNow,
                            }
                        );
                        player.Deleted?.RemoveAll(home => SameHomeName(home.Name, name));
                        return null;
                    }
                ),
            (error, unavailable) => done(unavailable ?? error)
        );
    }

    private const string Missing = "The stated home does not exist.";

    /// <summary>Removes a home; done gets whether it was there, or why not, on the game thread</summary>
    public static void Remove(ulong steamId, string name, Action<bool, string> done)
    {
        name = NormalizeName(name);
        Io(
            homes =>
                Change(
                    homes,
                    steamId,
                    player =>
                    {
                        if (player.Homes.RemoveAll(home => SameHomeName(home.Name, name)) == 0)
                            return Missing;
                        player.Deleted ??= new List<DeletedHome>();
                        player.Deleted.RemoveAll(home => SameHomeName(home.Name, name));
                        player.Deleted.Add(
                            new DeletedHome { Name = name, RemovedUtc = DateTime.UtcNow }
                        );
                        return null;
                    }
                ),
            (error, unavailable) =>
                done(
                    error == null && unavailable == null,
                    unavailable ?? (error == Missing ? null : error)
                )
        );
    }

    /// <summary>The player's home names, sorted, or why not, on the game thread</summary>
    public static void List(ulong steamId, Action<IReadOnlyList<string>, string> done)
    {
        Io(
            async homes =>
                (await homes.Read(steamId))
                    .Record?.Homes.Select(home => home.Name)
                    .OrderBy(name => name)
                    .ToList()
                ?? new List<string>(),
            (names, unavailable) => done(names ?? new List<string>(), unavailable)
        );
    }

    /// <summary>The player's homes with their positions, or why not, on the game thread</summary>
    public static void ListWithPositions(
        ulong steamId,
        Action<IReadOnlyList<(string Name, Vector3D Position)>, string> done
    )
    {
        Io(
            async homes =>
            {
                HomePlayerRecord record = (await homes.Read(steamId)).Record;
                if (record == null)
                    return new List<(string, Vector3D)>();
                return record
                    .Homes.Select(home => (
                        home.Name,
                        new Vector3D(home.X, home.Y, home.Z)
                    ))
                    .OrderBy(home => home.Item1)
                    .ToList();
            },
            (homes, unavailable) =>
                done(homes ?? new List<(string, Vector3D)>(), unavailable)
        );
    }

    /// <summary>Where a home is, null when there is no such home, or why not, on the game thread</summary>
    public static void Get(ulong steamId, string name, Action<Vector3D?, string> done)
    {
        name = NormalizeName(name);
        Io(
            async homes =>
            {
                var home = (await homes.Read(steamId)).Record?.Homes.FirstOrDefault(candidate =>
                    SameHomeName(candidate.Name, name)
                );
                return home == null ? (Vector3D?)null : new Vector3D(home.X, home.Y, home.Z);
            },
            done
        );
    }

    /// <summary>
    /// The central Quasar sync and backup are a plain-server feature. In a cluster the homes
    /// already live in the cluster's shared storage, so there is nothing to synchronise.
    /// </summary>
    public static bool SupportsCentralSync => !PluginCluster.IsClusterProcess;

    /// <summary>Every home and tombstone of a plain server, for Quasar's central store.</summary>
    public static HomeExport ExportAll() =>
        Store() is LocalHomeStore local ? local.ExportAll() : new HomeExport();

    /// <summary>Merges homes and tombstones into a plain server's store.</summary>
    public static HomeMergeResult ImportAll(
        IEnumerable<HomeExportItem> homes,
        IEnumerable<HomeTombstone> deleted,
        Func<ulong, int> limitFor
    ) => Store() is LocalHomeStore local
        ? local.ImportAll(homes, deleted, limitFor)
        : new HomeMergeResult();

    private static string NormalizeName(string name) => name?.Trim();

    internal static bool SameHomeName(string left, string right) =>
        string.Equals(left, right, StringComparison.InvariantCultureIgnoreCase);
}

/// <summary>
/// Where Essentials keeps homes, one record per player. Called on a worker in a cluster, in place on
/// a plain server. The files are the first backends; a storage service is another one.
/// </summary>
internal interface IHomeStore
{
    /// <summary>The player's record, null when there is none, and its version</summary>
    Task<(HomePlayerRecord Record, string Version)> Read(ulong steamId);

    /// <summary>Writes the record if the stored one still has this version; false when it changed</summary>
    Task<bool> Replace(HomePlayerRecord record, string version);
}

/// <summary>
/// homes/steamid.xml in the cluster's shared storage. The version is a hash of the file. A player
/// is on one node at a time, so the compare and the write take no lock: two writes of the same
/// player's homes at the same moment can still lose one.
/// </summary>
internal sealed class SharedHomeStore : IHomeStore
{
    private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(HomePlayerRecord));
    private readonly string folder;

    public SharedHomeStore(string folder) => this.folder = folder;

    private string PathOf(ulong steamId) => System.IO.Path.Combine(folder, steamId + ".xml");

    private static byte[] Bytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string Hash(byte[] bytes)
    {
        if (bytes == null)
            return null;
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(bytes);
            var text = new System.Text.StringBuilder(hash.Length * 2);
            foreach (byte value in hash)
                text.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            return text.ToString();
        }
    }

    public Task<(HomePlayerRecord Record, string Version)> Read(ulong steamId)
    {
        byte[] bytes = Bytes(PathOf(steamId));
        if (bytes == null)
            return Task.FromResult<(HomePlayerRecord, string)>((null, null));
        HomePlayerRecord player;
        using (MemoryStream stream = new MemoryStream(bytes, false))
            player = (HomePlayerRecord)SafeXml.Deserialize(Serializer, stream);
        player.Homes ??= new List<HomeLocation>();
        return Task.FromResult((player, Hash(bytes)));
    }

    public Task<bool> Replace(HomePlayerRecord record, string version)
    {
        string path = PathOf(record.SteamId);
        if (Hash(Bytes(path)) != version)
            return Task.FromResult(false);
        // Written under a temporary name and renamed into place: a node reading it never sees half a file
        Directory.CreateDirectory(folder);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (Stream stream = File.Create(temporary))
                Serializer.Serialize(stream, record);
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        return Task.FromResult(true);
    }
}

/// <summary>A plain server's homes: one file of all players, kept in memory; game thread only</summary>
internal sealed class LocalHomeStore : IHomeStore
{
    private HomeStoreData data;

    private static string Path => PluginPaths.HomesFile;

    private HomeStoreData Data()
    {
        if (data != null)
            return data;
        try
        {
            if (File.Exists(Path))
            {
                XmlSerializer serializer = new XmlSerializer(typeof(HomeStoreData));
                using Stream stream = File.OpenRead(Path);
                data = (HomeStoreData)SafeXml.Deserialize(serializer, stream);
                data.Players ??= new List<HomePlayerRecord>();
                foreach (HomePlayerRecord player in data.Players)
                    player.Homes ??= new List<HomeLocation>();
                return data;
            }
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Failed to load home store: {0}", Path);
        }

        return data = new HomeStoreData();
    }

    // One process and one thread: the records are the version
    public Task<(HomePlayerRecord Record, string Version)> Read(ulong steamId) =>
        Task.FromResult<(HomePlayerRecord, string)>(
            (Data().Players.FirstOrDefault(player => player.SteamId == steamId), null)
        );

    public Task<bool> Replace(HomePlayerRecord record, string version)
    {
        var players = Data().Players;
        int index = players.FindIndex(player => player.SteamId == record.SteamId);
        if (index < 0)
            players.Add(record);
        else
            players[index] = record;
        Save();
        return Task.FromResult(true);
    }

    internal HomeExport ExportAll()
    {
        HomeExport export = new HomeExport();
        foreach (HomePlayerRecord player in Data().Players)
        {
            foreach (HomeLocation home in player.Homes ?? new List<HomeLocation>())
            {
                export.Homes.Add(
                    new HomeExportItem
                    {
                        SteamId = player.SteamId,
                        Name = home.Name,
                        X = home.X,
                        Y = home.Y,
                        Z = home.Z,
                        UpdatedUtc = home.UpdatedUtc,
                    }
                );
            }

            foreach (DeletedHome deleted in player.Deleted ?? new List<DeletedHome>())
            {
                export.Deleted.Add(
                    new HomeTombstone
                    {
                        SteamId = player.SteamId,
                        Name = deleted.Name,
                        RemovedUtc = deleted.RemovedUtc,
                    }
                );
            }
        }

        return export;
    }

    internal HomeMergeResult ImportAll(
        IEnumerable<HomeExportItem> homes,
        IEnumerable<HomeTombstone> deleted,
        Func<ulong, int> limitFor
    )
    {
        HomeStoreData records = Data();
        HomeMergeResult result = HomeMerge.Apply(
            steamId =>
            {
                HomePlayerRecord player = records.Players.Find(candidate =>
                    candidate.SteamId == steamId
                );
                if (player == null)
                {
                    player = new HomePlayerRecord { SteamId = steamId };
                    records.Players.Add(player);
                }

                return player;
            },
            homes,
            deleted,
            limitFor
        );
        if (result.Changed != 0)
            Save();
        return result;
    }

    private void Save()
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

    public List<DeletedHome> Deleted { get; set; } = new List<DeletedHome>();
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

    [XmlAttribute]
    public DateTime UpdatedUtc { get; set; }
}

public sealed class DeletedHome
{
    [XmlAttribute]
    public string Name { get; set; }

    [XmlAttribute]
    public DateTime RemovedUtc { get; set; }
}

/// <summary>Homes and tombstones as the companion exchanges them with Quasar.</summary>
public sealed class HomeExport
{
    public List<HomeExportItem> Homes { get; set; } = new List<HomeExportItem>();
    public List<HomeTombstone> Deleted { get; set; } = new List<HomeTombstone>();
}

public sealed class HomeExportItem
{
    public ulong SteamId { get; set; }
    public string Name { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

public sealed class HomeTombstone
{
    public ulong SteamId { get; set; }
    public string Name { get; set; }
    public DateTime RemovedUtc { get; set; }
}
