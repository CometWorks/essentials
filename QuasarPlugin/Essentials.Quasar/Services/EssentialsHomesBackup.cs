#nullable enable
using System.Text.Json;

namespace EssentialsQuasar.Services;

/// <summary>
/// One backup file per Essentials server under Quasar's install directory. A
/// single shared file would let a backup from server A overwrite server B's and
/// then restore A's homes to B.
/// </summary>
public sealed class EssentialsHomesBackup
{
    private readonly string directory;

    public EssentialsHomesBackup(string directory)
    {
        this.directory = directory;
    }

    public string PathFor(string serverId) =>
        Path.Combine(directory, "essentials-homes-backup-" + SafeName(serverId) + ".json");

    public async Task SaveAsync(
        string serverId,
        string json,
        CancellationToken cancellationToken = default
    )
    {
        string path = PathFor(serverId);
        Directory.CreateDirectory(directory);

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, json, cancellationToken);
            using (FileStream stream = new(
                temporary,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            ))
            {
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch (IOException)
            {
                // The replace already succeeded or the failure is being reported.
            }
            catch (UnauthorizedAccessException)
            {
                // The replace already succeeded or the failure is being reported.
            }
        }
    }

    public async Task<JsonElement?> LoadAsync(
        string serverId,
        CancellationToken cancellationToken = default
    )
    {
        string path = PathFor(serverId);
        if (!File.Exists(path))
            return null;

        string json = await File.ReadAllTextAsync(path, cancellationToken);
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string SafeName(string serverId)
    {
        System.Text.StringBuilder text = new(serverId.Length);
        foreach (char value in serverId)
        {
            if (char.IsLetterOrDigit(value) || value is '-' or '_')
                text.Append(value);
        }

        return text.Length == 0 ? "unknown" : text.ToString();
    }
}
