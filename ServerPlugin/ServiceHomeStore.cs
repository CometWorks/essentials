#if PLUGIN_SDK_1_2
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Xml.Serialization;
using PluginSdk.Storage;

namespace ServerPlugin;

/// <summary>
/// homes/steamid.xml in the cluster's storage service, through the Plugin SDK's shared store
/// (contract 1.2, SE-2282): the same record on every node of every host, in the same file a cluster
/// on one host keeps in its shared directory. A replace is a compare-and-set on the store's version.
/// Each call costs a far node one round trip, and an unreachable storage throws instead of blocking.
/// </summary>
internal sealed class ServiceHomeStore : IHomeStore
{
    private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(HomePlayerRecord));
    private readonly SharedStore store;

    private ServiceHomeStore(SharedStore store) => this.store = store;

    public static IHomeStore Create() => new ServiceHomeStore(EssentialsCluster.SharedStore());

    private static string KeyOf(ulong steamId) => "homes/" + steamId + ".xml";

    public async Task<(HomePlayerRecord Record, string Version)> Read(ulong steamId)
    {
        var read = await store.GetAsync(KeyOf(steamId)).ConfigureAwait(false);
        if (read.Code == StoreCode.NotFound)
            return (null, null);
        if (!read.Ok)
            throw new IOException($"Homes storage is not reachable ({read.Code})");
        var player = (HomePlayerRecord)Serializer.Deserialize(new MemoryStream(read.Data));
        player.Homes ??= new List<HomeLocation>();
        return (player, read.Version);
    }

    public async Task<bool> Replace(HomePlayerRecord record, string version)
    {
        byte[] data;
        using (var buffer = new MemoryStream())
        {
            Serializer.Serialize(buffer, record);
            data = buffer.ToArray();
        }
        var put = await store
            .PutAsync(KeyOf(record.SteamId), data, StoreCondition.IfVersion(version))
            .ConfigureAwait(false);
        if (put.Code == StoreCode.Conflict)
            return false;
        if (!put.Ok)
            throw new IOException($"Homes storage is not reachable ({put.Code})");
        return true;
    }
}
#endif
