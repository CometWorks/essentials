using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Shared.Logging;

namespace ServerPlugin.Features.Administration;

/// <summary>
/// The Steam ids the message of the day has been shown to, kept in memory and in a text file with
/// one id per line. An id the file could not take stays known for the session and is written with
/// the next new id, so a failed write does not give the player the new-user message again after a
/// restart.
/// </summary>
internal sealed class KnownSteamIds
{
    private readonly object gate = new object();
    private readonly HashSet<ulong> ids = new HashSet<ulong>();
    private readonly List<ulong> unsaved = new List<ulong>();
    private string path;

    /// <summary>
    /// Replaces the ids in memory with the ones in the file. Ids that could not be written yet stay
    /// known and stay waiting to be written.
    /// </summary>
    /// <param name="filePath">The file the ids are kept in.</param>
    /// <param name="log">Where a failed read is logged; may be null.</param>
    internal void Read(string filePath, IPluginLogger log)
    {
        lock (gate)
        {
            path = filePath;
            ids.Clear();
            try
            {
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path))
                    {
                        if (ulong.TryParse(line.Trim(), out ulong id) && id != 0)
                            ids.Add(id);
                    }
                }
            }
            catch (Exception e)
            {
                log?.Warning(e, "Failed to read known Steam ids from {0}", path);
            }

            foreach (ulong id in unsaved)
                ids.Add(id);
        }
    }

    /// <summary>True when the id is known.</summary>
    /// <param name="steamId">The Steam id.</param>
    internal bool Contains(ulong steamId)
    {
        lock (gate)
            return ids.Contains(steamId);
    }

    /// <summary>
    /// Remembers the id and appends it to the file, together with every id an earlier write could
    /// not save. A failed write is logged and tried again with the next new id.
    /// </summary>
    /// <param name="steamId">The Steam id.</param>
    /// <param name="log">Where a failed write is logged; may be null.</param>
    internal void Add(ulong steamId, IPluginLogger log)
    {
        lock (gate)
        {
            if (steamId == 0 || !ids.Add(steamId))
                return;

            unsaved.Add(steamId);
            try
            {
                File.AppendAllLines(
                    path,
                    unsaved.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList()
                );
                unsaved.Clear();
            }
            catch (Exception e)
            {
                log?.Warning(e, "Failed to save known Steam id {0}; it is written with the next new one", steamId);
            }
        }
    }
}
