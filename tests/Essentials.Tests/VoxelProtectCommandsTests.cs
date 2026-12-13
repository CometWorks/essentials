using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PluginSdk.Commands;
using ServerPlugin.Features.Grids;
using Shared.Config;
using VRage.Game.ModAPI;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The four voxel protection commands (!ess admin voxels protect status, missiles, meteors and
/// collisions), run through the host dispatcher against the in-memory configuration. The voxel
/// reset and cleanup commands of the same class change the world and are not part of these tests.
/// </summary>
[Collection(EssentialsStaticsCollection.Name)]
public sealed class VoxelProtectCommandsTests : IDisposable
{
    private const string NoPermission = "You do not have permission to use that command.";
    private const string NotLoaded = "Configuration is not loaded.";

    private readonly CommandHarness harness = new CommandHarness(typeof(VoxelCommands));

    public void Dispose() => harness.Dispose();

    private string? Reply(CommandCaller caller, string line) =>
        Assert.Single(harness.Run(caller, line)).Text;

    [Fact]
    public void Every_command_of_the_class_needs_Admin()
    {
        List<string> seen = new List<string>();
        foreach (
            MethodInfo method in typeof(VoxelCommands).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
            )
        )
        {
            CommandAttribute? command = method.GetCustomAttribute<CommandAttribute>();
            if (command == null)
                continue;

            PermissionAttribute? permission = method.GetCustomAttribute<PermissionAttribute>();
            Assert.NotNull(permission);
            Assert.Equal(MyPromoteLevel.Admin, permission.Level);
            seen.Add(command.Command);
        }

        Assert.Contains("admin voxels protect status", seen);
        Assert.Contains("admin voxels protect missiles", seen);
        Assert.Contains("admin voxels protect meteors", seen);
        Assert.Contains("admin voxels protect collisions", seen);
        Assert.Equal(seen.Count, seen.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData(MyPromoteLevel.None)]
    [InlineData(MyPromoteLevel.Scripter)]
    [InlineData(MyPromoteLevel.Moderator)]
    [InlineData(MyPromoteLevel.SpaceMaster)]
    public void Below_Admin_the_protect_commands_are_refused_and_change_nothing(MyPromoteLevel level)
    {
        PluginConfig config = new PluginConfig();
        harness.Config = config;

        foreach (
            string line in new[]
            {
                "!ess admin voxels protect status",
                "!ess admin voxels protect missiles on",
                "!ess admin voxels protect meteors on",
                "!ess admin voxels protect collisions on",
            }
        )
        {
            CommandHarness.RecordedReply reply = Assert.Single(harness.Run(Callers.At(level), line));

            Assert.Equal(NoPermission, reply.Text);
            Assert.Equal("Red", reply.Font);
            Assert.Equal("Essentials", reply.Author);
        }

        Assert.False(config.ProtectVoxelsFromMissiles);
        Assert.False(config.ProtectVoxelsFromMeteors);
        Assert.False(config.ProtectVoxelsFromGridCollisions);
    }

    [Fact]
    public void Status_of_a_default_configuration_says_every_protection_is_off()
    {
        harness.Config = new PluginConfig();

        Assert.Equal(
            "Voxel protection: missiles off, meteors off, grid collisions off.",
            Reply(Callers.Admin, "!ess admin voxels protect status")
        );
    }

    [Fact]
    public void Status_reports_each_protection_on_its_own()
    {
        harness.Config = new PluginConfig
        {
            ProtectVoxelsFromMissiles = true,
            ProtectVoxelsFromMeteors = false,
            ProtectVoxelsFromGridCollisions = true,
        };

        Assert.Equal(
            "Voxel protection: missiles on, meteors off, grid collisions on.",
            Reply(Callers.Admin, "!ess admin voxels protect status")
        );
    }

    [Fact]
    public void Missiles_switches_only_the_missile_protection()
    {
        PluginConfig config = new PluginConfig();
        harness.Config = config;

        Assert.Equal("Missile voxel protection on.", Reply(Callers.Admin, "!ess admin voxels protect missiles on"));

        Assert.True(config.ProtectVoxelsFromMissiles);
        Assert.False(config.ProtectVoxelsFromMeteors);
        Assert.False(config.ProtectVoxelsFromGridCollisions);

        Assert.Equal("Missile voxel protection off.", Reply(Callers.Admin, "!ess admin voxels protect missiles off"));
        Assert.False(config.ProtectVoxelsFromMissiles);
    }

    [Fact]
    public void Meteors_switches_only_the_meteor_protection()
    {
        PluginConfig config = new PluginConfig();
        harness.Config = config;

        Assert.Equal("Meteor voxel protection on.", Reply(Callers.Admin, "!ess admin voxels protect meteors true"));

        Assert.False(config.ProtectVoxelsFromMissiles);
        Assert.True(config.ProtectVoxelsFromMeteors);
        Assert.False(config.ProtectVoxelsFromGridCollisions);

        Assert.Equal("Meteor voxel protection off.", Reply(Callers.Admin, "!ess admin voxels protect meteors false"));
        Assert.False(config.ProtectVoxelsFromMeteors);
    }

    [Fact]
    public void Collisions_switches_only_the_grid_collision_protection()
    {
        PluginConfig config = new PluginConfig();
        harness.Config = config;

        Assert.Equal(
            "Grid collision voxel protection on.",
            Reply(Callers.Admin, "!ess admin voxels protect collisions yes")
        );

        Assert.False(config.ProtectVoxelsFromMissiles);
        Assert.False(config.ProtectVoxelsFromMeteors);
        Assert.True(config.ProtectVoxelsFromGridCollisions);

        Assert.Equal(
            "Grid collision voxel protection off.",
            Reply(Callers.Admin, "!ess admin voxels protect collisions no")
        );
        Assert.False(config.ProtectVoxelsFromGridCollisions);
    }

    [Fact]
    public void A_protection_that_is_set_shows_in_the_status()
    {
        harness.Config = new PluginConfig();

        Reply(Callers.Admin, "!ess admin voxels protect meteors on");

        Assert.Equal(
            "Voxel protection: missiles off, meteors on, grid collisions off.",
            Reply(Callers.Admin, "!ess admin voxels protect status")
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Owner_and_console_can_switch_a_protection(bool console)
    {
        PluginConfig config = new PluginConfig();
        harness.Config = config;

        Assert.Equal(
            "Missile voxel protection on.",
            Reply(console ? Callers.Console : Callers.Owner, "!ess admin voxels protect missiles on")
        );
        Assert.True(config.ProtectVoxelsFromMissiles);
    }

    [Theory]
    [InlineData("!ess admin voxels protect status")]
    [InlineData("!ess admin voxels protect missiles on")]
    [InlineData("!ess admin voxels protect meteors on")]
    [InlineData("!ess admin voxels protect collisions on")]
    public void With_no_configuration_loaded_every_protect_command_says_so(string line)
    {
        harness.Config = null;

        Assert.Equal(NotLoaded, Reply(Callers.Admin, line));
        Assert.Empty(harness.Failures);
    }

    [Fact]
    public void A_value_that_is_not_true_or_false_is_refused_and_changes_nothing()
    {
        PluginConfig config = new PluginConfig();
        harness.Config = config;

        string? text = Reply(Callers.Admin, "!ess admin voxels protect missiles maybe");

        Assert.NotNull(text);
        Assert.StartsWith("'maybe' is not a valid true/false for <enabled>. Usage: ", text, StringComparison.Ordinal);
        Assert.False(config.ProtectVoxelsFromMissiles);
    }
}
