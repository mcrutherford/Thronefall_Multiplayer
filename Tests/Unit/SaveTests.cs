using System;
using System.IO;
using System.Linq;
using ThronefallMP.Network;
using Xunit;

namespace ThronefallMP.Tests;

public class SaveTests
{
    [Theory]
    [InlineData("""{"intsToSerialize":[{"key":"EnemySpawner_wavenumber","value":4}]}""", 4)]
    [InlineData("""{"intsToSerialize":[{"key":"EnemySpawner_wavenumber","value":-1}]}""", -1)]
    [InlineData("""{"intsToSerialize":[]}""", -1)]
    public void ReadsHowFarARunIs(string save, int wave) => Assert.Equal(wave, SaveSync.WaveOf(save));
}

public class ProgressTests
{
    private static string Progress(string crown, int level, int xp) => string.Join("\r\n",
        "Perk Level", level.ToString(), "",
        "WardrobeItemCrown", crown, "",
        "Perk XP", xp.ToString(), "",
        "WardrobeElementStates", $"{crown}_a", $"{crown}_b", "",
        "Nordfels", "beaten", "");

    // The wardrobe is in the progress file. Taking over the host's progress once dressed the client like the host.
    [Fact]
    public void KeepsOurOwnOutfit()
    {
        var merged = ProgressSync.WithOwnOutfit(Progress("theirs", 9, 500), Progress("ours", 2, 10));

        Assert.Contains("ours", merged);
        Assert.Contains("ours_b", merged);
        Assert.DoesNotContain("theirs", merged);
        Assert.Equal((9, 500), ProgressSync.Score(merged, ""));
        Assert.Contains("Nordfels\r\nbeaten", merged);
    }

    [Fact]
    public void LeavesAnEmptyProgressAlone() => Assert.Equal("", ProgressSync.WithOwnOutfit("", Progress("ours", 2, 10)));

    [Fact]
    public void ScoresBothRealmsTogether()
    {
        Assert.Equal((5, 130), ProgressSync.Score(Progress("a", 3, 100), Progress("b", 2, 30)));
        Assert.Equal((0, 0), ProgressSync.Score("", null));
    }
}

public sealed class BackupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("thronefall-tests-").FullName;
    private readonly string _save;

    public BackupTests()
    {
        TestSetup.Set(typeof(BepInEx.Paths), null, nameof(BepInEx.Paths.ConfigPath), _root);
        _save = Path.Combine(_root, "mp_1.sav");
        File.WriteAllText(_save, "first");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string Folder => Path.Combine(_root, "ThronefallMP backups");

    private string[] Backups => Directory.Exists(Folder)
        ? Directory.GetDirectories(Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()
        : Array.Empty<string>();

    [Fact]
    public void CopiesWhatExists()
    {
        ProgressBackup.Make("Suda: ../x", new[] { _save, Path.Combine(_root, "missing.sav") });

        var backup = Assert.Single(Backups);
        Assert.EndsWith(" Suda x", backup);
        Assert.Equal("first", File.ReadAllText(Path.Combine(Folder, backup, "mp_1.sav")));
    }

    [Fact]
    public void MakesNoneWithoutAChange()
    {
        ProgressBackup.Make("a", new[] { _save });
        ProgressBackup.Make("b", new[] { _save });

        Assert.Single(Backups);
    }

    [Fact]
    public void KeepsTheTenNewestAndForeignFolders()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "my own copy"));
        for (var day = 1; day <= 12; ++day)
        {
            var old = Directory.CreateDirectory(Path.Combine(Folder, $"2026-01-{day:00} 10-00-00 a"));
            File.WriteAllText(Path.Combine(old.FullName, "mp_1.sav"), $"day {day}");
        }

        ProgressBackup.Make("a", new[] { _save });

        Assert.Equal(11, Backups.Length);
        Assert.Contains("my own copy", Backups);
        Assert.DoesNotContain("2026-01-03 10-00-00 a", Backups);
        Assert.Contains("2026-01-04 10-00-00 a", Backups);
    }
}
