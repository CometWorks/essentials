using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PluginSdk.Clustering;
using PluginSdk.Commands;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using ServerPlugin.Features.Support;
using ServerPlugin.Features.Grids;
using static ServerPlugin.InvariantText;
using System.Globalization;
using VRage.Game.ModAPI;

namespace ServerPlugin.Features.Grids;

// The ship fixer on a Magnetar cluster. A node may cut and paste only grids it owns and
// simulates: a grid frozen for a handover would come back on the target node next to its
// pasted copy, and a copy of a grid another node owns is not this node's to replace. A grid
// asked for by name or id may be on any node, so the search and the fix go to every node
// (PluginSdk broadcast), and only the node holding the grid acts. On a plain server none of
// this runs: every grid is local.
internal static class ShipFixerCluster
{
    private const string FindTopic = "fixship-find";
    private const string FixTopic = "fixship-fix";
    private const string CooldownTopic = "fixship-cooldown";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly List<IDisposable> Handlers = new List<IDisposable>();
    private static int nextRegistrationTick;

    /// <summary>Cluster process with the broadcast handlers registered.</summary>
    public static bool Routes => Handlers.Count > 0;

    /// <summary>Game thread: registers the handlers once the cluster's plugin services exist.</summary>
    public static void Update(long tick)
    {
        if (Routes || !PluginCluster.IsClusterProcess || tick < nextRegistrationTick)
            return;

        nextRegistrationTick = (int)tick + 60;
        if (PluginCluster.Current == null || Client() is not PluginClusterClient cluster)
            return;

        try
        {
            Handlers.Add(cluster.RegisterHandler(FindTopic, message => Handle(message, false)));
            Handlers.Add(cluster.RegisterHandler(FixTopic, message => Handle(message, true)));
            Handlers.Add(cluster.RegisterHandler(CooldownTopic, message => OnCooldown(message)));
            Plugin.Instance.Log.Info("Ship fixer: cluster handlers registered");
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Ship fixer: cluster handlers not registered");
            Dispose();
        }
    }

    public static void Dispose()
    {
        foreach (IDisposable handler in Handlers)
            handler.Dispose();
        Handlers.Clear();
    }

    private static PluginClusterClient Client() => EssentialsCluster.Client();

    /// <summary>Game thread: OK when this node may cut and paste every grid, else why not.</summary>
    public static ShipFixerResult CheckResidence(IEnumerable<MyCubeGrid> grids)
    {
        if (!PluginCluster.IsClusterProcess || Client() is not PluginClusterClient cluster)
            return ShipFixerResult.OK;

        foreach (MyCubeGrid grid in grids)
        {
            // Null: this cluster build has no views; behave as before
            PluginEntityPlacement placement = cluster.LocateEntity(grid.EntityId);
            if (placement != null && placement.Residence != PluginEntityResidence.Local)
                return ShipFixerResult.GridMoving;
        }

        return ShipFixerResult.OK;
    }

    /// <summary>Game thread: a copy of a grid owned by another node (or by none), not to be found here.</summary>
    public static bool IsCopy(MyCubeGrid grid)
    {
        if (!PluginCluster.IsClusterProcess || Client() is not PluginClusterClient cluster)
            return false;

        PluginEntityResidence? residence = cluster.LocateEntity(grid.EntityId)?.Residence;
        return residence == PluginEntityResidence.Unowned
            || residence == PluginEntityResidence.Absent;
    }

    /// <summary>The answer of the node that has the grid, or the most telling refusal.</summary>
    public sealed class Answer
    {
        public ShipFixerResult Result;
        public long GridId;

        /// <summary>Why the caller may not fix it, with the result Refused.</summary>
        public string Refusal;
        public string GridName;

        public byte[] Encode() =>
            Encoding.UTF8.GetBytes(Inv($"{Result}\n{GridId}\n{OneLine(Refusal)}\n{GridName}"));

        public static Answer Decode(byte[] payload)
        {
            string[] parts = Encoding
                .UTF8.GetString(payload ?? Array.Empty<byte>())
                .Split(LineBreak, 4);
            return
                parts.Length == 4
                && Enum.TryParse(parts[0], out ShipFixerResult result)
                && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long gridId)
                ? new Answer
                {
                    Result = result,
                    GridId = gridId,
                    Refusal = parts[2],
                    GridName = parts[3],
                }
                : null;
        }
    }

    private static string OneLine(string text) => text?.Replace('\n', ' ');

    // Lower rank wins when nodes answer differently: the node that has the grid speaks for it
    private static readonly ShipFixerResult[] Rank =
    {
        ShipFixerResult.ShipFixed,
        ShipFixerResult.ShipFixedMoved,
        ShipFixerResult.ShipFixedStuck,
        ShipFixerResult.ShipFixedLocked,
        ShipFixerResult.TooManyGrids,
        ShipFixerResult.OK,
        ShipFixerResult.GridMoving,
        ShipFixerResult.Refused,
        ShipFixerResult.GridOccupied,
        ShipFixerResult.OwnedByDifferentPlayer,
        ShipFixerResult.GridNotFound,
        ShipFixerResult.UnknownProblem,
    };

    /// <summary>
    /// Asks every node for the grid (fix = false: may it be fixed; fix = true: fix it). The caller
    /// goes along for the rank check and the log of the node that has the grid. Calls
    /// back on the game thread with the best answer, or null when no node could be asked.
    /// </summary>
    public static void Request(
        bool fix,
        CommandCaller caller,
        long playerId,
        string gridName,
        long gridId,
        Action<Answer> done
    )
    {
        string payload = Inv(
            $"{playerId}\n{gridId}\n{caller.SteamId}\n{caller.IdentityId}\n{caller.PromoteLevel}\n{caller.IsConsole}\n{OneLine(caller.Name)}\n{gridName}"
        );
        _ = AskAllNodes(fix ? FixTopic : FindTopic, Encoding.UTF8.GetBytes(payload), done);
    }

    private static async Task AskAllNodes(string topic, byte[] payload, Action<Answer> done)
    {
        PluginBroadcastResult result = null;
        try
        {
            result = await Client()
                .BroadcastAsync(topic, payload, Guid.NewGuid(), Timeout, includeWorldAuthority: false)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A failed or cancelled broadcast reads as no answer from any node.
            Plugin.Instance?.Log.Debug(ex, "Ship fixer: the cluster broadcast did not complete");
        }

        Answer best = Best(result);
        MyAPIGateway.Utilities.InvokeOnGameThread(() => done(best));
    }

    private static Answer Best(PluginBroadcastResult result) =>
        Best(
            (result?.Nodes ?? new Dictionary<string, PluginResult>(StringComparer.Ordinal))
                .Where(node => node.Value.Code == PluginResultCode.Success)
                .OrderBy(node => node.Key, StringComparer.Ordinal)
                .Select(node => Answer.Decode(node.Value.Payload))
        );

    internal static Answer Best(IEnumerable<Answer> nodes)
    {
        List<Answer> answers = nodes
            .Where(answer => answer != null && Array.IndexOf(Rank, answer.Result) >= 0)
            .ToList();

        // A grid on its way between two nodes may answer from both, with the same id
        bool ambiguous =
            answers.Where(answer => answer.GridId != 0).Select(answer => answer.GridId).Distinct().Count()
            > 1;
        return ambiguous
            ? new Answer { Result = ShipFixerResult.TooManyGrids }
            : answers.OrderBy(answer => Array.IndexOf(Rank, answer.Result)).FirstOrDefault();
    }

    public static void StartCooldownEverywhere(string callerKey)
    {
        _ = Client()
            ?.BroadcastAsync(
                CooldownTopic,
                Encoding.UTF8.GetBytes(callerKey),
                Guid.NewGuid(),
                Timeout,
                includeWorldAuthority: false
            );
    }

    private static Task<byte[]> OnCooldown(PluginMessage message)
    {
        ShipFixerCommands.StartCommandCooldown(
            Encoding.UTF8.GetString(message.Payload ?? Array.Empty<byte>())
        );
        return Task.FromResult<byte[]>(null);
    }

    private static readonly char[] LineBreak = { '\n' };

    // Game thread, on every node: look for the grid among the grids this node owns
    private static Task<byte[]> Handle(PluginMessage message, bool fix) => HandleRequest(message, fix);

    private static Task<byte[]> HandleRequest(PluginMessage message, bool fix)
    {
        string[] parts = Encoding
            .UTF8.GetString(message.Payload ?? Array.Empty<byte>())
            .Split(LineBreak, 8);
        Answer answer = new Answer { Result = ShipFixerResult.GridNotFound };
        if (
            parts.Length == 8
            && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long playerId)
            && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long gridId)
            && ulong.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong steamId)
            && long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long identityId)
            && Enum.TryParse(parts[4], out MyPromoteLevel level)
            && bool.TryParse(parts[5], out bool isConsole)
        )
        {
            try
            {
                var caller = new CommandCaller(steamId, identityId, parts[6], level, isConsole);
                answer = ShipFixerCore.AnswerHere(caller, playerId, parts[7], gridId, fix);
            }
            catch (Exception ex)
            {
                Plugin.Instance.Log.Error(ex, "Ship fixer: cluster request failed");
                answer = new Answer { Result = ShipFixerResult.UnknownProblem };
            }
        }

        return Task.FromResult(answer.Encode());
    }
}
