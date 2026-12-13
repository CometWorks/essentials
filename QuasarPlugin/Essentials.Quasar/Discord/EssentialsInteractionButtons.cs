#nullable enable
using System.Collections.Concurrent;
using System.Text.Json;
using EssentialsQuasar.Services;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Logging;
using Quasar.Plugin.Abstractions.Discord;
using SimpleDiscordNet.Commands;
using SimpleDiscordNet.Primitives;

namespace EssentialsQuasar.Discord;

/// <summary>
/// Confirmation buttons for the Discord command. Pending actions are keyed by a
/// short id, so a custom id stays inside Discord's 100 character limit whatever
/// the player and home names are.
/// </summary>
public sealed class EssentialsInteractionButtons : IQuasarDiscordInteractionHandler
{
    private sealed record Pending(
        string ServerId,
        ulong UserId,
        string Player,
        string Home,
        DateTime ExpiresUtc
    );

    private static readonly ConcurrentDictionary<string, Pending> PendingActions = new(
        StringComparer.Ordinal
    );

    private readonly EssentialsCompanion companion;
    private readonly ILogger<EssentialsInteractionButtons> log;

    public EssentialsInteractionButtons(
        EssentialsCompanion companion,
        ILogger<EssentialsInteractionButtons> log
    )
    {
        this.companion = companion;
        this.log = log;
    }

    public string CustomIdPrefix => EssentialsIdentity.DiscordCommandName;

    public static string Pend(string serverId, ulong userId, string player, string home)
    {
        Cleanup();
        if (PendingActions.Count >= 1000)
        {
            string? oldest = PendingActions
                .OrderBy(pair => pair.Value.ExpiresUtc)
                .Select(pair => pair.Key)
                .FirstOrDefault();
            if (oldest is not null)
                PendingActions.TryRemove(oldest, out _);
        }

        string id = Guid.NewGuid().ToString("N").Substring(0, 12);
        PendingActions[id] = new Pending(
            serverId,
            userId,
            player,
            home,
            DateTime.UtcNow.AddMinutes(5)
        );
        return id;
    }

    public async Task HandleAsync(InteractionContext interaction, CancellationToken cancellationToken)
    {
        Cleanup();
        string customId = interaction.CustomId ?? "";

        if (!customId.StartsWith(CustomIdPrefix + ":", StringComparison.Ordinal))
        {
            await interaction.RespondAsync(
                "This button is not an Essentials action.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        string[] parts = customId.Split(':');
        if (parts.Length < 3)
        {
            await interaction.RespondAsync(
                "This Essentials action is incomplete.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        string action = parts[1];
        string id = parts[2];

        if (action == "cancel")
        {
            PendingActions.TryRemove(id, out _);
            await interaction.UpdateAsync(
                "Cancelled.",
                Array.Empty<IComponent>(),
                ct: cancellationToken
            );
            return;
        }

        if (action != "confirm" || !PendingActions.TryGetValue(id, out Pending? pending))
        {
            await interaction.RespondAsync(
                "This confirmation expired. Run the command again.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        if (pending.UserId != (interaction.User?.Id ?? 0))
        {
            await interaction.RespondAsync(
                "This confirmation belongs to another user.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        if (!PendingActions.TryRemove(id, out pending))
        {
            await interaction.RespondAsync(
                "This confirmation expired. Run the command again.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        if (pending.ExpiresUtc < DateTime.UtcNow)
        {
            await interaction.RespondAsync(
                "This confirmation expired. Run the command again.",
                ephemeral: true,
                ct: cancellationToken
            );
            return;
        }

        try
        {
            JsonElement response = await companion.SendToAsync(
                pending.ServerId,
                "homes.delete",
                new { player = pending.Player, home = pending.Home },
                cancellationToken
            );

            bool ok = EssentialsCompanion.Succeeded(response);
            string text = ok
                ? $"Deleted home '{pending.Home}' of {pending.Player}."
                : EssentialsCompanion.ErrorOf(response);

            await interaction.UpdateAsync(
                text,
                Array.Empty<IComponent>(),
                ct: cancellationToken
            );
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Essentials Discord home-delete confirmation failed");
            await interaction.RespondAsync(
                "Delete failed: " + e.Message,
                ephemeral: true,
                ct: cancellationToken
            );
        }
    }

    private static void Cleanup()
    {
        DateTime now = DateTime.UtcNow;
        foreach (var pair in PendingActions)
        {
            if (pair.Value.ExpiresUtc < now)
                PendingActions.TryRemove(pair.Key, out _);
        }
    }
}
