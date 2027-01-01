using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PluginSdk.Commands;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.World;
using Shared.Core;
using VRage.Collections;
using VRage.Network;
using VRage.Replication;
using VRageMath;
using static ServerPlugin.InvariantText;

namespace ServerPlugin.Features.Grids;

/// <summary>
/// `!ess entities refresh`: removes what a player's client has and sends it again, the nearest first. All of
/// it at once is thousands of reliable messages next to a large base, which ends the connection. So the
/// next grid goes out once the client has confirmed most of the earlier ones. A grid's blocks are sent by
/// the game with the grid.
/// </summary>
internal static class ReplicationRefresh
{
    /// <summary>Grids and blocks the client still has to confirm before the next grid is sent.</summary>
    private const int MaxOpen = 500;

    private const int UpdateTicks = 10;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private const BindingFlags Any =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type Server = typeof(MyReplicationServer);
    private static readonly FieldInfo ClientStatesField = Server.GetField("m_clientStates", Any);
    private static readonly FieldInfo HierarchyField = Server.GetField("m_replicables", Any);
    private static readonly MethodInfo RemoveForClientMethod = Server
        .GetMethods(Any)
        .FirstOrDefault(method =>
            method.Name == "RemoveForClient" && method.GetParameters().Length == 3
        );
    private static readonly MethodInfo ForceReplicableMethod = Server.GetMethod(
        "ForceReplicable",
        Any,
        null,
        new[] { typeof(IMyReplicable), typeof(Endpoint) },
        null
    );

    private static readonly Dictionary<ulong, Refresh> Running = new Dictionary<ulong, Refresh>();

    private sealed class Refresh
    {
        public CommandContext Context;
        public object Client;
        public PacedQueue<IMyReplicable> Queue;
    }

    public static void Clear() => Running.Clear();

    public static bool IsRunning(ulong steamId) => Running.ContainsKey(steamId);

    /// <summary>Starts a refresh. Returns how many entities it sends, or null with the reason.</summary>
    public static int? Start(CommandContext context, out string refusal)
    {
        ulong steamId = context.Caller.SteamId;
        refusal = null;
        if (
            MyMultiplayer.ReplicationLayer is not MyReplicationServer server
            || RemoveForClientMethod == null
            || ForceReplicableMethod == null
            || HierarchyField?.GetValue(server) is not MyReplicablesBase hierarchy
        )
        {
            refusal = "Replication refresh is not available.";
            return null;
        }

        object client = FindClient(server, steamId);
        if (
            client?.GetType().GetField("Replicables")?.GetValue(client)
            is not MyConcurrentDictionary<IMyReplicable, MyReplicableClientData> has
        )
        {
            refusal = "Could not find your replication client state.";
            return null;
        }

        var endpoint = new Endpoint(steamId, 0);
        var children = new List<IMyReplicable>();
        Vector3D? position = MySession
            .Static.Players.GetPlayerById(new MyPlayer.PlayerId(steamId))
            ?.GetPosition();
        List<IMyReplicable> roots = has.Select(pair => pair.Key)
            .Where(one => one.GetParent() is not IMyReplicable parent || !has.ContainsKey(parent))
            .OrderBy(Distance)
            .ToList();

        // The client never confirms some components of a character, so a refresh doesn't wait for those.
        var ignored = new HashSet<IMyReplicable>(
            roots.Where(one => !IsOnTheWay(has[one])).SelectMany(Children).Where(IsPending)
        );

        Running[steamId] = new Refresh
        {
            Context = context,
            Client = client,
            Queue = new PacedQueue<IMyReplicable>(
                roots,
                Size,
                Open,
                Send,
                MaxOpen,
                Patience,
                GiveUp
            ),
        };
        return roots.Count;

        double Distance(IMyReplicable one) =>
            one.IsSpatial && position.HasValue ? one.GetAABB().DistanceSquared(position.Value) : 0;

        // What has left the client since is not sent: the game does that when it's in view again.
        int Size(IMyReplicable one) => has.ContainsKey(one) ? 1 + Children(one).Count : 0;

        int Open(IMyReplicable one)
        {
            if (!has.TryGetValue(one, out MyReplicableClientData data))
                return 0;
            // The blocks follow once the grid is sent, so until then all of them are open.
            if (IsOnTheWay(data))
                return 1 + Children(one).Count;
            return Children(one).Count(child => IsPending(child) && !ignored.Contains(child));
        }

        bool IsPending(IMyReplicable one) =>
            has.TryGetValue(one, out MyReplicableClientData data) && data.IsPending;

        void Send(IMyReplicable one)
        {
            RemoveForClientMethod.Invoke(server, new[] { one, client, true });
            ForceReplicableMethod.Invoke(server, new object[] { one, endpoint });
        }

        void GiveUp(IMyReplicable one, int left) =>
            Plugin.Instance.Log.Warning(
                "Refresh for {0}: {1} {2} is not confirmed, {3} left",
                steamId,
                one.GetType().Name,
                one.InstanceName,
                left
            );

        List<IMyReplicable> Children(IMyReplicable one)
        {
            children.Clear();
            hierarchy.GetAllChildren(one, children);
            return children;
        }
    }

    public static void Update(long tick)
    {
        if (Running.Count == 0 || tick % UpdateTicks != 0)
            return;

        var server = MyMultiplayer.ReplicationLayer as MyReplicationServer;
        foreach (KeyValuePair<ulong, Refresh> pair in Running.ToList())
        {
            Refresh refresh = pair.Value;
            // The player left, or joined again and got everything anew
            bool here = server != null && FindClient(server, pair.Key) == refresh.Client;
            bool done;
            try
            {
                done = here && refresh.Queue.Update(DateTime.UtcNow);
            }
            catch
            {
                Running.Remove(pair.Key);
                throw;
            }
            if (here && !done)
                continue;

            Running.Remove(pair.Key);
            Plugin.Instance.Log.Info(
                "Refresh for {0}: sent {1} entities, {2}",
                pair.Key,
                refresh.Queue.Count,
                done ? "done" : "the player left"
            );
            if (done)
                refresh.Context.Respond(Inv($"Refreshed {refresh.Queue.Count:#,##0} entities."));
        }
    }

    private static bool IsOnTheWay(MyReplicableClientData data) =>
        data.IsPending || data.IsStreaming;

    /// <summary>
    /// The player's replication client, or null. A client that isn't ready is gone as well: a cluster has
    /// then given its view to another node, and the object stays here for a moment with nothing in it.
    /// </summary>
    private static object FindClient(MyReplicationServer server, ulong steamId)
    {
        object clients = ClientStatesField?.GetValue(server);
        object[] arguments = { new Endpoint(steamId, 0), null };
        clients?.GetType().GetMethod("TryGetValue")?.Invoke(clients, arguments);
        object client = arguments[1];
        return client?.GetType().GetField("IsReady")?.GetValue(client) is false ? null : client;
    }
}
