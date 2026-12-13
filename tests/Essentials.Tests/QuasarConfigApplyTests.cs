using System.Text.Json;
using ServerPlugin;
using Shared.Config;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// What a config.apply request from Quasar changes on the server: only the options the JSON names. A page
/// or a saved profile older than the server's option set must not put a newer option back to its default.
/// It runs on net10 only, because the server's JSON writer is not part of the net48 test output.
/// </summary>
public sealed class QuasarConfigApplyTests
{
    private static PluginConfig Live() =>
        new PluginConfig
        {
            Motd = "old motd",
            NewUserMotd = "keep this",
            RegionBarrierDistanceKm = 80,
            Enabled = false,
        };

    private static bool Succeeded(string reply)
    {
        using JsonDocument document = JsonDocument.Parse(reply);
        return document.RootElement.GetProperty("success").GetBoolean();
    }

    [Fact]
    public void An_option_missing_from_the_json_keeps_its_current_value()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(
            live,
            "{\"config\":{\"Motd\":\"from the page\",\"RegionBarrierDistanceKm\":10}}",
            out string reply
        );

        Assert.True(applied);
        Assert.True(Succeeded(reply));
        Assert.Equal("from the page", live.Motd);
        Assert.Equal(10, live.RegionBarrierDistanceKm);
        Assert.Equal("keep this", live.NewUserMotd);
        Assert.False(live.Enabled);
    }

    [Fact]
    public void Option_names_match_without_regard_to_case()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(live, "{\"config\":{\"motd\":\"lower case\"}}", out _);

        Assert.True(applied);
        Assert.Equal("lower case", live.Motd);
        Assert.Equal("keep this", live.NewUserMotd);
    }

    [Fact]
    public void A_config_object_without_the_config_wrapper_is_applied_too()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(live, "{\"Enabled\":true}", out _);

        Assert.True(applied);
        Assert.True(live.Enabled);
        Assert.Equal("old motd", live.Motd);
    }

    [Fact]
    public void A_json_null_for_a_named_option_is_still_applied()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(live, "{\"config\":{\"Motd\":null}}", out _);

        Assert.True(applied);
        Assert.Null(live.Motd);
    }

    [Fact]
    public void Json_that_cannot_be_read_changes_nothing()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(live, "{\"config\":", out string reply);

        Assert.False(applied);
        Assert.False(Succeeded(reply));
        Assert.Equal("old motd", live.Motd);
        Assert.Equal(80, live.RegionBarrierDistanceKm);
    }

    [Fact]
    public void A_config_that_is_not_an_object_changes_nothing()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(live, "{\"config\":[1,2]}", out string reply);

        Assert.False(applied);
        Assert.False(Succeeded(reply));
        Assert.Equal("old motd", live.Motd);
    }

    private static string Problems(string reply)
    {
        using JsonDocument document = JsonDocument.Parse(reply);
        return document.RootElement.GetProperty("problems").GetRawText();
    }

    [Fact]
    public void A_new_discord_handler_switched_on_without_a_channel_is_refused_and_nothing_changes()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(
            live,
            "{\"config\":{\"Motd\":\"changed\",\"DiscordLogHandlers\":[{\"Name\":\"New\",\"ChannelId\":\"\",\"Enabled\":true}]}}",
            out string reply
        );

        Assert.False(applied);
        Assert.False(Succeeded(reply));
        Assert.Contains("Discord handler 'New': a channel ID is required.", Problems(reply));
        Assert.Equal("old motd", live.Motd);
        Assert.Empty(live.DiscordLogHandlers ?? []);
    }

    [Fact]
    public void A_discord_handler_switched_off_without_a_channel_is_accepted()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(
            live,
            "{\"config\":{\"DiscordLogHandlers\":[{\"Name\":\"Parked\",\"ChannelId\":\"\",\"Enabled\":false}]}}",
            out string reply
        );

        Assert.True(applied);
        Assert.True(Succeeded(reply));
        Assert.Equal("Parked", Assert.Single(live.DiscordLogHandlers!).Name);
    }

    [Fact]
    public void A_discord_handler_switched_on_with_a_channel_is_accepted()
    {
        PluginConfig live = Live();

        bool applied = QuasarConfigMerge.TryApply(
            live,
            "{\"config\":{\"DiscordLogHandlers\":[{\"Name\":\"Errors\",\"ChannelId\":\"123456789012345678\",\"Enabled\":true}]}}",
            out string reply
        );

        Assert.True(applied);
        Assert.True(Succeeded(reply));
        Assert.Equal("123456789012345678", Assert.Single(live.DiscordLogHandlers!).ChannelId);
    }
}
