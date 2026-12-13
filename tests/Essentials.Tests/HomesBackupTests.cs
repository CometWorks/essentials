using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using EssentialsQuasar.Services;
using Xunit;

namespace Essentials.Tests;

public sealed class HomesBackupTests : IDisposable
{
    private readonly string directory = Path.Combine(
        Path.GetTempPath(),
        "essentials-homes-backups-" + Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // Test cleanup only.
        }
    }

    [Fact]
    public async Task Backups_are_kept_per_server()
    {
        EssentialsHomesBackup backup = new(directory);
        await backup.SaveAsync(
            "server-a",
            """{"homes":[{"steamId":"1","name":"base","position":[1,2,3]}]}"""
        );
        await backup.SaveAsync(
            "server-b",
            """{"homes":[{"steamId":"2","name":"outpost","position":[4,5,6]}]}"""
        );

        JsonElement? a = await backup.LoadAsync("server-a");
        JsonElement? b = await backup.LoadAsync("server-b");
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal("base", a.Value.GetProperty("homes")[0].GetProperty("name").GetString());
        Assert.Equal("outpost", b.Value.GetProperty("homes")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_unknown_server_has_no_backup()
    {
        EssentialsHomesBackup backup = new(directory);
        Assert.Null(await backup.LoadAsync("missing"));
    }
}
