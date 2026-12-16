#nullable enable
using System.Globalization;
using System.Text.Json;
using EssentialsQuasar.Services;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Logging;
using Quasar.Plugin.Abstractions.Companion;
using Quasar.Plugin.Abstractions.Discord;
using SimpleDiscordNet;
using SimpleDiscordNet.Commands;
using SimpleDiscordNet.Entities;
using SimpleDiscordNet.Models;
using SimpleDiscordNet.Primitives;

namespace EssentialsQuasar.Discord;

/// <summary>
/// The /essentials slash command. It reads live state through the companion
/// and applies the same Discord role rules the server enforces. Destructive actions
/// ask for a button confirmation first.
/// </summary>
public sealed class EssentialsDiscordCommand : IQuasarDiscordCommand
{
    private static readonly string[] Actions =
    [
        "status",
        "commands",
        "autocommands",
        "config-check",
        "homes-list",
        "homes-delete",
        "run",
        "log-drain",
    ];

    private readonly EssentialsCompanion companion;
    private readonly IQuasarDiscordChannels channels;
    private readonly ILogger<EssentialsDiscordCommand> log;

    public EssentialsDiscordCommand(
        EssentialsCompanion companion,
        IQuasarDiscordChannels channels,
        ILogger<EssentialsDiscordCommand> log
    )
    {
        this.companion = companion;
        this.channels = channels;
        this.log = log;
    }

    public ApplicationCommandDefinition BuildCommand() =>
        CommandBuilder
            .Slash(
                EssentialsIdentity.DiscordCommandName,
                $"{EssentialsIdentity.DisplayName} server administration."
            )
            .AddString(
                "action",
                "What to do.",
                required: true,
                choices: Actions
                    .Select(action => (Name: action, Value: action))
                    .ToArray()
            )
            .AddString(
                "server",
                "Connected server.",
                required: true,
                autocomplete: true
            )
            .AddString(
                "player",
                "Player name or Steam ID, for the homes actions.",
                autocomplete: true
            )
            .AddString("home", "Home name, for homes-delete.")
            .AddString("command", "Server command to run, for run. Include the leading !.")
            .Build();

    public async Task<IEnumerable<CommandChoice>> AutocompleteAsync(
        InteractionContext interaction,
        CancellationToken cancellationToken
    )
    {
        InteractionOption? focusedOption = interaction.Command?.Options.FirstOrDefault(option =>
            option.Focused == true
        );
        string focused = focusedOption?.Name ?? "";
        string text = focusedOption?.String ?? "";

        if (focused == "server")
        {
            return companion
                .GetServers()
                .Where(server =>
                    text.Length == 0
                    || server.DisplayName.Contains(text, StringComparison.OrdinalIgnoreCase)
                )
                .Take(25)
                .Select(server =>
                    CommandChoice.Create(server.DisplayName, server.ServerId)
                )
                .ToArray();
        }

        if (focused != "player")
            return Array.Empty<CommandChoice>();

        string server = interaction.GetOption("server") ?? "";
        List<QuasarCompanionServer> connected = companion.GetServers().ToList();
        QuasarCompanionServer? target = connected.FirstOrDefault(candidate =>
            string.Equals(candidate.ServerId, server, StringComparison.OrdinalIgnoreCase)
            || string.Equals(candidate.DisplayName, server, StringComparison.OrdinalIgnoreCase)
        );
        if (
            target is null
            || interaction.Member is not { } member
            || !await AllowedAsync(
                member,
                target.ServerId,
                "admin homes list",
                cancellationToken
            )
        )
            return Array.Empty<CommandChoice>();

        try
        {
            JsonElement response = await companion.SendToAsync(
                target.ServerId,
                "players.list",
                null,
                cancellationToken
            );
            if (
                !EssentialsCompanion.Succeeded(response)
                || !response.TryGetProperty("players", out JsonElement players)
                || players.ValueKind != JsonValueKind.Array
            )
                return Array.Empty<CommandChoice>();

            List<CommandChoice> choices = [];
            for (int i = 0; i < players.GetArrayLength() && choices.Count < 25; i++)
            {
                JsonElement player = players[i];
                string name = player.TryGetProperty("name", out JsonElement n)
                    ? n.GetString() ?? ""
                    : "";
                string steamId = player.TryGetProperty("steamId", out JsonElement s)
                    ? s.GetString() ?? ""
                    : "";
                if (
                    name.Length == 0
                    || (
                        text.Length > 0
                        && !name.Contains(text, StringComparison.OrdinalIgnoreCase)
                        && !steamId.Contains(text, StringComparison.Ordinal)
                    )
                )
                    continue;

                choices.Add(
                    CommandChoice.Create(
                        steamId.Length == 0 ? name : name + " (" + steamId + ")",
                        steamId.Length == 0 ? name : steamId
                    )
                );
            }

            return choices.ToArray();
        }
        catch (Exception e)
        {
            log.LogDebug(e, "Essentials player autocomplete failed");
            return Array.Empty<CommandChoice>();
        }
    }

    public async Task HandleAsync(
        InteractionContext interaction,
        CancellationToken cancellationToken
    )
    {
        if (interaction.Member is not { } user)
        {
            await interaction.RespondAsync(
                $"Use /{EssentialsIdentity.DiscordCommandName} inside the configured Discord guild.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        await interaction.DeferAsync(ephemeral: true, ct: cancellationToken);

        try
        {
            IReadOnlyDictionary<string, string> options = ReadOptions(interaction);
            string action = options.GetValueOrDefault("action", "");
            string server = options.GetValueOrDefault("server", "");
            string player = options.GetValueOrDefault("player", "");
            string home = options.GetValueOrDefault("home", "");
            string command = options.GetValueOrDefault("command", "");

            List<QuasarCompanionServer> connected = companion.GetServers().ToList();
            QuasarCompanionServer? target = connected.FirstOrDefault(candidate =>
                string.Equals(candidate.ServerId, server, StringComparison.OrdinalIgnoreCase)
            );
            if (target is null)
            {
                List<QuasarCompanionServer> byName = connected
                    .Where(candidate =>
                        string.Equals(
                            candidate.DisplayName,
                            server,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    .ToList();
                if (byName.Count > 1)
                {
                    await FollowupAsync(
                        interaction,
                        "Several connected servers have that name; choose one from the list.",
                        cancellationToken
                    );
                    return;
                }

                target = byName.FirstOrDefault();
            }

            if (target == null)
            {
                await FollowupAsync(interaction, "That server is not connected.", cancellationToken);
                return;
            }

            switch (action)
            {
                case "status":
                {
                    if (!await AllowedAsync(user, target.ServerId, "admin status", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "status",
                        null,
                        cancellationToken
                    );
                    if (!EssentialsCompanion.Succeeded(response))
                    {
                        await FollowupAsync(
                            interaction,
                            "The server reported: " + EssentialsCompanion.ErrorOf(response),
                            cancellationToken
                        );
                        return;
                    }

                    StatusDto status =
                        JsonSerializer.Deserialize<StatusDto>(
                            response.GetRawText(),
                            EssentialsJson.Options
                        ) ?? new StatusDto();
                    await FollowupAsync(
                        interaction,
                        $"**{status.SessionName}**\n"
                            + $"Plugin {status.Version}, world loaded: {status.WorldLoaded}, "
                            + "pending logs: "
                            + status.PendingLogs.ToString(CultureInfo.InvariantCulture),
                        cancellationToken
                    );
                    return;
                }

                case "commands":
                {
                    if (!await AllowedAsync(user, target.ServerId, "admin commands", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "commands.list",
                        null,
                        cancellationToken
                    );
                    if (!EssentialsCompanion.Succeeded(response))
                    {
                        await FollowupAsync(
                            interaction,
                            "The server reported: " + EssentialsCompanion.ErrorOf(response),
                            cancellationToken
                        );
                        return;
                    }

                    if (!response.TryGetProperty("commands", out JsonElement commands))
                    {
                        await FollowupAsync(interaction, "The server returned no command list.", cancellationToken);
                        return;
                    }

                    List<string> names = [];
                    for (int i = 0; i < commands.GetArrayLength(); i++)
                    {
                        string name = commands[i].TryGetProperty("path", out JsonElement path)
                            ? path.GetString() ?? ""
                            : "";
                        if (name.Length > 0)
                            names.Add(name);
                    }

                    await FollowupAsync(
                        interaction,
                        names.Count == 0
                            ? "No commands are registered."
                            : string.Join(", ", names.Take(60)),
                        cancellationToken
                    );
                    return;
                }

                case "autocommands":
                {
                    if (!await AllowedAsync(user, target.ServerId, "admin listauto", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "autocommands.snapshot",
                        null,
                        cancellationToken
                    );
                    if (!EssentialsCompanion.Succeeded(response))
                    {
                        await FollowupAsync(
                            interaction,
                            "The server reported: " + EssentialsCompanion.ErrorOf(response),
                            cancellationToken
                        );
                        return;
                    }

                    AutomationSnapshotDto snapshot = AutomationSnapshotDto.From(response);
                    await FollowupAsync(interaction, FormatAutomation(snapshot), cancellationToken);
                    return;
                }

                case "config-check":
                {
                    if (!await AllowedAsync(user, target.ServerId, "admin configcheck", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "config.check",
                        null,
                        cancellationToken
                    );
                    await FollowupAsync(interaction, FormatProblems(response), cancellationToken);
                    return;
                }

                case "homes-list":
                {
                    if (string.IsNullOrWhiteSpace(player))
                    {
                        await FollowupAsync(interaction, "Pass the player option.", cancellationToken);
                        return;
                    }

                    if (!await AllowedAsync(user, target.ServerId, "admin homes list", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "homes.list",
                        new { player },
                        cancellationToken
                    );
                    await FollowupAsync(interaction, FormatHomes(response), cancellationToken);
                    return;
                }

                case "homes-delete":
                {
                    if (string.IsNullOrWhiteSpace(player) || string.IsNullOrWhiteSpace(home))
                    {
                        await FollowupAsync(interaction, "Pass the player and home options.", cancellationToken);
                        return;
                    }

                    if (!await AllowedAsync(user, target.ServerId, "admin homes delete", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    string id = EssentialsInteractionButtons.Pend(
                        target.ServerId,
                        user.User.Id,
                        player,
                        home
                    );
                    MessageBuilder components = new MessageBuilder()
                        .WithContent(
                            $"Delete home '{home}' of {player} on {target.DisplayName}?"
                        )
                        .WithButtons(
                            new Button(
                                "Delete",
                                $"{EssentialsIdentity.DiscordCommandName}:confirm:{id}",
                                4
                            ),
                            new Button(
                                "Cancel",
                                $"{EssentialsIdentity.DiscordCommandName}:cancel:{id}",
                                2
                            )
                        );

                    await interaction.FollowupAsync(
                        components,
                        ephemeral: true,
                        ct: cancellationToken
                    );
                    return;
                }

                case "run":
                {
                    if (string.IsNullOrWhiteSpace(command))
                    {
                        await FollowupAsync(interaction, "Pass the command option.", cancellationToken);
                        return;
                    }

                    if (!await AllowedAsync(user, target.ServerId, command, cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "command.run",
                        new { command },
                        cancellationToken
                    );
                    await FollowupAsync(interaction, FormatCommand(response), cancellationToken);
                    return;
                }

                case "log-drain":
                {
                    if (!await AllowedAsync(user, target.ServerId, "admin logdrain", cancellationToken))
                    {
                        await FollowupAsync(interaction, Denied, cancellationToken);
                        return;
                    }

                    JsonElement response = await companion.SendToAsync(
                        target.ServerId,
                        "log.drain",
                        new { max = 20 },
                        cancellationToken
                    );
                    if (
                        response.TryGetProperty("success", out JsonElement success)
                        && success.ValueKind == JsonValueKind.False
                    )
                    {
                        await FollowupAsync(
                            interaction,
                            "The server reported: " + EssentialsCompanion.ErrorOf(response),
                            cancellationToken
                        );
                        return;
                    }

                    int count =
                        response.TryGetProperty("entries", out JsonElement entries)
                        && entries.ValueKind == JsonValueKind.Array
                            ? entries.GetArrayLength()
                            : 0;

                    if (count == 0)
                    {
                        await FollowupAsync(interaction, "No pending log entries.", cancellationToken);
                        return;
                    }

                    // Each entry goes to the channels of the handlers that selected it, under the
                    // server's name, in the same layout the log relay uses.
                    string serverName = EssentialsLogFormat.ServerNameOf(response, target.DisplayName);
                    int posted = 0;
                    List<string> used = new List<string>();
                    for (int i = 0; i < entries.GetArrayLength(); i++)
                    {
                        JsonElement entry = entries[i];
                        bool accepted = true;
                        foreach (LogPost post in EssentialsLogFormat.Build(entry, serverName))
                        {
                            foreach (string channel in post.ChannelIds)
                            {
                                if (
                                    !await EssentialsLogFormat.PostAsync(
                                        channels,
                                        channel,
                                        post.Messages,
                                        cancellationToken
                                    )
                                )
                                {
                                    accepted = false;
                                    break;
                                }

                                if (!used.Contains(channel))
                                    used.Add(channel);
                            }

                            if (!accepted)
                                break;
                        }

                        if (!accepted)
                            break;
                        posted++;
                    }

                    string noun = count == 1 ? "entry" : "entries";
                    await FollowupAsync(
                        interaction,
                        posted == 0
                            ? "Discord did not accept any of the "
                                + count.ToString(CultureInfo.InvariantCulture)
                                + " drained "
                                + noun
                                + "."
                            : "Posted "
                                + posted.ToString(CultureInfo.InvariantCulture)
                                + " of "
                                + count.ToString(CultureInfo.InvariantCulture)
                                + " "
                                + noun
                                + " to "
                                + string.Join(", ", used.Select(channel => "<#" + channel + ">"))
                                + ".",
                        cancellationToken
                    );
                    return;
                }

                default:
                    await FollowupAsync(interaction, "Unknown action.", cancellationToken);
                    return;
            }
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Essentials Discord command failed");
            try
            {
                await FollowupAsync(interaction, "Request failed: " + e.Message, cancellationToken);
            }
            catch (Exception followupError)
            {
                log.LogDebug(
                    followupError,
                    "Could not report the Essentials Discord command failure"
                );
            }
        }
    }

    private const string Denied = "You do not have permission to use that command.";

    private async Task<bool> AllowedAsync(
        DiscordMember member,
        string serverId,
        string command,
        CancellationToken token
    )
    {
        // Discord administrators are trusted, as they are for every other Quasar
        // action. Everyone else needs an explicit matching role rule that allows
        // the command; with permissions off the server reports no match.
        if (member.HasPermission(PermissionFlags.Administrator))
            return true;

        string[] roles = member.Roles
            .Select(role => role.ToString(CultureInfo.InvariantCulture))
            .ToArray();
        JsonElement response = await companion.SendToAsync(
            serverId,
            "permissions.check-discord",
            new { roles, command },
            token
        );

        if (response.ValueKind != JsonValueKind.Object)
            return false;

        bool allowed =
            response.TryGetProperty("allowed", out JsonElement allowedValue)
            && allowedValue.ValueKind == JsonValueKind.True;
        bool matched =
            response.TryGetProperty("matched", out JsonElement matchedValue)
            && matchedValue.ValueKind == JsonValueKind.True;

        return allowed && matched;
    }

    private static Dictionary<string, string> ReadOptions(InteractionContext interaction) =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["action"] = interaction.GetOption("action") ?? "",
            ["server"] = interaction.GetOption("server") ?? "",
            ["player"] = interaction.GetOption("player") ?? "",
            ["home"] = interaction.GetOption("home") ?? "",
            ["command"] = interaction.GetOption("command") ?? "",
        };

    private static Task FollowupAsync(
        InteractionContext interaction,
        string text,
        CancellationToken cancellationToken
    ) =>
        interaction.FollowupAsync(
            Truncate(text, 2000),
            ephemeral: true,
            ct: cancellationToken
        );

    private static string Truncate(string text, int maximum)
    {
        if (text.Length <= maximum)
            return text;

        int length = maximum;
        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
            length--;
        return text.Substring(0, length);
    }

    private static string FormatAutomation(AutomationSnapshotDto snapshot)
    {
        if (snapshot.Commands.Count == 0)
            return "No auto commands are configured.";

        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Auto commands: {snapshot.Commands.Count} configured, {snapshot.Runs.Count} running"
            )
        );

        foreach (AutomationCommandDto command in snapshot.Commands.Take(20))
        {
            text.Append("- ").Append(command.Name).Append(" [").Append(command.Trigger).Append("] ");
            text.Append(command.StepCount).Append(" step(s)");
            if (command.RunningCount > 0)
                text.Append(", running ").Append(command.RunningCount);
            if (!string.IsNullOrWhiteSpace(command.Problem))
                text.Append(", blocked: ").Append(command.Problem);
            text.AppendLine();
        }

        return text.ToString();
    }

    private static string FormatProblems(JsonElement response)
    {
        if (!EssentialsCompanion.Succeeded(response))
            return "The server reported: " + EssentialsCompanion.ErrorOf(response);

        if (
            !response.TryGetProperty("problems", out JsonElement problems)
            || problems.ValueKind != JsonValueKind.Array
            || problems.GetArrayLength() == 0
        )
            return "No configuration problems found.";

        List<string> lines = [];
        for (int i = 0; i < problems.GetArrayLength() && lines.Count < 20; i++)
            lines.Add("- " + problems[i].GetString());
        return string.Join('\n', lines);
    }

    private static string FormatHomes(JsonElement response)
    {
        if (
            !response.TryGetProperty("homes", out JsonElement homes)
            || homes.ValueKind != JsonValueKind.Array
        )
            return EssentialsCompanion.ErrorOf(response);

        List<string> lines = ["Homes:"];
        for (int i = 0; i < homes.GetArrayLength(); i++)
        {
            string name = homes[i].TryGetProperty("name", out JsonElement value)
                ? value.GetString() ?? ""
                : "";
            lines.Add("- " + name);
        }

        return lines.Count == 1
            ? "This player has no homes."
            : string.Join('\n', lines.Take(40));
    }

    private static string FormatCommand(JsonElement response)
    {
        if (
            !response.TryGetProperty("replies", out JsonElement replies)
            || replies.ValueKind != JsonValueKind.Array
        )
            return EssentialsCompanion.ErrorOf(response);

        List<string> lines = [];
        for (int i = 0; i < replies.GetArrayLength(); i++)
        {
            string line = replies[i].GetString() ?? "";
            if (line.Length > 0)
                lines.Add(line);
        }

        return lines.Count == 0 ? "The command produced no output." : string.Join('\n', lines);
    }

}
