using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EssentialsQuasar.Services;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Quasar.Plugin.Abstractions;
using Quasar.Plugin.Abstractions.Companion;
using Quasar.Plugin.Abstractions.Discord;
using Quasar.Plugin.Abstractions.Manifests;
using Quasar.Plugin.Abstractions.Operations;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Exercises the worker side of the browser contract with a fake companion: the
/// page gets the inner config object, applies a bare config object and finds the
/// PascalCase Discord handler that Newtonsoft writes.
/// </summary>
public sealed class QuasarUiOperationTests
{
    [Fact]
    public async Task StateReturnsTheInnerConfigObject()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["status"] =
            """{"success":true,"plugin":"Essentials","version":"1.2.0","enabled":true,"worldLoaded":true,"sessionName":"Test"}""";
        fixture.Companion.Responses["config.schema"] =
            """{"success":true,"tabs":[],"sections":[],"options":[]}""";
        fixture.Companion.Responses["config.get"] =
            """{"success":true,"config":{"Enabled":true,"Motd":"hello"}}""";

        StateResponse state = await fixture.InvokeAsync<StateResponse>(
            EssentialsOperations.State,
            new ServerIdRequest { ServerId = "server-1" }
        );

        Assert.True(state.Status.WorldLoaded);
        Assert.Equal(JsonValueKind.Object, state.Config.ValueKind);
        Assert.True(state.Config.GetProperty("Enabled").GetBoolean());
        Assert.Equal("hello", state.Config.GetProperty("Motd").GetString());
        Assert.DoesNotContain(
            "success",
            state.Config.EnumerateObject().Select(property => property.Name)
        );
    }

    [Fact]
    public async Task ConfigApplySendsABareConfigObject()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["config.apply"] =
            """{"success":true,"problems":[]}""";

        MessageResponse result = await fixture.InvokeUploadAsync<MessageResponse>(
            EssentialsOperations.ConfigApply,
            new ConfigApplyUploadRequest { ServerId = "server-1" },
            """{"Enabled":false}"""
        );

        Assert.Equal("Configuration applied and saved.", result.Notice);
        using JsonDocument sent = JsonDocument.Parse(fixture.Companion.LastRequest);
        JsonElement root = sent.RootElement;
        Assert.True(root.TryGetProperty("config", out JsonElement config));
        Assert.False(config.GetProperty("Enabled").GetBoolean());
        Assert.False(root.TryGetProperty("success", out _));
    }

    [Fact]
    public async Task ImportFileSendsTheUploadedBytesToTheServer()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["import.check"] =
            """{"success":true,"imported":["Motd = hi"],"skipped":[],"warnings":["w"],"errors":[]}""";

        ImportResultDto result = await fixture.InvokeUploadAsync<ImportResultDto>(
            EssentialsOperations.ImportFileCheck,
            new ImportFileUploadRequest { ServerId = "server-1", FileName = "Essentials.cfg" },
            """{"contentBase64":"PFBsdWdpbkNvbmZpZyAvPg=="}"""
        );

        Assert.True(result.Success);
        Assert.Equal(["Motd = hi"], result.Imported);
        Assert.Equal(["w"], result.Warnings);
        using JsonDocument sent = JsonDocument.Parse(fixture.Companion.LastRequest);
        Assert.Equal("PFBsdWdpbkNvbmZpZyAvPg==", sent.RootElement.GetProperty("content").GetString());
        Assert.Equal("Essentials.cfg", sent.RootElement.GetProperty("fileName").GetString());
        Assert.False(sent.RootElement.TryGetProperty("path", out _));
    }

    [Fact]
    public async Task ImportFileRefusesAnEmptyUpload()
    {
        using Fixture fixture = new();

        QuasarOperationException error = await Assert.ThrowsAsync<QuasarOperationException>(() =>
            fixture.InvokeUploadAsync<ImportResultDto>(
                EssentialsOperations.ImportFileApply,
                new ImportFileUploadRequest { ServerId = "server-1", FileName = "Essentials.cfg" },
                """{"contentBase64":""}"""
            )
        );

        Assert.Equal(400, error.StatusCode);
    }

    [Fact]
    public async Task ProfileSaveAndLoadRoundTrip()
    {
        using Fixture fixture = new();

        ProfilesResponse saved = await fixture.InvokeUploadAsync<ProfilesResponse>(
            EssentialsOperations.ProfilesSave,
            new ProfileSaveUploadRequest { Name = "test-profile" },
            """{"Enabled":false}"""
        );
        Assert.Contains("test-profile", saved.Names);

        ProfileLoadResponse loaded = await fixture.InvokeAsync<ProfileLoadResponse>(
            EssentialsOperations.ProfilesLoad,
            new ProfileLoadRequest { Name = "test-profile" }
        );
        Assert.False(loaded.Config.GetProperty("Enabled").GetBoolean());
    }

    [Fact]
    public async Task LogsDrainAcceptsTheServerResponseShape()
    {
        using Fixture fixture = new();
        fixture.Companion.Responses["log.drain"] =
            """{"success":true,"entries":[{"level":"Info","logger":"Essentials","message":"hello","handlers":[{"channelId":"111"},{"channelId":"222"},{"channelId":"111"}]}]}""";

        LogsDrainResponse result = await fixture.InvokeAsync<LogsDrainResponse>(
            EssentialsOperations.LogsDrain,
            new LogsDrainRequest { ServerId = "server-1", Max = 50 }
        );

        LogEntryDto entry = Assert.Single(result.Entries);
        Assert.Contains("hello", entry.Text);
        Assert.Equal(["111", "222"], entry.ChannelIds);
    }

    [Fact]
    public async Task LogsPostReportsDiscordRefusalInsteadOfClaimingSuccess()
    {
        using Fixture fixture = new();
        fixture.Discord.Accept = false;

        QuasarOperationException error =
            await Assert.ThrowsAsync<QuasarOperationException>(() =>
                fixture.InvokeUploadAsync<LogsPostResponse>(
                    EssentialsOperations.LogsPost,
                    new LogsPostUploadRequest { ServerId = "server-1" },
                    """{"entries":[{"text":"line one","channelIds":["12345"]}]}"""
                )
            );

        Assert.Equal(502, error.StatusCode);
    }

    [Fact]
    public async Task LogsPostSendsEachEntryToTheChannelsOfItsOwnHandlers()
    {
        using Fixture fixture = new();

        LogsPostResponse result = await fixture.InvokeUploadAsync<LogsPostResponse>(
            EssentialsOperations.LogsPost,
            new LogsPostUploadRequest { ServerId = "server-1" },
            """
            {"entries":[
              {"text":"errors only","channelIds":["111"]},
              {"text":"everything","channelIds":["222","111"]},
              {"text":"ops","channelIds":["333"]}
            ]}
            """
        );

        Assert.Equal(3, result.Posted);
        Assert.Equal(["111", "222", "333"], result.ChannelIds.Order().ToList());
        Assert.Equal(["111", "222", "111", "333"], fixture.Discord.Channels);
    }

    [Fact]
    public async Task LogsPostStopsAtTheFirstEntryAChannelRefuses()
    {
        using Fixture fixture = new();
        fixture.Discord.RefuseChannel = "222";

        LogsPostResponse result = await fixture.InvokeUploadAsync<LogsPostResponse>(
            EssentialsOperations.LogsPost,
            new LogsPostUploadRequest { ServerId = "server-1" },
            """
            {"entries":[
              {"text":"a","channelIds":["111"]},
              {"text":"b","channelIds":["111","222"]},
              {"text":"c","channelIds":["111"]}
            ]}
            """
        );

        Assert.Equal(1, result.Posted);
        Assert.Contains("1 of 3", result.Notice);
    }

    [Fact]
    public async Task LogsPostRefusesAnEntryWithNoChannel()
    {
        using Fixture fixture = new();

        QuasarOperationException error =
            await Assert.ThrowsAsync<QuasarOperationException>(() =>
                fixture.InvokeUploadAsync<LogsPostResponse>(
                    EssentialsOperations.LogsPost,
                    new LogsPostUploadRequest { ServerId = "server-1" },
                    """{"entries":[{"text":"orphan","channelIds":[]}]}"""
                )
            );

        Assert.Equal(400, error.StatusCode);
        Assert.Empty(fixture.Discord.Channels);
    }

    [Fact]
    public async Task HomesRestoreReportsTheChangedHomeCount()
    {
        using Fixture fixture = new();
        EssentialsHomesBackup backups = new(Path.Combine(fixture.Root, "backups"));
        string backupPath = backups.PathFor("server-1");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        await File.WriteAllTextAsync(
            backupPath,
            """{"homes":[{"steamId":"1","name":"base","position":[1,2,3]}],"deleted":[]}"""
        );
        fixture.Companion.Responses["homes.import-all"] =
            """{"success":true,"changed":2,"homes":2,"deleted":0}""";

        MessageResponse result = await fixture.InvokeAsync<MessageResponse>(
            EssentialsOperations.HomesRestore,
            new ServerIdRequest { ServerId = "server-1" }
        );

        Assert.Contains("2 home change", result.Notice);
        using JsonDocument sent = JsonDocument.Parse(fixture.Companion.LastRequest);
        Assert.True(sent.RootElement.TryGetProperty("homes", out _));
        Assert.False(sent.RootElement.TryGetProperty("deleted", out _));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly string root;
        private readonly QuasarOperationContext context;

        public Fixture()
        {
            root = Path.Combine(
                Path.GetTempPath(),
                "essentials-quasar-operation-tests",
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(root);

            Companion = new FakeCompanion();
            Discord = new FakeDiscordChannels();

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

        public FakeDiscordChannels Discord { get; }

        public string Root => root;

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

        public async Task<T> InvokeUploadAsync<T>(
            string operation,
            object request,
            string body
        )
        {
            QuasarOperation registered = Operation(operation);
            using MemoryStream upload = new(Encoding.UTF8.GetBytes(body));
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
        public Dictionary<string, string?> Responses { get; } = new(StringComparer.Ordinal);

        public string LastRequest { get; private set; } = "";

        public Task<TResponse> SendAsync<TRequest, TResponse>(
            string serverId,
            string companionPluginId,
            string operation,
            TRequest request,
            CancellationToken cancellationToken
        )
        {
            LastRequest = JsonSerializer.Serialize(request);
            string json =
                Responses.TryGetValue(operation, out string? configured) && configured is not null
                    ? configured
                    : """{"success":true}""";
            using JsonDocument document = JsonDocument.Parse(json);
            return Task.FromResult((TResponse)(object)document.RootElement.Clone());
        }
    }

    private sealed class FakeDiscordChannels : IQuasarDiscordChannels
    {
        public bool Accept { get; set; } = true;

        public string? RefuseChannel { get; set; }

        public List<string> Channels { get; } = [];

        public Task<bool> PostAsync(string channelId, string text, CancellationToken token)
        {
            Channels.Add(channelId);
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
