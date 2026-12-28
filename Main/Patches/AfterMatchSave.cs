using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// The end screen awards XP and saves the beaten level, score and progress only at the end of its animation. A level change
// started by another player cut that short, and only the one who had pressed Continue kept the win.
public static class AfterMatchSave
{
    // From then on unlocks are accepted for a player who left the end screen open.
    private const float AcceptUnlocksAfter = 45f;
    private const float Timeout = 90f;

    private static bool _saved = true;

    // The end screen is open and has not saved yet.
    public static bool Pending => !_saved && MatchIsOver;

    public static bool MatchIsOver => LocalGamestate.Instance != null &&
        LocalGamestate.Instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat;

    // Waits until the end screen has saved the match, and helps it along when nobody is looking.
    public static IEnumerator Finish()
    {
        var waited = 0f;
        while (Pending && waited < Timeout)
        {
            waited += Time.unscaledDeltaTime;
            if (waited > AcceptUnlocksAfter)
            {
                AcceptUnlock();
            }

            yield return null;
        }

        if (Pending)
        {
            SaveBeatenLevel();
        }

        _saved = true;
    }

    // The end screen stops at every unlock until it is accepted, and goes on by itself otherwise.
    public static void AcceptUnlock()
    {
        var frames = UIFrameManager.instance;
        if (frames != null && frames.ActiveFrame != null &&
            frames.ActiveFrame == Traverse.Create(frames).Field<UIFrame>("levelUpRewardFrame").Value)
        {
            frames.CloseActiveFrame();
        }
    }

    // The last resort: what the game saves at the end of the end screen. Missing XP comes from the other players' copy.
    private static void SaveBeatenLevel()
    {
        if (LocalGamestate.SelectedGameMode != LocalGamestate.GameMode.Classic)
        {
            return;
        }

        try
        {
            var level = SceneTransitionManager.instance.ComingFromGameplayScene;
            Plugin.Log.LogInfo($"The end screen of '{level}' was left open, saving the result without it");
            LevelProgressManager.instance.GetLevelDataForScene(level).SaveScoreAndStatsToBestIfBest(true);
            SaveLoadManager.instance.SaveGame();
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogError($"Could not save the result: {e}");
        }
    }

    [HarmonyPatch(typeof(LocalGamestate), nameof(LocalGamestate.SetState))]
    private static class SetStatePatch
    {
        private static void Postfix(LocalGamestate __instance)
        {
            if (__instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat)
            {
                // The screen between two Eternal Trials stages saves nothing.
                _saved = __instance.CurrentState == LocalGamestate.State.AfterMatchVictory &&
                                   LocalGamestate.SelectedGameMode == LocalGamestate.GameMode.EternalTrial;
            }
        }
    }

    [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.SaveGame))]
    private static class SaveGamePatch
    {
        private static void Postfix()
        {
            if (MatchIsOver)
            {
                _saved = true;
            }
        }
    }
}
