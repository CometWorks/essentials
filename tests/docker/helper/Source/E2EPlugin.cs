// Test helper only. This plugin belongs to the Docker end-to-end suite of Essentials. It adds the
// !e2e commands that build and inspect world state on the dedicated server. It opens no listener
// and no socket, never touches the network, and is never listed in Essentials.xml: the suite
// loads it as a Magnetar dev folder inside the test container and nowhere else.
using System.Reflection;
using PluginSdk.Commands;
using PluginSdk.Logging;
using VRage.Plugins;

namespace E2EHelper;

public sealed class E2EPlugin : IPlugin
{
    internal static Logger Log { get; } = Logger.Create("E2EHelper");

    public void Init(object gameInstance)
    {
        ServerCommands.Register(Assembly.GetExecutingAssembly());
        Log.Info("E2EHelper loaded: !e2e commands registered");
    }

    public void Update()
    {
        // Nothing runs per tick: every !e2e command does its work when its chat line arrives.
    }

    public void Dispose()
    {
        // Nothing to release: the helper holds no handle, patch or subscription.
    }
}
