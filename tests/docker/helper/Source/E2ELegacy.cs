using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text;
using VRage.FileSystem;

namespace E2EHelper;

/// <summary>
/// Writes and inspects a main-branch Essentials.cfg for the import tests. The test identity keeps
/// its files under UserData/EssentialsTest, so nothing here can touch a production install.
/// </summary>
internal static class E2ELegacy
{
    private const string FolderName = "EssentialsTest";
    private const string LegacyFolder = "Legacy";
    private const string ImportedFolder = "Imported";
    private const string FileName = "Essentials.cfg";

    private static string DataFolder => Path.Combine(MyFileSystem.UserDataPath, FolderName);

    internal static string LegacyPath => Path.Combine(DataFolder, LegacyFolder, FileName);

    public static JsonObject Write(string motd)
    {
        string message = string.IsNullOrWhiteSpace(motd)
            ? "Imported from the end-to-end test"
            : motd;
        Directory.CreateDirectory(Path.GetDirectoryName(LegacyPath));
        string xml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
            + "<PluginConfig><Motd>"
            + SecurityElement.Escape(message)
            + "</Motd></PluginConfig>";
        string temporary = LegacyPath + ".tmp";
        using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.Write(xml);
        if (File.Exists(LegacyPath))
            File.Replace(temporary, LegacyPath, null);
        else
            File.Move(temporary, LegacyPath);
        return JsonObject.Ok().Str("path", LegacyPath).Bool("legacyExists", File.Exists(LegacyPath));
    }

    public static JsonObject Status()
    {
        string imported = Path.Combine(DataFolder, ImportedFolder);
        List<string> archived = Directory.Exists(imported)
            ? Directory
                .GetFiles(imported, FileName, SearchOption.AllDirectories)
                .Select(path => path.Substring(imported.Length + 1))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList()
            : new List<string>();
        return JsonObject
            .Ok()
            .Str("path", LegacyPath)
            .Bool("legacyExists", File.Exists(LegacyPath))
            .Strs("archived", archived);
    }

    /// <summary>Make the legacy file unreadable for the server, to test the permission warning.</summary>
    public static JsonObject Lock()
    {
        Chmod("000");
        return Status();
    }

    /// <summary>Restore read/write permission after the permission test.</summary>
    public static JsonObject Unlock()
    {
        if (File.Exists(LegacyPath))
            Chmod("600");
        return Status();
    }

    private static void Chmod(string mode)
    {
        // File.SetUnixFileMode is net6+; resolve it by name so the net48 compile stays
        // clean. The helper runs on the Linux net10 server, where the method exists.
        Type unixFileMode = typeof(File).Assembly.GetType("System.IO.UnixFileMode");
        MethodInfo setMode =
            unixFileMode == null
                ? null
                : typeof(File).GetMethod("SetUnixFileMode", new[] { typeof(string), unixFileMode });
        if (setMode == null)
            throw new E2EFailure("File.SetUnixFileMode is not available on this runtime");

        object value = Enum.ToObject(unixFileMode, Convert.ToInt32(mode, 8));
        setMode.Invoke(null, new[] { (object)LegacyPath, value });
    }
}
