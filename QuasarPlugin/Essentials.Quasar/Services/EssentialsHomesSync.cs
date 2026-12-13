#nullable enable
using System.Text.Json;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Logging;

namespace EssentialsQuasar.Services;

/// <summary>
/// Quasar's central copy of every home seen on any connected server. Servers keep
/// their own HomeStore; this store merges their exports by timestamp and sends the
/// merged set back, so a home added or deleted anywhere reaches every node.
/// </summary>
public sealed class EssentialsHomesSync
{
    private sealed class Record
    {
        public string SteamId { get; set; } = "";
        public string Name { get; set; } = "";
        public double[] Position { get; set; } = [0, 0, 0];
        public DateTime UpdatedUtc { get; set; }
        public bool Deleted { get; set; }
    }

    private sealed class FileModel
    {
        public List<Record> Homes { get; set; } = [];
    }

    private readonly object sync = new();
    private readonly Dictionary<string, List<HomeConflictDto>> conflicts =
        new(StringComparer.Ordinal);
    private const int MaximumConflicts = 200;
    private readonly Dictionary<string, Record> records = new(StringComparer.OrdinalIgnoreCase);
    private readonly string path;
    private readonly ILogger<EssentialsHomesSync>? log;
    private bool loadFailed;

    public EssentialsHomesSync(string path, ILogger<EssentialsHomesSync>? log = null)
    {
        this.path = path;
        this.log = log;
        Load();
    }

    public string Path => path;

    /// <summary>Set when the central file could not be read; empty when it loaded.</summary>
    public string? LoadWarning { get; private set; }

    public int HomeCount
    {
        get
        {
            lock (sync)
                return records.Values.Count(record => !record.Deleted);
        }
    }

    public int DeletedCount
    {
        get
        {
            lock (sync)
                return records.Values.Count(record => record.Deleted);
        }
    }

    /// <summary>Merges one server's export. Returns true when the central copy changed.</summary>
    public bool Merge(JsonElement export)
    {
        bool changed = false;
        lock (sync)
        {
            if (export.TryGetProperty("homes", out JsonElement homes)
                && homes.ValueKind == JsonValueKind.Array)
            {
                for (int i = 0; i < homes.GetArrayLength(); i++)
                {
                    JsonElement home = homes[i];
                    string steamId = home.TryGetProperty("steamId", out JsonElement s)
                        ? s.GetString() ?? ""
                        : "";
                    string name = home.TryGetProperty("name", out JsonElement n)
                        ? n.GetString() ?? ""
                        : "";
                    if (steamId.Length == 0 || name.Length == 0)
                        continue;

                    JsonElement position = home.TryGetProperty("position", out JsonElement p)
                        ? p
                        : default;
                    if (position.ValueKind != JsonValueKind.Array || position.GetArrayLength() != 3)
                        continue;

                    DateTime updated = ParseTime(home, "updatedUtc");
                    string key = Key(steamId, name);
                    if (
                        records.TryGetValue(key, out Record? existing)
                        && existing != null
                        && existing.UpdatedUtc >= updated
                    )
                        continue;

                    records[key] = new Record
                    {
                        SteamId = steamId,
                        Name = name,
                        Position =
                        [
                            position[0].GetDouble(),
                            position[1].GetDouble(),
                            position[2].GetDouble(),
                        ],
                        UpdatedUtc = updated,
                        Deleted = false,
                    };
                    changed = true;
                }
            }

            if (export.TryGetProperty("deleted", out JsonElement deleted)
                && deleted.ValueKind == JsonValueKind.Array)
            {
                for (int i = 0; i < deleted.GetArrayLength(); i++)
                {
                    JsonElement tombstone = deleted[i];
                    string steamId = tombstone.TryGetProperty("steamId", out JsonElement s)
                        ? s.GetString() ?? ""
                        : "";
                    string name = tombstone.TryGetProperty("name", out JsonElement n)
                        ? n.GetString() ?? ""
                        : "";
                    if (steamId.Length == 0 || name.Length == 0)
                        continue;

                    DateTime removed = ParseTime(tombstone, "removedUtc");
                    if (removed == DateTime.MinValue)
                        continue;

                    string key = Key(steamId, name);
                    if (
                        records.TryGetValue(key, out Record? existing)
                        && existing != null
                        && existing.UpdatedUtc >= removed
                    )
                        continue;

                    records[key] = new Record
                    {
                        SteamId = steamId,
                        Name = name,
                        UpdatedUtc = removed,
                        Deleted = true,
                    };
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>
    /// Records which central homes a server did not apply after an import, because a
    /// player's rank limit there was reached. The list is replaced by each import, so it
    /// shows the latest outcome for that server.
    /// </summary>
    public void RecordConflicts(string serverId, JsonElement importResponse)
    {
        List<HomeConflictDto> found = [];
        if (
            importResponse.ValueKind == JsonValueKind.Object
            && importResponse.TryGetProperty("dropped", out JsonElement dropped)
            && dropped.ValueKind == JsonValueKind.Array
        )
        {
            for (int i = 0; i < dropped.GetArrayLength(); i++)
            {
                JsonElement home = dropped[i];
                if (found.Count >= MaximumConflicts)
                    break;

                string steamId = home.TryGetProperty("steamId", out JsonElement s)
                    ? s.GetString() ?? ""
                    : "";
                string name = home.TryGetProperty("name", out JsonElement n)
                    ? n.GetString() ?? ""
                    : "";
                if (steamId.Length == 0 || name.Length == 0)
                    continue;

                found.Add(
                    new HomeConflictDto
                    {
                        SteamId = steamId,
                        Name = name,
                        Limit =
                            home.TryGetProperty("limit", out JsonElement l)
                            && l.ValueKind == JsonValueKind.Number
                                ? l.GetInt32()
                                : 0,
                    }
                );
            }
        }

        lock (sync)
        {
            if (found.Count == 0)
                conflicts.Remove(serverId);
            else
                conflicts[serverId] = found;
        }
    }

    /// <summary>The central homes the server kept off, from its latest import.</summary>
    public List<HomeConflictDto> Conflicts(string serverId)
    {
        lock (sync)
            return conflicts.TryGetValue(serverId, out List<HomeConflictDto>? found)
                ? [.. found]
                : [];
    }

    /// <summary>The merged set as the companion's import payload.</summary>
    public object SnapshotPayload()
    {
        lock (sync)
        {
            return new
            {
                homes = records.Values
                    .Where(record => !record.Deleted)
                    .Select(record => new
                    {
                        steamId = record.SteamId,
                        name = record.Name,
                        position = record.Position,
                        updatedUtc = record.UpdatedUtc.ToString("o"),
                    })
                    .ToList(),
                deleted = records.Values
                    .Where(record => record.Deleted)
                    .Select(record => new
                    {
                        steamId = record.SteamId,
                        name = record.Name,
                        removedUtc = record.UpdatedUtc.ToString("o"),
                    })
                    .ToList(),
            };
        }
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(path))
                return;

            FileModel model = JsonSerializer.Deserialize<FileModel>(
                File.ReadAllText(path),
                EssentialsJson.Options
            ) ?? new FileModel();

            lock (sync)
            {
                records.Clear();
                foreach (Record record in model.Homes ?? [])
                {
                    if (
                        record is null
                        || string.IsNullOrWhiteSpace(record.SteamId)
                        || string.IsNullOrWhiteSpace(record.Name)
                        || record.Position is not { Length: 3 }
                    )
                        continue;

                    records[Key(record.SteamId, record.Name)] = record;
                }
            }
        }
        catch (Exception e)
        {
            log?.LogWarning(e, "Could not read the central Essentials homes from {Path}", path);
            bool moved = TryMoveAside();
            loadFailed = !moved;
            LoadWarning =
                $"The central homes file {path} could not be read: {e.Message}"
                + (
                    moved
                        ? " The damaged file was moved aside."
                        : " The damaged file could not be moved aside; central changes are not saved."
                );
        }
    }

    /// <summary>Writes the central copy. Returns false when it could not be written.</summary>
    public bool Save()
    {
        if (loadFailed)
            return false;

        try
        {
            FileModel model = new FileModel();
            lock (sync)
                model.Homes.AddRange(records.Values);

            AtomicTextFile.Write(
                path,
                JsonSerializer.Serialize(model, EssentialsJson.Options)
            );
            LoadWarning = null;
            loadFailed = false;
            return true;
        }
        catch (IOException)
        {
            // The sync service logs this once and retries on its next tick.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // The sync service logs this once and retries on its next tick.
            return false;
        }
    }

    private bool TryMoveAside()
    {
        try
        {
            if (!File.Exists(path))
                return true;

            string damaged =
                path
                + ".bad."
                + DateTime.UtcNow.ToString(
                    "yyyyMMddHHmmssfff",
                    System.Globalization.CultureInfo.InvariantCulture
                );
            File.Move(path, damaged);
            return true;
        }
        catch (IOException)
        {
            // Best effort: the load warning says central changes are disabled when this fails.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort: the load warning says central changes are disabled when this fails.
            return false;
        }
    }

    private static string Key(string steamId, string name) =>
        steamId.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ":"
        + steamId
        + name;

    private static DateTime ParseTime(JsonElement element, string name)
    {
        if (
            element.TryGetProperty(name, out JsonElement value)
            && DateTime.TryParse(
                value.GetString(),
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out DateTime parsed
            )
        )
            return parsed.ToUniversalTime();

        return DateTime.MinValue;
    }
}
