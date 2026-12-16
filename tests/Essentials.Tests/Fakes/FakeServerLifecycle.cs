using System.Collections.Generic;
using ServerPlugin.Ports;

namespace Essentials.Tests.Fakes;

/// <summary>
/// An in-memory server behind the lifecycle port. It saves, restarts and stops nothing; it records
/// every call in order, so a test can assert that a stop command asked for exactly one stop and
/// that a refused command asked for nothing.
/// </summary>
internal sealed class FakeServerLifecycle : IServerLifecycle
{
    public const string SaveWorldCall = "SaveWorld";
    public const string ReloadConfigCall = "ReloadConfig";
    public const string SaveAndRestartCall = "SaveAndRestart";
    public const string SaveAndQuitCall = "SaveAndQuit";

    /// <summary>The name of every call made, in order.</summary>
    public List<string> Calls { get; } = new List<string>();

    /// <summary>What saving the world answers: false stands for no world being loaded.</summary>
    public bool SaveWorldResult { get; set; } = true;

    /// <summary>What reloading the configuration answers: false stands for no world being loaded.</summary>
    public bool ReloadConfigResult { get; set; } = true;

    public bool SaveWorld()
    {
        Calls.Add(SaveWorldCall);
        return SaveWorldResult;
    }

    public bool ReloadConfig()
    {
        Calls.Add(ReloadConfigCall);
        return ReloadConfigResult;
    }

    public void SaveAndRestart() => Calls.Add(SaveAndRestartCall);

    public void SaveAndQuit() => Calls.Add(SaveAndQuitCall);
}
