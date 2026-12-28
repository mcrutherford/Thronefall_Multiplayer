using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace ThronefallMP.Patches;

// Craaghelm's Lava Golem and Crystal Dragon change when a hit has brought their health below a mark. A client hears of a
// hit before the health is gone, so its boss changed one phase later than the host's.
[HarmonyPatch]
internal static class BossPhasePatch
{
    private const string OnReceiveDamage = "OnReceiveDamageHandler";

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(LavaGolemPhasing), OnReceiveDamage);
        yield return AccessTools.DeclaredMethod(typeof(CrystalDragonPhasing), OnReceiveDamage);
    }

    // On the host a boss that is changing cannot be hit. The report of the last hit can still reach a client.
    private static bool Prefix(Hp ___hp) => Plugin.Instance.Network.Server || !___hp.invulnerable;

    // On a client, once the host's health has arrived.
    public static void HealthLost(Hp hp)
    {
        if (hp.TryGetComponent<LavaGolemPhasing>(out var golem))
        {
            Traverse.Create(golem).Method(OnReceiveDamage, false).GetValue();
        }
        else if (hp.TryGetComponent<CrystalDragonPhasing>(out var dragon))
        {
            Traverse.Create(dragon).Method(OnReceiveDamage, false).GetValue();
        }
    }
}
