using PluginSdk;

namespace ServerPlugin.Ports.Game;

/// <summary>
/// The host's server control behind <see cref="IServerLifecycle"/>. It holds no state and creating
/// it touches nothing; the host is only asked when a method runs. Before the host has bound its
/// implementation, the calls do nothing and the two that report a result report false.
/// </summary>
internal sealed class GameServerLifecycle : IServerLifecycle
{
    public bool SaveWorld() => ServerControl.SaveWorld();

    public bool ReloadConfig() => ServerControl.ReloadConfig();

    public void SaveAndRestart() => ServerControl.SaveAndRestart();

    public void SaveAndQuit() => ServerControl.SaveAndQuit();
}
