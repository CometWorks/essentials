#nullable enable
using System.Globalization;
using System.Text.Json;
using EssentialsQuasar.Discord;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.DependencyInjection;
using Quasar.Plugin.Abstractions;
using Quasar.Plugin.Abstractions.Discord;
using Quasar.Plugin.Abstractions.Operations;
using Quasar.Plugin.Abstractions.Security;

namespace EssentialsQuasar.Services;

/// <summary>
/// The browser SDK operations the Quasar 1.8 page calls. The page runs in the
/// browser; the companion channel, files and Discord stay in the worker, so every
/// request is authorized and audited here.
/// </summary>
public static class EssentialsUiOperations
{
    private const long MaximumJsonUploadBytes = 8L * 1024 * 1024;
    private const int MaximumServerIdLength = 256;
    private const int MaximumProfileNameLength = 128;
    private const int MaximumPlayerNameLength = 128;
    private const int MaximumHomeNameLength = 128;
    private const int MaximumCommandLength = 4000;
    private const int MaximumPathLength = 4096;
    private const int MaximumLogEntryLength = 10000;
    private const int MaximumLogMessages = 8;
    private const int MaximumHandlerNameLength = 256;

    // A 4 MiB legacy config as base64 in a small JSON body.
    private const long MaximumImportUploadBytes = 6L * 1024 * 1024;

    public static void Register(IServiceCollection services, QuasarPluginContext context)
    {
        string plugin = context.PluginId;

        services.AddQuasarOperation<EmptyPayload, ServerListResponse>(
            plugin,
            EssentialsOperations.Servers,
            [QuasarPolicyNames.CanView],
            (caller, _, _) => Task.FromResult(Servers(caller)),
            Read("Lists the Essentials servers connected to Quasar.")
        );

        services.AddQuasarOperation<ServerIdRequest, StateResponse>(
            plugin,
            EssentialsOperations.State,
            [QuasarPolicyNames.CanEditConfigs],
            StateAsync,
            Read(
                "Reads one server's status, config schema, config values, config profile names and central homes counts.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarUpload<ConfigApplyUploadRequest, MessageResponse>(
            plugin,
            EssentialsOperations.ConfigApply,
            [QuasarPolicyNames.CanEditConfigs],
            MaximumJsonUploadBytes,
            async (caller, request, stream, token) =>
            {
                JsonElement config = await ReadUploadedJsonAsync(stream, token);
                return new QuasarUpload<MessageResponse>(
                    commitToken => ApplyConfigAsync(caller, request.ServerId, config, commitToken)
                );
            },
            Change(
                "Validates and applies a complete Essentials config on one connected server.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarOperation<ServerIdRequest, ConfigCheckResponse>(
            plugin,
            EssentialsOperations.ConfigCheck,
            [QuasarPolicyNames.CanEditConfigs],
            ConfigCheckAsync,
            Read(
                "Validates the live Essentials config of one connected server and returns its problems."
            )
        );

        services.AddQuasarOperation<EmptyPayload, ProfilesResponse>(
            plugin,
            EssentialsOperations.ProfilesList,
            [QuasarPolicyNames.CanEditConfigs],
            (caller, _, _) =>
            {
                return Task.FromResult(ProfilesResponseOf(caller, Profiles(caller)));
            },
            Read("Lists the named Essentials config profiles saved beside the Quasar install.")
        );

        services.AddQuasarUpload<ProfileSaveUploadRequest, ProfilesResponse>(
            plugin,
            EssentialsOperations.ProfilesSave,
            [QuasarPolicyNames.CanEditConfigs],
            MaximumJsonUploadBytes,
            async (caller, request, stream, token) =>
            {
                JsonElement config = await ReadUploadedJsonAsync(stream, token);
                return new QuasarUpload<ProfilesResponse>(
                    commitToken =>
                        Task.FromResult(
                            SaveProfile(caller, request.Name, request.ExpectedRevision, config, commitToken)
                        )
                );
            },
            Change(
                "Saves a config value object as a named profile beside the Quasar install, unless the profile was saved by someone else since the caller read it."
            )
        );

        services.AddQuasarOperation<ProfileLoadRequest, ProfileLoadResponse>(
            plugin,
            EssentialsOperations.ProfilesLoad,
            [QuasarPolicyNames.CanEditConfigs],
            LoadProfile,
            Read(
                "Reads a saved config profile so the editor can show it without applying it."
            )
        );

        services.AddQuasarOperation<ProfileDeleteRequest, ProfilesResponse>(
            plugin,
            EssentialsOperations.ProfilesDelete,
            [QuasarPolicyNames.CanEditConfigs],
            DeleteProfile,
            Change("Deletes a saved config profile.")
        );

        services.AddQuasarOperation<ProfileAssignRequest, ProfilesResponse>(
            plugin,
            EssentialsOperations.ProfilesAssign,
            [QuasarPolicyNames.CanEditConfigs],
            AssignProfile,
            Change(
                "Turns on or off the automatic apply of a config profile to a server or its cluster, and applies it to the connected servers at once when it is turned on.",
                TimeSpan.FromSeconds(120)
            )
        );

        services.AddQuasarOperation<ProfileRenameRequest, ProfilesResponse>(
            plugin,
            EssentialsOperations.ProfilesRename,
            [QuasarPolicyNames.CanEditConfigs],
            RenameProfile,
            Change("Gives a saved config profile a new name; its assignments stay with it.")
        );

        services.AddQuasarOperation<ServerIdRequest, AutomationSnapshotDto>(
            plugin,
            EssentialsOperations.AutomationRead,
            [QuasarPolicyNames.CanEditConfigs],
            AutomationAsync,
            Read(
                "Reads the auto-command trigger, schedule and running-run snapshot of one server."
            )
        );

        services.AddQuasarOperation<HomesListRequest, HomesListResponse>(
            plugin,
            EssentialsOperations.HomesList,
            [QuasarPolicyNames.CanEditConfigs],
            HomesListAsync,
            Read("Lists one player's homes on a connected server.")
        );

        services.AddQuasarOperation<HomeDeleteRequest, MessageResponse>(
            plugin,
            EssentialsOperations.HomesDelete,
            [QuasarPolicyNames.CanControlServers],
            HomesDeleteAsync,
            Change("Deletes one home of one player on a connected server.")
        );

        services.AddQuasarOperation<HomesPlayerRequest, MessageResponse>(
            plugin,
            EssentialsOperations.HomesClear,
            [QuasarPolicyNames.CanControlServers],
            HomesClearAsync,
            Change("Deletes every home of one player on a connected server.")
        );

        services.AddQuasarOperation<ServerIdRequest, MessageResponse>(
            plugin,
            EssentialsOperations.HomesBackup,
            [QuasarPolicyNames.CanEditConfigs],
            HomesBackupAsync,
            Change(
                "Exports every home from a connected server and saves it beside the Quasar install.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarOperation<ServerIdRequest, MessageResponse>(
            plugin,
            EssentialsOperations.HomesRestore,
            [QuasarPolicyNames.CanEditConfigs],
            HomesRestoreAsync,
            Change(
                "Imports the saved homes backup into a connected server without deleting its other homes.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarOperation<LogsDrainRequest, LogsDrainResponse>(
            plugin,
            EssentialsOperations.LogsDrain,
            [QuasarPolicyNames.CanControlServers],
            LogsDrainAsync,
            Change(
                "Removes buffered Essentials log entries from one server and returns them for preview or posting.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarUpload<LogsPostUploadRequest, LogsPostResponse>(
            plugin,
            EssentialsOperations.LogsPost,
            [QuasarPolicyNames.CanControlServers],
            MaximumJsonUploadBytes,
            async (caller, request, stream, token) =>
            {
                LogsPostBody body;
                try
                {
                    body =
                        await JsonSerializer.DeserializeAsync<LogsPostBody>(
                            stream,
                            EssentialsJson.Options,
                            token
                        ) ?? new LogsPostBody();
                }
                catch (JsonException)
                {
                    throw new QuasarOperationException(
                        400,
                        "The uploaded log entries are not valid JSON."
                    );
                }

                return new QuasarUpload<LogsPostResponse>(
                    commitToken => LogsPostAsync(caller, request.ServerId, body.Entries, commitToken)
                );
            },
            Change(
                "Posts already drained Essentials log entries to the Discord log channels of the handlers that selected them.",
                TimeSpan.FromSeconds(120)
            )
        );

        services.AddQuasarOperation<LogsTestRequest, LogsPostResponse>(
            plugin,
            EssentialsOperations.LogsTest,
            [QuasarPolicyNames.CanControlServers],
            LogsTestAsync,
            Change(
                "Posts a test message to the Discord channel of one log handler, or of every handler, whatever its level filters say.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarOperation<ServerIdRequest, ImportSourcesResponse>(
            plugin,
            EssentialsOperations.ImportSources,
            [QuasarPolicyNames.CanEditConfigs],
            ImportSourcesAsync,
            Read("Finds legacy Essentials config files on one connected server.")
        );

        services.AddQuasarOperation<ImportPathRequest, ImportResultDto>(
            plugin,
            EssentialsOperations.ImportCheck,
            [QuasarPolicyNames.CanEditConfigs],
            (caller, request, token) => ImportAsync(caller, "import.check", request, token),
            Read("Checks a legacy Essentials config on one server without importing it.")
        );

        services.AddQuasarOperation<ImportPathRequest, ImportResultDto>(
            plugin,
            EssentialsOperations.ImportApply,
            [QuasarPolicyNames.CanControlServers],
            (caller, request, token) => ImportAsync(caller, "import.apply", request, token),
            Change(
                "Imports a checked legacy Essentials config on one server and archives the old file.",
                TimeSpan.FromSeconds(120)
            )
        );

        services.AddQuasarUpload<ImportFileUploadRequest, ImportResultDto>(
            plugin,
            EssentialsOperations.ImportFileCheck,
            [QuasarPolicyNames.CanEditConfigs],
            MaximumImportUploadBytes,
            async (caller, request, stream, token) =>
            {
                string content = await ReadImportUploadAsync(stream, token);
                return new QuasarUpload<ImportResultDto>(
                    commitToken => ImportFileAsync(caller, "import.check", request, content, commitToken)
                );
            },
            Read(
                "Checks a legacy Essentials config uploaded from the admin's computer on one server, in memory, without importing it.",
                TimeSpan.FromSeconds(60)
            )
        );

        services.AddQuasarUpload<ImportFileUploadRequest, ImportResultDto>(
            plugin,
            EssentialsOperations.ImportFileApply,
            [QuasarPolicyNames.CanControlServers],
            MaximumImportUploadBytes,
            async (caller, request, stream, token) =>
            {
                string content = await ReadImportUploadAsync(stream, token);
                return new QuasarUpload<ImportResultDto>(
                    commitToken => ImportFileAsync(caller, "import.apply", request, content, commitToken)
                );
            },
            Change(
                "Imports a legacy Essentials config uploaded from the admin's computer on one server; the upload is read in memory and not saved.",
                TimeSpan.FromSeconds(120)
            )
        );

        services.AddQuasarOperation<ServerIdRequest, CommandsListResponse>(
            plugin,
            EssentialsOperations.CommandsList,
            [QuasarPolicyNames.CanView],
            CommandsListAsync,
            Read("Lists the registered Essentials commands and their permission levels.")
        );

        services.AddQuasarOperation<ServerIdRequest, PlayersListResponse>(
            plugin,
            EssentialsOperations.PlayersList,
            [QuasarPolicyNames.CanEditConfigs],
            PlayersListAsync,
            Read("Lists the real players online on one connected server, for the player pickers of the config editor.")
        );

        services.AddQuasarOperation<CommandRunRequest, CommandRunResponse>(
            plugin,
            EssentialsOperations.CommandsRun,
            [QuasarPolicyNames.CanControlServers],
            CommandsRunAsync,
            Change(
                "Runs one Essentials command as the server console on a connected server.",
                TimeSpan.FromSeconds(60)
            )
        );
    }

    private static QuasarOperationMetadata Read(
        string description,
        TimeSpan? deadline = null
    ) =>
        new()
        {
            Effect = QuasarOperationEffect.Read,
            Reversal = QuasarReversal.NothingToReverse,
            Deadline = deadline,
            Description = description,
        };

    private static QuasarOperationMetadata Change(
        string description,
        TimeSpan? deadline = null
    ) =>
        new()
        {
            Effect = QuasarOperationEffect.Change,
            Deadline = deadline,
            Description = description,
        };

    private static ServerListResponse Servers(QuasarOperationContext caller) =>
        new()
        {
            Servers = Companion(caller)
                .GetServers()
                .Select(server => new ServerInfoDto
                {
                    ServerId = server.ServerId,
                    DisplayName = server.DisplayName,
                    ClusterId = server.ClusterId,
                    ClusterSlot = server.ClusterSlot,
                })
                .ToList(),
        };

    private static async Task<StateResponse> StateAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        try
        {
            return await ReadStateAsync(caller, serverId, token);
        }
        catch (InvalidOperationException e)
        {
            // A connected server without the companion is a normal state for the
            // picker, not a server fault. Return it in-band so the page can show
            // an inline explanation instead of the SDK's generic error toast.
            return new StateResponse { Error = e.Message };
        }
        catch (QuasarOperationException e)
        {
            return new StateResponse { Error = e.Message };
        }
    }

    private static async Task<StateResponse> ReadStateAsync(
        QuasarOperationContext caller,
        string serverId,
        CancellationToken token
    )
    {
        EssentialsCompanion companion = Companion(caller);
        JsonElement status = await companion.SendToAsync(serverId, "status", null, token);
        EnsureSuccess(status, "status");
        JsonElement schema = await companion.SendToAsync(serverId, "config.schema", null, token);
        EnsureSuccess(schema, "config.schema");
        JsonElement config = await companion.SendToAsync(serverId, "config.get", null, token);
        EnsureSuccess(config, "config.get");
        if (
            !config.TryGetProperty("config", out JsonElement values)
            || values.ValueKind != JsonValueKind.Object
        )
            throw new QuasarOperationException(
                502,
                "The server returned no config object."
            );

        EssentialsConfigProfiles profiles = Profiles(caller);
        EssentialsHomesSync homes = HomesSync(caller);
        return new StateResponse
        {
            Status = StatusDto.From(status),
            Schema = ConfigSchemaDto.From(schema),
            Config = values.Clone(),
            Profiles = profiles.Names.ToList(),
            ProfileAssignments = AssignmentsOf(profiles),
            ProfileRevisions = profiles.Revisions().ToDictionary(pair => pair.Key, pair => pair.Value),
            ProfileServers = ProfileServers(caller, profiles),
            CentralHomeCount = homes.HomeCount,
            CentralDeletedCount = homes.DeletedCount,
            HomeConflicts = homes.Conflicts(serverId),
            BackupPath = HomesBackup(caller).PathFor(serverId),
            ProfilesWarning = profiles.LoadWarning ?? "",
            HomesWarning = homes.LoadWarning ?? "",
        };
    }

    private static async Task<MessageResponse> ApplyConfigAsync(
        QuasarOperationContext caller,
        string requestedServerId,
        JsonElement config,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(requestedServerId);
        if (config.ValueKind != JsonValueKind.Object)
            throw new QuasarOperationException(400, "A config object is required.");

        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "config.apply", new { config }, token);
        if (!EssentialsCompanion.Succeeded(response))
            throw new QuasarOperationException(400, ConfigRefusal(response));

        return new MessageResponse { Notice = "Configuration applied and saved." };
    }

    private static async Task<ConfigCheckResponse> ConfigCheckAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "config.check", null, token);
        EnsureSuccess(response, "config.check");

        return new ConfigCheckResponse { Problems = ReadStrings(response, "problems") };
    }

    private static ProfilesResponse SaveProfile(
        QuasarOperationContext caller,
        string requestedName,
        long? expectedRevision,
        JsonElement config,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        string name = RequireProfileName(requestedName);
        if (config.ValueKind != JsonValueKind.Object)
            throw new QuasarOperationException(400, "A config object is required.");

        EssentialsConfigProfiles profiles = Profiles(caller);
        try
        {
            profiles.Save(name, config, expectedRevision);
        }
        catch (ProfileConflictException)
        {
            ProfilesResponse conflict = ProfilesResponseOf(caller, profiles);
            conflict.Conflict = true;
            return conflict;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new QuasarOperationException(
                500,
                $"Could not save the config profile: {e.Message}"
            );
        }

        token.ThrowIfCancellationRequested();
        return ProfilesResponseOf(caller, profiles);
    }

    private static ProfilesResponse ProfilesResponseOf(
        QuasarOperationContext caller,
        EssentialsConfigProfiles profiles
    ) =>
        new()
        {
            Names = profiles.Names.ToList(),
            Warning = profiles.LoadWarning ?? "",
            Assignments = AssignmentsOf(profiles),
            Revisions = profiles.Revisions().ToDictionary(pair => pair.Key, pair => pair.Value),
            Servers = ProfileServers(caller, profiles),
        };

    /// <summary>
    /// For each connected server, the profile it follows and how the last attempt to apply it went.
    /// A profile counts as applied only when its current content was.
    /// </summary>
    private static List<ProfileServerStatusDto> ProfileServers(
        QuasarOperationContext caller,
        EssentialsConfigProfiles profiles
    )
    {
        List<ProfileServerStatusDto> rows = [];
        foreach (var server in Companion(caller).GetServers())
        {
            ProfileServerStatusDto row = new()
            {
                ServerId = server.ServerId,
                DisplayName = server.DisplayName,
                ClusterId = server.ClusterId,
            };
            rows.Add(row);

            var assigned = profiles.AssignedTo(
                server.ClusterId.Length > 0 ? "" : server.ServerId,
                server.ClusterId
            );
            if (assigned is not { } profile)
                continue;

            string key = EssentialsProfileAssignmentService.KeyOf(
                server.ServerId,
                server.ClusterId,
                server.ClusterSlot
            );
            EssentialsConfigProfiles.ApplyResult? last = profiles.ApplyResultOf(key);
            if (last is not null && !string.Equals(last.Hash, profile.Hash, StringComparison.Ordinal))
                last = null;
            row.Profile = profile.Name;
            if (profiles.IsApplied(profile.Name, key, profile.Hash))
            {
                row.State = "applied";
                row.AtUtc = last is { Applied: true } ? last.AtUtc : null;
            }
            else if (last is { Applied: false })
            {
                row.State = "failed";
                row.Error = last.Error;
                row.AtUtc = last.AtUtc;
            }
            else
            {
                row.State = "pending";
            }
        }

        return rows;
    }

    private static List<ProfileAssignmentDto> AssignmentsOf(EssentialsConfigProfiles profiles) =>
        profiles
            .Assignments()
            .Select(assignment => new ProfileAssignmentDto
            {
                Name = assignment.Name,
                Targets = [.. assignment.Targets],
            })
            .ToList();

    private static async Task<ProfilesResponse> AssignProfile(
        QuasarOperationContext caller,
        ProfileAssignRequest request,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        string name = RequireProfileName(request.Name);
        string serverId = RequireServerId(request.ServerId);
        string clusterId = (request.ClusterId ?? "").Trim();
        EssentialsConfigProfiles profiles = Profiles(caller);
        if (!profiles.Names.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new QuasarOperationException(404, $"No profile named '{name}'.");

        bool assigned;
        try
        {
            // A clustered node is reached through its cluster, so only a standalone server
            // can be assigned by itself.
            if (clusterId.Length == 0)
            {
                assigned = request.ApplyToServer;
                profiles.SetTarget(name, "server:" + serverId, assigned);
            }
            else
            {
                assigned = request.ApplyToCluster;
                profiles.SetTarget(name, "cluster:" + clusterId, assigned);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new QuasarOperationException(
                500,
                $"Could not save the profile assignment: {e.Message}"
            );
        }

        // An admin who assigns a profile expects it on the server now, and the page shows what
        // each server answered. Without the service (a host that does not run it) the
        // background pass applies it as before.
        if (assigned)
        {
            EssentialsProfileAssignmentService? service =
                caller.Services.GetService<EssentialsProfileAssignmentService>();
            if (service is not null)
                await service.ApplyAssignedAsync(token, ignoreRetryPause: true);
        }

        return ProfilesResponseOf(caller, profiles);
    }

    private static Task<ProfilesResponse> RenameProfile(
        QuasarOperationContext caller,
        ProfileRenameRequest request,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        string name = RequireProfileName(request.Name);
        string newName = RequireProfileName(request.NewName);
        EssentialsConfigProfiles profiles = Profiles(caller);
        try
        {
            profiles.Rename(name, newName);
        }
        catch (KeyNotFoundException)
        {
            throw new QuasarOperationException(404, $"No profile named '{name}'.");
        }
        catch (InvalidOperationException e)
        {
            throw new QuasarOperationException(409, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new QuasarOperationException(
                500,
                $"Could not rename the config profile: {e.Message}"
            );
        }

        return Task.FromResult(ProfilesResponseOf(caller, profiles));
    }

    private static Task<ProfileLoadResponse> LoadProfile(
        QuasarOperationContext caller,
        ProfileLoadRequest request,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        string name = RequireProfileName(request.Name);
        EssentialsConfigProfiles profiles = Profiles(caller);
        JsonElement? config = profiles.Load(name);
        if (config is null)
        {
            bool exists = profiles.Names.Any(candidate =>
                string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase)
            );
            throw new QuasarOperationException(
                exists ? 500 : 404,
                exists
                    ? $"The config profile '{name}' is damaged."
                    : $"No profile named '{name}'."
            );
        }

        return Task.FromResult(
            new ProfileLoadResponse { Config = config.Value, Revision = profiles.RevisionOf(name) }
        );
    }

    private static Task<ProfilesResponse> DeleteProfile(
        QuasarOperationContext caller,
        ProfileDeleteRequest request,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        string name = RequireProfileName(request.Name);
        EssentialsConfigProfiles profiles = Profiles(caller);
        try
        {
            if (!profiles.Delete(name))
                throw new QuasarOperationException(404, $"No profile named '{name}'.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new QuasarOperationException(
                500,
                $"Could not delete the config profile: {e.Message}"
            );
        }

        return Task.FromResult(ProfilesResponseOf(caller, profiles));
    }

    private static async Task<AutomationSnapshotDto> AutomationAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "autocommands.snapshot", null, token);
        EnsureSuccess(response, "autocommands.snapshot");
        return AutomationSnapshotDto.From(response);
    }

    private static async Task<HomesListResponse> HomesListAsync(
        QuasarOperationContext caller,
        HomesListRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string player = RequirePlayer(request.Player);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "homes.list", new { player }, token);
        EnsureSuccess(response, "homes.list");

        List<HomeDto> homes = [];
        if (
            response.TryGetProperty("homes", out JsonElement entries)
            && entries.ValueKind == JsonValueKind.Array
        )
        {
            for (int i = 0; i < entries.GetArrayLength(); i++)
            {
                JsonElement entry = entries[i];
                homes.Add(
                    new HomeDto
                    {
                        Name = ReadString(entry, "name"),
                        X = ReadDouble(entry, "x"),
                        Y = ReadDouble(entry, "y"),
                        Z = ReadDouble(entry, "z"),
                    }
                );
            }
        }

        return new HomesListResponse { Homes = homes };
    }

    private static async Task<MessageResponse> HomesDeleteAsync(
        QuasarOperationContext caller,
        HomeDeleteRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string player = RequirePlayer(request.Player);
        string home = RequireHome(request.Home);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "homes.delete", new { player, home }, token);
        EnsureSuccess(response, "homes.delete");

        return new MessageResponse { Notice = $"Deleted home '{home}'." };
    }

    private static async Task<MessageResponse> HomesClearAsync(
        QuasarOperationContext caller,
        HomesPlayerRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string player = RequirePlayer(request.Player);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "homes.clear", new { player }, token);
        EnsureSuccess(response, "homes.clear");

        return new MessageResponse { Notice = "Deleted every home of the player." };
    }

    private static async Task<MessageResponse> HomesBackupAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "homes.export-all", null, token);
        EnsureSuccess(response, "homes.export-all");

        EssentialsHomesBackup backup = HomesBackup(caller);
        await backup.SaveAsync(serverId, response.GetRawText(), token);
        return new MessageResponse
        {
            Notice = "Homes backed up to " + backup.PathFor(serverId),
        };
    }

    private static async Task<MessageResponse> HomesRestoreAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        EssentialsHomesBackup backup = HomesBackup(caller);
        JsonElement? stored;
        try
        {
            stored = await backup.LoadAsync(serverId, token);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new QuasarOperationException(
                400,
                "The homes backup for this server could not be read: " + e.Message
            );
        }

        if (stored is null)
            throw new QuasarOperationException(404, "No backup file exists yet.");
        if (
            !stored.Value.TryGetProperty("homes", out JsonElement homes)
            || homes.ValueKind != JsonValueKind.Array
        )
            throw new QuasarOperationException(400, "The backup file has no homes array.");

        // Restore adds homes; it does not apply the backup's deletion tombstones,
        // which would remove homes saved after the backup was taken.
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "homes.import-all", new { homes }, token);
        EnsureSuccess(response, "homes.import-all");
        int changed = ReadInt(response, "changed");
        int offered = ReadInt(response, "homes");
        int dropped =
            response.TryGetProperty("dropped", out JsonElement droppedHomes)
            && droppedHomes.ValueKind == JsonValueKind.Array
                ? droppedHomes.GetArrayLength()
                : 0;

        return new MessageResponse
        {
            Notice =
                "Restored "
                + changed.ToString(CultureInfo.InvariantCulture)
                + " home change(s) from "
                + offered.ToString(CultureInfo.InvariantCulture)
                + " backup home(s)."
                + (
                    dropped == 0
                        ? ""
                        : " "
                            + dropped.ToString(CultureInfo.InvariantCulture)
                            + " home(s) were not applied because the player's rank limit was reached."
                ),
        };
    }

    private static async Task<LogsDrainResponse> LogsDrainAsync(
        QuasarOperationContext caller,
        LogsDrainRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        int max = Math.Clamp(request.Max, 1, 500);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "log.drain", new { max }, token);

        // Older Essentials servers return only { entries }; a success:false is
        // still an error, but a missing success is not.
        if (
            response.TryGetProperty("success", out JsonElement success)
            && success.ValueKind == JsonValueKind.False
        )
            EnsureSuccess(response, "log.drain");

        List<LogEntryDto> entries = [];
        if (
            response.TryGetProperty("entries", out JsonElement values)
            && values.ValueKind == JsonValueKind.Array
        )
        {
            string serverName = EssentialsLogFormat.ServerNameOf(
                response,
                ServerDisplayName(caller, serverId)
            );
            for (int i = 0; i < values.GetArrayLength(); i++)
                entries.AddRange(EntriesOf(values[i], serverName));
        }

        return new LogsDrainResponse { Entries = entries };
    }

    /// <summary>One drained entry as the posts its handlers need: their messages and their channels.</summary>
    private static IEnumerable<LogEntryDto> EntriesOf(JsonElement entry, string serverName) =>
        EssentialsLogFormat
            .Build(entry, serverName)
            .Select(post => new LogEntryDto
            {
                Text = EssentialsLogFormat.Shorten(post.Text, MaximumLogEntryLength),
                ChannelIds = post.ChannelIds,
                Messages = post.Messages,
            });

    /// <summary>The name Quasar knows a connected server by, or an empty string.</summary>
    private static string ServerDisplayName(QuasarOperationContext caller, string serverId) =>
        Companion(caller)
            .GetServers()
            .FirstOrDefault(server =>
                string.Equals(server.ServerId, serverId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(server.AgentId, serverId, StringComparison.OrdinalIgnoreCase)
            )
            ?.DisplayName ?? "";

    private static async Task<LogsPostResponse> LogsTestAsync(
        QuasarOperationContext caller,
        LogsTestRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string handler = (request.Handler ?? "").Trim();
        if (handler.Length > MaximumHandlerNameLength)
            throw new QuasarOperationException(
                400,
                "The handler must be at most "
                    + MaximumHandlerNameLength.ToString(CultureInfo.InvariantCulture)
                    + " characters."
            );

        // The server builds the test message for each chosen handler, ahead of the level filters and
        // the rate limit, and says why a handler cannot post. Posting is here, so the answer says
        // whether Discord took it.
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "log.test", new { handler }, token);
        EnsureSuccess(response, "log.test");

        IQuasarDiscordChannels channels = caller.Services.GetRequiredService<IQuasarDiscordChannels>();
        string serverName = EssentialsLogFormat.ServerNameOf(
            response,
            ServerDisplayName(caller, serverId)
        );
        List<string> used = [];
        List<string> refused = [];
        int posted = 0;
        if (
            response.TryGetProperty("entries", out JsonElement values)
            && values.ValueKind == JsonValueKind.Array
        )
        {
            for (int i = 0; i < values.GetArrayLength(); i++)
            {
                JsonElement entry = values[i];
                foreach (LogPost post in EssentialsLogFormat.Build(entry, serverName))
                {
                    foreach (string channel in post.ChannelIds)
                    {
                        if (
                            await EssentialsLogFormat.PostAsync(
                                channels,
                                channel,
                                post.Messages,
                                token
                            )
                        )
                        {
                            posted++;
                            if (!used.Contains(channel))
                                used.Add(channel);
                        }
                        else if (!refused.Contains(channel))
                        {
                            refused.Add(channel);
                        }
                    }
                }
            }
        }

        if (posted == 0)
            throw new QuasarOperationException(
                502,
                "Discord did not accept the test message for "
                    + string.Join(", ", refused.Select(channel => $"<#{channel}>"))
                    + ". Check that the bot is connected and can post there."
            );

        string notice =
            "Test message sent to " + string.Join(", ", used.Select(channel => $"<#{channel}>")) + ".";
        if (refused.Count > 0)
            notice +=
                " Discord did not accept it for "
                + string.Join(", ", refused.Select(channel => $"<#{channel}>"))
                + ".";
        string skipped = string.Join("; ", ReadStrings(response, "problems"));
        if (skipped.Length > 0)
            notice += " Skipped: " + skipped;

        return new LogsPostResponse
        {
            Notice = notice,
            Posted = posted,
            ChannelId = used[0],
            ChannelIds = used,
        };
    }

    private static async Task<LogsPostResponse> LogsPostAsync(
        QuasarOperationContext caller,
        string requestedServerId,
        List<LogEntryDto> entries,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(requestedServerId);
        if (entries is null || entries.Count == 0)
            throw new QuasarOperationException(400, "There are no log entries to post.");
        if (entries.Count > 100)
            throw new QuasarOperationException(
                400,
                "At most 100 log entries can be posted at once."
            );

        foreach (LogEntryDto entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry?.Text))
                throw new QuasarOperationException(400, "A log entry is empty.");
            if (entry.Text.Length > MaximumLogEntryLength)
                throw new QuasarOperationException(
                    400,
                    "A log entry must be at most "
                        + MaximumLogEntryLength.ToString(CultureInfo.InvariantCulture)
                        + " characters."
                );
            if (
                entry.ChannelIds is null
                || !entry.ChannelIds.Any(channel => !string.IsNullOrWhiteSpace(channel))
            )
                throw new QuasarOperationException(
                    400,
                    "A log entry has no Discord channel. Drain the entries again."
                );
            if (entry.Messages is not null)
            {
                if (entry.Messages.Count > MaximumLogMessages)
                    throw new QuasarOperationException(
                        400,
                        "A log entry must be at most "
                            + MaximumLogMessages.ToString(CultureInfo.InvariantCulture)
                            + " messages."
                    );
                if (
                    entry.Messages.Any(message =>
                        string.IsNullOrWhiteSpace(message)
                        || message.Length > MaximumLogEntryLength
                    )
                )
                    throw new QuasarOperationException(
                        400,
                        "A log entry message is empty or longer than "
                            + MaximumLogEntryLength.ToString(CultureInfo.InvariantCulture)
                            + " characters."
                    );
            }
        }

        // Each entry goes to the channels of the handlers that selected it on the server,
        // not to one channel for the whole batch. An entry counts as posted only when
        // every one of its channels accepted it, and posting stops at the first refusal.
        IQuasarDiscordChannels channels = caller.Services.GetRequiredService<IQuasarDiscordChannels>();
        int posted = 0;
        List<string> used = [];
        foreach (LogEntryDto entry in entries)
        {
            List<string> targets = entry
                .ChannelIds.Where(channel => !string.IsNullOrWhiteSpace(channel))
                .Select(channel => channel.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            // An entry from this version carries its Discord messages; an older page sends only the text.
            IReadOnlyList<string> messages =
                entry.Messages is { Count: > 0 } ? entry.Messages : [entry.Text];
            bool accepted = true;
            foreach (string channel in targets)
            {
                if (!await EssentialsLogFormat.PostAsync(channels, channel, messages, token))
                {
                    accepted = false;
                    break;
                }

                if (!used.Contains(channel))
                    used.Add(channel);
            }

            if (!accepted)
                break;
            posted++;
        }

        if (posted == 0)
            throw new QuasarOperationException(
                502,
                "Discord did not accept the first log entry in "
                    + string.Join(
                        ", ",
                        entries[0].ChannelIds.Where(channel => !string.IsNullOrWhiteSpace(channel)).Select(channel => $"<#{channel.Trim()}>")
                    )
                    + "."
            );

        string where = string.Join(", ", used.Select(channel => $"<#{channel}>"));
        return new LogsPostResponse
        {
            Notice =
                posted == entries.Count
                    ? "Posted "
                        + posted.ToString(CultureInfo.InvariantCulture)
                        + " entries to "
                        + where
                        + "."
                    : "Posted "
                        + posted.ToString(CultureInfo.InvariantCulture)
                        + " of "
                        + entries.Count.ToString(CultureInfo.InvariantCulture)
                        + " entries to "
                        + where
                        + ".",
            Posted = posted,
            ChannelId = used.Count > 0 ? used[0] : "",
            ChannelIds = used,
        };
    }

    private static async Task<ImportSourcesResponse> ImportSourcesAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "import.sources", null, token);
        EnsureSuccess(response, "import.sources");
        return new ImportSourcesResponse { Sources = ReadStrings(response, "sources") };
    }

    private static async Task<ImportResultDto> ImportAsync(
        QuasarOperationContext caller,
        string operation,
        ImportPathRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string path = RequireText(
            request.Path,
            "A config path is required.",
            MaximumPathLength
        );

        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, operation, new { path }, token);
        return ImportResultOf(response);
    }

    private static async Task<string> ReadImportUploadAsync(Stream stream, CancellationToken token)
    {
        ImportFileBody? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<ImportFileBody>(
                stream,
                EssentialsJson.Options,
                token
            );
        }
        catch (JsonException)
        {
            throw new QuasarOperationException(400, "The uploaded config is not valid JSON.");
        }

        string content = body?.ContentBase64?.Trim() ?? "";
        if (content.Length == 0)
            throw new QuasarOperationException(400, "The uploaded file is empty.");

        return content;
    }

    private static async Task<ImportResultDto> ImportFileAsync(
        QuasarOperationContext caller,
        string operation,
        ImportFileUploadRequest request,
        string content,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string fileName = (request.FileName ?? "").Trim();
        if (fileName.Length > MaximumPathLength)
            fileName = fileName[..MaximumPathLength];

        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, operation, new { content, fileName }, token);
        return ImportResultOf(response);
    }

    private static ImportResultDto ImportResultOf(JsonElement response)
    {
        return new ImportResultDto
        {
            Success = EssentialsCompanion.Succeeded(response),
            Imported = ReadStrings(response, "imported"),
            Skipped = ReadStrings(response, "skipped"),
            Warnings = ReadStrings(response, "warnings"),
            Errors = ReadStrings(response, "errors"),
            Error = TryGetProperty(response, "error", out JsonElement error)
                ? error.GetString()
                : null,
        };
    }

    private static async Task<CommandsListResponse> CommandsListAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "commands.list", null, token);
        EnsureSuccess(response, "commands.list");

        List<CommandRowDto> commands = [];
        if (
            response.TryGetProperty("commands", out JsonElement values)
            && values.ValueKind == JsonValueKind.Array
        )
        {
            for (int i = 0; i < values.GetArrayLength(); i++)
            {
                JsonElement command = values[i];
                commands.Add(
                    new CommandRowDto
                    {
                        Path = ReadString(command, "path"),
                        Permission = ReadString(command, "permission"),
                        Description = ReadString(command, "description"),
                    }
                );
            }
        }

        return new CommandsListResponse { Commands = commands };
    }

    private static async Task<PlayersListResponse> PlayersListAsync(
        QuasarOperationContext caller,
        ServerIdRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "players.list", null, token);
        EnsureSuccess(response, "players.list");

        List<OnlinePlayerDto> players = [];
        if (
            response.TryGetProperty("players", out JsonElement values)
            && values.ValueKind == JsonValueKind.Array
        )
        {
            for (int i = 0; i < values.GetArrayLength(); i++)
            {
                JsonElement player = values[i];
                string steamId = ReadString(player, "steamId");
                if (steamId.Length == 0)
                    continue;

                players.Add(
                    new OnlinePlayerDto { SteamId = steamId, Name = ReadString(player, "name") }
                );
            }
        }

        return new PlayersListResponse { Players = players };
    }

    private static async Task<CommandRunResponse> CommandsRunAsync(
        QuasarOperationContext caller,
        CommandRunRequest request,
        CancellationToken token
    )
    {
        string serverId = RequireServerId(request.ServerId);
        string command = RequireText(
            request.Command,
            "A command is required.",
            MaximumCommandLength
        );

        JsonElement response = await Companion(caller)
            .SendToAsync(serverId, "command.run", new { command }, token);
        EnsureSuccess(response, "command.run");

        return new CommandRunResponse { Replies = ReadStrings(response, "replies") };
    }

    private static EssentialsCompanion Companion(QuasarOperationContext caller) =>
        caller.Services.GetRequiredService<EssentialsCompanion>();

    private static EssentialsConfigProfiles Profiles(QuasarOperationContext caller) =>
        caller.Services.GetRequiredService<EssentialsConfigProfiles>();

    private static EssentialsHomesBackup HomesBackup(QuasarOperationContext caller) =>
        caller.Services.GetRequiredService<EssentialsHomesBackup>();

    private static EssentialsHomesSync HomesSync(QuasarOperationContext caller) =>
        caller.Services.GetRequiredService<EssentialsHomesSync>();

    private static string RequireServerId(string? serverId) =>
        RequireText(serverId, "A server id is required.", MaximumServerIdLength);

    private static string RequireProfileName(string? name) =>
        RequireText(name, "A profile name is required.", MaximumProfileNameLength);

    private static string RequirePlayer(string? player) =>
        RequireText(player, "A player is required.", MaximumPlayerNameLength);

    private static string RequireHome(string? home) =>
        RequireText(home, "A home name is required.", MaximumHomeNameLength);

    private static string RequireText(string? text, string missing, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new QuasarOperationException(400, missing);

        string value = text.Trim();
        if (value.Length > maximumLength)
            throw new QuasarOperationException(
                400,
                "The value must be at most "
                    + maximumLength.ToString(CultureInfo.InvariantCulture)
                    + " characters."
            );

        return value;
    }

    private static void EnsureSuccess(JsonElement response, string operation)
    {
        if (EssentialsCompanion.Succeeded(response))
            return;

        throw new QuasarOperationException(
            400,
            $"{operation}: {EssentialsCompanion.FailureOf(response)}"
        );
    }

    /// <summary>
    /// What the server said when it refused a config, with each problem on its own line so the page can
    /// show them as a list.
    /// </summary>
    private static string ConfigRefusal(JsonElement response)
    {
        string message = "The server did not apply the configuration: " + EssentialsCompanion.ErrorOf(response);
        foreach (string problem in ReadStrings(response, "problems"))
            message += "\n- " + problem;
        return message;
    }

    /// <summary>
    /// The server serializes config through Newtonsoft, so its option names are
    /// PascalCase even though most companion payloads use explicit camelCase.
    /// </summary>
    private static bool TryGetProperty(
        JsonElement element,
        string name,
        out JsonElement value
    )
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(name, out value))
                return true;

            using (JsonElement.ObjectEnumerator properties = element.EnumerateObject())
            {
                while (properties.MoveNext())
                {
                    JsonProperty property = properties.Current;
                    if (
                        string.Equals(
                            property.Name,
                            name,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }
        }

        value = default;
        return false;
    }

    private static async Task<JsonElement> ReadUploadedJsonAsync(
        Stream stream,
        CancellationToken token
    )
    {
        try
        {
            using JsonDocument document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: token
            );
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new QuasarOperationException(
                400,
                "The uploaded JSON is not valid."
            );
        }
    }

    private static List<string> ReadStrings(JsonElement element, string name)
    {
        if (
            !TryGetProperty(element, name, out JsonElement values)
            || values.ValueKind != JsonValueKind.Array
        )
            return [];

        List<string> strings = [];
        for (int i = 0; i < values.GetArrayLength(); i++)
        {
            string text = values[i].GetString() ?? "";
            if (text.Length > 0)
                strings.Add(text);
        }

        return strings;
    }

    private static string ReadString(JsonElement element, string name) =>
        TryGetProperty(element, name, out JsonElement value)
            ? value.GetString() ?? ""
            : "";

    private static double ReadDouble(JsonElement element, string name) =>
        TryGetProperty(element, name, out JsonElement value)
        && value.TryGetDouble(out double number)
            ? number
            : 0d;

    private static int ReadInt(JsonElement element, string name) =>
        TryGetProperty(element, name, out JsonElement value)
        && value.TryGetInt32(out int number)
            ? number
            : 0;
}
