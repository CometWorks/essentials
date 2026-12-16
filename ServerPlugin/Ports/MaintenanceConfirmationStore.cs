using System;
using System.Collections.Generic;

namespace ServerPlugin.Ports;

/// <summary>
/// The two-step confirmations of maintenance commands: the first call arms a key for thirty
/// seconds, the second call inside that time confirms it. Kept apart from the command base class
/// so that class carries no state of its own. Game thread only.
/// </summary>
internal static class MaintenanceConfirmationStore
{
    private static readonly Dictionary<string, DateTime> Pending =
        new Dictionary<string, DateTime>(StringComparer.Ordinal);

    /// <summary>True, and the key is used up, when it was armed and has not expired.</summary>
    public static bool TryConfirm(string key, DateTime utcNow)
    {
        if (Pending.TryGetValue(key, out DateTime expiresAt) && expiresAt >= utcNow)
        {
            Pending.Remove(key);
            return true;
        }

        return false;
    }

    /// <summary>Arms the key for thirty seconds from now.</summary>
    public static void Arm(string key, DateTime utcNow) => Pending[key] = utcNow.AddSeconds(30);
}
