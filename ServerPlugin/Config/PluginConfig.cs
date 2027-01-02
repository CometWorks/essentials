using System.Collections.Generic;
using System.Runtime.InteropServices;
using PluginSdk.Config;

namespace Shared.Config;

[Tab("general", caption: "General")]
[Tab("motd", caption: "MOTD")]
[Tab("cleanup", caption: "Cleanup")]
[Tab("pcu", caption: "PCU Tools")]
[Tab("shipfixer", caption: "Ship Fixer")]
[Tab("autocmd", caption: "Auto Commands")]
[Tab("presets", caption: "Presets")]
[Tab("homes", caption: "Homes")]
[Tab("info", caption: "Info Commands")]
[Tab("admin", caption: "Admin Tools")]
[Tab("permissions", caption: "Permissions")]
[Tab("discord", caption: "Discord")]
[Tab("migration", caption: "Migration")]
[Section("core", "general", "Core")]
[Section("regions", "general", "Combat regions")]
[Section("grid", "general", "Grid Utilities")]
[Section("voxels", "general", "Voxel Deformation")]
[Section("economy", "general", "Economy")]
[Section("motd-main", "motd", "Messages")]
[Section("motd-url", "motd", "URL")]
[Section("cleanup-bags", "cleanup", "Backpacks")]
[Section("cleanup-notices", "cleanup", "Grid Look Notifications")]
[Section("pcu-core", "pcu", "Limits")]
[Section("shipfixer-core", "shipfixer", "Core")]
[Section("autocmd-list", "autocmd", "Auto Commands")]
[Section("autocmd-lifecycle", "autocmd", "Restart / Shutdown Sequences")]
[Section("presets-blocks", "presets", "Block Presets")]
[Section("presets-cleanup", "presets", "Cleanup Presets")]
[Section("homes-core", "homes", "Homes")]
[Section("info-list", "info", "Info Commands")]
[Section("admin-refill", "admin", "Suit Refill")]
[Section("permissions-core", "permissions", "Command Permissions")]
[Section("permissions-players", "permissions", "Player Rules")]
[Section("permissions-game-roles", "permissions", "Game Role Rules")]
[Section("permissions-discord-roles", "permissions", "Discord Role Rules")]
[Section("discord-log", "discord", "Discord Log Relay")]
[Section("migration-core", "migration", "Config Import")]
public class PluginConfig : PluginSdk.Config.PluginConfig, IPluginConfig
{
    [BoolOption("Enable Essentials plugin runtime.", Parent = "core")]
    public bool Enabled
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [IntOption(
        0,
        500,
        "Maximum barrier visibility from either side of a region border in kilometres (0 hides barriers).",
        Parent = "regions"
    )]
    public int RegionBarrierDistanceKm
    {
        get;
        set => SetField(ref field, System.Math.Max(0, System.Math.Min(500, value)));
    } = 50;

    [BoolOption("Cut mods and block limits from matchmaking server info.", Parent = "core")]
    public bool CutGameTags
    {
        get;
        set => SetField(ref field, value);
    }

    [StringOption(
        description: "Message displayed to players when they connect.",
        Multiline = true,
        Parent = "motd-main"
    )]
    public string Motd
    {
        get;
        set => SetField(ref field, value);
    } = "";

    [StringOption(
        description: "Message displayed only to first-time players.",
        Multiline = true,
        Parent = "motd-main"
    )]
    public string NewUserMotd
    {
        get;
        set => SetField(ref field, value);
    } = "";

    [StringOption(
        description: "URL opened in the Steam overlay on player connect.",
        Parent = "motd-url"
    )]
    public string MotdUrl
    {
        get;
        set => SetField(ref field, value);
    } = "";

    [BoolOption("Open MOTD URL only for first-time players.", Parent = "motd-url")]
    public bool NewUserMotdUrl
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Stop all entities when the server starts.", Parent = "core")]
    public bool StopShipsOnStart
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Show positions in owned-grid list output.", Parent = "grid")]
    public bool UtilityShowPosition
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Show GPS markers for owned-grid list output.", Parent = "grid")]
    public bool MarkerShowPosition
    {
        get;
        set => SetField(ref field, value);
    }

    [IntOption(0, int.MaxValue, "Player !stone cooldown in seconds.", Parent = "grid")]
    public int StoneCooldownInSeconds
    {
        get;
        set => SetField(ref field, value);
    } = 10 * 60;

    [BoolOption(
        "Prevent missile explosions from deforming voxels. Grid and character damage still applies.",
        Parent = "voxels"
    )]
    public bool ProtectVoxelsFromMissiles
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption(
        "Prevent meteor impacts on grids from cutting out voxels. Grid damage still applies.",
        Parent = "voxels"
    )]
    public bool ProtectVoxelsFromMeteors
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption(
        "Prevent grid collision damage from cutting out voxels. Grid damage and collision physics still apply.",
        Parent = "voxels"
    )]
    public bool ProtectVoxelsFromGridCollisions
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Allow players to save and teleport to home locations.", Parent = "homes-core")]
    public bool HomesEnabled
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption(
        "Players can see each other's balances with !ess econ top and !ess econ check. When off, only Admins can.",
        Parent = "economy"
    )]
    public bool PublicBalances
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [IntOption(0, 100, "Maximum saved homes per player.", Parent = "homes-core")]
    public int MaxHomesPerPlayer
    {
        get;
        set => SetField(ref field, value);
    } = 3;

    [IntOption(0, 86400, "Seconds between home teleports. 0 disables the cooldown.", Parent = "homes-core")]
    public int HomeCooldownSeconds
    {
        get;
        set => SetField(ref field, value);
    } = 60;

    [BoolOption("Block home teleports while enemies are nearby.", Parent = "homes-core")]
    public bool EnableHomeCombatBlock
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [IntOption(0, 3600, "Enemy distance in metres for the home combat block.", Parent = "homes-core")]
    public int HomeEnemyDistance
    {
        get;
        set => SetField(ref field, value);
    } = 500;

    [StructOption(
        "Maximum homes per promote level. Empty uses MaxHomesPerPlayer.",
        Parent = "homes-core"
    )]
    public List<HomeRankLimit> HomeRankLimits
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [StructOption(
        "Player info commands with chat, notification, dialog, or URL responses. Use !ess info list to see configured names.",
        Parent = "info-list"
    )]
    public List<InfoCommand> InfoCommands
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [IntOption(
        -1,
        int.MaxValue,
        "Maximum empty backpacks per player. Set -1 for no limit.",
        Parent = "cleanup-bags"
    )]
    public int BackpackLimit
    {
        get;
        set => SetField(ref field, value);
    } = 3;

    [StructOption(
        "Notify a grid's BigOwners when they look at a grid matching cleanup conditions. Empty by default.",
        Parent = "cleanup-notices"
    )]
    public List<CleanupLookNotice> CleanupLookNotices
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [IntOption(
        1,
        1440,
        "Minutes between reminders for a grid after its BigOwner receives a cleanup notice.",
        Parent = "cleanup-notices"
    )]
    public int CleanupLookReminderMinutes
    {
        get;
        set => SetField(ref field, value);
    } = 1;

    [BoolOption(
        "Use BlockLimits Plugin when validating PCU transfer limits. Ignored when BlockLimits is detected and enabled.",
        Parent = "pcu-core"
    )]
    public bool UseBlockLimitsPlugin
    {
        get;
        set => SetField(ref field, value);
    }

    [IntOption(0, int.MaxValue, "Player fixship cooldown in seconds. Admins with admin mode on (Alt+F10) have none.", Parent = "shipfixer-core")]
    public int ShipFixerCooldownInSeconds
    {
        get;
        set => SetField(ref field, value);
    } = 5 * 60;

    [IntOption(
        0,
        int.MaxValue,
        "Fixship confirmation window in seconds. Admins with admin mode on (Alt+F10) are not asked.",
        Parent = "shipfixer-core"
    )]
    public int ShipFixerConfirmationInSeconds
    {
        get;
        set => SetField(ref field, value);
    } = 30;

    [BoolOption("Remove blueprints from projectors during fixship.", Parent = "shipfixer-core")]
    public bool ShipFixerRemoveBlueprintsFromProjectors
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Allow player fixship command.", Parent = "shipfixer-core")]
    public bool ShipFixerPlayerCommandEnabled
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption(
        "Allow faction ownership to satisfy player fixship ownership checks.",
        Parent = "shipfixer-core"
    )]
    public bool ShipFixerFactionEnabled
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Build the grids of a fixed ship on several threads. The server waits for them either way.", Parent = "shipfixer-core")]
    public bool ShipFixerInParallel
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Allow players to use !ess fixship transfer to take ownership and PCU.", Parent = "shipfixer-core")]
    public bool ShipFixerPlayerTransferEnabled
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Allow admins to transfer ownership and PCU during a fix.", Parent = "shipfixer-core")]
    public bool ShipFixerAdminTransferEnabled
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Check PCU and block limits before an ownership transfer.", Parent = "shipfixer-core")]
    public bool ShipFixerTransferRequiresPcu
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Allow !ess admin fixship forcetransfer to ignore PCU and block limits.", Parent = "shipfixer-core")]
    public bool ShipFixerTransferForceEnabled
    {
        get;
        set => SetField(ref field, value);
    }

    [DoubleOption(
        0,
        100,
        "Moving ships faster than this (m/s) use a safe spawn search instead of the original position. A ship locked to something that isn't fixed keeps its place.",
        Parent = "shipfixer-core"
    )]
    public double ShipFixerSpeedThresholdMps
    {
        get;
        set => SetField(ref field, value);
    } = 5;

    [BoolOption("Include grids docked by connectors in the fix. When off they stay as they are, and stay docked.", Parent = "shipfixer-core")]
    public bool ShipFixerIncludeConnectorDocked
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption(
        "Always respawn at the original position, even for moving or stuck ships. Can cause overlap.",
        Parent = "shipfixer-core"
    )]
    public bool ShipFixerAlwaysRespawnInPlace
    {
        get;
        set => SetField(ref field, value);
    }

    [DoubleOption(0, 100000, "Safe spawn search radius in metres.", Parent = "shipfixer-core")]
    public double ShipFixerSafeSearchRadius
    {
        get;
        set => SetField(ref field, value);
    } = 750;

    [StructOption(
        "Timed, scheduled and triggered server command sequences. Empty by default.",
        Parent = "autocmd-list"
    )]
    public List<AutoCommand> AutoCommands
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [StringOption(
        description: "Name of the auto command run as the countdown when an admin issues !ess restart. "
            + "Empty restarts immediately.",
        Parent = "autocmd-lifecycle"
    )]
    public string OnRestartSequence
    {
        get;
        set => SetField(ref field, value);
    } = "";

    [StringOption(
        description: "Name of the auto command run as the countdown when an admin issues !ess stop. "
            + "Empty stops immediately.",
        Parent = "autocmd-lifecycle"
    )]
    public string OnShutdownSequence
    {
        get;
        set => SetField(ref field, value);
    } = "";

    [IntOption(
        5,
        3600,
        "Default length in seconds of a player vote started with !ess vote. A Vote auto command with its own Interval uses that instead.",
        Parent = "autocmd-lifecycle"
    )]
    public int VoteDurationSeconds
    {
        get;
        set => SetField(ref field, value);
    } = 60;

    [BoolOption("Top up the suits of the players chosen below every 10 seconds.", Parent = "admin-refill")]
    public bool SuitRefillEnabled
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Refill admins and owners.", Parent = "admin-refill")]
    public bool SuitRefillAdmins
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Refill every online player (lobby mode).", Parent = "admin-refill")]
    public bool SuitRefillEveryone
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Refill oxygen.", Parent = "admin-refill")]
    public bool SuitRefillOxygen
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Refill hydrogen.", Parent = "admin-refill")]
    public bool SuitRefillHydrogen
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Refill energy.", Parent = "admin-refill")]
    public bool SuitRefillEnergy
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Refill health.", Parent = "admin-refill")]
    public bool SuitRefillHealth
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Refill food (worlds that use food).", Parent = "admin-refill")]
    public bool SuitRefillFood
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Refill radiation immunity (worlds that use radiation).", Parent = "admin-refill")]
    public bool SuitRefillRadiationImmunity
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption("Bring radiation down to a low level.", Parent = "admin-refill")]
    public bool SuitResetRadiation
    {
        get;
        set => SetField(ref field, value);
    } = true;

    [BoolOption(
        "Enforce the command permission rules below. Off by default so a fresh install behaves as before.",
        Parent = "permissions-core"
    )]
    public bool EnableCommandPermissions
    {
        get;
        set => SetField(ref field, value);
    }

    [StructOption(
        "Per-player command rules. Subject is a player name or Steam ID. The most specific matching rule wins; Deny wins ties.",
        Parent = "permissions-players"
    )]
    public List<CommandPermissionRule> PlayerPermissions
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [StructOption(
        "Per-game-role command rules. Subject is None, Scripter, Moderator, SpaceMaster, Admin or Owner.",
        Parent = "permissions-game-roles"
    )]
    public List<CommandPermissionRule> GameRolePermissions
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [StructOption(
        "Per-Discord-role command rules, enforced by the Quasar bot. Subject is a Discord role ID or name.",
        Parent = "permissions-discord-roles"
    )]
    public List<CommandPermissionRule> DiscordRolePermissions
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [BoolOption(
        "Send log entries to Discord through Quasar: Essentials' own and those of every other Magnetar plugin.",
        Parent = "discord-log"
    )]
    public bool DiscordLoggingEnabled
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption(
        "Only relay log entries while a world is loaded. Off relays startup and shutdown messages too.",
        Parent = "discord-log"
    )]
    public bool DiscordLogOnlyWhenServerOnline
    {
        get;
        set => SetField(ref field, value);
    }

    [BoolOption("Include exception stack traces in Discord log messages.", Parent = "discord-log")]
    public bool DiscordLogIncludeStackTrace
    {
        get;
        set => SetField(ref field, value);
    }

    [IntOption(
        0,
        2500,
        "A stack trace of up to this many characters is shown in the first Discord message; a longer one follows in the next messages. 0 never shows it in the first message.",
        Parent = "discord-log"
    )]
    public int DiscordStackTraceInlineLimit
    {
        get;
        set => SetField(ref field, value);
    } = 2000;

    [IntOption(
        0,
        3600,
        "Minimum seconds between two Discord log messages in one channel. Entries over the limit are dropped and the channel is told how many. 0 disables the rate limit.",
        Parent = "discord-log"
    )]
    public int DiscordLogRateLimitSeconds
    {
        get;
        set => SetField(ref field, value);
    } = 1;

    [StructOption(
        "Discord channels that receive filtered log entries. Empty disables the relay.",
        Parent = "discord-log"
    )]
    public List<DiscordLogHandlerConfig> DiscordLogHandlers
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [EnumOption("Keep legacy config files in Imported/<timestamp>/ after a verified import.", Parent = "migration-core")]
    public ConfigImportMode ImportMode
    {
        get;
        set => SetField(ref field, value);
    } = ConfigImportMode.Archive;

    [StructOption(
        "Named block operations run with !ess admin runpreset <name>. Empty by default.",
        Parent = "presets-blocks"
    )]
    public List<BlockPreset> BlockPresets
    {
        get;
        set => SetField(ref field, value);
    } = new();

    [StructOption(
        "Named cleanup operations run with !ess admin runcleanup <name>. Empty by default.",
        Parent = "presets-cleanup"
    )]
    public List<CleanupPreset> CleanupPresets
    {
        get;
        set => SetField(ref field, value);
    } = new();
}

public struct InfoCommand
{
    [StructMember("Top-level player command, for example !rules or !fixship."), StructCaption]
    public string Command { get; set; }

    [StructMember("Private chat response when the command is used.")]
    public string ChatResponse { get; set; }

    [StructMember("Center-screen notification shown only to the player using the command.")]
    public string NotificationResponse { get; set; }

    [StructMember("Notification display time in milliseconds (0 = default 5000).")]
    public int NotificationDurationMs { get; set; }

    [StructMember(
        "Mission-screen text when the command is used. Falls back to chat if mission screens are unavailable."
    )]
    public string DialogResponse { get; set; }

    [StructMember("HTTP(S) URL sent in chat and opened in the player's Steam overlay.")]
    public string URL { get; set; }
}

public struct CleanupLookNotice
{
    [
        StructMember(
            "!ess cleanup condition arguments without the command prefix. Quote values with spaces; include haspilot to match occupied grids."
        ),
        StructCaption
    ]
    public string Conditions { get; set; }

    [StructMember(
        "HUD notification shown to BigOwners looking at a matching grid. Use {GridName} for the grid's name."
    )]
    public string Message { get; set; }
}

public enum HomeRank
{
    [EnumCaption("None")]
    None,
    [EnumCaption("Scripter")]
    Scripter,
    [EnumCaption("Moderator")]
    Moderator,
    [EnumCaption("SpaceMaster")]
    SpaceMaster,
    [EnumCaption("Admin")]
    Admin,
    [EnumCaption("Owner")]
    Owner,
}

[StructLayout(LayoutKind.Auto)]
public struct HomeRankLimit
{
    [StructMember("Promote level")]
    public HomeRank Rank { get; set; }

    [StructMember("Maximum homes for this rank")]
    public int MaxHomes { get; set; }
}

/// <summary>Whether a permission rule applies to in-game, Discord or both command surfaces.</summary>
public enum PermissionScope
{
    [EnumCaption("Game chat")]
    Game,

    [EnumCaption("Discord")]
    Discord,

    [EnumCaption("Game and Discord")]
    Both,
}

/// <summary>
/// One command permission rule. <see cref="Command"/> is a command path without the
/// leading "!"; a trailing "*" matches everything below it, and "*" alone
/// matches every command. The longest matching rule wins, and Deny wins ties.
/// </summary>
public struct CommandPermissionRule
{
    [
        StructMember("Player name or Steam ID; a game promote level; or a Discord role ID or name."),
        StructCaption
    ]
    public string Subject { get; set; }

    [StructMember("Command path such as 'admin fixship', 'admin *' or '*'. Omit the leading '!'.")]
    public string Command { get; set; }

    [StructMember("Allow or deny the command.")]
    public bool Allowed { get; set; }

    [StructMember("Where the rule applies.")]
    public PermissionScope Scope { get; set; }
}

/// <summary>Minimum level a log handler relays.</summary>
public enum DiscordLogLevel
{
    [EnumCaption("Trace")]
    Trace,

    [EnumCaption("Debug")]
    Debug,

    [EnumCaption("Info")]
    Info,

    [EnumCaption("Warning")]
    Warning,

    [EnumCaption("Error")]
    Error,

    [EnumCaption("Fatal")]
    Fatal,
}

/// <summary>One Discord channel that receives plugin log entries through Quasar.</summary>
public struct DiscordLogHandlerConfig
{
    /// <summary>
    /// The values the config editor gives a handler it adds: switched on, Warning to Fatal, and no
    /// channel yet, which keeps it from posting until a channel is set. Handlers already saved keep
    /// the values they have; a struct cannot carry defaults without changing how they load.
    /// </summary>
    public static DiscordLogHandlerConfig EditorDefault() =>
        new DiscordLogHandlerConfig
        {
            Name = "",
            ChannelId = "",
            Enabled = true,
            MinLevel = DiscordLogLevel.Warning,
            MaxLevel = DiscordLogLevel.Fatal,
            LoggerNames = "",
            IgnoredLoggerNames = "",
            RolePings = "",
            UserPings = "",
            OnlyWhenServerOnline = false,
            IncludeStackTrace = false,
        };

    [StructMember("Name shown in the UI."), StructCaption]
    public string Name { get; set; }

    [StructMember("Discord channel ID. Required; webhooks are not supported.")]
    public string ChannelId { get; set; }

    [StructMember("Send entries through this handler.")]
    public bool Enabled { get; set; }

    [StructMember("Lowest level this channel receives.")]
    public DiscordLogLevel MinLevel { get; set; }

    [StructMember("Highest level this channel receives.")]
    public DiscordLogLevel MaxLevel { get; set; }

    [StructMember("Only these loggers are sent, comma separated. A trailing * matches by prefix. Empty sends all.")]
    public string LoggerNames { get; set; }

    [StructMember("These loggers are never sent, comma separated. A trailing * matches by prefix.")]
    public string IgnoredLoggerNames { get; set; }

    [StructMember("Discord role IDs to ping, separated by commas. Quasar posts mentions without notifying anyone, so a ping only shows the mention until Quasar can send allowed mentions.")]
    public string RolePings { get; set; }

    [StructMember("Discord user IDs to ping, separated by commas. See Role Pings.")]
    public string UserPings { get; set; }

    [StructMember("Only relay while a world is loaded.")]
    public bool OnlyWhenServerOnline { get; set; }

    [StructMember("Include exception stack traces in this channel.")]
    public bool IncludeStackTrace { get; set; }
}

/// <summary>What to do with a legacy config file after a verified import.</summary>
public enum ConfigImportMode
{
    [EnumCaption("Archive in Imported/<timestamp>/")]
    Archive,

    [EnumCaption("Delete after verification")]
    Delete,
}
