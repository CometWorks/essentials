#nullable enable
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EssentialsQuasar.Services;

/// <summary>
/// Pulls homes and tombstones from every connected server, merges them in the
/// central store, then pushes the merged set back. Runs off the game thread; the
/// server applies imports on its own game thread.
/// </summary>
public sealed class EssentialsHomesSyncService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private readonly EssentialsCompanion companion;
    private readonly EssentialsHomesSync sync;
    private readonly ILogger<EssentialsHomesSyncService> log;
    private readonly HashSet<string> pushedServers = new(StringComparer.Ordinal);
    private readonly EssentialsOutageLog outages;
    private bool savePending;
    private bool warnedLoad;
    private bool warnedSave;

    public EssentialsHomesSyncService(
        EssentialsCompanion companion,
        EssentialsHomesSync sync,
        ILogger<EssentialsHomesSyncService> log
    )
        : this(companion, sync, log, new EssentialsOutageLog(log)) { }

    /// <summary>For tests: an outage log with a clock that can be moved.</summary>
    public EssentialsHomesSyncService(
        EssentialsCompanion companion,
        EssentialsHomesSync sync,
        ILogger<EssentialsHomesSyncService> log,
        EssentialsOutageLog outages
    )
    {
        this.companion = companion;
        this.sync = sync;
        this.log = log;
        this.outages = outages;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SyncAsync(stoppingToken);
                outages.Worked("tick", "The Essentials homes sync");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                outages.Failed("tick", "The Essentials homes sync", e.Message, e);
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task SyncAsync(CancellationToken token)
    {
        if (!warnedLoad && sync.LoadWarning is { } warning)
        {
            warnedLoad = true;
            log.LogWarning("{Warning}", warning);
        }

        var servers = companion.GetServers();
        if (servers.Count == 0)
        {
            if (savePending)
                TrySave();
            return;
        }

        HashSet<string> connected = servers
            .Select(server => server.ServerId)
            .ToHashSet(StringComparer.Ordinal);
        pushedServers.RemoveWhere(serverId => !connected.Contains(serverId));

        bool changed = false;
        foreach (var server in servers)
        {
            try
            {
                JsonElement export = await companion.SendToAsync(
                    server.ServerId,
                    "homes.export-all",
                    null,
                    token
                );
                changed |= sync.Merge(export);
                outages.Worked("export:" + server.ServerId, "Exporting homes from " + server.DisplayName);
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                outages.Failed(
                    "export:" + server.ServerId,
                    "Exporting homes from " + server.DisplayName,
                    e.Message,
                    e
                );
            }
        }

        if (changed || savePending)
            TrySave();

        if (
            !changed
            && servers.All(server => pushedServers.Contains(server.ServerId))
        )
            return;

        object payload = sync.SnapshotPayload();
        foreach (var server in servers)
        {
            try
            {
                JsonElement response = await companion.SendToAsync(
                    server.ServerId,
                    "homes.import-all",
                    payload,
                    token
                );
                sync.RecordConflicts(server.ServerId, response);
                pushedServers.Add(server.ServerId);
                outages.Worked("import:" + server.ServerId, "Importing homes to " + server.DisplayName);
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                pushedServers.Remove(server.ServerId);
                outages.Failed(
                    "import:" + server.ServerId,
                    "Importing homes to " + server.DisplayName,
                    e.Message,
                    e
                );
            }
        }
    }

    private void TrySave()
    {
        if (sync.Save())
        {
            savePending = false;
            warnedSave = false;
            return;
        }

        savePending = true;
        if (warnedSave)
            return;

        warnedSave = true;
        log.LogWarning(
            "Could not save the central Essentials homes copy at {Path}; retrying",
            sync.Path
        );
    }
}
