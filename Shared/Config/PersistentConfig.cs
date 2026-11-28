using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using PluginSdk.Config;
using Shared.Logging;

namespace Shared.Config;

// Loads and saves the plugin configuration through the PluginSdk's ConfigStorage, and saves it
// again shortly after each change.
//
// On a managed cluster ConfigStorage returns the deployment's canonical values instead of the
// file's, and a save only checks that the live values still match them. Reading the file there
// would run the node on other values than the cluster approved, which the cluster reports as
// configuration drift and answers by closing the node.
/// <typeparam name="T">Data class type</typeparam>
public class PersistentConfig<T> : IDisposable
    where T : PluginSdk.Config.PluginConfig, new()
{
    private readonly IPluginLogger log;
    private T data;
    private Timer saveConfigTimer;
    private const int SaveDelay = 500;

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

    ~PersistentConfig() => Dispose();

    private PersistentConfig(IPluginLogger log, string path, T data)
    {
        this.log = log;
        Path = path;
        Data = data;
    }

    private void SaveLater()
    {
        if (saveConfigTimer == null)
            saveConfigTimer = new Timer(x => Save());

        saveConfigTimer.Change(SaveDelay, -1);
    }

    private void OnPropertyChanged(object sender, PropertyChangedEventArgs e) => SaveLater();

    public static PersistentConfig<T> Load(IPluginLogger log, string path)
    {
        // The cluster owns the values: there is no file to move aside or to write defaults into,
        // and a failure must stop the plugin instead of running it on defaults.
        if (ManagedPluginConfiguration.Required)
            return new PersistentConfig<T>(log, path, ConfigStorage.LoadXml<T>(path));

        T data;
        try
        {
            // The defaults if there is no file
            data = ConfigStorage.LoadXml<T>(path);
        }
        catch (Exception e)
        {
            log.Error(e, "Failed to load configuration file: {0}", path);
            try
            {
                var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var corruptedPath = $"{path}.corrupted.{timestamp}.txt";
                log.Info("Moving corrupted configuration file: {0} => {1}", path, corruptedPath);
                File.Move(path, corruptedPath);
            }
            catch (Exception)
            {
                // Ignored
            }

            data = new T();
        }

        var config = new PersistentConfig<T>(log, path, data);
        if (!File.Exists(path))
        {
            log.Info("Writing default configuration file: {0}", path);
            config.Save();
        }

        return config;
    }

    // Runs on a timer thread too, where an exception would end the server
    private void Save()
    {
        try
        {
            // NOTE: There is a minimal chance of inconsistency here if the config data
            // is changed concurrently, but it is negligible in practice. Also, it would be
            // corrected by the next scheduled save operation after SaveDelay milliseconds.
            ConfigStorage.SaveXml(Data, Path);
        }
        catch (Exception e)
        {
            log.Error(e, "Failed to save configuration file: {0}", Path);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Data is INotifyPropertyChanged d)
                d.PropertyChanged -= OnPropertyChanged;

            saveConfigTimer?.Dispose();
            Save();
        }
        catch
        {
            // Ignored
        }
    }
}
