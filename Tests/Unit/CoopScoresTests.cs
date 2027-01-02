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

    private static CoopScores.Row Group(int score, params CSteamID[] players) => new() { Players = players.ToList(), Score = score };

    private static string Show(IEnumerable<CoopScores.Row> rows) => rows == null ? null : string.Join(" | ", rows.Select(row =>
        $"{string.Join(" ", row.Players.Select(id => id.GetAccountID().m_AccountID).OrderBy(id => id))}: {row.Score}"));

    [Fact]
    public void AnEntryHoldsEveryGroupOfThePlayer()
    {
        var details = CoopScores.Pack(new[] { Group(900, Ann, Ben), Group(1000, Cleo, Ann), Group(950, Ben, Cleo, Ann) }, Ann);
        Assert.Equal("77 1234: 1000 | 77 1234 4000000000: 950 | 1234 4000000000: 900", Show(CoopScores.Unpack(details, Ann)));
        // The entry's own score, which has to be the best one.
        Assert.Equal(1000, details[1]);
    }

    [Theory]
    [InlineData(800, 900)]
    [InlineData(900, 900)]
    [InlineData(1100, 1100)]
    public void OnlyABetterScoreOfTheSameGroupChangesIt(int score, int expected)
    {
        var before = CoopScores.Pack(new[] { Group(900, Ann, Ben), Group(1000, Ann, Cleo) }, Ann);
        var after = CoopScores.Pack(CoopScores.Unpack(before, Ann).Append(Group(score, Ben, Ann)), Ann);
        Assert.Equal(expected == 900, before.SequenceEqual(after));
        Assert.Contains($"1234 4000000000: {expected}", Show(CoopScores.Unpack(after, Ann)));
        Assert.Contains("77 1234: 1000", Show(CoopScores.Unpack(after, Ann)));
    }

    [Theory]
    [InlineData(1, 21)]
    [InlineData(3, 12)]
    [InlineData(61, 1)]
    [InlineData(62, 0)]
    public void AFullEntryKeepsTheBestGroups(int others, int fitting)
    {
        var groups = Enumerable.Range(1, 30).Select(score => Group(score,
            Enumerable.Range(1, others).Select(i => Player((uint)(score * 10000 + i))).Append(Ann).ToArray()));
        var details = CoopScores.Pack(groups, Ann);
        Assert.True(details.Length <= Constants.k_cLeaderboardDetailsMax);
        Assert.Equal(Enumerable.Range(1, 30).Reverse().Take(fitting), CoopScores.Unpack(details, Ann).Select(row => row.Score));
    }

    [Fact]
    public void EntriesItCannotReadAreLeftOut()
    {
        Assert.Null(CoopScores.Unpack(new int[0], Ann));
        Assert.Null(CoopScores.Unpack(new[] { 2, 900, 1, 77 }, Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 900 }, Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 900, 0 }, Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 900, -1, 77 }, Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 900, 2, 77 }, Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 900, int.MaxValue, 77 }, Ann));
        Assert.Null(CoopScores.Unpack(new[] { 1, 900, 1, 77, 800 }, Ann));
        Assert.Equal("77 1234: 900", Show(CoopScores.Unpack(new[] { 1, 900, 1, 77 }, Ann)));
        Assert.Empty(CoopScores.Unpack(new[] { 1, 900, 1, 1234 }, Ann));
    }

    [Fact]
    public void AGroupIsListedOnceWithItsBestScore()
    {
        var rows = CoopScores.Merge(new[]
        {
            Group(900, Ann, Ben), Group(1000, Ann, Cleo), Group(1100, Ben, Ann), Group(950, Ann, Ben, Cleo), Group(1050, Ann),
            Group(1100, Ann, Ben)
        });
        Assert.Equal("1234 4000000000: 1100 | 1234: 1050 | 77 1234: 1000 | 77 1234 4000000000: 950", Show(rows));
    }

    [Theory]
    [InlineData(10, "1 2 3 4 5 6")]
    [InlineData(4, "1 2 4 6")]
    [InlineData(2, "4 6")]
    [InlineData(1, "4")]
    public void OwnScoresAreShownWhereverTheyStand(int count, string places)
    {
        var rows = new[]
        {
            Group(600, Ben), Group(500, Cleo), Group(400, Ben, Cleo), Group(300, Ann, Ben), Group(200, Player(5)), Group(100, Ann)
        };
        Assert.Equal(places, string.Join(" ", CoopScores.Choose(rows, count, Ann).Select(row => row.Place)));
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
        Assert.Equal(expected, CoopScores.Wrap(names));
}
