using System.Threading;

namespace Shared.Core;

/// <summary>
/// Which world is loaded. It changes when a world loads and when it starts to
/// unload, so work queued in one world can check it before running and never run
/// in the next. Long-lived features compare <see cref="Current"/> with the value
/// they started under.
/// </summary>
public static class WorldSession
{
    private static int current;
    private static volatile bool loaded;

    public static int Current => Volatile.Read(ref current);

    /// <summary>True from when a world has loaded until it starts to unload.</summary>
    public static bool IsLoaded => loaded;

    /// <summary>A world has loaded.</summary>
    public static void Begin()
    {
        Interlocked.Increment(ref current);
        loaded = true;
    }

    /// <summary>The world starts to unload: work from it stops, and nothing new starts until the next one loads.</summary>
    public static void End()
    {
        loaded = false;
        Interlocked.Increment(ref current);
    }
}
