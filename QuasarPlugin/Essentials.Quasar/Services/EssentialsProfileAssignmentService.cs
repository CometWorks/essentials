#nullable enable
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EssentialsQuasar.Services;

/// <summary>
/// Applies a config profile to the servers it is assigned to. A profile is pushed to a
/// server once per change of its content: when a server first connects, or when the
/// profile is saved again. A manual edit on a server stays until then. A failed apply is
/// retried after a pause, so a bad profile does not hammer the server.
/// </summary>
public sealed class EssentialsProfileAssignmentService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    private readonly EssentialsCompanion companion;
    private readonly EssentialsConfigProfiles profiles;
    private readonly ILogger<EssentialsProfileAssignmentService> log;
    private readonly Dictionary<string, DateTime> retryAt = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim pass = new(1, 1);
    private readonly Func<DateTime> clock;
    private readonly EssentialsOutageLog outages;

    public EssentialsProfileAssignmentService(
        EssentialsCompanion companion,
        EssentialsConfigProfiles profiles,
        ILogger<EssentialsProfileAssignmentService> log
    )
        : this(companion, profiles, log, () => DateTime.UtcNow) { }

    /// <summary>For tests: a clock that can be moved.</summary>
    public EssentialsProfileAssignmentService(
        EssentialsCompanion companion,
        EssentialsConfigProfiles profiles,
        ILogger<EssentialsProfileAssignmentService> log,
        Func<DateTime> clock
    )
    {
        this.companion = companion;
        this.profiles = profiles;
        this.log = log;
        this.clock = clock;
        outages = new EssentialsOutageLog(log, clock);
    }

    /// <summary>The key a server's applied profile is remembered under; stable across a cluster node's restarts.</summary>
    public static string KeyOf(string serverId, string clusterId, string clusterSlot) =>
        clusterId.Length > 0 ? clusterId + "/" + clusterSlot : serverId;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ApplyAssignedAsync(stoppingToken);
                outages.Worked("tick", "The Essentials profile assignment");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                outages.Failed("tick", "The Essentials profile assignment", e.Message, e);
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

    /// <summary>
    /// One pass over the connected servers. Returns how many profiles were applied. A pass an admin
    /// asks for passes <paramref name="ignoreRetryPause"/> so a failed attempt is tried again at once.
    /// The outcome per server is kept in the profile store for the page.
    /// </summary>
    public async Task<int> ApplyAssignedAsync(CancellationToken token, bool ignoreRetryPause = false)
    {
        await pass.WaitAsync(token);
        try
        {
            return await ApplyPassAsync(token, ignoreRetryPause);
        }
        finally
        {
            pass.Release();
        }
    }

    private async Task<int> ApplyPassAsync(CancellationToken token, bool ignoreRetryPause)
    {
        int applied = 0;
        foreach (var server in companion.GetServers())
        {
            // A standalone server is addressed by its id. A cluster node is addressed by its
            // cluster and slot, which survive a node being replaced.
            var assigned = profiles.AssignedTo(
                server.ClusterId.Length > 0 ? "" : server.ServerId,
                server.ClusterId
            );
            if (assigned is not { } profile)
                continue;

            string key = KeyOf(server.ServerId, server.ClusterId, server.ClusterSlot);
            if (profiles.IsApplied(profile.Name, key, profile.Hash))
                continue;

            string attempt = key + "|" + profile.Hash;
            if (
                !ignoreRetryPause
                && retryAt.TryGetValue(attempt, out DateTime next)
                && clock() < next
            )
                continue;

            JsonElement? config = profiles.Load(profile.Name);
            if (config is null)
            {
                log.LogWarning(
                    "Config profile {Profile} is assigned to {Server} but cannot be read",
                    profile.Name,
                    server.DisplayName
                );
                Fail(key, profile, "The profile cannot be read.");
                retryAt[attempt] = clock() + RetryAfter;
                continue;
            }

            try
            {
                JsonElement response = await companion.SendToAsync(
                    server.ServerId,
                    "config.apply",
                    new { config = config.Value },
                    token
                );
                if (!EssentialsCompanion.Succeeded(response))
                {
                    string failure = EssentialsCompanion.FailureOf(response);
                    log.LogWarning(
                        "Config profile {Profile} was not applied to {Server}: {Error}",
                        profile.Name,
                        server.DisplayName,
                        failure
                    );
                    Fail(key, profile, failure);
                    retryAt[attempt] = clock() + RetryAfter;
                    continue;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(
                    e,
                    "Config profile {Profile} could not be sent to {Server}",
                    profile.Name,
                    server.DisplayName
                );
                Fail(key, profile, "The server could not be reached: " + e.Message);
                retryAt[attempt] = clock() + RetryAfter;
                continue;
            }

            retryAt.Remove(attempt);
            profiles.MarkApplied(profile.Name, key, profile.Hash);
            profiles.RecordApply(
                key,
                new EssentialsConfigProfiles.ApplyResult(profile.Name, profile.Hash, true, "", clock())
            );
            applied++;
            log.LogInformation(
                "Applied config profile {Profile} to {Server}",
                profile.Name,
                server.DisplayName
            );
        }

        return applied;
    }

    private void Fail(string key, (string Name, string ConfigJson, string Hash) profile, string error) =>
        profiles.RecordApply(
            key,
            new EssentialsConfigProfiles.ApplyResult(profile.Name, profile.Hash, false, error, clock())
        );

    private bool disposed;

    public override void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        base.Dispose();
        pass.Dispose();
        GC.SuppressFinalize(this);
    }
}
