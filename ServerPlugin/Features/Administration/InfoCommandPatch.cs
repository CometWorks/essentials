using System;
using HarmonyLib;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.World;
using Shared.Tools;
using VRage.Network;

namespace ServerPlugin;

[HarmonyPatch(typeof(MyMultiplayerBase), "OnChatMessageReceived_Server")]
[HarmonyPatch(new[] { typeof(ChatMsg) })]
public static class InfoCommandPatch
{
    // The host's registered commands run first; configured info names fill only unused roots.
    [HarmonyPriority(Priority.Low)]
    [EnsureCode("98d349e2|d6f22d12")]
    public static bool Prefix(ChatMsg msg)
    {
        if (!ChatChannelIds.IsPlayerChannel(msg.Channel))
            return true;

        // Surrounding spaces do not matter to an info command
        if (string.IsNullOrWhiteSpace(msg.Text) || msg.Text.TrimStart()[0] != '!')
            return true;

        try
        {
            ulong steamId = MyEventContext.Current.Sender.Value;
            long identityId = MySession.Static?.Players?.TryGetIdentityId(steamId) ?? 0;
            return !InfoCommandHandler.TryHandle(msg.Text, identityId);
        }
        catch (Exception ex)
        {
            Plugin.Instance?.Log.Warning(ex, "Info command interception failed.");
            return true;
        }
    }
}
