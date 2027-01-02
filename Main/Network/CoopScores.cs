using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Steamworks;
using Thronefall.GameServices;

namespace ThronefallMP.Network;

// Scores of levels played together go to Steam leaderboards of their own, one per level. The game's boards compare people
// who played alone, and Steam keeps one score per player on a board: a better one from a group would replace the solo one
// there for good. They are only read here, to show both kinds of scores in one list.
//
// Steam keeps one entry per player on the groups' boards too. Its details hold the best score of every group the player has
// been in, so that a better one with somebody else does not push a group off the list.
public static class CoopScores
{
    // Steam boards cannot be renamed or removed from here. Changing this starts all of them from zero.
    private const string BoardPrefix = "ThronefallMP Coop ";

    // The first number of an entry's details. For every group follow its score, how many others there were, and their
    // account ids.
    private const int Format = 1;
    private const int MostDetails = Constants.k_cLeaderboardDetailsMax;

    // A longer list of names is split into two lines.
    private const int LineLength = 24;

    private static ConfigEntry<bool> _enabled;

    // Who was there when the level began. Somebody who leaves before the end has still been part of it.
    private static List<CSteamID> _group = new();
    private static bool _cheats;

    // Not the game's own: it has one for everything, and a second request drops the first.
    private static readonly Request OwnEntry = new();
    private static readonly CallResult<LeaderboardScoreUploaded_t> Uploaded = new();
    private static readonly Request Groups = new();
    private static readonly Request Solo = new();
    private static Callback<PersonaStateChange_t> _nameArrived;
    private static readonly HashSet<ulong> AwaitedNames = new();

    // Best first. Null while Steam has not answered.
    private static List<Row> _rows;

    public class Row
    {
        // One for a score from playing alone.
        public List<CSteamID> Players;
        public int Score;
    }

    public class Line
    {
        public string Names;
        public int Score;
        public int Place;
        public bool Group;
        public bool Own;
    }

    // The leaderboard on the screen is the one with groups.
    public static bool Showing { get; private set; }

    public static void Bind(ConfigFile config)
    {
        _enabled = config.Bind("Leaderboards", "UploadCoopScores", true,
            "Send scores of levels played together to Steam leaderboards of their own, with the Steam accounts of everyone " +
            "who played. They never count for the game's own leaderboards, which are for playing alone.");
    }

    public static void LevelStarted()
    {
        _group = Players();
        _cheats = CheatHandler.CheatsEnabled;
    }

    private static List<CSteamID> Players() => Plugin.Instance.PlayerManager.GetAllPlayers().Select(player => player.SteamID)
        .Where(id => id.m_SteamID != 0).Distinct().ToList();

    public static void Upload(int score, string level)
    {
        var reason = !_enabled.Value ? "switched off in the config"
            : !Plugin.Instance.Network.Online ? "the session has ended"
            : _group.Count < 2 ? "nobody else was there"
            : _cheats ? "cheats are allowed in this lobby"
            : null;
        if (reason != null)
        {
            Plugin.Log.LogInfo($"Scores> {score} in '{level}' is not sent to Steam: {reason}");
            return;
        }

        Plugin.Log.LogInfo($"Scores> {score} in '{level}' by {_group.Count} players");
        var self = SteamUser.GetSteamID();
        var played = new Row { Players = _group.Append(self).Distinct().ToList(), Score = score };
        OwnEntry.Send(
            SteamUserStats.FindOrCreateLeaderboard(Board(level), ELeaderboardSortMethod.k_ELeaderboardSortMethodDescending,
                ELeaderboardDisplayType.k_ELeaderboardDisplayTypeNumeric),
            board => SteamUserStats.DownloadLeaderboardEntriesForUsers(board, new[] { self }, 1),
            (board, entries) => Upload(board, entries, played, self));
    }

    private static void Upload(SteamLeaderboard_t board, List<Entry> entries, Row played, CSteamID self)
    {
        // Sent without knowing what is there, this score would take the place of every other group's.
        var known = entries == null ? null
            : entries.Count == 0 ? new List<Row>()
            : Unpack(entries[0].Details, self);
        if (known == null)
        {
            Plugin.Log.LogWarning("Scores> not sent, Steam did not say which scores are there already");
            return;
        }

        var details = Pack(known.Append(played), self);
        if (details.SequenceEqual(Pack(known, self)))
        {
            Plugin.Log.LogInfo("Scores> Steam has a better one of this group already");
            return;
        }

        // Steam would leave the details alone when told to keep the best and this is not the best score with anybody.
        Uploaded.Set(
            SteamUserStats.UploadLeaderboardScore(board,
                ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodForceUpdate, details[1], details, details.Length),
            (result, failed) => Plugin.Log.LogInfo(failed || result.m_bSuccess == 0
                ? "Scores> Steam did not take the score"
                : "Scores> Steam has it"));
    }

    // For the game's own leaderboard screen, in place of SteamManager.DownloadFriendsHighscores.
    public static void Download(string level)
    {
        Showing = true;
        _rows = null;
        SteamManager.Instance.lastDownloadedLeaderboardEntires.Clear();
        if (!SteamManager.Initialized)
        {
            return;
        }

        _nameArrived ??= Callback<PersonaStateChange_t>.Create(OnNameArrived);
        var rows = new List<Row>();
        var missing = 2;
        DownloadFriends(Groups, Board(level), entry => Unpack(entry.Details, entry.Player) ?? new List<Row>());
        DownloadFriends(Solo, level,
            entry => new List<Row> { new() { Players = new List<CSteamID> { entry.Player }, Score = entry.Score } });
        return;

        void DownloadFriends(Request request, string name, Func<Entry, List<Row>> read)
        {
            request.Send(
                SteamUserStats.FindLeaderboard(name),
                board => SteamUserStats.DownloadLeaderboardEntries(
                    board, ELeaderboardDataRequest.k_ELeaderboardDataRequestFriends, 1, 100),
                (_, entries) =>
                {
                    rows.AddRange((entries ?? new List<Entry>()).SelectMany(read));
                    if (--missing == 0)
                    {
                        _rows = Merge(rows);
                        Show();
                    }
                });
        }
    }

    // The game shows its own board again. Answers that are still on their way no longer count.
    public static void Hide()
    {
        Showing = false;
    }

    private static void Show()
    {
        if (Showing && _rows != null)
        {
            SteamManager.Instance.OnLeaderboardDownloadCallbackComplete.Invoke();
        }
    }

    public static List<Line> Lines(int count)
    {
        var self = SteamUser.GetSteamID();
        return Choose(_rows ?? new List<Row>(), count, self).Select(chosen =>
        {
            var (row, place) = chosen;
            var own = row.Players.Contains(self);
            var others = row.Players.Where(id => id != self).Select(Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
            return new Line
            {
                Names = Wrap((own ? new[] { Name(self) } : Array.Empty<string>()).Concat(others).ToList()),
                Score = row.Score,
                Place = place,
                Group = row.Players.Count > 1,
                Own = own
            };
        }).ToList();
    }

    // The place of the players who are in the lobby now, like the highscore next to it. 0 without a score.
    public static int Place()
    {
        var players = Players();
        return (_rows ?? new List<Row>()).FindIndex(row => Key(row) == Key(players)) + 1;
    }

    // Steam knows the names of friends and of people in the same lobby. Those of a friend's other friends come later.
    private static string Name(CSteamID id)
    {
        if (SteamFriends.RequestUserInformation(id, true))
        {
            AwaitedNames.Add(id.m_SteamID);
        }

        return SteamFriends.GetFriendPersonaName(id);
    }

    private static void OnNameArrived(PersonaStateChange_t change)
    {
        if (AwaitedNames.Remove(change.m_ulSteamID))
        {
            Show();
        }
    }

    internal static string Board(string level) => BoardPrefix + level;

    // The best groups, as many as fit: 21 pairs, or 12 groups of four.
    internal static int[] Pack(IEnumerable<Row> groups, CSteamID self)
    {
        var details = new List<int> { Format };
        foreach (var group in Merge(groups))
        {
            var others = group.Players.Where(id => id != self)
                .Select(id => unchecked((int)id.GetAccountID().m_AccountID)).ToList();
            if (details.Count + 2 + others.Count <= MostDetails)
            {
                details.Add(group.Score);
                details.Add(others.Count);
                details.AddRange(others);
            }
        }

        return details.ToArray();
    }

    // Null for an entry this version cannot read.
    internal static List<Row> Unpack(int[] details, CSteamID player)
    {
        if (details.Length == 0 || details[0] != Format)
        {
            return null;
        }

        var groups = new List<Row>();
        for (var i = 1; i < details.Length;)
        {
            var others = i + 1 < details.Length ? details[i + 1] : 0;
            if (others < 1 || others > details.Length - i - 2)
            {
                return null;
            }

            groups.Add(new Row
            {
                Players = details.Skip(i + 2).Take(others).Select(id => new CSteamID(new AccountID_t(unchecked((uint)id)),
                    EUniverse.k_EUniversePublic, EAccountType.k_EAccountTypeIndividual)).Append(player).Distinct().ToList(),
                Score = details[i]
            });
            i += 2 + others;
        }

        return groups.Where(group => group.Players.Count > 1).ToList();
    }

    // Everybody in a group sends the score, whoever hosted, so the same group is there several times.
    internal static List<Row> Merge(IEnumerable<Row> rows)
    {
        return rows.GroupBy(Key).Select(group => group.OrderByDescending(row => row.Score).First())
            .OrderByDescending(row => row.Score).ThenBy(Key, StringComparer.Ordinal).ToList();
    }

    private static string Key(Row row) => Key(row.Players);

    private static string Key(IEnumerable<CSteamID> players) =>
        string.Join("_", players.Select(id => id.m_SteamID).OrderBy(id => id));

    // The best ones, but the player's own are there wherever they stand.
    internal static List<(Row Row, int Place)> Choose(IEnumerable<Row> rows, int count, CSteamID self)
    {
        return rows.Select((row, index) => (Row: row, Place: index + 1))
            .OrderByDescending(row => row.Row.Players.Contains(self)).ThenBy(row => row.Place)
            .Take(count).OrderBy(row => row.Place).ToList();
    }

    internal static string Wrap(IReadOnlyList<string> names)
    {
        var line = string.Join(", ", names);
        if (line.Length <= LineLength || names.Count < 2)
        {
            return line;
        }

        return Enumerable.Range(1, names.Count - 1)
            .Select(first => (top: string.Join(", ", names.Take(first)) + ",", bottom: string.Join(", ", names.Skip(first))))
            .OrderBy(lines => Math.Max(lines.top.Length, lines.bottom.Length))
            .Select(lines => $"{lines.top}\n{lines.bottom}").First();
    }

    private class Entry
    {
        public CSteamID Player;
        public int Score;
        public int[] Details;
    }

    // Finds a board and reads entries from it. A new request drops an unfinished one.
    private class Request
    {
        private readonly CallResult<LeaderboardFindResult_t> _found = new();
        private readonly CallResult<LeaderboardScoresDownloaded_t> _downloaded = new();

        // The entries are null without an answer from Steam or without such a board.
        public void Send(SteamAPICall_t find, Func<SteamLeaderboard_t, SteamAPICall_t> download,
            Action<SteamLeaderboard_t, List<Entry>> done)
        {
            _downloaded.Cancel();
            _found.Set(find, (board, failed) =>
            {
                if (failed || board.m_bLeaderboardFound == 0)
                {
                    done(board.m_hSteamLeaderboard, null);
                    return;
                }

                _downloaded.Set(download(board.m_hSteamLeaderboard),
                    (result, lost) => done(board.m_hSteamLeaderboard, lost ? null : Read(result)));
            });
        }

        private static List<Entry> Read(LeaderboardScoresDownloaded_t result)
        {
            var entries = new List<Entry>();
            var details = new int[MostDetails];
            for (var i = 0; i < result.m_cEntryCount; ++i)
            {
                if (SteamUserStats.GetDownloadedLeaderboardEntry(
                        result.m_hSteamLeaderboardEntries, i, out var entry, details, details.Length))
                {
                    entries.Add(new Entry
                    {
                        Player = entry.m_steamIDUser,
                        Score = entry.m_nScore,
                        Details = details.Take(entry.m_cDetails).ToArray()
                    });
                }
            }

            return entries;
        }
    }
}
