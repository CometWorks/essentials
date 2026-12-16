using System;

namespace ServerPlugin.Features.Support;

/// <summary>
/// The server plugin's identity. A release build is Essentials; a test
/// build is EssentialsTest. Magnetar compiles a dev folder with its
/// manifest's FriendlyName as the assembly-name prefix, so detecting the
/// prefix works for both the explicit -p:EssentialsTestIdentity=true
/// build and a dev folder built from the same sources.
/// </summary>
public static class ServerIdentity
{
    public static bool IsTest { get; } = Detect();

    public static string Name => IsTest ? "EssentialsTest" : "Essentials";

    public static string CompanionPluginId => Name;

    public static string DataFolderName => Name;

    public static string ClusterPluginId =>
        IsTest ? "9C4E7A21-6B3D-4F8A-9E2C-5A1D7B0F3C64" : "DF09925B-6D53-41F2-899C-CA6214B5DD6F";

    private static bool Detect()
    {
        string name = typeof(ServerIdentity).Assembly.GetName().Name ?? "";
        return name.StartsWith("EssentialsTest", StringComparison.OrdinalIgnoreCase);
    }
}
