using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Essentials.Tests.Fakes;
using Shared.Config;
using Xunit;

namespace Essentials.Tests;

public sealed class PersistentConfigSample : INotifyPropertyChanged
{
    private string name = "default";

    public string Name
    {
        get => name;
        set
        {
            name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class PersistentConfigTests : IDisposable
{
    private const string Unreadable = "this is not xml";

    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "essentials-persistent-config-" + Guid.NewGuid().ToString("N")
    );

    public PersistentConfigTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
        }
    }

    private string ConfigPath => Path.Combine(folder, "config.xml");

    [Fact]
    public void Unreadable_config_that_cannot_be_moved_aside_is_never_overwritten()
    {
        File.WriteAllText(ConfigPath, Unreadable);
        CapturingLogger log = new CapturingLogger();

        PersistentConfig<PersistentConfigSample> config =
            PersistentConfig.Load<PersistentConfigSample>(
                log,
                ConfigPath,
                (source, target) => throw new IOException("locked")
            );
        config.Data.Name = "changed in memory";
        config.SaveNow();
        config.SaveNow();
        config.Dispose();

        Assert.True(config.SavingOff);
        Assert.Equal(Unreadable, File.ReadAllText(ConfigPath));
        Assert.False(File.Exists(ConfigPath + ".tmp"));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void The_saving_off_line_is_logged_once_with_the_reason()
    {
        File.WriteAllText(ConfigPath, Unreadable);
        CapturingLogger log = new CapturingLogger();

        PersistentConfig<PersistentConfigSample> config =
            PersistentConfig.Load<PersistentConfigSample>(
                log,
                ConfigPath,
                (source, target) => throw new IOException("locked")
            );
        config.SaveNow();
        config.SaveNow();
        config.Dispose();

        CapturingLogger.Entry[] lines = log
            .Entries.Where(entry =>
                entry.Level == CapturingLogger.ErrorLevel
                && entry.Message.StartsWith("Settings are not saved until the server restarts", StringComparison.Ordinal)
            )
            .ToArray();
        Assert.Single(lines);
        Assert.Contains("could not be moved aside", Assert.IsType<string>(lines[0].Data[0]));
        Assert.Equal(ConfigPath, lines[0].Data[1]);
    }

    [Fact]
    public void Unreadable_config_that_is_moved_aside_is_replaced_by_the_defaults()
    {
        File.WriteAllText(ConfigPath, Unreadable);

        PersistentConfig<PersistentConfigSample> config =
            PersistentConfig.Load<PersistentConfigSample>(new CapturingLogger(), ConfigPath);
        config.Dispose();

        Assert.False(config.SavingOff);
        string copy = Directory
            .GetFiles(folder, "config.xml.corrupted.*.txt")
            .Single();
        Assert.Equal(Unreadable, File.ReadAllText(copy));
        Assert.Contains("<Name>default</Name>", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void Corrupted_copy_name_is_utc_and_marked_with_z()
    {
        string name = PersistentConfig.CorruptedCopyPath(
            "config.xml",
            new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc)
        );

        Assert.Equal("config.xml.corrupted.20260304-050607Z.txt", name);
    }

    [Fact]
    public void A_missing_file_gives_the_defaults_and_writes_them()
    {
        PersistentConfig<PersistentConfigSample> config =
            PersistentConfig.Load<PersistentConfigSample>(new CapturingLogger(), ConfigPath);
        config.Dispose();

        Assert.False(config.SavingOff);
        Assert.Equal("default", config.Data.Name);
        Assert.True(File.Exists(ConfigPath));
    }

    [Fact]
    public void A_save_is_read_back_and_leaves_no_temporary_file()
    {
        PersistentConfig<PersistentConfigSample> config =
            PersistentConfig.Load<PersistentConfigSample>(new CapturingLogger(), ConfigPath);
        config.Data.Name = "saved value";
        config.SaveNow();
        config.Dispose();

        PersistentConfig<PersistentConfigSample> reread =
            PersistentConfig.Load<PersistentConfigSample>(new CapturingLogger(), ConfigPath);
        reread.Dispose();

        Assert.Equal("saved value", reread.Data.Name);
        Assert.False(File.Exists(ConfigPath + ".tmp"));
    }

    [Fact]
    public async Task Saves_from_several_threads_leave_a_complete_file()
    {
        CapturingLogger log = new CapturingLogger();
        PersistentConfig<PersistentConfigSample> config =
            PersistentConfig.Load<PersistentConfigSample>(log, ConfigPath);

        Task[] writers = Enumerable
            .Range(0, 8)
            .Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 25; i++)
                    config.SaveNow();
            }))
            .ToArray();
        await Task.WhenAll(writers);
        config.Dispose();

        Assert.DoesNotContain(log.Entries, entry => entry.Level == CapturingLogger.ErrorLevel);
        Assert.False(File.Exists(ConfigPath + ".tmp"));
        PersistentConfig<PersistentConfigSample> reread =
            PersistentConfig.Load<PersistentConfigSample>(new CapturingLogger(), ConfigPath);
        reread.Dispose();
        Assert.Equal("default", reread.Data.Name);
    }
}
