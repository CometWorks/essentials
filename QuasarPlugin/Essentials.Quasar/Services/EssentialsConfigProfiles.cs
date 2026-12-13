#nullable enable
using System.Globalization;
using System.Text.Json;
using EssentialsQuasar.Ui;
using Microsoft.Extensions.Logging;

namespace EssentialsQuasar.Services;

/// <summary>
/// Named snapshots of the Essentials config, kept in Quasar's install folder.
/// Loading a profile fills the config editor; applying it is still the normal
/// server call, so validation and the live apply path are unchanged.
/// </summary>
public sealed class EssentialsConfigProfiles
{
    /// <summary>The outcome of the last attempt to apply a profile to one server key.</summary>
    public sealed record ApplyResult(
        string Profile,
        string Hash,
        bool Applied,
        string Error,
        DateTime AtUtc
    );

    private sealed class Profile
    {
        public string Name { get; set; } = "";
        public string ConfigJson { get; set; } = "";
        public DateTime UpdatedUtc { get; set; }

        /// <summary>Counts the saves of this profile, so a save made from an older read can be refused.</summary>
        public long Revision { get; set; }

        /// <summary>Where this profile is applied automatically: server:&lt;id&gt; or cluster:&lt;id&gt;.</summary>
        public List<string> Targets { get; set; } = [];

        /// <summary>The content hash last applied to each server key, so a profile is pushed once per change.</summary>
        public Dictionary<string, string> Applied { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class FileModel
    {
        public List<Profile> Profiles { get; set; } = [];
    }

    private readonly object sync = new();
    private readonly List<Profile> profiles = [];
    private readonly Dictionary<string, ApplyResult> results = new(StringComparer.Ordinal);
    private readonly string path;
    private readonly ILogger<EssentialsConfigProfiles>? log;
    private readonly Lazy<bool> loaded;
    private bool loadFailed;
    private string? loadWarning;

    /// <summary>
    /// Reads the profile file when a member first needs the profiles, not here, so a slow disk does not
    /// delay Quasar's start. Every member that needs the profiles loads them first.
    /// </summary>
    public EssentialsConfigProfiles(
        string path,
        ILogger<EssentialsConfigProfiles>? log = null
    )
    {
        this.path = path;
        this.log = log;
        loaded = new Lazy<bool>(() =>
        {
            ReadFileOnce();
            return true;
        });
    }

    public string Path => path;

    /// <summary>Set when the profile file could not be read; empty when it loaded.</summary>
    public string? LoadWarning
    {
        get
        {
            WaitUntilLoaded();
            return loadWarning;
        }
    }

    /// <summary>Makes sure the profile file has been read once. It never throws: a failed read sets the warning.</summary>
    public void WaitUntilLoaded() => _ = loaded.Value;

    public IReadOnlyList<string> Names
    {
        get
        {
            WaitUntilLoaded();
            lock (sync)
                return profiles
                    .Select(profile => profile.Name)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();
        }
    }

    /// <summary>The revision of every saved profile, by name.</summary>
    public IReadOnlyDictionary<string, long> Revisions()
    {
        WaitUntilLoaded();
        Dictionary<string, long> revisions = new(StringComparer.Ordinal);
        lock (sync)
        {
            foreach (Profile profile in profiles)
                revisions[profile.Name] = profile.Revision;
        }

        return revisions;
    }

    /// <summary>The revision of a saved profile, or 0 when there is none of that name.</summary>
    public long RevisionOf(string name)
    {
        WaitUntilLoaded();
        name = name.Trim();
        lock (sync)
            return profiles
                    .FirstOrDefault(candidate =>
                        string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
                    )
                    ?.Revision ?? 0;
    }

    /// <summary>Remembers how the last attempt to apply a profile to a server key went.</summary>
    public void RecordApply(string serverKey, ApplyResult result)
    {
        lock (sync)
            results[serverKey] = result;
    }

    /// <summary>The last attempt to apply a profile to a server key, or null when none was made.</summary>
    public ApplyResult? ApplyResultOf(string serverKey)
    {
        lock (sync)
            return results.TryGetValue(serverKey, out ApplyResult? result) ? result : null;
    }

    /// <summary>The auto-apply targets of every profile that has any.</summary>
    public IReadOnlyList<(string Name, IReadOnlyList<string> Targets)> Assignments()
    {
        WaitUntilLoaded();
        lock (sync)
            return profiles
                .Where(profile => profile.Targets.Count > 0)
                .OrderBy(profile => profile.Name, StringComparer.Ordinal)
                .Select(profile => (profile.Name, (IReadOnlyList<string>)[.. profile.Targets]))
                .ToList();
    }

    /// <summary>
    /// Turns auto-apply of a profile on or off for one target. A target belongs to one
    /// profile at a time, so assigning it moves it from the profile that had it.
    /// </summary>
    public void SetTarget(string name, string target, bool assigned)
    {
        WaitUntilLoaded();
        name = name.Trim();
        if (!IsTarget(target))
            throw new ArgumentException("A target is server:<id> or cluster:<id>.", nameof(target));

        lock (sync)
        {
            if (loadFailed)
                throw new IOException(
                    LoadWarning ?? "The profile store could not be read; refusing to overwrite it."
                );

            Profile profile =
                profiles.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
                ) ?? throw new KeyNotFoundException($"No profile named '{name}'.");

            List<(Profile Profile, List<string> Targets)> before =
            [
                .. profiles.Select(candidate => (candidate, new List<string>(candidate.Targets))),
            ];
            if (assigned)
            {
                foreach (Profile other in profiles)
                    other.Targets.Remove(target);
                profile.Targets.Add(target);
            }
            else
            {
                profile.Targets.Remove(target);
            }

            try
            {
                SaveFileLocked();
            }
            catch
            {
                foreach ((Profile restored, List<string> targets) in before)
                    restored.Targets = targets;
                throw;
            }
        }
    }

    /// <summary>
    /// The profile that applies to a server: one assigned to the server itself, else one
    /// assigned to its cluster. Null when none is.
    /// </summary>
    public (string Name, string ConfigJson, string Hash)? AssignedTo(
        string serverId,
        string clusterId
    )
    {
        WaitUntilLoaded();
        lock (sync)
        {
            Profile? profile = null;
            if (serverId.Length > 0)
                profile = profiles.FirstOrDefault(candidate =>
                    candidate.Targets.Contains("server:" + serverId, StringComparer.Ordinal)
                );
            if (profile is null && clusterId.Length > 0)
                profile = profiles.FirstOrDefault(candidate =>
                    candidate.Targets.Contains("cluster:" + clusterId, StringComparer.Ordinal)
                );

            return profile is null
                ? null
                : (profile.Name, profile.ConfigJson, HashOf(profile.ConfigJson));
        }
    }

    /// <summary>Whether this exact profile content was already applied to the server key.</summary>
    public bool IsApplied(string profileName, string serverKey, string hash)
    {
        WaitUntilLoaded();
        lock (sync)
            return profiles
                    .FirstOrDefault(candidate =>
                        string.Equals(candidate.Name, profileName, StringComparison.OrdinalIgnoreCase)
                    )
                    ?.Applied.TryGetValue(serverKey, out string? applied) == true
                && string.Equals(applied, hash, StringComparison.Ordinal);
    }

    public void MarkApplied(string profileName, string serverKey, string hash)
    {
        WaitUntilLoaded();
        lock (sync)
        {
            Profile? profile = profiles.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, profileName, StringComparison.OrdinalIgnoreCase)
            );
            if (profile is null || loadFailed)
                return;

            profile.Applied[serverKey] = hash;
            try
            {
                SaveFileLocked();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The apply happened; if the note is lost the profile is applied once more.
                log?.LogWarning(e, "Could not record that profile {Profile} was applied", profileName);
            }
        }
    }

    internal static string HashOf(string json) =>
        Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json))
        );

    private static bool IsTarget(string target) =>
        target.Length > 8
        && (
            target.StartsWith("server:", StringComparison.Ordinal)
            || target.StartsWith("cluster:", StringComparison.Ordinal)
        );

    /// <summary>
    /// Saves a profile and returns its new revision. When <paramref name="expectedRevision"/> is given
    /// and a profile of that name is saved at another revision, nothing is written and
    /// <see cref="ProfileConflictException"/> is thrown.
    /// </summary>
    public long Save(string name, JsonElement config, long? expectedRevision = null)
    {
        name = name.Trim();
        if (name.Length == 0)
            throw new ArgumentException("A profile name is required.", nameof(name));
        if (config.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("The profile must be a config object.", nameof(config));

        string json = config.GetRawText();
        WaitUntilLoaded();
        lock (sync)
        {
            if (loadFailed)
                throw new IOException(
                    LoadWarning ?? "The profile store could not be read; refusing to overwrite it."
                );

            Profile? profile = profiles.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
            );
            if (profile is not null && expectedRevision is { } expected && expected != profile.Revision)
                throw new ProfileConflictException(profile.Name, profile.Revision);

            Profile? previous = null;
            if (profile is null)
            {
                profile = new Profile { Name = name };
                profiles.Add(profile);
            }
            else
            {
                previous = new Profile
                {
                    Name = profile.Name,
                    ConfigJson = profile.ConfigJson,
                    UpdatedUtc = profile.UpdatedUtc,
                    Revision = profile.Revision,
                };
            }

            profile.ConfigJson = json;
            profile.UpdatedUtc = DateTime.UtcNow;
            profile.Revision++;

            try
            {
                SaveFileLocked();
            }
            catch
            {
                if (previous is null)
                    profiles.Remove(profile);
                else
                {
                    profile.Name = previous.Name;
                    profile.ConfigJson = previous.ConfigJson;
                    profile.UpdatedUtc = previous.UpdatedUtc;
                    profile.Revision = previous.Revision;
                }

                throw;
            }

            loadWarning = null;
            loadFailed = false;
            return profile.Revision;
        }
    }

    /// <summary>
    /// Gives a profile a new name. Its assignments and its record of what was applied stay with it.
    /// </summary>
    public void Rename(string name, string newName)
    {
        WaitUntilLoaded();
        name = name.Trim();
        newName = newName.Trim();
        if (newName.Length == 0)
            throw new ArgumentException("A profile name is required.", nameof(newName));

        lock (sync)
        {
            if (loadFailed)
                throw new IOException(
                    LoadWarning ?? "The profile store could not be read; refusing to overwrite it."
                );

            Profile profile =
                profiles.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
                ) ?? throw new KeyNotFoundException($"No profile named '{name}'.");
            Profile? clash = profiles.FirstOrDefault(candidate =>
                !ReferenceEquals(candidate, profile)
                && string.Equals(candidate.Name, newName, StringComparison.OrdinalIgnoreCase)
            );
            if (clash is not null)
                throw new InvalidOperationException($"A profile named '{clash.Name}' already exists.");

            string oldName = profile.Name;
            long oldRevision = profile.Revision;
            DateTime oldUpdated = profile.UpdatedUtc;
            profile.Name = newName;
            profile.Revision++;
            profile.UpdatedUtc = DateTime.UtcNow;
            try
            {
                SaveFileLocked();
            }
            catch
            {
                profile.Name = oldName;
                profile.Revision = oldRevision;
                profile.UpdatedUtc = oldUpdated;
                throw;
            }
        }
    }

    public JsonElement? Load(string name)
    {
        WaitUntilLoaded();
        name = name.Trim();
        string json;
        lock (sync)
        {
            Profile? profile = profiles.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
            );
            if (profile == null)
                return null;
            json = profile.ConfigJson;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public bool Delete(string name)
    {
        WaitUntilLoaded();
        name = name.Trim();
        lock (sync)
        {
            if (loadFailed)
                throw new IOException(
                    LoadWarning ?? "The profile store could not be read; refusing to overwrite it."
                );

            Profile? profile = profiles.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
            );
            if (profile is null)
                return false;

            profiles.Remove(profile);
            try
            {
                SaveFileLocked();
            }
            catch
            {
                profiles.Add(profile);
                throw;
            }

            loadWarning = null;
            loadFailed = false;
            return true;
        }
    }

    private void ReadFileOnce()
    {
        try
        {
            ReadFile();
        }
        catch (Exception e)
        {
            log?.LogError(e, "Could not set up the Essentials config profiles from {Path}", path);
            lock (sync)
            {
                loadFailed = true;
                loadWarning = $"The config profile file {path} could not be set up: {e.Message}";
            }
        }
    }

    private void ReadFile()
    {
        try
        {
            if (!File.Exists(path))
                return;

            FileModel model =
                JsonSerializer.Deserialize<FileModel>(
                    File.ReadAllText(path),
                    EssentialsJson.Options
                ) ?? new FileModel();

            List<Profile> entries = (model.Profiles ?? [])
                .Where(profile =>
                    profile is not null
                    && !string.IsNullOrWhiteSpace(profile.Name)
                    && !string.IsNullOrWhiteSpace(profile.ConfigJson)
                )
                .ToList();
            foreach (Profile profile in entries)
            {
                if (profile.Revision < 1)
                    profile.Revision = 1;
            }

            lock (sync)
            {
                profiles.Clear();
                profiles.AddRange(entries);
            }
        }
        catch (Exception e)
        {
            log?.LogWarning(e, "Could not read the Essentials config profiles from {Path}", path);
            bool moved = TryMoveAside();
            lock (sync)
            {
                loadFailed = !moved;
                loadWarning =
                    $"The config profile file {path} could not be read: {e.Message}"
                    + (
                        moved
                            ? " The damaged file was moved aside."
                            : " The damaged file could not be moved aside; profile changes are disabled."
                    );
            }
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
                + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
            File.Move(path, damaged);
            RestrictToOwner(damaged);
            return true;
        }
        catch (IOException)
        {
            // Best effort: the load warning says profiles are disabled when this fails.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort: the load warning says profiles are disabled when this fails.
            return false;
        }
    }

    /// <summary>The moved-aside copy keeps the profiles, so on Linux only the Quasar user may read it.</summary>
    private void RestrictToOwner(string file)
    {
        if (OperatingSystem.IsWindows())
            return;

        try
        {
            File.SetUnixFileMode(file, AtomicTextFile.OwnerFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.LogWarning(e, "Could not restrict the damaged profile file copy {Path} to its owner", file);
        }
    }

    /// <summary>Writes while <see cref="sync"/> is held, so two admins cannot race.</summary>
    private void SaveFileLocked() =>
        AtomicTextFile.Write(
            path,
            JsonSerializer.Serialize(
                new FileModel { Profiles = profiles },
                EssentialsJson.Options
            )
        );
}

/// <summary>A save was refused because the profile was saved again after the caller read it.</summary>
public sealed class ProfileConflictException(string name, long currentRevision)
    : InvalidOperationException($"The config profile '{name}' was saved by someone else first.")
{
    public string ProfileName { get; } = name;

    public long CurrentRevision { get; } = currentRevision;
}
