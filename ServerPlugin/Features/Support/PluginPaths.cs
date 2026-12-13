using System;
using System.IO;
using VRage.FileSystem;

namespace ServerPlugin.Features.Support;

/// <summary>
/// Where Essentials keeps its files. Everything lives under
/// UserData/Essentials/, so the old root-level Essentials.cfg of the main
/// branch cannot collide with it.
/// </summary>
public static class PluginPaths
{
    private static string FolderName => ServerIdentity.DataFolderName;
    private static string dataDir;

    /// <summary>The plugin's data folder. Falls back to UserData when it cannot be created.</summary>
    public static string DataDir
    {
        get
        {
            if (dataDir != null)
                return dataDir;

            string userData = MyFileSystem.UserDataPath;
            string candidate = Path.Combine(userData, FolderName);
            try
            {
                Directory.CreateDirectory(candidate);
                dataDir = candidate;
            }
            catch (Exception e)
            {
                ServerPlugin.Plugin.Instance?.Log.Warning(
                    e,
                    "Could not create {0}; using {1} instead",
                    candidate,
                    userData
                );
                dataDir = userData;
            }

            return dataDir;
        }
    }

    public static string ConfigFile => Path.Combine(DataDir, "Essentials.cfg");
    public static string HomesFile => Path.Combine(DataDir, "Essentials.Homes.xml");
    public static string KnownSteamIdsFile => Path.Combine(DataDir, "Essentials.KnownSteamIds.txt");
    public static string ImportReportFile => Path.Combine(DataDir, "Essentials.import-report.txt");
    public static string ImportedDir => Path.Combine(DataDir, "Imported");
    public static string ExportedGridsDir => Path.Combine(DataDir, "ExportedGrids");

    /// <summary>The config of the main branch. The test identity keeps it inside its own folder.</summary>
    public static string LegacyQmEssentials =>
        ServerIdentity.IsTest
            ? Path.Combine(DataDir, "Legacy", "Essentials.cfg")
            : Path.Combine(MyFileSystem.UserDataPath, "Essentials.cfg");

    /// <summary>
    /// Moves the pre-merge homes and known-player files into the new folder the
    /// first time the plugin starts. Existing files in the new folder always win.
    /// </summary>
    public static void MigrateLegacyFiles(Shared.Logging.IPluginLogger log)
    {
        if (ServerIdentity.IsTest)
        {
            // The test plugin must never move or consume production Essentials files.
            log?.Info("Test identity: legacy file migration is disabled.");
            return;
        }

        MoveIfMissing(Path.Combine(MyFileSystem.UserDataPath, "Essentials.Homes.xml"), HomesFile, log);
        MoveIfMissing(
            Path.Combine(MyFileSystem.UserDataPath, "Essentials.KnownSteamIds.txt"),
            KnownSteamIdsFile,
            log
        );
    }

    private static void MoveIfMissing(string source, string target, Shared.Logging.IPluginLogger log)
    {
        try
        {
            if (File.Exists(source) && !File.Exists(target))
            {
                File.Move(source, target);
                log?.Info("Moved legacy file {0} to {1}", source, target);
            }
        }
        catch (Exception e)
        {
            log?.Warning(e, "Could not move legacy file {0} to {1}", source, target);
        }
    }
}
