#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EssentialsQuasar.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Quasar.Plugin.Abstractions.Companion;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Automatic apply of a config profile: who a profile is assigned to, which one wins for a
/// server, and the service that pushes a profile once per change of its content.
/// </summary>
public sealed class ProfileAssignmentTests : IDisposable
{
    private readonly string path = Path.Combine(
        Path.GetTempPath(),
        "essentials-assign-" + Guid.NewGuid() + ".json"
    );

    public void Dispose()
    {
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
            File.Delete(file);
        if (File.Exists(path))
            File.Delete(path);
    }

    private static JsonElement Config(string motd) =>
        JsonSerializer.SerializeToElement(new { Motd = motd });

    private EssentialsConfigProfiles Store()
    {
        EssentialsConfigProfiles profiles = new(path);
        profiles.Save("Main", Config("main"));
        profiles.Save("Other", Config("other"));
        return profiles;
    }

    [Fact]
    public void A_server_target_beats_a_cluster_target_and_nothing_matches_by_default()
    {
        EssentialsConfigProfiles profiles = Store();
        Assert.Null(profiles.AssignedTo("s1", ""));

        profiles.SetTarget("Main", "cluster:c1", true);
        profiles.SetTarget("Other", "server:s1", true);

        Assert.Equal("Other", profiles.AssignedTo("s1", "")!.Value.Name);
        Assert.Equal("Main", profiles.AssignedTo("", "c1")!.Value.Name);
        Assert.Null(profiles.AssignedTo("s2", ""));
    }

    [Fact]
    public void Assigning_a_target_moves_it_from_the_profile_that_had_it()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);

        profiles.SetTarget("Other", "server:s1", true);

        Assert.Equal("Other", profiles.AssignedTo("s1", "")!.Value.Name);
        Assert.Equal(["Other"], profiles.Assignments().Select(a => a.Name).ToList());
    }

    [Fact]
    public void Unassigning_removes_the_target_and_assignments_survive_a_reload()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);
        profiles.SetTarget("Main", "cluster:c1", true);
        Assert.Equal(2, new EssentialsConfigProfiles(path).Assignments().Single().Targets.Count);

        profiles.SetTarget("Main", "server:s1", false);

        EssentialsConfigProfiles reloaded = new(path);
        Assert.Equal(["cluster:c1"], reloaded.Assignments().Single().Targets.ToList());
    }

    [Theory]
    [InlineData("")]
    [InlineData("server:")]
    [InlineData("rack:1")]
    public void A_malformed_target_is_refused(string target)
    {
        EssentialsConfigProfiles profiles = Store();

        Assert.Throws<ArgumentException>(() => profiles.SetTarget("Main", target, true));
    }

    [Fact]
    public void Deleting_a_profile_drops_its_assignment()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);

        profiles.Delete("Main");

        Assert.Null(profiles.AssignedTo("s1", ""));
        Assert.Empty(profiles.Assignments());
    }

    [Fact]
    public void A_profile_counts_as_applied_until_its_content_changes()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);
        var first = profiles.AssignedTo("s1", "")!.Value;
        Assert.False(profiles.IsApplied(first.Name, "s1", first.Hash));

        profiles.MarkApplied(first.Name, "s1", first.Hash);
        Assert.True(new EssentialsConfigProfiles(path).IsApplied(first.Name, "s1", first.Hash));

        profiles.Save("Main", Config("changed"));
        var second = profiles.AssignedTo("s1", "")!.Value;
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.False(profiles.IsApplied(second.Name, "s1", second.Hash));
    }

    // ----- the service ------------------------------------------------------------

    private sealed class FakeChannel : IQuasarCompanionChannel
    {
        public List<QuasarCompanionServer> Servers { get; } = [];
        public List<(string ServerId, string Operation, string Body)> Sent { get; } = [];
        public string Response { get; set; } = """{"success":true}""";
        public string? ThrowFor { get; set; }

        public IReadOnlyList<QuasarCompanionServer> GetConnectedServers() => Servers;

        public Task<TResponse> SendAsync<TRequest, TResponse>(
            string serverId,
            string companionPluginId,
            string operation,
            TRequest request,
            CancellationToken cancellationToken
        )
        {
            if (serverId == ThrowFor)
                throw new InvalidOperationException("offline");
            Sent.Add((serverId, operation, JsonSerializer.Serialize(request)));
            using JsonDocument document = JsonDocument.Parse(Response);
            return Task.FromResult((TResponse)(object)document.RootElement.Clone());
        }
    }

    private static (EssentialsProfileAssignmentService Service, FakeChannel Channel, Func<DateTime> Clock, Action<TimeSpan> Advance) Service(
        EssentialsConfigProfiles profiles
    )
    {
        FakeChannel channel = new();
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        EssentialsProfileAssignmentService service = new(
            new EssentialsCompanion(channel),
            profiles,
            NullLogger<EssentialsProfileAssignmentService>.Instance,
            () => now
        );
        return (service, channel, () => now, span => now += span);
    }

    [Fact]
    public async Task An_assigned_profile_is_sent_once_and_again_after_it_changes()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);
        var (service, channel, _, _) = Service(profiles);
        channel.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Alpha"));

        Assert.Equal(1, await service.ApplyAssignedAsync(default));
        Assert.Equal(0, await service.ApplyAssignedAsync(default));
        Assert.Single(channel.Sent);
        Assert.Equal("config.apply", channel.Sent[0].Operation);
        Assert.Contains("\"Motd\":\"main\"", channel.Sent[0].Body);

        profiles.Save("Main", Config("changed"));
        Assert.Equal(1, await service.ApplyAssignedAsync(default));
        Assert.Contains("changed", channel.Sent[1].Body);
    }

    [Fact]
    public async Task A_server_with_no_assignment_is_left_alone()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);
        var (service, channel, _, _) = Service(profiles);
        channel.Servers.Add(new QuasarCompanionServer("s2", "agent-2", "Beta"));

        Assert.Equal(0, await service.ApplyAssignedAsync(default));
        Assert.Empty(channel.Sent);
    }

    [Fact]
    public async Task Every_node_of_a_cluster_gets_the_cluster_profile_by_slot()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Other", "cluster:c1", true);
        var (service, channel, _, _) = Service(profiles);
        channel.Servers.Add(
            new QuasarCompanionServer("node-a-1", "agent-a", "A") { ClusterId = "c1", ClusterSlot = "a" }
        );
        channel.Servers.Add(
            new QuasarCompanionServer("node-b-1", "agent-b", "B") { ClusterId = "c1", ClusterSlot = "b" }
        );

        Assert.Equal(2, await service.ApplyAssignedAsync(default));

        // A replacement incarnation of slot a has a new server id but the same slot: no second push.
        channel.Servers[0] = new QuasarCompanionServer("node-a-2", "agent-a2", "A")
        {
            ClusterId = "c1",
            ClusterSlot = "a",
        };
        Assert.Equal(0, await service.ApplyAssignedAsync(default));
        Assert.Equal(2, channel.Sent.Count);
    }

    [Fact]
    public async Task A_refused_apply_is_retried_only_after_the_pause()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);
        var (service, channel, _, advance) = Service(profiles);
        channel.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Alpha"));
        channel.Response = """{"success":false,"error":"invalid config"}""";

        Assert.Equal(0, await service.ApplyAssignedAsync(default));
        Assert.Equal(0, await service.ApplyAssignedAsync(default));
        Assert.Single(channel.Sent);

        advance(TimeSpan.FromMinutes(6));
        channel.Response = """{"success":true}""";
        Assert.Equal(1, await service.ApplyAssignedAsync(default));
        Assert.Equal(2, channel.Sent.Count);
    }

    [Fact]
    public async Task An_unreachable_server_does_not_stop_the_other_servers()
    {
        EssentialsConfigProfiles profiles = Store();
        profiles.SetTarget("Main", "server:s1", true);
        profiles.SetTarget("Other", "server:s2", true);
        var (service, channel, _, _) = Service(profiles);
        channel.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Alpha"));
        channel.Servers.Add(new QuasarCompanionServer("s2", "agent-2", "Beta"));
        channel.ThrowFor = "s1";

        // Beta is applied even though Alpha could not be reached.
        Assert.Equal(1, await service.ApplyAssignedAsync(default));
        Assert.Equal("s2", Assert.Single(channel.Sent).ServerId);
    }
}
