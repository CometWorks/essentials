using System;
using System.Collections.Generic;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Automation;
using ServerPlugin.Ports.Game;
using Shared.Config;
using Shared.Logging;

namespace ServerPlugin.Ports;

/// <summary>
/// The seam between the command classes and the game. The host creates a command module with
/// its parameterless constructor, so the module cannot be handed its dependencies; it reads
/// them from here instead. The plugin leaves the defaults, which reach the real game; a test
/// replaces them with in-memory fakes and calls <see cref="Reset"/> when it is done.
/// </summary>
public static class EssentialsPorts
{
    private static readonly IPluginLogger Silent = new NullPluginLogger();

    private static IPlayerDirectory players = new GamePlayerDirectory();
    private static IServerAdmin admin = new GameServerAdmin();
    private static IBank bank = new GameBank();
    private static IFactionDirectory factions = new GameFactionDirectory();
    private static Func<PluginConfig> config = DefaultConfig;
    private static Func<IPluginLogger> log = DefaultLog;
    private static Func<DateTime> utcNow = SystemUtcNow;
    private static IPlayerMessenger messenger = new GamePlayerMessenger();
    private static IServerLifecycle lifecycle = new GameServerLifecycle();
    private static Func<AutoCommandExecutor> autoCommands = DefaultAutoCommands;
    private static Func<IReadOnlyList<string>> legacyConfigSources = ConfigImporter.FindLegacySources;

    /// <summary>The players the server knows.</summary>
    public static IPlayerDirectory Players
    {
        get => players;
        set => players = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The server settings the administration commands change.</summary>
    public static IServerAdmin Admin
    {
        get => admin;
        set => admin = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The bank accounts the economy commands read and change.</summary>
    public static IBank Bank
    {
        get => bank;
        set => bank = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The factions the server knows.</summary>
    public static IFactionDirectory Factions
    {
        get => factions;
        set => factions = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Where the live plugin configuration comes from. It can return null.</summary>
    public static Func<PluginConfig> Config
    {
        get => config;
        set => config = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Where the plugin log comes from. It can return null; use <see cref="Logger"/>.</summary>
    public static Func<IPluginLogger> Log
    {
        get => log;
        set => log = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The current UTC time.</summary>
    public static Func<DateTime> UtcNow
    {
        get => utcNow;
        set => utcNow = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>What the commands say to players: chat, notifications and mission screens.</summary>
    public static IPlayerMessenger Messenger
    {
        get => messenger;
        set => messenger = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Saving, reloading, restarting and stopping the server.</summary>
    public static IServerLifecycle Lifecycle
    {
        get => lifecycle;
        set => lifecycle = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Where the auto command executor comes from. It can return null before the plugin has started.</summary>
    public static Func<AutoCommandExecutor> AutoCommands
    {
        get => autoCommands;
        set => autoCommands = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Where the list of legacy Essentials config files found on this server comes from.</summary>
    public static Func<IReadOnlyList<string>> LegacyConfigSources
    {
        get => legacyConfigSources;
        set => legacyConfigSources = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The plugin log, or a logger that keeps nothing when there is none. Never null.</summary>
    public static IPluginLogger Logger => log() ?? Silent;

    /// <summary>Puts every port and provider back to the real game and the real clock.</summary>
    public static void Reset()
    {
        players = new GamePlayerDirectory();
        admin = new GameServerAdmin();
        bank = new GameBank();
        factions = new GameFactionDirectory();
        config = DefaultConfig;
        log = DefaultLog;
        utcNow = SystemUtcNow;
        messenger = new GamePlayerMessenger();
        lifecycle = new GameServerLifecycle();
        autoCommands = DefaultAutoCommands;
        legacyConfigSources = ConfigImporter.FindLegacySources;
        CommandPermissions.ConfigProvider = CommandPermissions.PortsConfig;
    }

    private static PluginConfig DefaultConfig() => Plugin.Instance?.PluginConfig;

    private static IPluginLogger DefaultLog() => Plugin.Instance?.Log;

    private static DateTime SystemUtcNow() => DateTime.UtcNow;

    private static AutoCommandExecutor DefaultAutoCommands() => Plugin.Instance?.AutoCommands;
}
