using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Reflection;
using System.Threading;
using System.Xml.Serialization;
using PluginSdk.Config;
using Shared.Logging;
using Shared.Tools;

namespace Shared.Config;

// Simple class that manages saving plugin configuration to disk using XML serialization.
// Can automatically save on changes by implementing <see cref="T:System.ComponentModel.INotifyPropertyChanged" /> in the data class.
/// <typeparam name="T">Data class type</typeparam>
public sealed class PersistentConfig<T> : IDisposable
    where T : class, INotifyPropertyChanged, new()
{
    private T data;
    private Timer saveConfigTimer;
    private const int SaveDelay = 500;
    private readonly IPluginLogger log;
    private readonly string savingOffReason;
    private readonly object saveLock = new object();
    private readonly object timerLock = new object();
    private bool savingOffLogged;
    private bool disposed;

    private string Path { get; }

    public T Data
    {
        get => data;
        private set
        {
            if (data != null)
                data.PropertyChanged -= OnPropertyChanged;

            data = value;
            data.PropertyChanged += OnPropertyChanged;
        }
    }

    /// <summary>True when this config never writes its file, because the file it was loaded from could not be read or kept.</summary>
    public bool SavingOff => savingOffReason != null;

    /// <param name="savingOffReason">
    /// When not null, the file on disk is the only copy of settings that could not be read, so nothing is
    /// ever written to it. The text says why, for the log.
    /// </param>
    internal PersistentConfig(
        string path,
        T data = null,
        IPluginLogger log = null,
        string savingOffReason = null
    )
    {
        Path = path;
        this.log = log;
        this.savingOffReason = savingOffReason;
        Data = data;
    }

    private void SaveLater()
    {
        lock (timerLock)
        {
            if (disposed)
                return;

            saveConfigTimer ??= new Timer(x => Save());
            saveConfigTimer.Change(SaveDelay, -1);
        }
    }

    private void OnPropertyChanged(object sender, PropertyChangedEventArgs e) => SaveLater();

    /// <summary>Writes the current data immediately instead of waiting for the save timer.</summary>
    public void SaveNow() => Save();

    private void Save()
    {
        if (ManagedPluginConfiguration.Required)
        {
            // Writes nothing: it fails when the values are no longer the cluster's. Caught, because
            // the save timer's thread runs this too, where an exception ends the server.
            try
            {
                SaveManaged(Data, Path);
            }
            catch (Exception e)
            {
                log?.Error(e, "The settings are no longer the ones the cluster gave this node");
            }

            return;
        }

        if (savingOffReason != null)
        {
            LogSavingOff();
            return;
        }

        // One writer at a time: the timer and SaveNow share the temporary file.
        lock (saveLock)
        {
            string temporary = Path + ".tmp";
            try
            {
                // Write beside the target and replace it in one step, so a crash or a
                // half-written file never leaves the admin without a config.
                using (
                    FileStream stream = new FileStream(
                        temporary,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    using (StreamWriter text = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
                    {
                        new XmlSerializer(typeof(T)).Serialize(text, Data);
                        text.Flush();
                    }

                    // To the disk, not only the system cache, so a power cut after the replace
                    // cannot leave an empty config.
                    stream.Flush(true);
                }

                if (File.Exists(Path))
                    File.Replace(temporary, Path, null);
                else
                    File.Move(temporary, Path);
            }
            catch (Exception e)
            {
                log?.Error(e, "Failed to save configuration file: {0}", Path);
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception deleteError)
                {
                    log?.Warning(deleteError, "Could not remove the temporary file: {0}", temporary);
                }
            }
        }
    }

    /// <summary>
    /// Writes through the Plugin SDK's ConfigStorage when the cluster manages this plugin's
    /// configuration. The call is generic over <see cref="PluginSdk.Config.PluginConfig"/>, while
    /// this class also supports the small test configurations, so the type is supplied at runtime.
    /// </summary>
    internal static void SaveManaged(T data, string path)
    {
        MethodInfo save = typeof(ConfigStorage)
            .GetMethod(nameof(ConfigStorage.SaveXml), BindingFlags.Public | BindingFlags.Static)
            ?.MakeGenericMethod(typeof(T));
        if (save == null)
            throw new InvalidOperationException("ConfigStorage.SaveXml was not found.");
        save.Invoke(null, new object[] { data, path });
    }

    internal static T LoadManaged(string path)
    {
        MethodInfo load = typeof(ConfigStorage)
            .GetMethod(nameof(ConfigStorage.LoadXml), BindingFlags.Public | BindingFlags.Static)
            ?.MakeGenericMethod(typeof(T));
        if (load == null)
            throw new InvalidOperationException("ConfigStorage.LoadXml was not found.");
        return (T)load.Invoke(null, new object[] { path });
    }

    private void LogSavingOff()
    {
        lock (saveLock)
        {
            if (savingOffLogged)
                return;
            savingOffLogged = true;
        }

        log?.Error(
            "Settings are not saved until the server restarts, because {0}: {1}",
            savingOffReason,
            Path
        );
    }

    /// <summary>Stops the save timer and writes the current data once more.</summary>
    public void Dispose()
    {
        lock (timerLock)
        {
            if (disposed)
                return;
            disposed = true;
        }

        try
        {
            if (Data is INotifyPropertyChanged d)
                d.PropertyChanged -= OnPropertyChanged;

            saveConfigTimer?.Dispose();
            Save();
        }
        catch (Exception e)
        {
            log?.Warning(e, "Failed to close the configuration file: {0}", Path);
        }
    }
}

/// <summary>Loads a <see cref="PersistentConfig{T}"/> from its XML file.</summary>
public static class PersistentConfig
{
    /// <summary>
    /// Why the settings can't be changed on this server, or null when they can. A managed cluster
    /// closes a node whose settings differ from the ones it gave it.
    /// </summary>
    public static string ChangeRefusal =>
        ManagedPluginConfiguration.Required
            ? "The cluster manages these settings. Change them in the cluster's plugin configuration in Quasar."
            : null;

    /// <summary>
    /// Reads the config at <paramref name="path"/>. A missing file gives the defaults. A file that cannot
    /// be read is moved aside and replaced by the defaults; when it cannot be moved aside, the defaults
    /// are used in memory only and the file is never written until the server restarts.
    /// </summary>
    public static PersistentConfig<T> Load<T>(IPluginLogger log, string path)
        where T : class, INotifyPropertyChanged, new() => Load<T>(log, path, File.Move);

    internal static PersistentConfig<T> Load<T>(
        IPluginLogger log,
        string path,
        Action<string, string> moveAside
    )
        where T : class, INotifyPropertyChanged, new()
    {
        // The cluster owns these values: a failure must stop the plugin instead of running it
        // on defaults, and the file is never read or moved aside.
        if (ManagedPluginConfiguration.Required)
            return new PersistentConfig<T>(path, PersistentConfig<T>.LoadManaged(path), log);

        string savingOffReason = null;
        try
        {
            if (File.Exists(path))
            {
                var xmlSerializer = new XmlSerializer(typeof(T));
                using (var streamReader = File.OpenText(path))
                    return new PersistentConfig<T>(
                        path,
                        (T)SafeXml.Deserialize(xmlSerializer, streamReader),
                        log
                    );
            }
        }
        catch (Exception e)
        {
            log.Error(e, "Failed to load configuration file: {0}", path);
            var corruptedPath = CorruptedCopyPath(path, DateTime.UtcNow);
            try
            {
                log.Info("Moving corrupted configuration file: {0} => {1}", path, corruptedPath);
                moveAside(path, corruptedPath);
            }
            catch (Exception moveError)
            {
                log.Warning(moveError, "Could not move the corrupted configuration file: {0}", path);
                savingOffReason = "the unreadable configuration file could not be moved aside";
            }
        }

        if (savingOffReason != null)
        {
            log.Warning(
                "Using the default configuration in memory only; the file is left as it is: {0}",
                path
            );
            return new PersistentConfig<T>(path, new T(), log, savingOffReason);
        }

        log.Info("Writing default configuration file: {0}", path);
        var config = new PersistentConfig<T>(path, new T(), log);
        config.SaveNow();
        return config;
    }

    /// <summary>
    /// The name an unreadable config is moved to. The time is UTC and ends in Z, so the name reads the
    /// same on any server clock.
    /// </summary>
    internal static string CorruptedCopyPath(string path, DateTime utcNow) =>
        path
        + ".corrupted."
        + utcNow.ToString("yyyyMMdd-HHmmss'Z'", CultureInfo.InvariantCulture)
        + ".txt";
}
