using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Steamworks;
using Thronefall.GameServices;

namespace ThronefallMP.Network;

// Scores of levels played together go to Steam leaderboards of their own, one per level, and every entry says who played.
// The game's boards compare people who played alone, and Steam keeps one score per player on a board: a better one from a
// group would replace the solo one there for good.
public static class CoopScores
{
    // Steam boards cannot be renamed or removed from here. Changing this starts all of them from zero.
    private const string BoardPrefix = "ThronefallMP Coop ";

    // The first number of an entry's details. The players' account ids follow.
    private const int Format = 1;
    private const int MostDetails = Constants.k_cLeaderboardDetailsMax;

    // A longer list of names is split into two lines.
    private const int LineLength = 24;

    private static ConfigEntry<bool> _enabled;

    // Who was there when the level began. Somebody who leaves before the end has still been part of it.
    private static List<CSteamID> _group = new();
    private static bool _cheats;

    // Not the game's own: it has one for everything, and a second request drops the first.
    private static readonly CallResult<LeaderboardFindResult_t> FoundForUpload = new();
    private static readonly CallResult<LeaderboardScoreUploaded_t> Uploaded = new();
    private static readonly CallResult<LeaderboardFindResult_t> FoundForDownload = new();
    private static readonly CallResult<LeaderboardScoresDownloaded_t> Downloaded = new();
    private static Callback<PersonaStateChange_t> _nameArrived;
    private static readonly HashSet<ulong> AwaitedNames = new();

    private static List<Row> _rows = new();
    private static readonly HashSet<string> OwnRows = new();

    public class Row
    {
        public List<CSteamID> Players;
        public int Score;
    }

    // The leaderboard on the screen is the one for groups.
    public static bool Showing { get; private set; }

    public static void Bind(ConfigFile config)
    {
        _enabled = config.Bind("Leaderboards", "UploadCoopScores", true,
            "Send scores of levels played together to Steam leaderboards of their own, with the Steam accounts of everyone " +
            "who played. They never count for the game's own leaderboards, which are for playing alone.");
    }

    public static void LevelStarted()
    {
        _group = Plugin.Instance.PlayerManager.GetAllPlayers().Select(player => player.SteamID)
            .Where(id => id.m_SteamID != 0).Distinct().ToList();
        _cheats = CheatHandler.CheatsEnabled;
    }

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

        var details = Pack(_group);
        Plugin.Log.LogInfo($"Scores> sending {score} in '{level}' by {_group.Count} players");
        FoundForUpload.Set(
            SteamUserStats.FindOrCreateLeaderboard(Board(level), ELeaderboardSortMethod.k_ELeaderboardSortMethodDescending,
                ELeaderboardDisplayType.k_ELeaderboardDisplayTypeNumeric),
            (board, failed) =>
            {
                if (failed || board.m_bLeaderboardFound == 0)
                {
                    Plugin.Log.LogWarning($"Scores> Steam has no co-op leaderboard for '{level}'");
                    return;
                }

                Uploaded.Set(
                    SteamUserStats.UploadLeaderboardScore(board.m_hSteamLeaderboard,
                        ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodKeepBest, score, details, details.Length),
                    (result, lost) => Plugin.Log.LogInfo(lost || result.m_bSuccess == 0 ? "Scores> Steam did not take the score"
                        : result.m_bScoreChanged == 0 ? "Scores> Steam has a better one already"
                        : $"Scores> Steam has it, rank {result.m_nGlobalRankNew}"));
            });
    }

    // For the game's own leaderboard screen, in place of SteamManager.DownloadFriendsHighscores.
    public static void Download(string level)
    {
        Showing = true;
        _rows = new List<Row>();
        SteamManager.Instance.lastDownloadedLeaderboardEntires.Clear();
        if (!SteamManager.Initialized)
        {
            return;
        }

        _nameArrived ??= Callback<PersonaStateChange_t>.Create(OnNameArrived);
        FoundForDownload.Set(SteamUserStats.FindLeaderboard(Board(level)), (board, failed) =>
        {
            if (failed || board.m_bLeaderboardFound == 0)
            {
                Show();
                return;
            }

            Downloaded.Set(
                SteamUserStats.DownloadLeaderboardEntries(board.m_hSteamLeaderboard,
                    ELeaderboardDataRequest.k_ELeaderboardDataRequestFriends, 1, 100),
                OnDownloaded);
        });
    }

    // The game shows its own board again. Answers that are still on their way no longer count.
    public static void Hide()
    {
        Showing = false;
    }

    private static void OnDownloaded(LeaderboardScoresDownloaded_t result, bool failed)
    {
        var entries = new List<Row>();
        var details = new int[MostDetails];
        for (var i = 0; !failed && i < result.m_cEntryCount; ++i)
        {
            if (!SteamUserStats.GetDownloadedLeaderboardEntry(
                    result.m_hSteamLeaderboardEntries, i, out var entry, details, details.Length))
            {
                continue;
            }

            var players = Unpack(details, entry.m_cDetails, entry.m_steamIDUser);
            if (players != null)
            {
                entries.Add(new Row { Players = players, Score = entry.m_nScore });
            }
        }

        _rows = Merge(entries);
        Show();
    }

    private static void Show()
    {
        if (!Showing)
        {
            return;
        }

        var self = SteamUser.GetSteamID();
        var entries = SteamManager.Instance.lastDownloadedLeaderboardEntires;
        entries.Clear();
        OwnRows.Clear();
        foreach (var row in _rows)
        {
            var own = row.Players.Contains(self);
            var others = row.Players.Where(id => id != self).Select(Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
            var names = Lines((own ? new[] { Name(self) } : Array.Empty<string>()).Concat(others).ToList());
            entries.Add(new LeaderboardEntry { username = names, score = row.Score });
            if (own)
            {
                OwnRows.Add(names);
            }
        }

        SteamManager.Instance.OnLeaderboardDownloadCallbackComplete.Invoke();
    }

    public static bool IsOwn(string names) => OwnRows.Contains(names);

    // The place of this player's best group, 0 without one.
    public static int OwnRank()
    {
        var self = SteamUser.GetSteamID();
        return _rows.FindIndex(row => row.Players.Contains(self)) + 1;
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

    internal static int[] Pack(IEnumerable<CSteamID> players)
    {
        return players.Select(id => id.GetAccountID().m_AccountID).Distinct().OrderBy(id => id)
            .Take(MostDetails - 1).Select(id => unchecked((int)id)).Prepend(Format).ToArray();
    }

    // Null for an entry this version cannot read.
    internal static List<CSteamID> Unpack(int[] details, int count, CSteamID uploader)
    {
        if (count < 3 || count > details.Length || details[0] != Format)
        {
            return null;
        }

        var players = details.Skip(1).Take(count - 1).Distinct().Select(id => new CSteamID(
            new AccountID_t(unchecked((uint)id)), EUniverse.k_EUniversePublic, EAccountType.k_EAccountTypeIndividual)).ToList();
        return players.Count > 1 && players.Contains(uploader) ? players : null;
    }

    // Everybody in a group sends the score, so the same one is there several times.
    internal static List<Row> Merge(IEnumerable<Row> entries)
    {
        return entries.GroupBy(row => string.Join("_", row.Players.Select(id => id.m_SteamID).OrderBy(id => id)))
            .Select(group => group.OrderByDescending(row => row.Score).First())
            .OrderByDescending(row => row.Score).ToList();
    }

    internal static string Lines(IReadOnlyList<string> names)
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
}
