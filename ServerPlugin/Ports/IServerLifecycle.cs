namespace ServerPlugin.Ports;

/// <summary>
/// Saving, reloading, restarting and stopping the server. The plugin backs it with the host's
/// server control; tests back it with a recorder, so a stop command can be checked without
/// stopping anything.
/// </summary>
public interface IServerLifecycle
{
    /// <summary>Saves the world. False when no world is loaded.</summary>
    bool SaveWorld();

    /// <summary>Saves the world and reloads the dedicated server configuration. False when no world is loaded.</summary>
    bool ReloadConfig();

    /// <summary>Saves the world, then restarts the server.</summary>
    void SaveAndRestart();

    /// <summary>Saves the world, then stops the server.</summary>
    void SaveAndQuit();
}
