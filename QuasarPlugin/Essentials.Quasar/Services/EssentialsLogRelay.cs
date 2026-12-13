#nullable enable
using System.Globalization;
using System.Text.Json;
using EssentialsQuasar.Discord;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EssentialsQuasar.Services;

/// <summary>
/// Polls every connected Essentials companion for buffered log entries and posts
/// them to the configured Discord channels. The server decides who receives what;
/// this service only delivers, under the server's name so several servers can share
/// a channel. It never throws out of a tick.
/// </summary>
public sealed class EssentialsLogRelay : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FlushOnStop = TimeSpan.FromSeconds(3);

    private readonly EssentialsCompanion companion;
    private readonly Quasar.Plugin.Abstractions.Discord.IQuasarDiscordChannels channels;
    private readonly ILogger<EssentialsLogRelay> log;
    private readonly EssentialsOutageLog outages;

    public EssentialsLogRelay(
        EssentialsCompanion companion,
        Quasar.Plugin.Abstractions.Discord.IQuasarDiscordChannels channels,
        ILogger<EssentialsLogRelay> log
    )
        : this(companion, channels, log, new EssentialsOutageLog(log)) { }

    /// <summary>For tests: an outage log with a clock that can be moved.</summary>
    public EssentialsLogRelay(
        EssentialsCompanion companion,
        Quasar.Plugin.Abstractions.Discord.IQuasarDiscordChannels channels,
        ILogger<EssentialsLogRelay> log,
        EssentialsOutageLog outages
    )
    {
        this.companion = companion;
        this.channels = channels;
        this.log = log;
        this.outages = outages;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DeliverOnceAsync(stoppingToken);
                outages.Worked("tick", "The Essentials log relay");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                outages.Failed("tick", "The Essentials log relay", e.Message, e);
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Stops the poll, then drains the connected servers one last time, for at most
    /// <see cref="FlushOnStop"/>, so entries buffered since the last poll still go out when Quasar stops.
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);

        using CancellationTokenSource flush = new(FlushOnStop);
        try
        {
            await DeliverOnceAsync(flush.Token);
        }
        catch (OperationCanceledException)
        {
            log.LogWarning(
                "The Essentials log relay did not finish its last flush within {Seconds} seconds; entries still buffered on the servers stay there",
                FlushOnStop.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)
            );
        }
        catch (Exception e)
        {
            log.LogWarning(e, "The Essentials log relay could not flush on stop");
        }
    }

    /// <summary>Drains every connected server once and posts what it handed over.</summary>
    public async Task DeliverOnceAsync(CancellationToken token)
    {
        foreach (var server in companion.GetServers())
        {
            JsonElement response;
            try
            {
                response = await companion.SendToAsync(
                    server.ServerId,
                    "log.drain",
                    new { max = 100 },
                    token
                );
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                outages.Failed(
                    "drain:" + server.ServerId,
                    "Draining Essentials logs from " + server.DisplayName,
                    e.Message,
                    e
                );
                continue;
            }

            outages.Worked("drain:" + server.ServerId, "Draining Essentials logs from " + server.DisplayName);

            if (
                response.ValueKind != JsonValueKind.Object
                || !response.TryGetProperty("entries", out JsonElement entries)
                || entries.ValueKind != JsonValueKind.Array
            )
                continue;

            string serverName = EssentialsLogFormat.ServerNameOf(response, server.DisplayName);
            for (int i = 0; i < entries.GetArrayLength(); i++)
            {
                JsonElement entry = entries[i];
                foreach (LogPost post in EssentialsLogFormat.Build(entry, serverName))
                {
                    foreach (string channelId in post.ChannelIds)
                        await PostAsync(channelId, post.Messages, token);
                }
            }
        }
    }

    private async Task PostAsync(string channelId, IReadOnlyList<string> messages, CancellationToken token)
    {
        string key = "channel:" + channelId;
        string what = "Posting Essentials log entries to Discord channel " + channelId;
        bool posted;
        try
        {
            posted = await EssentialsLogFormat.PostAsync(channels, channelId, messages, token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            outages.Failed(key, what, e.Message, e);
            return;
        }

        if (posted)
            outages.Worked(key, what);
        else
            outages.Failed(
                key,
                what,
                "Discord did not accept the post (Quasar reports no status code): the bot may be disconnected, "
                    + "or the channel is not a text channel of the configured server. The drained entry is dropped"
            );
    }
}
