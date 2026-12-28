using HarmonyLib;

namespace ThronefallMP.Patches;

// The Long Bow's stab counts as a hit when its target has lost health. On a client only the host takes health away, so
// every stab sounded like a miss.
[HarmonyPatch(typeof(StabMA), "StabMissed")]
internal static class StabPatch
{
    private static bool Prefix(StabMA __instance)
    {
        var network = Plugin.Instance.Network;
        if (!network.Online || network.Server)
        {
            return true;
        }

        var target = __instance.FindAttackTarget(true);
        if (target == null || target.Hp == null || target.Hp.invulnerable)
        {
            return true;
        }

        Traverse.Create(__instance).Method("StabSuccessful").GetValue();
        return false;
    }
}
