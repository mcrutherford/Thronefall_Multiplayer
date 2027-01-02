using ThronefallMP.Network;

namespace ThronefallMP.Patches;

// Steam's leaderboards compare scores of people who played alone. Groups have their own, see CoopScores.
public static class SteamManagerPatch
{
    public static void Apply()
    {
        On.SteamManager.UploadHighscore += UploadHighscore;
        On.SteamManager.DownloadFriendsHighscores += DownloadFriendsHighscores;
    }

    private static void UploadHighscore(On.SteamManager.orig_UploadHighscore orig, SteamManager self, int _score, string _leaderboardname)
    {
        if (SceneTransitionManagerPatch.EnteredOnline)
        {
            CoopScores.Upload(_score, _leaderboardname);
            return;
        }

        orig(self, _score, _leaderboardname);
    }

    private static void DownloadFriendsHighscores(On.SteamManager.orig_DownloadFriendsHighscores orig, SteamManager self, string _leaderboardname)
    {
        if (Plugin.Instance.Network.Online)
        {
            CoopScores.Download(_leaderboardname);
            return;
        }

        CoopScores.Hide();
        orig(self, _leaderboardname);
    }
}
