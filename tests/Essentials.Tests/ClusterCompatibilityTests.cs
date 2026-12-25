using System;
using System.IO;
using System.Linq;
using Essentials.Tests.Fakes;
using PluginSdk.Commands;
using ServerPlugin;
using ServerPlugin.Features.Administration;
using Shared.Config;
using Xunit;
using ConfigStorage = PluginSdk.Config.ConfigStorage;

namespace Essentials.Tests;

/// <summary>
/// What a cluster needs of Essentials. The variable below is how a managed cluster hands a node
/// its settings; here it names no real file, so every check of the settings fails as after a change.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class ClusterCompatibilityTests : IDisposable
{
    private const string Managed = "CLUSTER_PLUGIN_CONFIGURATION";

    public void Dispose() => Environment.SetEnvironmentVariable(Managed, null);

    [Fact]
    public void The_cluster_finds_Essentials_by_the_type_it_looks_for()
    {
        // ClusterPlugin.EssentialsAssembly.CommandsType
        Type? marker = typeof(Plugin).Assembly.GetType("ServerPlugin.Commands.EssentialsModule", false);

        Assert.NotNull(marker);
        Assert.False(typeof(CommandModule).IsAssignableFrom(marker));
    }

    [Fact]
    public void The_cluster_can_export_the_settings_and_read_them_back()
    {
        // Magnetar's managed preparation does this before any node starts, and fails the deployment on an exception
        string json = ConfigStorage.SaveJson(new PluginConfig { Motd = "exported" });

        Assert.Equal("exported", ConfigStorage.LoadJson<PluginConfig>(json).Motd);
    }

    [Fact]
    public void A_save_that_fails_on_a_managed_cluster_is_logged_and_not_thrown()
    {
        CapturingLogger log = new CapturingLogger();
        PersistentConfig<PluginConfig> config = new PersistentConfig<PluginConfig>(
            Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new PluginConfig(),
            log
        );
        Environment.SetEnvironmentVariable(Managed, "managed");

        config.SaveNow();

        Assert.Single(log.Entries, entry => entry.Level == CapturingLogger.ErrorLevel);
    }

    [Fact]
    public void Quasar_cannot_change_the_settings_of_a_managed_node()
    {
        PluginConfig live = new PluginConfig { Motd = "the cluster's" };
        Environment.SetEnvironmentVariable(Managed, "managed");

        bool applied = QuasarConfigMerge.TryApply(live, "{\"config\":{\"Motd\":\"new\"}}", out string reply);

        Assert.False(applied);
        Assert.Contains("The cluster manages these settings", reply);
        Assert.Equal("the cluster's", live.Motd);
    }

    [Fact]
    public void An_import_is_refused_on_a_managed_node()
    {
        Environment.SetEnvironmentVariable(Managed, "managed");
        byte[] old = "<PluginConfig><Motd>old</Motd></PluginConfig>"u8.ToArray();

        ConfigImporter.ImportReport report = ConfigImporter.Apply("Essentials.cfg", old, new CapturingLogger());

        Assert.Equal(PersistentConfig.ChangeRefusal, Assert.Single(report.Errors));
    }
}
