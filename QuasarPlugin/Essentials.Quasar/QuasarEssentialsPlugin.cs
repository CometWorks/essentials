#nullable enable
using System.Reflection;
using EssentialsQuasar.Discord;
using EssentialsQuasar.Pages;
using EssentialsQuasar.Services;
using EssentialsQuasar.Ui;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quasar.Plugin.Abstractions;
using Quasar.Plugin.Abstractions.Companion;
using Quasar.Plugin.Abstractions.Discord;
using Quasar.Plugin.Abstractions.Extensions;
using Quasar.Plugin.Abstractions.Navigation;
using Quasar.Plugin.Abstractions.Security;

namespace EssentialsQuasar;

/// <summary>
/// Quasar worker adapter for Essentials. It registers the browser page, the SDK
/// operations the page calls, the Discord command and the log relay; all game
/// state comes from the Essentials Magnetar companion through the companion
/// channel and never reaches the browser directly.
/// </summary>
public sealed class QuasarEssentialsPlugin : IQuasarPlugin
{
    public const string PluginId = EssentialsOperations.PluginId;

    private const string Icon =
        "<svg viewBox=\"0 0 24 24\" width=\"20\" height=\"20\" fill=\"currentColor\" aria-hidden=\"true\">"
        + "<path d=\"M12 2 3 7l9 5 9-5-9-5zm0 12L3 9v7l9 5 9-5V9l-9 5z\"/></svg>";

    public string Id => PluginId;

    public string DisplayName => EssentialsIdentity.DisplayName;

    public void ConfigureServices(IServiceCollection services, QuasarPluginContext context)
    {
        services.AddSingleton<EssentialsCompanion>();
        services.AddSingleton(
            new EssentialsHomesBackup(
                System.IO.Path.Combine(
                    context.InstallDirectory,
                    "essentials-homes-backups" + EssentialsIdentity.DataSuffix
                )
            )
        );
        services.AddSingleton(sp => new EssentialsHomesSync(
            System.IO.Path.Combine(
                context.InstallDirectory,
                "essentials-homes-central" + EssentialsIdentity.DataSuffix + ".json"
            ),
            sp.GetRequiredService<ILogger<EssentialsHomesSync>>()
        ));
        services.AddSingleton(sp => new EssentialsConfigProfiles(
            System.IO.Path.Combine(
                context.InstallDirectory,
                "essentials-config-profiles" + EssentialsIdentity.DataSuffix + ".json"
            ),
            sp.GetRequiredService<ILogger<EssentialsConfigProfiles>>()
        ));
        EssentialsUiOperations.Register(services, context);
        services.AddHostedService<EssentialsHomesSyncService>();
        services.AddSingleton<EssentialsProfileAssignmentService>();
        services.AddHostedService(sp => sp.GetRequiredService<EssentialsProfileAssignmentService>());
        services.AddHostedService<EssentialsLogRelay>();
        services.AddSingleton<IQuasarDiscordCommand, EssentialsDiscordCommand>();
        services.AddSingleton<IQuasarDiscordInteractionHandler, EssentialsInteractionButtons>();
    }

    public void ConfigureEndpoints(IEndpointRouteBuilder endpoints, QuasarPluginContext context)
    {
        // The page is served from the browser assembly and calls the registered
        // SDK operations; the worker needs no extra HTTP endpoint.
    }

    public IEnumerable<Assembly> GetRazorAssemblies()
    {
        // Quasar 1.8 loads this separate assembly into its browser dashboard and
        // verifies it against the browserAssembly declared in quasar-plugin.json.
        yield return typeof(EssentialsPage).Assembly;
    }

    public IEnumerable<QuasarNavItem> GetNavItems()
    {
        yield return new QuasarNavItem(
            EssentialsIdentity.DisplayName,
            EssentialsIdentity.Route,
            Icon,
            QuasarNavZones.Main,
            800,
            QuasarPolicyNames.CanEditConfigs
        );
    }

    public IEnumerable<QuasarExtensionContribution> GetExtensions() =>
        Array.Empty<QuasarExtensionContribution>();
}
