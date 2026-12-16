using System;
using System.Runtime.Versioning;
using System.Text.Json;
using EssentialsQuasar.Services;
using Xunit;

namespace Essentials.Tests;

public sealed class ConfigProfilesTests : IDisposable
{
    private readonly string path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        "essentials-profiles-" + Guid.NewGuid() + ".json"
    );

    public void Dispose()
    {
        if (System.IO.File.Exists(path))
            System.IO.File.Delete(path);
        foreach (string damaged in System.IO.Directory.GetFiles(
            System.IO.Path.GetDirectoryName(path)!,
            System.IO.Path.GetFileName(path) + ".bad.*"
        ))
            System.IO.File.Delete(damaged);
        foreach (string temporary in System.IO.Directory.GetFiles(
            System.IO.Path.GetDirectoryName(path)!,
            System.IO.Path.GetFileName(path) + ".*.tmp"
        ))
            System.IO.File.Delete(temporary);
    }

    [Fact]
    public void Profiles_save_load_and_survive_a_reload()
    {
        EssentialsConfigProfiles profiles = new EssentialsConfigProfiles(path);
        profiles.Save("Main", JsonSerializer.SerializeToElement(new { Motd = "Hello" }));

        JsonElement? loaded = profiles.Load("Main");
        Assert.NotNull(loaded);
        Assert.Equal("Hello", loaded.Value.GetProperty("Motd").GetString());

        EssentialsConfigProfiles reloaded = new EssentialsConfigProfiles(path);
        Assert.Contains("Main", reloaded.Names);
        Assert.Equal("Hello", reloaded.Load("Main")!.Value.GetProperty("Motd").GetString());
    }

    [Fact]
    public void Saving_the_same_name_replaces_the_profile()
    {
        EssentialsConfigProfiles profiles = new EssentialsConfigProfiles(path);
        profiles.Save("Main", JsonSerializer.SerializeToElement(new { Motd = "One" }));
        profiles.Save("main", JsonSerializer.SerializeToElement(new { Motd = "Two" }));

        Assert.Single(profiles.Names);
        Assert.Equal("Two", profiles.Load("Main")!.Value.GetProperty("Motd").GetString());
    }

    [Fact]
    public void Deleting_a_profile_removes_it()
    {
        EssentialsConfigProfiles profiles = new EssentialsConfigProfiles(path);
        profiles.Save("Main", JsonSerializer.SerializeToElement(new { Motd = "Hello" }));

        Assert.True(profiles.Delete("Main"));
        Assert.Empty(profiles.Names);
        Assert.Null(profiles.Load("Main"));
    }

    [Fact]
    public void Saving_to_an_invalid_path_reports_failure_and_rolls_back()
    {
        string blocker = path + ".parent";
        WriteText(blocker, "not a directory");
        try
        {
            EssentialsConfigProfiles profiles = new EssentialsConfigProfiles(
                System.IO.Path.Combine(blocker, "profiles.json")
            );

            Assert.ThrowsAny<Exception>(() =>
                profiles.Save(
                    "Main",
                    JsonSerializer.SerializeToElement(new { Motd = "Hello" })
                )
            );
            Assert.Empty(profiles.Names);
        }
        finally
        {
            System.IO.File.Delete(blocker);
        }
    }

    [Fact]
    public void A_corrupt_profile_file_is_moved_aside_and_can_be_replaced()
    {
        WriteText(path, "{ this is not json");
        EssentialsConfigProfiles profiles = new EssentialsConfigProfiles(path);
        profiles.WaitUntilLoaded();

        Assert.False(System.IO.File.Exists(path));
        Assert.NotEmpty(
            System.IO.Directory.GetFiles(
                System.IO.Path.GetDirectoryName(path)!,
                System.IO.Path.GetFileName(path) + ".bad.*"
            )
        );
        Assert.False(string.IsNullOrWhiteSpace(profiles.LoadWarning));

        profiles.Save("Main", JsonSerializer.SerializeToElement(new { Motd = "Hello" }));
        Assert.Contains("Main", profiles.Names);
        Assert.True(System.IO.File.Exists(path));
        Assert.NotEmpty(
            System.IO.Directory.GetFiles(
                System.IO.Path.GetDirectoryName(path)!,
                System.IO.Path.GetFileName(path) + ".bad.*"
            )
        );
        Assert.Null(profiles.LoadWarning);
    }

    [Fact]
    public void The_first_member_called_after_the_background_read_sees_the_stored_profiles()
    {
        new EssentialsConfigProfiles(path).Save(
            "Main",
            JsonSerializer.SerializeToElement(new { Motd = "Hello" })
        );

        EssentialsConfigProfiles reloaded = new EssentialsConfigProfiles(path);

        Assert.Equal(1, reloaded.RevisionOf("Main"));
        Assert.Null(reloaded.LoadWarning);
    }

    private const System.IO.UnixFileMode OwnerFile =
        System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite;

    [LinuxFact]
    [UnsupportedOSPlatform("windows")]
    public void A_saved_profile_file_and_the_folder_made_for_it_are_owner_only_on_linux()
    {
        string folder = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "essentials-profiles-" + Guid.NewGuid()
        );
        string nested = System.IO.Path.Combine(folder, "nested");
        try
        {
            new EssentialsConfigProfiles(System.IO.Path.Combine(nested, "profiles.json")).Save(
                "Main",
                JsonSerializer.SerializeToElement(new { Motd = "Hello" })
            );

            Assert.Equal(OwnerFile, System.IO.File.GetUnixFileMode(System.IO.Path.Combine(nested, "profiles.json")));
            Assert.Equal(OwnerFile | System.IO.UnixFileMode.UserExecute, System.IO.File.GetUnixFileMode(nested));
            Assert.Empty(System.IO.Directory.GetFiles(nested, "*.tmp"));
        }
        finally
        {
            if (System.IO.Directory.Exists(folder))
                System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    [LinuxFact]
    [UnsupportedOSPlatform("windows")]
    public void A_world_readable_profile_file_is_owner_only_after_the_next_save()
    {
        EssentialsConfigProfiles profiles = new EssentialsConfigProfiles(path);
        profiles.Save("Main", JsonSerializer.SerializeToElement(new { Motd = "Hello" }));
        System.IO.File.SetUnixFileMode(
            path,
            OwnerFile | System.IO.UnixFileMode.GroupRead | System.IO.UnixFileMode.OtherRead
        );

        profiles.Save("Second", JsonSerializer.SerializeToElement(new { Motd = "Hi" }));

        Assert.Equal(OwnerFile, System.IO.File.GetUnixFileMode(path));
    }

    private static void WriteText(string path, string text)
    {
        using System.IO.FileStream stream = new(
            path,
            System.IO.FileMode.Create,
            System.IO.FileAccess.Write,
            System.IO.FileShare.Read
        );
        using System.IO.StreamWriter writer = new(stream);
        writer.Write(text);
    }
}
