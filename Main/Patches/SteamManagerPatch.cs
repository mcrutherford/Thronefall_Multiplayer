namespace ThronefallMP.Patches;

// Steam's leaderboards compare scores of people who played alone.
public static class SteamManagerPatch
{
    public static void Apply()
    {
        On.SteamManager.UploadHighscore += UploadHighscore;
    }

    private static void UploadHighscore(On.SteamManager.orig_UploadHighscore orig, SteamManager self, int _score, string _leaderboardname)
    {
        if (SceneTransitionManagerPatch.EnteredOnline)
        {
            Plugin.Log.LogInfo($"Played online, the score {_score} is not sent to Steam");
            return;
        }

        orig(self, _score, _leaderboardname);
    }
}
