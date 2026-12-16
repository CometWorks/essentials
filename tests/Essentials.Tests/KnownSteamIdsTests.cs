using System;
using System.IO;
using System.Linq;
using Essentials.Tests.Fakes;
using ServerPlugin.Features.Administration;
using Xunit;

namespace Essentials.Tests;

/// <summary>
/// The list of Steam ids the message of the day was shown to: an id the file could not take is not
/// lost, it is written with the next new id.
/// </summary>
public sealed class KnownSteamIdsTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(),
        "essentials-knownids-" + Guid.NewGuid().ToString("N")
    );

    private readonly CapturingLogger log = new CapturingLogger();

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
    }

    private string FilePath => Path.Combine(root, "ids.txt");

    private string[] Lines() => File.ReadAllLines(FilePath);

    [Fact]
    public void A_new_id_is_known_and_appended_to_the_file()
    {
        Directory.CreateDirectory(root);
        KnownSteamIds known = new KnownSteamIds();
        known.Read(FilePath, log);

        known.Add(76561198000000001UL, log);

        Assert.True(known.Contains(76561198000000001UL));
        Assert.Equal(new[] { "76561198000000001" }, Lines());
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void An_id_that_is_known_already_is_not_written_again()
    {
        Directory.CreateDirectory(root);
        File.WriteAllLines(FilePath, new[] { "11", "junk", "0", "22" });
        KnownSteamIds known = new KnownSteamIds();
        known.Read(FilePath, log);

        known.Add(11UL, log);

        Assert.True(known.Contains(11UL));
        Assert.True(known.Contains(22UL));
        Assert.False(known.Contains(0UL));
        Assert.Equal(new[] { "11", "junk", "0", "22" }, Lines());
    }

    [Fact]
    public void An_id_the_file_could_not_take_is_known_and_written_with_the_next_new_id()
    {
        KnownSteamIds known = new KnownSteamIds();
        known.Read(FilePath, log);

        known.Add(101UL, log);

        Assert.True(known.Contains(101UL));
        CapturingLogger.Entry failure = Assert.Single(log.Entries);
        Assert.Equal(CapturingLogger.WarningLevel, failure.Level);
        Assert.False(File.Exists(FilePath));

        Directory.CreateDirectory(root);
        known.Add(102UL, log);

        Assert.Equal(new[] { "101", "102" }, Lines());
        Assert.Single(log.Entries);
    }

    [Fact]
    public void Several_failed_writes_are_all_written_once_the_file_can_be_written()
    {
        KnownSteamIds known = new KnownSteamIds();
        known.Read(FilePath, log);

        known.Add(1UL, log);
        known.Add(2UL, log);
        known.Add(3UL, log);
        Directory.CreateDirectory(root);
        known.Add(4UL, log);
        known.Add(5UL, log);

        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, Lines());
    }

    [Fact]
    public void Reading_again_keeps_the_ids_that_are_still_waiting_to_be_written()
    {
        KnownSteamIds known = new KnownSteamIds();
        known.Read(FilePath, log);
        known.Add(7UL, log);

        Directory.CreateDirectory(root);
        known.Read(FilePath, log);

        Assert.True(known.Contains(7UL));
        known.Add(8UL, log);
        Assert.Equal(new[] { "7", "8" }, Lines());
    }

    [Fact]
    public void A_zero_id_is_never_remembered()
    {
        Directory.CreateDirectory(root);
        KnownSteamIds known = new KnownSteamIds();
        known.Read(FilePath, log);

        known.Add(0UL, log);

        Assert.False(known.Contains(0UL));
        Assert.False(File.Exists(FilePath) && Lines().Any());
    }
}
