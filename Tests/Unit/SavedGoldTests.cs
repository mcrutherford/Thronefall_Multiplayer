using ThronefallMP.Patches;
using Xunit;

namespace ThronefallMP.Tests;

public class SavedGoldTests
{
    [Theory]
    // Saved by this version.
    [InlineData(100, 100, 100, 100)]
    // Without the mod only.
    [InlineData(null, 83, null, 83)]
    // By a version up to 1.3.9.12 only.
    [InlineData(114, null, null, 114)]
    // By this version, then without the mod.
    [InlineData(100, 250, 100, 250)]
    // By this version, then by 1.3.9.12, which leaves the game's entry as it was.
    [InlineData(300, 100, 100, 300)]
    // Without the mod, then by 1.3.9.12.
    [InlineData(300, 83, null, 300)]
    // A new run.
    [InlineData(null, null, null, null)]
    public void TheLastOneToSaveCounts(int? ours, int? games, int? gamesThen, int? expected) =>
        Assert.Equal(expected, SavedGold.Last(ours, games, gamesThen));
}
