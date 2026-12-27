using HarmonyLib;
using ThronefallMP.Components;

namespace ThronefallMP.Patches;

// Every pawn has a PlayerUpgradeManager, and the last one to wake up became the shared instance that upgrades write to
// and weapons read from. When that player left, or if the replaced vanilla player woke up last, it was a destroyed
// object. The local pawn exists for the whole session.
[HarmonyPatch(typeof(PlayerUpgradeManager), "Awake")]
internal static class PlayerUpgradeManagerPatch
{
    private static bool Prefix(PlayerUpgradeManager __instance)
    {
        var data = __instance.GetComponentInParent<PlayerNetworkData>();
        return data != null && data.IsLocal;
    }
}
