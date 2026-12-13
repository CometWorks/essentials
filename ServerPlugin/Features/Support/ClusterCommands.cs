using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using PluginSdk.Clustering;
using ServerPlugin.Features.Administration;
using ServerPlugin.Features.Support;
using ServerPlugin.Ports;
using static ServerPlugin.InvariantText;

namespace ServerPlugin;

// A private message to a player on another node of a Magnetar cluster (that node shows it). On a
// plain server none of this runs.
internal static class ClusterCommands
{
    private const string MessageTopic = "private-message";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly char[] LineBreak = { '\n' };
    private static readonly Func<PluginMessage, Task<byte[]>> MessageHandler = OnMessage;

    private static readonly List<IDisposable> Handlers = new List<IDisposable>();
    private static long nextRegistrationTick;

    /// <summary>Game thread: registers the handler once the cluster's plugin services exist.</summary>
    public static void Update(long tick)
    {
        if (Handlers.Count > 0 || !PluginCluster.IsClusterProcess || tick < nextRegistrationTick)
            return;

        nextRegistrationTick = tick + 60;
        if (
            PluginCluster.Current == null
            || EssentialsCluster.Client() is not PluginClusterClient cluster
        )
            return;

        try
        {
            Handlers.Add(cluster.RegisterHandler(MessageTopic, MessageHandler));
        }
        catch (Exception ex)
        {
            Plugin.Instance.Log.Error(ex, "Cluster command handlers not registered");
            Dispose();
        }
    }

    public static void Dispose()
    {
        foreach (IDisposable handler in Handlers)
            handler.Dispose();
        Handlers.Clear();
    }

    /// <summary>Sends the message to the node of a recipient online on another node.</summary>
    public static void SendMessage(long recipientIdentityId, string senderName, string message) =>
        _ = BroadcastMessageAsync(recipientIdentityId, senderName, message);

    // The send is not awaited by the caller; a failure is logged here instead of going unobserved.
    private static async Task BroadcastMessageAsync(
        long recipientIdentityId,
        string senderName,
        string message
    )
    {
        PluginClusterClient client = EssentialsCluster.Client();
        if (client == null)
            return;

        try
        {
            await client
                .BroadcastAsync(
                    MessageTopic,
                    Encoding.UTF8.GetBytes(Inv($"{recipientIdentityId}\n{senderName}\n{message}")),
                    Guid.NewGuid(),
                    Timeout,
                    includeWorldAuthority: false
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Cluster private message was not sent");
        }
    }

    // Game thread, on every node: only the node the recipient is connected to shows it
    private static Task<byte[]> OnMessage(PluginMessage message)
    {
        string[] parts = Encoding
            .UTF8.GetString(message.Payload ?? Array.Empty<byte>())
            .Split(LineBreak, 3);
        if (
            parts.Length == 3
            && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long recipient)
            && Utilities.GetPlayerByIdentityId(recipient) != null
        )
            EssentialsPorts.Messenger.SendChat(
                recipient,
                parts[2],
                parts[1],
                PlayerAdminCommands.WhisperFont
            );

        return Task.FromResult<byte[]>(null);
    }
}
