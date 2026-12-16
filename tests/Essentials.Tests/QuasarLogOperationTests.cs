using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EssentialsQuasar.Services;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quasar.Plugin.Abstractions;
using Quasar.Plugin.Abstractions.Companion;
using Quasar.Plugin.Abstractions.Discord;
using Quasar.Plugin.Abstractions.Manifests;
using Quasar.Plugin.Abstractions.Operations;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The Quasar side of the Discord log relay: the background relay that posts what the server drains,
/// and the page operations that drain, post and test. They run against a fake companion and a fake bot,
/// so what is checked is which messages go to which channel, under which server name.
/// </summary>
public sealed class QuasarLogOperationTests
{
    private const string ErrorEntry =
        """{"level":"Error","logger":"Essentials","message":"it broke","handlers":[{"channelId":"111","rolePings":"","userPings":"","includeStackTrace":false}]}""";

    private static string Drain(string entries, string? serverName = null) =>
        "{\"success\":true,"
        + (serverName == null ? "" : "\"serverName\":\"" + serverName + "\",")
        + "\"entries\":["
        + entries
        + "]}";

    [Fact]
    public async Task The_relay_posts_each_entry_under_the_servers_quasar_name_when_the_server_sends_none()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Responses["s1|log.drain"] = Drain(ErrorEntry);
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        (string channel, string text) = Assert.Single(channels.Posts);
        Assert.Equal("111", channel);
        Assert.Equal("**Survival 1** · Error · Essentials\n```\nit broke\n```", text);
        Assert.Equal("log.drain", Assert.Single(companion.Calls).Operation);
    }

    [Fact]
    public async Task The_relay_prefers_the_name_the_server_gives_itself()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Responses["s1|log.drain"] = Drain(ErrorEntry, "UpsideDown PvE");
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.StartsWith("**UpsideDown PvE** · Error", Assert.Single(channels.Posts).Text);
    }

    [Fact]
    public async Task Servers_that_share_a_channel_each_post_under_their_own_name()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Servers.Add(new QuasarCompanionServer("s2", "agent-2", "Creative"));
        companion.Responses["s1|log.drain"] = Drain(ErrorEntry);
        companion.Responses["s2|log.drain"] = Drain(ErrorEntry);
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.Equal(2, channels.Posts.Count);
        Assert.All(channels.Posts, post => Assert.Equal("111", post.Channel));
        Assert.StartsWith("**Survival 1**", channels.Posts[0].Text);
        Assert.StartsWith("**Creative**", channels.Posts[1].Text);
    }

    [Fact]
    public async Task The_relay_puts_the_pings_of_each_handler_on_its_own_post()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Responses["s1|log.drain"] = Drain(
            """
            {"level":"Fatal","logger":"Essentials","message":"down","handlers":[
              {"channelId":"111","rolePings":"5","userPings":"6"},
              {"channelId":"222","rolePings":"","userPings":""}]}
            """
        );
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.Equal(2, channels.Posts.Count);
        Assert.Equal("111", channels.Posts[0].Channel);
        Assert.StartsWith("<@&5> <@6>\n**Survival 1**", channels.Posts[0].Text);
        Assert.Equal("222", channels.Posts[1].Channel);
        Assert.StartsWith("**Survival 1**", channels.Posts[1].Text);
    }

    [Fact]
    public async Task A_long_entry_is_posted_as_the_cut_entry_and_then_the_whole_entry()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        string message = new string('m', 3000);
        companion.Responses["s1|log.drain"] = Drain(
            "{\"level\":\"Error\",\"logger\":\"Essentials\",\"message\":\""
                + message
                + "\",\"handlers\":[{\"channelId\":\"111\"}]}"
        );
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.Equal(3, channels.Posts.Count);
        Assert.All(channels.Posts, post => Assert.True(post.Text.Length <= 2000));
        Assert.StartsWith("Full entry:\n```\n", channels.Posts[1].Text);
    }

    [Fact]
    public async Task A_notice_about_dropped_entries_is_posted_under_the_server_name()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Responses["s1|log.drain"] = Drain(
            """{"kind":"notice","level":"Warning","logger":"Essentials Discord","message":"Rate limit reached for handler **Errors**. Dropped 2 log entries.","handlers":[{"channelId":"111","name":"Errors"}]}"""
        );
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.Equal(
            "**Survival 1**\nRate limit reached for handler **Errors**. Dropped 2 log entries.",
            Assert.Single(channels.Posts).Text
        );
    }

    [Fact]
    public async Task A_channel_that_refuses_a_post_does_not_stop_the_other_channels_or_servers()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Servers.Add(new QuasarCompanionServer("s2", "agent-2", "Creative"));
        companion.Responses["s1|log.drain"] = Drain(
            """{"level":"Error","logger":"Essentials","message":"a","handlers":[{"channelId":"111"},{"channelId":"222"}]}"""
        );
        companion.Responses["s2|log.drain"] = Drain(ErrorEntry);
        RecordingChannels channels = new() { RefuseChannel = "111" };

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.Equal(new[] { "111", "222", "111" }, channels.Posts.Select(post => post.Channel).ToArray());
    }

    [Fact]
    public async Task A_server_that_cannot_be_drained_is_skipped_and_a_bad_answer_is_ignored()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("down", "agent-0", "Down"));
        companion.Servers.Add(new QuasarCompanionServer("odd", "agent-9", "Odd"));
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Failing.Add("down|log.drain");
        companion.Responses["odd|log.drain"] = """{"success":false,"error":"no"}""";
        companion.Responses["s1|log.drain"] = Drain(ErrorEntry);
        RecordingChannels channels = new();

        await Relay(companion, channels).DeliverOnceAsync(CancellationToken.None);

        Assert.StartsWith("**Survival 1**", Assert.Single(channels.Posts).Text);
    }

    [Fact]
    public async Task Drained_entries_come_back_as_the_messages_their_handlers_post()
    {
        using Fixture fixture = new();
        fixture.Companion.Servers.Add(new QuasarCompanionServer("server-1", "agent-1", "Survival 1"));
        fixture.Companion.Responses["server-1|log.drain"] = Drain(
            """
            {"level":"Error","logger":"Essentials","message":"it broke","handlers":[
              {"channelId":"111","rolePings":"5"},{"channelId":"222","rolePings":"5"},{"channelId":"333"}]}
            """
        );

        LogsDrainResponse result = await fixture.InvokeAsync<LogsDrainResponse>(
            EssentialsOperations.LogsDrain,
            new LogsDrainRequest { ServerId = "server-1", Max = 10 }
        );

        Assert.Equal(2, result.Entries.Count);
        LogEntryDto pinged = result.Entries[0];
        Assert.Equal(["111", "222"], pinged.ChannelIds);
        Assert.Equal("<@&5>\n**Survival 1** · Error · Essentials\n```\nit broke\n```", Assert.Single(pinged.Messages));
        Assert.Equal(pinged.Messages[0], pinged.Text);
        Assert.Equal(["333"], result.Entries[1].ChannelIds);
        Assert.StartsWith("**Survival 1**", result.Entries[1].Text);
    }

    [Fact]
    public async Task A_long_drained_entry_keeps_every_message_and_reads_as_them_joined()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["server-1|log.drain"] = Drain(
            "{\"level\":\"Error\",\"logger\":\"Essentials\",\"message\":\""
                + new string('m', 3000)
                + "\",\"handlers\":[{\"channelId\":\"111\"}]}",
            "World"
        );

        LogsDrainResponse result = await fixture.InvokeAsync<LogsDrainResponse>(
            EssentialsOperations.LogsDrain,
            new LogsDrainRequest { ServerId = "server-1", Max = 10 }
        );

        LogEntryDto entry = Assert.Single(result.Entries);
        Assert.Equal(3, entry.Messages.Count);
        Assert.Equal(string.Join("\n\n", entry.Messages), entry.Text);
        Assert.StartsWith("**World**", entry.Messages[0]);
    }

    [Fact]
    public async Task Posting_sends_each_message_of_an_entry_to_each_of_its_channels_in_order()
    {
        using Fixture fixture = new();

        LogsPostResponse result = await fixture.InvokeUploadAsync<LogsPostResponse>(
            EssentialsOperations.LogsPost,
            new LogsPostUploadRequest { ServerId = "server-1" },
            """{"entries":[{"text":"one\n\ntwo","channelIds":["111","222"],"messages":["one","two"]}]}"""
        );

        Assert.Equal(1, result.Posted);
        Assert.Equal(
            new[] { "111:one", "111:two", "222:one", "222:two" },
            fixture.Discord.Posts.Select(post => post.Channel + ":" + post.Text).ToArray()
        );
    }

    [Fact]
    public async Task Posting_an_entry_from_an_older_page_sends_its_text()
    {
        using Fixture fixture = new();

        await fixture.InvokeUploadAsync<LogsPostResponse>(
            EssentialsOperations.LogsPost,
            new LogsPostUploadRequest { ServerId = "server-1" },
            """{"entries":[{"text":"line one","channelIds":["111"]}]}"""
        );

        Assert.Equal(new[] { "111:line one" }, fixture.Discord.Posts.Select(post => post.Channel + ":" + post.Text).ToArray());
    }

    [Fact]
    public async Task Posting_refuses_too_many_or_empty_messages()
    {
        using Fixture fixture = new();
        string many = string.Join(",", Enumerable.Repeat("\"m\"", 9));

        QuasarOperationException tooMany = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeUploadAsync<LogsPostResponse>(
                EssentialsOperations.LogsPost,
                new LogsPostUploadRequest { ServerId = "server-1" },
                "{\"entries\":[{\"text\":\"t\",\"channelIds\":[\"111\"],\"messages\":[" + many + "]}]}"
            )
        );
        QuasarOperationException blank = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeUploadAsync<LogsPostResponse>(
                EssentialsOperations.LogsPost,
                new LogsPostUploadRequest { ServerId = "server-1" },
                """{"entries":[{"text":"t","channelIds":["111"],"messages":["a"," "]}]}"""
            )
        );

        Assert.Equal(400, tooMany.StatusCode);
        Assert.Equal(400, blank.StatusCode);
        Assert.Empty(fixture.Discord.Posts);
    }

    [Fact]
    public async Task A_test_posts_the_handlers_test_message_and_says_where_it_went()
    {
        using Fixture fixture = new();
        fixture.Companion.Servers.Add(new QuasarCompanionServer("server-1", "agent-1", "Survival 1"));
        fixture.Companion.Responses["server-1|log.test"] = Drain(
            """
            {"kind":"test","title":"Test message","level":"Info","logger":"Essentials Discord",
             "message":"Essentials can post to this channel.\nHandler: **Errors**\nLevels: Error to Fatal",
             "handlers":[{"channelId":"111","name":"Errors","rolePings":"5","userPings":""}]}
            """,
            "UpsideDown PvE"
        );

        LogsPostResponse result = await fixture.InvokeAsync<LogsPostResponse>(
            EssentialsOperations.LogsTest,
            new LogsTestRequest { ServerId = "server-1", Handler = " Errors " }
        );

        Assert.Equal("Test message sent to <#111>.", result.Notice);
        Assert.Equal(1, result.Posted);
        Assert.Equal("111", result.ChannelId);
        Assert.Equal(["111"], result.ChannelIds);
        (string channel, string text) = Assert.Single(fixture.Discord.Posts);
        Assert.Equal("111", channel);
        Assert.Equal(
            "<@&5>\n**UpsideDown PvE** · Test message\nEssentials can post to this channel.\nHandler: **Errors**\nLevels: Error to Fatal",
            text
        );
        using JsonDocument sent = JsonDocument.Parse(fixture.Companion.LastRequest);
        Assert.Equal("Errors", sent.RootElement.GetProperty("handler").GetString());
        Assert.Equal("log.test", fixture.Companion.Calls.Single().Operation);
    }

    [Fact]
    public async Task A_test_for_every_handler_reports_the_ones_the_server_skipped()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["server-1|log.test"] =
            """
            {"success":true,"serverName":"World","problems":["Broken: Enter the Discord channel ID."],"entries":[
              {"kind":"test","title":"Test message","message":"hello","handlers":[{"channelId":"111"}]},
              {"kind":"test","title":"Test message","message":"hello","handlers":[{"channelId":"222"}]}]}
            """;
        fixture.Discord.RefuseChannel = "222";

        LogsPostResponse result = await fixture.InvokeAsync<LogsPostResponse>(
            EssentialsOperations.LogsTest,
            new LogsTestRequest { ServerId = "server-1" }
        );

        Assert.Equal(
            "Test message sent to <#111>. Discord did not accept it for <#222>. Skipped: Broken: Enter the Discord channel ID.",
            result.Notice
        );
        Assert.Equal(1, result.Posted);
    }

    [Fact]
    public async Task A_test_says_so_when_discord_takes_none_of_it()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["server-1|log.test"] = Drain(
            """{"kind":"test","title":"Test message","message":"hello","handlers":[{"channelId":"111"}]}"""
        );
        fixture.Discord.Accept = false;

        QuasarOperationException error = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeAsync<LogsPostResponse>(
                EssentialsOperations.LogsTest,
                new LogsTestRequest { ServerId = "server-1" }
            )
        );

        Assert.Equal(502, error.StatusCode);
        Assert.Contains("<#111>", error.Message);
    }

    [Fact]
    public async Task A_test_the_server_cannot_make_is_refused_with_its_reason()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["server-1|log.test"] =
            """{"success":false,"error":"Broken: Enter the Discord channel ID."}""";

        QuasarOperationException error = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeAsync<LogsPostResponse>(
                EssentialsOperations.LogsTest,
                new LogsTestRequest { ServerId = "server-1", Handler = "Broken" }
            )
        );

        Assert.Equal(400, error.StatusCode);
        Assert.Contains("Enter the Discord channel ID.", error.Message);
        Assert.Empty(fixture.Discord.Posts);
    }

    [Fact]
    public async Task A_test_needs_a_server_and_a_reasonable_handler_name()
    {
        using Fixture fixture = new();

        QuasarOperationException noServer = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeAsync<LogsPostResponse>(EssentialsOperations.LogsTest, new LogsTestRequest())
        );
        QuasarOperationException longName = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeAsync<LogsPostResponse>(
                EssentialsOperations.LogsTest,
                new LogsTestRequest { ServerId = "server-1", Handler = new string('h', 300) }
            )
        );

        Assert.Equal(400, noServer.StatusCode);
        Assert.Equal(400, longName.StatusCode);
        Assert.Empty(fixture.Companion.Calls);
    }

    [Fact]
    public async Task The_player_list_returns_the_players_the_server_reports_and_skips_rows_without_a_steam_id()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["server-1|players.list"] =
            """
            {"success":true,"players":[
              {"name":"Alice","steamId":"76561198000000001"},
              {"name":"Nameless","steamId":""},
              {"name":"Bob","steamId":"76561198000000002"}]}
            """;

        PlayersListResponse result = await fixture.InvokeAsync<PlayersListResponse>(
            EssentialsOperations.PlayersList,
            new ServerIdRequest { ServerId = "server-1" }
        );

        Assert.Equal(["76561198000000001", "76561198000000002"], result.Players.Select(player => player.SteamId));
        Assert.Equal(["Alice", "Bob"], result.Players.Select(player => player.Name));
        Assert.Equal("players.list", Assert.Single(fixture.Companion.Calls).Operation);
    }

    [Fact]
    public async Task The_player_list_is_refused_with_the_servers_reason_and_needs_a_server()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["server-1|players.list"] =
            """{"success":false,"error":"The server is not ready."}""";

        QuasarOperationException failed = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeAsync<PlayersListResponse>(
                EssentialsOperations.PlayersList,
                new ServerIdRequest { ServerId = "server-1" }
            )
        );
        QuasarOperationException noServer = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeAsync<PlayersListResponse>(
                EssentialsOperations.PlayersList,
                new ServerIdRequest()
            )
        );

        Assert.Equal(400, failed.StatusCode);
        Assert.Contains("The server is not ready.", failed.Message);
        Assert.Equal(400, noServer.StatusCode);
    }

    [Fact]
    public void The_config_schema_carries_the_row_the_editor_adds_to_a_list()
    {
        using JsonDocument document = JsonDocument.Parse(
            """
            {"success":true,"tabs":[],"sections":[],"options":[
              {"name":"DiscordLogHandlers","kind":"list","value":[],
               "itemDefault":{"Name":"","ChannelId":"","Enabled":true,"MinLevel":"Warning","MaxLevel":"Fatal"}},
              {"name":"DiscordRolePermissions","kind":"list","value":[],"itemDefault":null},
              {"name":"Motd","kind":"string","value":""}]}
            """
        );

        ConfigSchemaDto schema = ConfigSchemaDto.From(document.RootElement);

        JsonElement added = schema.Options[0].ItemDefault!.Value;
        Assert.Equal(JsonValueKind.Object, added.ValueKind);
        Assert.True(added.GetProperty("Enabled").GetBoolean());
        Assert.Equal("Warning", added.GetProperty("MinLevel").GetString());
        Assert.Equal("Fatal", added.GetProperty("MaxLevel").GetString());
        Assert.Equal("", added.GetProperty("ChannelId").GetString());
        Assert.Null(schema.Options[1].ItemDefault);
        Assert.Null(schema.Options[2].ItemDefault);
    }

    [Fact]
    public async Task A_channel_that_keeps_refusing_is_warned_about_once_and_again_when_it_recovers()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Responses["s1|log.drain"] = Drain(ErrorEntry);
        RecordingChannels channels = new() { Accept = false };
        RecordingLogger<EssentialsLogRelay> logger = new();
        EssentialsLogRelay relay = new(
            new EssentialsCompanion(companion),
            channels,
            logger
        );

        await relay.DeliverOnceAsync(CancellationToken.None);
        await relay.DeliverOnceAsync(CancellationToken.None);
        await relay.DeliverOnceAsync(CancellationToken.None);

        var warning = Assert.Single(logger.At(LogLevel.Warning));
        Assert.Contains("Discord channel 111", warning.Message, StringComparison.Ordinal);
        Assert.Contains("did not accept the post", warning.Message, StringComparison.Ordinal);

        channels.Accept = true;
        await relay.DeliverOnceAsync(CancellationToken.None);

        var recovered = Assert.Single(logger.At(LogLevel.Information));
        Assert.Contains("Discord channel 111 works again after 3 failures", recovered.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_cannot_be_drained_is_logged_as_a_warning_with_its_exception()
    {
        FakeCompanion companion = new();
        companion.Servers.Add(new QuasarCompanionServer("s1", "agent-1", "Survival 1"));
        companion.Failing.Add("s1|log.drain");
        RecordingLogger<EssentialsLogRelay> logger = new();
        EssentialsLogRelay relay = new(
            new EssentialsCompanion(companion),
            new RecordingChannels(),
            logger
        );

        await relay.DeliverOnceAsync(CancellationToken.None);
        await relay.DeliverOnceAsync(CancellationToken.None);

        var warning = Assert.Single(logger.At(LogLevel.Warning));
        Assert.Contains("Draining Essentials logs from Survival 1 failed", warning.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(warning.Exception);
    }

    private static EssentialsLogRelay Relay(FakeCompanion companion, RecordingChannels channels) =>
        new(
            new EssentialsCompanion(companion),
            channels,
            NullLogger<EssentialsLogRelay>.Instance
        );

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly string root;
        private readonly QuasarOperationContext context;

        public Fixture()
        {
            root = Path.Combine(
                Path.GetTempPath(),
                "essentials-quasar-log-tests",
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);

            Companion = new FakeCompanion();
            Discord = new RecordingChannels();

            ServiceCollection services = new();
            services.AddSingleton<IQuasarCompanionChannel>(Companion);
            services.AddSingleton<IQuasarDiscordChannels>(Discord);
            services.AddSingleton<EssentialsCompanion>();
            services.AddSingleton(
                new EssentialsConfigProfiles(Path.Combine(root, "profiles.json"))
            );
            services.AddSingleton(new EssentialsHomesBackup(Path.Combine(root, "backups")));
            services.AddSingleton(new EssentialsHomesSync(Path.Combine(root, "central.json")));
            EssentialsUiOperations.Register(services, Context());
            provider = services.BuildServiceProvider();
            context = new QuasarOperationContext(
                new ClaimsPrincipal(new ClaimsIdentity()),
                provider
            );
        }

        public FakeCompanion Companion { get; }

        public RecordingChannels Discord { get; }

        public async Task<T> InvokeAsync<T>(string operation, object request)
        {
            QuasarOperation registered = Operation(operation);
            object? result = await registered.InvokeAsync(
                context,
                JsonSerializer.SerializeToElement(request),
                CancellationToken.None
            );
            return Assert.IsType<T>(result);
        }

        public async Task<T> InvokeUploadAsync<T>(string operation, object request, string body)
        {
            QuasarOperation registered = Operation(operation);
            using MemoryStream upload = new(System.Text.Encoding.UTF8.GetBytes(body));
            QuasarOperationContext uploadContext = context with
            {
                Upload = upload,
                VerifyAccess = _ => Task.CompletedTask,
            };
            object? result = await registered.InvokeAsync(
                uploadContext,
                JsonSerializer.SerializeToElement(request),
                CancellationToken.None
            );
            return Assert.IsType<T>(result);
        }

        private QuasarOperation Operation(string operation) =>
            provider
                .GetServices<QuasarOperation>()
                .Single(candidate => candidate.OperationId == operation);

        public void Dispose()
        {
            provider.Dispose();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
                // Test cleanup only.
            }
        }

        private QuasarPluginContext Context() =>
            new()
            {
                Manifest = new QuasarPluginManifest
                {
                    Id = EssentialsOperations.PluginId,
                    DisplayName = "Essentials",
                    Version = "test",
                    EntryAssembly = "EssentialsQuasar.dll",
                    EntryType = "EssentialsQuasar.QuasarEssentialsPlugin",
                    ProjectPath = "QuasarPlugin/Essentials.Quasar/Essentials.Quasar.csproj",
                },
                InstallDirectory = root,
                PluginDirectory = root,
                CacheDirectory = root,
                Configuration = new ConfigurationBuilder().Build(),
                Environment = new TestEnvironment { ContentRootPath = root },
            };
    }

    private sealed class FakeCompanion : IQuasarCompanionChannel
    {
        public List<QuasarCompanionServer> Servers { get; } = [];

        /// <summary>Answers by "serverId|operation", then by the operation alone.</summary>
        public Dictionary<string, string> Responses { get; } = new(StringComparer.Ordinal);

        /// <summary>The "serverId|operation" pairs that throw.</summary>
        public HashSet<string> Failing { get; } = new(StringComparer.Ordinal);

        public List<(string ServerId, string Operation)> Calls { get; } = [];

        public string LastRequest { get; private set; } = "";

        public IReadOnlyList<QuasarCompanionServer> GetConnectedServers() => Servers;

        public Task<TResponse> SendAsync<TRequest, TResponse>(
            string serverId,
            string companionPluginId,
            string operation,
            TRequest request,
            CancellationToken cancellationToken
        )
        {
            Calls.Add((serverId, operation));
            LastRequest = JsonSerializer.Serialize(request);
            string key = serverId + "|" + operation;
            if (Failing.Contains(key))
                throw new InvalidOperationException("The server is not reachable.");

            string json =
                Responses.TryGetValue(key, out string? specific) ? specific
                : Responses.TryGetValue(operation, out string? general) ? general
                : """{"success":true}""";
            using JsonDocument document = JsonDocument.Parse(json);
            return Task.FromResult((TResponse)(object)document.RootElement.Clone());
        }
    }

    // Quasar posts every message with allowed mentions off, so a ping line only shows who would be pinged.
    // This fails the day Quasar adds a way to post with mentions: then the relay must use it, and the ping
    // text in the config description and the docs must be changed.
    [Fact]
    public void Quasar_offers_no_way_to_post_a_mention_that_notifies_so_pings_are_text_only()
    {
        System.Reflection.MethodInfo post = Assert.Single(
            typeof(IQuasarDiscordChannels).GetMethods(),
            method => method.Name == "PostAsync"
        );

        Assert.Equal(
            new[] { typeof(string), typeof(string), typeof(CancellationToken) },
            post.GetParameters().Select(parameter => parameter.ParameterType).ToArray()
        );
    }

    private sealed class RecordingChannels : IQuasarDiscordChannels
    {
        public bool Accept { get; set; } = true;

        public string? RefuseChannel { get; set; }

        public List<(string Channel, string Text)> Posts { get; } = [];

        public Task<bool> PostAsync(string channelId, string text, CancellationToken token)
        {
            Posts.Add((channelId, text));
            return Task.FromResult(Accept && channelId != RefuseChannel);
        }
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Essentials.Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
