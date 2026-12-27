using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network;
using ThronefallMP.UI;

namespace ThronefallMP.Patches;

// Online, the loadout popup's Play and Continue buttons say "I am done choosing" instead of starting the level: whoever
// pressed first used to take everyone along with whatever weapon they had equipped. The host starts the level once all
// players are ready (LoadoutWatcher). The buttons are UnityEvent-wired to one of two TransitionToSelectedLevel methods,
// so both are prefix-patched. The in-map restart flow uses the same helper and passes through.
[HarmonyPatch]
public static class LevelStartGatePatch
{
    [HarmonyPatch(typeof(TransitionToSelectedLevelHelper), nameof(TransitionToSelectedLevelHelper.TransitionToSelectedLevel))]
    [HarmonyPrefix]
    private static bool GateHelper()
    {
        return !MarkReady();
    }

    [HarmonyPatch(typeof(LevelSelectUIFrameHelper), nameof(LevelSelectUIFrameHelper.TransitionToSelectedLevel))]
    [HarmonyPrefix]
    private static bool GateFrameHelper()
    {
        return !MarkReady();
    }

    private static bool MarkReady()
    {
        if (!Plugin.Instance.Network.Online || !SceneTransitionManagerPatch.InLevelSelect)
        {
            return false;
        }

        var frame = UIFrameManager.instance != null ? UIFrameManager.instance.ActiveFrame : null;
        if (!LoadoutFrames.IsPopupFrame(frame))
        {
            return false;
        }

        // The flag is set by New Run and Play on the level-select frame, and cleared whenever that frame opens.
        LoadoutWatcher.SetLocalReady(true,
            LoadoutFrames.IsLevelSelectFrame(frame) ? LoadoutState.RunChoice.Continue
            : MatchSaveLoadHandler.OverwriteCurrentSave ? LoadoutState.RunChoice.New
            : LoadoutState.RunChoice.None);
        return true;
    }
}
