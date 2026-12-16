#nullable enable
using EssentialsQuasar.Ui;
using Microsoft.JSInterop;

namespace EssentialsQuasar.Browser;

/// <summary>
/// Calls the worker adapter's browser SDK operations. Quasar 1.8 exposes
/// quasarSdk.request; the worker authorizes and audits every call.
/// </summary>
public static class SdkClient
{
    public const string PluginId = EssentialsOperations.PluginId;

    public static Task<T> RequestAsync<T>(
        IJSRuntime js,
        string operation,
        CancellationToken cancellationToken
    ) => js.InvokeAsync<T>("quasarSdk.request", cancellationToken, PluginId, operation).AsTask();

    public static Task<T> RequestAsync<T>(
        IJSRuntime js,
        string operation,
        object request,
        CancellationToken cancellationToken
    ) =>
        js.InvokeAsync<T>(
            "quasarSdk.request",
            cancellationToken,
            PluginId,
            operation,
            request
        )
            .AsTask();

    /// <summary>
    /// Sends a JSON body through the SDK upload path. The control request stays
    /// small, so a config larger than 64 KiB still applies and saves.
    /// </summary>
    public static Task<T> UploadJsonAsync<T>(
        IJSRuntime js,
        string operation,
        object request,
        string json,
        CancellationToken cancellationToken
    ) =>
        js.InvokeAsync<T>(
            "quasarSdk.uploadJson",
            cancellationToken,
            PluginId,
            operation,
            request,
            json
        )
            .AsTask();
}
