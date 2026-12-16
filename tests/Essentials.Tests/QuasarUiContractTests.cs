using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using EssentialsQuasar;
using EssentialsQuasar.Discord;
using EssentialsQuasar.Pages;
using EssentialsQuasar.Services;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Quasar.Plugin.Abstractions;
using Quasar.Plugin.Abstractions.Manifests;
using Quasar.Plugin.Abstractions.Operations;
using Quasar.Plugin.Abstractions.Security;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// Guards the Quasar 1.7 split: the page is a Razor component in the browser
/// assembly, and the worker adapter registers every operation the page calls with
/// a valid id and a policy. A mismatch would only show up on a live dashboard.
/// </summary>
public sealed class QuasarUiContractTests
{
    [Fact]
    public void BrowserAssemblyDeclaresTheEssentialsPage()
    {
        Assembly assembly = typeof(EssentialsPage).Assembly;

#if ESSENTIALS_TEST_IDENTITY
        const string expectedAssembly = "Essentials.Quasar.Browser.Test";
        Type routePage = typeof(EssentialsTestRoute);
#else
        const string expectedAssembly = "Essentials.Quasar.Browser";
        Type routePage = typeof(EssentialsRoute);
#endif
        Assert.Equal(expectedAssembly, assembly.GetName().Name);

        RouteAttribute route = Assert.Single(
            routePage.GetCustomAttributes<RouteAttribute>()
        );
        Assert.Equal(EssentialsIdentity.Route, route.Template);

        AuthorizeAttribute authorize = Assert.Single(
            routePage.GetCustomAttributes<AuthorizeAttribute>()
        );
        Assert.Equal("CanEditConfigs", authorize.Policy);

        Assert.Empty(typeof(EssentialsPage).GetCustomAttributes<RouteAttribute>());
    }

    [Fact]
    public void BrowserAssemblyDoesNotReferenceTheWorkerOrQuasarServerTypes()
    {
        HashSet<string> references = typeof(EssentialsPage)
            .Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? "")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain("EssentialsQuasar", references);
        Assert.DoesNotContain("Quasar.Plugin.Abstractions", references);
        Assert.DoesNotContain("ServerPlugin", references);
        Assert.DoesNotContain("Magnetar.Protocol", references);
    }

    [Fact]
    public void OperationIdsAreUniqueLowercaseIdentifiers()
    {
        string[] ids = typeof(EssentialsOperations)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.True(QuasarOperation.IsIdentifier(id)));
        Assert.Contains(EssentialsOperations.PluginId, ids);
    }

    [Fact]
    public void WorkerRegistersEveryBrowserOperation()
    {
        ServiceCollection services = new();
        EssentialsUiOperations.Register(services, Context());

        List<QuasarOperation> operations = services
            .Where(descriptor => descriptor.ServiceType == typeof(QuasarOperation))
            .Select(descriptor => (QuasarOperation)descriptor.ImplementationInstance!)
            .ToList();

        string[] expected = typeof(EssentialsOperations)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .Where(id => id != EssentialsOperations.PluginId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, operations.Select(op => op.OperationId).OrderBy(id => id, StringComparer.Ordinal));
        Assert.All(
            operations,
            operation =>
            {
                Assert.Equal(EssentialsOperations.PluginId, operation.PluginId);
                Assert.NotEmpty(operation.DefaultPolicies);
                Assert.True(QuasarOperation.IsIdentifier(operation.OperationId));
            }
        );
    }

    [Fact]
    public void ReadAndChangeOperationsUseTheRightPolicies()
    {
        ServiceCollection services = new();
        EssentialsUiOperations.Register(services, Context());

        Dictionary<string, QuasarOperation> operations = services
            .Where(descriptor => descriptor.ServiceType == typeof(QuasarOperation))
            .Select(descriptor => (QuasarOperation)descriptor.ImplementationInstance!)
            .ToDictionary(operation => operation.OperationId, StringComparer.Ordinal);

        Assert.Equal(QuasarOperationKind.Json, operations[EssentialsOperations.State].Kind);
        Assert.Equal(QuasarOperationEffect.Read, operations[EssentialsOperations.State].Metadata.Effect);
        Assert.Equal(
            QuasarPolicyNames.CanEditConfigs,
            Assert.Single(operations[EssentialsOperations.State].DefaultPolicies)
        );
        Assert.Equal(QuasarOperationKind.Upload, operations[EssentialsOperations.ConfigApply].Kind);
        Assert.Equal(QuasarOperationEffect.Change, operations[EssentialsOperations.ConfigApply].Metadata.Effect);
        Assert.Equal(
            QuasarPolicyNames.CanEditConfigs,
            Assert.Single(operations[EssentialsOperations.ConfigApply].DefaultPolicies)
        );
        Assert.Equal(QuasarOperationKind.Upload, operations[EssentialsOperations.ProfilesSave].Kind);
        Assert.Equal(QuasarOperationKind.Upload, operations[EssentialsOperations.LogsPost].Kind);
        Assert.Equal(
            QuasarOperationEffect.Change,
            operations[EssentialsOperations.LogsDrain].Metadata.Effect
        );
        Assert.Equal(
            QuasarPolicyNames.CanControlServers,
            Assert.Single(operations[EssentialsOperations.LogsDrain].DefaultPolicies)
        );
        Assert.Equal(
            QuasarPolicyNames.CanControlServers,
            Assert.Single(operations[EssentialsOperations.HomesClear].DefaultPolicies)
        );
        Assert.Equal(
            QuasarPolicyNames.CanControlServers,
            Assert.Single(operations[EssentialsOperations.CommandsRun].DefaultPolicies)
        );
    }

    [Fact]
    public void WorkerAdapterMatchesTheDeclaredBrowserContract()
    {
        QuasarEssentialsPlugin plugin = new();

        Assert.Equal(EssentialsOperations.PluginId, plugin.Id);
        Assert.Contains(typeof(EssentialsPage).Assembly, plugin.GetRazorAssemblies());
    }

    [Fact]
    public void MagnetarManifestMatchesTheIdentity()
    {
        string root = FindRepositoryRoot();
        string manifestFile = EssentialsIdentity.IsTestIdentity
            ? Path.Combine("tests", "test-identity", "EssentialsTest.xml")
            : "Essentials.xml";
        string expectedId = EssentialsIdentity.IsTestIdentity
            ? "9C4E7A21-6B3D-4F8A-9E2C-5A1D7B0F3C64"
            : "DF09925B-6D53-41F2-899C-CA6214B5DD6F";

        XDocument manifest = XDocument.Load(Path.Combine(root, manifestFile));
        Assert.Equal(expectedId, manifest.Root?.Element("Id")?.Value);
        Assert.Equal(EssentialsIdentity.CompanionPluginId, manifest.Root?.Element("FriendlyName")?.Value);
        Assert.Equal(EssentialsIdentity.CompanionPluginId, ServerPlugin.Plugin.CompanionPluginIdValue);
        Assert.Equal(EssentialsIdentity.CompanionPluginId, ServerPlugin.Plugin.Name);
    }

    [Fact]
    public void DiscordInteractionPrefixMatchesTheIdentity()
    {
        EssentialsInteractionButtons handler = new(
            null!,
            NullLogger<EssentialsInteractionButtons>.Instance
        );

        Assert.Equal(EssentialsIdentity.DiscordCommandName, handler.CustomIdPrefix);
    }

    [Fact]
    public void ManifestDeclaresTheBrowserAssemblyAndPluginId()
    {
        string root = FindRepositoryRoot();
        string manifestFile = EssentialsIdentity.IsTestIdentity
            ? "quasar-plugin.test.json"
            : "quasar-plugin.json";
        string json = File.ReadAllText(Path.Combine(root, manifestFile));
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
        System.Text.Json.JsonElement manifest = document.RootElement;

        Assert.Equal(EssentialsOperations.PluginId, manifest.GetProperty("id").GetString());
        Assert.Equal(
            EssentialsIdentity.IsTestIdentity
                ? "Essentials.Quasar.Browser.Test.dll"
                : "Essentials.Quasar.Browser.dll",
            manifest.GetProperty("browserAssembly").GetString()
        );
        Assert.Equal(1, manifest.GetProperty("browserSdkVersion").GetInt32());
        Assert.Equal(
            typeof(QuasarEssentialsPlugin).Assembly.GetName().Name + ".dll",
            manifest.GetProperty("entryAssembly").GetString()
        );

        JsonElement companions = manifest.GetProperty("companionPlugins");
        Assert.Equal(1, companions.GetArrayLength());
        Assert.Equal(EssentialsIdentity.CompanionPluginId, companions[0].GetProperty("id").GetString());

        string assets = manifest.GetProperty("staticAssets").GetString()!;
        Assert.EndsWith("Essentials.Quasar.Browser/wwwroot", assets);
        Assert.True(
            File.Exists(
                Path.Combine(
                    root,
                    assets.Replace('/', Path.DirectorySeparatorChar),
                    "essentials.css"
                )
            )
        );
    }

    private static QuasarPluginContext Context()
    {
        string root = Path.Combine(Path.GetTempPath(), "essentials-quasar-contract-tests");
        Directory.CreateDirectory(root);
        return new QuasarPluginContext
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

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "quasar-plugin.json")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find the repository root.");
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Essentials.Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
