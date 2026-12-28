using HarmonyLib;

namespace ThronefallMP.Patches;

// The wardrobe reads its items from, and dresses, whichever pawn woke up last. That was the level's original player, which
// the mod removes: the lists stayed empty, opening the wardrobe failed halfway, and the menu could not be closed any more.
[HarmonyPatch]
public static class WardrobePatch
{
    [HarmonyPatch(typeof(WardrobePlayer), "Awake")]
    [HarmonyPostfix]
    private static void BaseGameAwake()
    {
        UseLocalPawn();
    }

    [HarmonyPatch(typeof(WardrobePlayerCraaghelm), "Awake")]
    [HarmonyPostfix]
    private static void CraaghelmAwake()
    {
        UseLocalPawn();
    }

    [HarmonyPatch(typeof(WardrobeTentTransition), nameof(WardrobeTentTransition.HideTent))]
    [HarmonyPrefix]
    private static void HideTent(ref PlayerMovement ___playerMovement)
    {
        UseLocalPawn();
        // Looked up once when the map loads; hosting or joining replaces the pawn after that.
        ___playerMovement = PlayerMovement.instance;
    }

    private static void UseLocalPawn()
    {
        var player = Plugin.Instance.PlayerManager.LocalPlayer;
        if (player == null || player.Object == null)
        {
            return;
        }

        var wardrobe = player.Object.GetComponentInChildren<WardrobePlayer>(true);
        if (wardrobe == null)
        {
            return;
        }

        WardrobePlayer.instance = wardrobe;
        if (wardrobe is WardrobePlayerCraaghelm craaghelm)
        {
            WardrobePlayerCraaghelm.instance = craaghelm;
        }
    }
}
