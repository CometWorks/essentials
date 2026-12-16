#nullable enable
using System.Text;

namespace EssentialsQuasar.Services;

/// <summary>
/// Writes a text file through a unique temp file in the same folder, then
/// replaces the destination. A crash or full disk leaves the old file intact. On Linux the file
/// (and a folder this creates) is readable by the Quasar user only, from the moment it exists.
/// </summary>
internal static class AtomicTextFile
{
    public const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    public const UnixFileMode OwnerFolder = OwnerFile | UnixFileMode.UserExecute;

    public static void Write(string path, string text)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(directory);
            else
                Directory.CreateDirectory(directory, OwnerFolder);
        }

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = OwnerFile;

        try
        {
            using (FileStream stream = new(temporary, options))
            using (StreamWriter writer = new(stream, new UTF8Encoding(false)))
            {
                writer.Write(text);
                writer.Flush();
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
}
