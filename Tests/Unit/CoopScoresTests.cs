using System.Collections.Generic;
using System.Linq;
using Steamworks;
using ThronefallMP.Network;
using Xunit;

namespace ThronefallMP.Tests;

public class CoopScoresTests
{
    private static CSteamID Player(uint account) => new(
        new AccountID_t(account), EUniverse.k_EUniversePublic, EAccountType.k_EAccountTypeIndividual);

    // The second number does not fit into a signed one, which is what Steam keeps.
    private static readonly CSteamID Ann = Player(1234);
    private static readonly CSteamID Ben = Player(4000000000);
    private static readonly CSteamID Cleo = Player(77);

    private static List<CSteamID> Read(int[] details, CSteamID uploader)
    {
        // Steam fills the front of a larger array.
        var buffer = new int[Constants.k_cLeaderboardDetailsMax];
        details.CopyTo(buffer, 0);
        return CoopScores.Unpack(buffer, details.Length, uploader);
    }

    [Fact]
    public void AnEntrySaysWhoPlayed()
    {
        var players = Read(CoopScores.Pack(new[] { Ann, Ben, Cleo }), Ben);
        Assert.Equal(new[] { Cleo, Ann, Ben }, players);
    }

    [Fact]
    public void EverybodySendsTheSameDetails() =>
        Assert.Equal(CoopScores.Pack(new[] { Ann, Ben, Cleo }), CoopScores.Pack(new[] { Cleo, Ann, Ben, Ann }));

    [Fact]
    public void ManyPlayersStillFit()
    {
        var details = CoopScores.Pack(Enumerable.Range(1, 200).Select(i => Player((uint)i)));
        Assert.Equal(Constants.k_cLeaderboardDetailsMax, details.Length);
    }

    [Fact]
    public void EntriesItCannotReadAreLeftOut()
    {
        Assert.Null(Read(new int[0], Ann));
        Assert.Null(Read(CoopScores.Pack(new[] { Ann }), Ann));
        Assert.Null(Read(new[] { 2, 1234, 77 }, Ann));
        Assert.Null(Read(CoopScores.Pack(new[] { Ben, Cleo }), Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 1234, 77 }, 60, Ann));
    }

    [Fact]
    public void AGroupIsListedOnceWithItsBestScore()
    {
        var rows = CoopScores.Merge(new[]
        {
            new CoopScores.Row { Players = new() { Ann, Ben }, Score = 900 },
            new CoopScores.Row { Players = new() { Ann, Cleo }, Score = 1000 },
            new CoopScores.Row { Players = new() { Ben, Ann }, Score = 1100 },
            new CoopScores.Row { Players = new() { Ann, Ben, Cleo }, Score = 950 }
        });
        Assert.Equal(new[] { 1100, 1000, 950 }, rows.Select(row => row.Score));
        Assert.Equal(new[] { 2, 2, 3 }, rows.Select(row => row.Players.Count));
    }

    [Theory]
    [InlineData("Neuland(Scene)")]
    [InlineData("Eternal Trials Season 4")]
    public void GroupsNeverUseTheGamesOwnBoards(string level)
    {
        Assert.NotEqual(level, CoopScores.Board(level));
        Assert.True(CoopScores.Board(level).Length <= Constants.k_cchLeaderboardNameMax);
    }

    [Theory]
    [InlineData("Ann, Ben", "Ann", "Ben")]
    [InlineData("Bertzerker, Wanderer", "Bertzerker", "Wanderer")]
    [InlineData("Bertzerker the Great,\nWanderer", "Bertzerker the Great", "Wanderer")]
    [InlineData("Bertzerker, Ben,\nWanderer, Cleopatra", "Bertzerker", "Ben", "Wanderer", "Cleopatra")]
    [InlineData("A name without any company", "A name without any company")]
    public void LongListsOfNamesTakeTwoLines(string expected, params string[] names) =>
        Assert.Equal(expected, CoopScores.Lines(names));
}
