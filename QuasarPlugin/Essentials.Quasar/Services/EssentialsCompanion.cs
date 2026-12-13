#nullable enable
using System.Text.Json;
using EssentialsQuasar.Ui;
using Quasar.Plugin.Abstractions.Companion;

namespace EssentialsQuasar.Services;

/// <summary>
/// Typed access to the Essentials Magnetar companion. Every call is one companion
/// operation; game state and files stay on the server. A caller always names the
/// server, because the browser session may change it between requests.
/// </summary>
public sealed class EssentialsCompanion
{
    public const string CompanionPluginId = EssentialsIdentity.CompanionPluginId;

    private readonly IQuasarCompanionChannel channel;

    public EssentialsCompanion(IQuasarCompanionChannel channel)
    {
        this.channel = channel;
    }

    public IReadOnlyList<QuasarCompanionServer> GetServers() => channel.GetConnectedServers();

    public Task<JsonElement> SendToAsync(
        string serverId,
        string operation,
        object? request = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(serverId))
            throw new InvalidOperationException("A server id is required.");

        return channel.SendAsync<object, JsonElement>(
            serverId,
            CompanionPluginId,
            operation,
            request ?? new { },
            cancellationToken
        );
    }

    public static string ErrorOf(JsonElement response) =>
        response.ValueKind == JsonValueKind.Object
        && response.TryGetProperty("error", out JsonElement error)
            ? error.GetString() ?? "The server reported an error."
            : "The server reported an error.";

    /// <summary>The server's error with the problems it listed after it, on one line.</summary>
    public static string FailureOf(JsonElement response)
    {
        string message = ErrorOf(response);
        if (
            response.ValueKind == JsonValueKind.Object
            && response.TryGetProperty("problems", out JsonElement problems)
            && problems.ValueKind == JsonValueKind.Array
            && problems.GetArrayLength() > 0
        )
        {
            List<string> parts = [];
            for (int i = 0; i < problems.GetArrayLength(); i++)
                parts.Add(problems[i].GetString() ?? "");
            message += " " + string.Join("; ", parts);
        }

        return message;
    }

    public static bool Succeeded(JsonElement response) =>
        response.ValueKind == JsonValueKind.Object
        && response.TryGetProperty("success", out JsonElement success)
        && success.ValueKind == JsonValueKind.True;
}
