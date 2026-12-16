#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EssentialsQuasar.Ui;

/// <summary>
/// The Quasar 1.8 browser contract: the worker adapter owns game state, files and
/// authorization; the browser assembly owns the rendered page. These types are
/// compiled into the browser assembly, so the browser must not reference the
/// worker adapter or any Quasar server type.
/// </summary>
public static class EssentialsOperations
{
    /// <summary>The Quasar UI plugin id, which must match quasar-plugin.json.</summary>
#if ESSENTIALS_TEST_IDENTITY
    public const string PluginId = "essentials.quasar.test";
#else
    public const string PluginId = "essentials.quasar";
#endif

    /// <summary><see cref="EmptyPayload"/> in, <see cref="ServerListResponse"/> out.</summary>
    public const string Servers = "servers.list";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="StateResponse"/> out.</summary>
    public const string State = "state.read";

    /// <summary><see cref="ConfigApplyUploadRequest"/> and a config JSON upload in, <see cref="MessageResponse"/> out.</summary>
    public const string ConfigApply = "config.apply";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="ConfigCheckResponse"/> out.</summary>
    public const string ConfigCheck = "config.check";

    /// <summary><see cref="EmptyPayload"/> in, <see cref="ProfilesResponse"/> out.</summary>
    public const string ProfilesList = "profiles.list";

    /// <summary><see cref="ProfileSaveUploadRequest"/> and a config JSON upload in, <see cref="ProfilesResponse"/> out.</summary>
    public const string ProfilesSave = "profiles.save";

    /// <summary><see cref="ProfileLoadRequest"/> in, <see cref="ProfileLoadResponse"/> out.</summary>
    public const string ProfilesLoad = "profiles.load";

    /// <summary><see cref="ProfileDeleteRequest"/> in, <see cref="ProfilesResponse"/> out.</summary>
    public const string ProfilesDelete = "profiles.delete";

    /// <summary><see cref="ProfileAssignRequest"/> in, <see cref="ProfilesResponse"/> out.</summary>
    public const string ProfilesAssign = "profiles.assign";

    /// <summary><see cref="ProfileRenameRequest"/> in, <see cref="ProfilesResponse"/> out.</summary>
    public const string ProfilesRename = "profiles.rename";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="AutomationSnapshotDto"/> out.</summary>
    public const string AutomationRead = "automation.read";

    /// <summary><see cref="HomesListRequest"/> in, <see cref="HomesListResponse"/> out.</summary>
    public const string HomesList = "homes.list";

    /// <summary><see cref="HomeDeleteRequest"/> in, <see cref="MessageResponse"/> out.</summary>
    public const string HomesDelete = "homes.delete";

    /// <summary><see cref="HomesPlayerRequest"/> in, <see cref="MessageResponse"/> out.</summary>
    public const string HomesClear = "homes.clear";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="MessageResponse"/> out.</summary>
    public const string HomesBackup = "homes.backup";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="MessageResponse"/> out.</summary>
    public const string HomesRestore = "homes.restore";

    /// <summary><see cref="LogsDrainRequest"/> in, <see cref="LogsDrainResponse"/> out.</summary>
    public const string LogsDrain = "logs.drain";

    /// <summary><see cref="LogsPostUploadRequest"/> and an entries JSON upload in, <see cref="LogsPostResponse"/> out.</summary>
    public const string LogsPost = "logs.post";

    /// <summary><see cref="LogsTestRequest"/> in, <see cref="LogsPostResponse"/> out.</summary>
    public const string LogsTest = "logs.test";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="ImportSourcesResponse"/> out.</summary>
    public const string ImportSources = "import.sources";

    /// <summary><see cref="ImportPathRequest"/> in, <see cref="ImportResultDto"/> out.</summary>
    public const string ImportCheck = "import.check";

    /// <summary><see cref="ImportPathRequest"/> in, <see cref="ImportResultDto"/> out.</summary>
    public const string ImportApply = "import.apply";

    /// <summary><see cref="ImportFileUploadRequest"/> and an <see cref="ImportFileBody"/> upload in, <see cref="ImportResultDto"/> out.</summary>
    public const string ImportFileCheck = "import.file.check";

    /// <summary><see cref="ImportFileUploadRequest"/> and an <see cref="ImportFileBody"/> upload in, <see cref="ImportResultDto"/> out.</summary>
    public const string ImportFileApply = "import.file.apply";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="CommandsListResponse"/> out.</summary>
    public const string CommandsList = "commands.list";

    /// <summary><see cref="CommandRunRequest"/> in, <see cref="CommandRunResponse"/> out.</summary>
    public const string CommandsRun = "commands.run";

    /// <summary><see cref="ServerIdRequest"/> in, <see cref="PlayersListResponse"/> out.</summary>
    public const string PlayersList = "players.list";
}

/// <summary>
/// Identity values that are not browser SDK operations. Keeping them out of
/// <see cref="EssentialsOperations"/> keeps the operation-id contract tests
/// limited to the actual operation names.
/// </summary>
public static class EssentialsIdentity
{
#if ESSENTIALS_TEST_IDENTITY
    public const string DisplayName = "Essentials Test";
    public const string CompanionPluginId = "EssentialsTest";
    public const string DiscordCommandName = "essentials-test";
    public const string DataSuffix = "-test";
    public const string Route = "/essentials-test";
    public static bool IsTestIdentity => true;
#else
    public const string DisplayName = "Essentials";
    public const string CompanionPluginId = "Essentials";
    public const string DiscordCommandName = "essentials";
    public const string DataSuffix = "";
    public const string Route = "/essentials";
    public static bool IsTestIdentity => false;
#endif
}

/// <summary>An operation with no request body.</summary>
public sealed class EmptyPayload { }

public sealed class ServerIdRequest
{
    public string ServerId { get; set; } = "";
}

public sealed class ServerInfoDto
{
    public string ServerId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ClusterId { get; set; } = "";
    public string ClusterSlot { get; set; } = "";
}

public sealed class ServerListResponse
{
    public List<ServerInfoDto> Servers { get; set; } = [];
}

public static class EssentialsJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };
}

public sealed class StatusDto
{
    public bool Success { get; init; }
    public string Plugin { get; init; } = "";
    public string Version { get; init; } = "";
    public bool Enabled { get; init; }
    public bool WorldLoaded { get; init; }
    public string SessionName { get; init; } = "";
    public string ConfigPath { get; init; } = "";
    public int PendingLogs { get; init; }
    public string? Error { get; init; }

    public static StatusDto From(JsonElement response) =>
        JsonSerializer.Deserialize<StatusDto>(response.GetRawText(), EssentialsJson.Options)
        ?? new StatusDto();
}

public sealed class ConfigSchemaDto
{
    public List<TabDto> Tabs { get; init; } = [];
    public List<SectionDto> Sections { get; init; } = [];
    public List<OptionDto> Options { get; init; } = [];

    public static ConfigSchemaDto From(JsonElement response) =>
        JsonSerializer.Deserialize<ConfigSchemaDto>(response.GetRawText(), EssentialsJson.Options)
        ?? new ConfigSchemaDto();

    public IEnumerable<OptionDto> OptionsFor(string section) =>
        Options.Where(option => string.Equals(option.Section, section, StringComparison.OrdinalIgnoreCase));
}

public sealed class TabDto
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
}

public sealed class SectionDto
{
    public string Id { get; init; } = "";
    public string Tab { get; init; } = "";
    public string Label { get; init; } = "";
}

public sealed class OptionDto
{
    public string Name { get; init; } = "";
    public string Label { get; init; } = "";
    public string? Description { get; init; }
    public string? Section { get; init; }
    public string Kind { get; init; } = "string";
    public string ElementKind { get; init; } = "";
    public List<string> EnumValues { get; init; } = [];
    public List<string> EnumCaptions { get; init; } = [];
    public bool Multiline { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public JsonElement Value { get; init; }
    public List<OptionFieldDto> ItemFields { get; init; } = [];
    public string ItemCaption { get; init; } = "";

    /// <summary>
    /// The row the editor adds to this list, as the server wants a new one to start. A JSON object when
    /// the server names one (Discord log handlers start switched on, Warning to Fatal); otherwise null, and
    /// the editor fills each field with the default of its type.
    /// </summary>
    public JsonElement? ItemDefault { get; init; }
}

/// <summary>One editable member of a list item struct.</summary>
public sealed class OptionFieldDto
{
    public string Name { get; init; } = "";
    public string Label { get; init; } = "";
    public string? Description { get; init; }
    public string Kind { get; init; } = "string";
    public string ElementKind { get; init; } = "";
    public List<string> EnumValues { get; init; } = [];
    public List<string> EnumCaptions { get; init; } = [];
    public bool IsFlags { get; init; }
    public List<string> Suggestions { get; init; } = [];
    public List<string> SuggestionCaptions { get; init; } = [];
    public bool AllowCustom { get; init; }
    public List<OptionFieldDto> ItemFields { get; init; } = [];
    public string ItemCaption { get; init; } = "";
}

public sealed class AutomationSnapshotDto
{
    public List<AutomationCommandDto> Commands { get; init; } = [];
    public List<AutomationRunDto> Runs { get; init; } = [];

    public static AutomationSnapshotDto From(JsonElement response)
    {
        if (!response.TryGetProperty("snapshot", out JsonElement snapshot))
            return new AutomationSnapshotDto();

        return JsonSerializer.Deserialize<AutomationSnapshotDto>(
                snapshot.GetRawText(),
                EssentialsJson.Options
            ) ?? new AutomationSnapshotDto();
    }
}

public sealed class AutomationCommandDto
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Trigger { get; init; } = "";
    public int StepCount { get; init; }
    public int RunningCount { get; init; }
    public DateTime? NextRunUtc { get; init; }
    public DateTime? LastRunUtc { get; init; }
    public string? Problem { get; init; }
}

public sealed class AutomationRunDto
{
    public string Name { get; init; } = "";
    public int Step { get; init; }
    public int StepCount { get; init; }
    public bool Waiting { get; init; }
    public DateTime? LastStepUtc { get; init; }
}

public sealed class StateResponse
{
    public StatusDto Status { get; set; } = new();
    public ConfigSchemaDto Schema { get; set; } = new();
    public JsonElement Config { get; set; }
    public List<string> Profiles { get; set; } = [];
    public List<ProfileAssignmentDto> ProfileAssignments { get; set; } = [];

    /// <summary>The revision of each saved profile, by name, as it is now.</summary>
    public Dictionary<string, long> ProfileRevisions { get; set; } = new();

    /// <summary>Which profile each connected server follows and whether it has been applied.</summary>
    public List<ProfileServerStatusDto> ProfileServers { get; set; } = [];
    public int CentralHomeCount { get; set; }
    public int CentralDeletedCount { get; set; }

    /// <summary>Central homes this server did not apply because the player's rank limit was reached.</summary>
    public List<HomeConflictDto> HomeConflicts { get; set; } = [];
    public string BackupPath { get; set; } = "";
    public string ProfilesWarning { get; set; } = "";
    public string HomesWarning { get; set; } = "";
    public string Error { get; set; } = "";
}

/// <summary>
/// The config itself is uploaded as a JSON body, so a config larger than the
/// SDK's 64 KiB control request still applies.
/// </summary>
public sealed class ConfigApplyUploadRequest
{
    public string ServerId { get; set; } = "";
}

public sealed class ConfigCheckResponse
{
    public List<string> Problems { get; set; } = [];
}

public sealed class ProfilesResponse
{
    public List<string> Names { get; set; } = [];
    public string Warning { get; set; } = "";
    public List<ProfileAssignmentDto> Assignments { get; set; } = [];

    /// <summary>The revision of each saved profile, by name, as it is now.</summary>
    public Dictionary<string, long> Revisions { get; set; } = new();

    /// <summary>Which profile each connected server follows and whether it has been applied.</summary>
    public List<ProfileServerStatusDto> Servers { get; set; } = [];

    /// <summary>
    /// True when a save was refused because the profile was saved by someone else after the page read it.
    /// Nothing was written; <see cref="Revisions"/> holds the revision now on the server.
    /// </summary>
    public bool Conflict { get; set; }
}

/// <summary>
/// What a connected server does with the profile assigned to it. <see cref="State"/> is
/// <c>none</c> (no profile), <c>pending</c> (not applied yet), <c>applied</c> or <c>failed</c>.
/// </summary>
public sealed class ProfileServerStatusDto
{
    public string ServerId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ClusterId { get; set; } = "";
    public string Profile { get; set; } = "";
    public string State { get; set; } = "none";

    /// <summary>Why the last attempt failed; empty unless <see cref="State"/> is <c>failed</c>.</summary>
    public string Error { get; set; } = "";

    /// <summary>When the profile was applied, or when the last attempt failed.</summary>
    public DateTime? AtUtc { get; set; }
}

/// <summary>
/// The servers a profile is applied to automatically. A target is <c>server:&lt;id&gt;</c> for a
/// standalone server or <c>cluster:&lt;id&gt;</c> for every node of a cluster.
/// </summary>
public sealed class ProfileAssignmentDto
{
    public string Name { get; set; } = "";
    public List<string> Targets { get; set; } = [];
}

/// <summary>
/// Turns the automatic apply of one profile on or off for the server and, when it is in a
/// cluster, for the whole cluster.
/// </summary>
public sealed class ProfileAssignRequest
{
    public string Name { get; set; } = "";
    public string ServerId { get; set; } = "";
    public string ClusterId { get; set; } = "";
    public bool ApplyToServer { get; set; }
    public bool ApplyToCluster { get; set; }
}

/// <summary>The config is uploaded as a JSON body, like <see cref="ConfigApplyUploadRequest"/>.</summary>
public sealed class ProfileSaveUploadRequest
{
    public string Name { get; set; } = "";

    /// <summary>
    /// The revision of the profile when the page read it, 0 for a profile the page believes is new.
    /// A saved profile at another revision is not overwritten. Null skips the check.
    /// </summary>
    public long? ExpectedRevision { get; set; }
}

public sealed class ProfileLoadRequest
{
    public string Name { get; set; } = "";
}

public sealed class ProfileLoadResponse
{
    public JsonElement Config { get; set; }
    public long Revision { get; set; }
}

public sealed class ProfileRenameRequest
{
    public string Name { get; set; } = "";
    public string NewName { get; set; } = "";
}

public sealed class ProfileDeleteRequest
{
    public string Name { get; set; } = "";
}

public sealed class HomesListRequest
{
    public string ServerId { get; set; } = "";
    public string Player { get; set; } = "";
}

public sealed class HomesPlayerRequest
{
    public string ServerId { get; set; } = "";
    public string Player { get; set; } = "";
}

public sealed class HomeDeleteRequest
{
    public string ServerId { get; set; } = "";
    public string Player { get; set; } = "";
    public string Home { get; set; } = "";
}

public sealed class HomesListResponse
{
    public List<HomeDto> Homes { get; set; } = [];
}

public sealed class HomeConflictDto
{
    public string SteamId { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>The player's home limit on that server.</summary>
    public int Limit { get; set; }
}

public sealed class HomeDto
{
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

public sealed class LogsDrainRequest
{
    public string ServerId { get; set; } = "";
    public int Max { get; set; } = 50;
}

/// <summary>
/// A drained log entry as it is posted: the Discord channels of the handlers that selected it, and its text.
/// <see cref="Messages"/> are the Discord messages to post in order, each within Discord's 2000 characters,
/// with the ping line, the server name and the follow-up messages of a long entry. <see cref="Text"/> is
/// them joined for reading. An entry that has no messages (an older page) is posted as <see cref="Text"/>.
/// </summary>
public sealed class LogEntryDto
{
    public string Text { get; set; } = "";
    public List<string> ChannelIds { get; set; } = [];
    public List<string> Messages { get; set; } = [];
}

/// <summary>
/// Sends a test message to the channel of one log handler, or of every handler when
/// <see cref="Handler"/> is empty, whatever the handler's level filters say.
/// </summary>
public sealed class LogsTestRequest
{
    public string ServerId { get; set; } = "";

    /// <summary>The handler's name, or its position in the list counted from 1.</summary>
    public string Handler { get; set; } = "";
}

public sealed class LogsDrainResponse
{
    public List<LogEntryDto> Entries { get; set; } = [];
}

/// <summary>The entries are uploaded as a <see cref="LogsPostBody"/> JSON body.</summary>
public sealed class LogsPostUploadRequest
{
    public string ServerId { get; set; } = "";
}

public sealed class LogsPostBody
{
    public List<LogEntryDto> Entries { get; set; } = [];
}

public sealed class LogsPostResponse
{
    public string Notice { get; set; } = "";
    public int Posted { get; set; }

    /// <summary>The first channel an entry went to.</summary>
    public string ChannelId { get; set; } = "";

    /// <summary>Every channel the posted entries went to.</summary>
    public List<string> ChannelIds { get; set; } = [];
}

public sealed class ImportSourcesResponse
{
    public List<string> Sources { get; set; } = [];
}

public sealed class ImportPathRequest
{
    public string ServerId { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>
/// A legacy config picked or dropped on the page, from the admin's own computer. The file
/// travels as an <see cref="ImportFileBody"/> upload; the game server saves a copy and imports it.
/// </summary>
public sealed class ImportFileUploadRequest
{
    public string ServerId { get; set; } = "";
    public string FileName { get; set; } = "";
}

public sealed class ImportFileBody
{
    /// <summary>The raw bytes of the file, base64, so the server reads its own encoding header.</summary>
    public string ContentBase64 { get; set; } = "";
}

public sealed class ImportResultDto
{
    public bool Success { get; set; }
    public List<string> Imported { get; set; } = [];
    public List<string> Skipped { get; set; } = [];

    /// <summary>Things the import changed or could not keep exactly, which the admin should check.</summary>
    public List<string> Warnings { get; set; } = [];
    public List<string> Errors { get; set; } = [];
    public string? Error { get; set; }
}

public sealed class CommandsListResponse
{
    public List<CommandRowDto> Commands { get; set; } = [];
}

public sealed class CommandRowDto
{
    public string Path { get; set; } = "";
    public string Permission { get; set; } = "";
    public string Description { get; set; } = "";
}

public sealed class CommandRunRequest
{
    public string ServerId { get; set; } = "";
    public string Command { get; set; } = "";
}

public sealed class CommandRunResponse
{
    public List<string> Replies { get; set; } = [];
}

public sealed class PlayersListResponse
{
    public List<OnlinePlayerDto> Players { get; set; } = [];
}

public sealed class OnlinePlayerDto
{
    public string SteamId { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class MessageResponse
{
    public string Notice { get; set; } = "";
}
