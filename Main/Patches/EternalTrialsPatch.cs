using HarmonyLib;
using ThronefallMP.UI;

namespace ThronefallMP.Patches;

// Eternal Trials keep their own run, choices and end screens on each machine. Played online they fall apart, and losing
// ends the singleplayer run, which is the only one there is.
[HarmonyPatch]
internal static class EternalTrialsPatch
{
    private static bool Refuse()
    {
        if (!Plugin.Instance.Network.Online)
        {
            return false;
        }

        UIManager.CreateMessageDialog("Eternal Trials", "Eternal Trials cannot be played in multiplayer.");
        return true;
    }

    [HarmonyPatch(typeof(EternalTrialsInteractor), nameof(EternalTrialsInteractor.InteractionBegin))]
    [HarmonyPrefix]
    private static bool Interact()
    {
        return !Refuse();
    }

    // Also reached from a message that is still open from before going online.
    [HarmonyPatch(typeof(UIFrameManager), nameof(UIFrameManager.TryOpenEternalTrialsSelect))]
    [HarmonyPrefix]
    private static bool Open(ref bool __result)
    {
        if (!Refuse())
        {
            return true;
        }

        __result = false;
        return false;
    }
}
