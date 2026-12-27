using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Risk Taker adds damage for missing health. Every weapon asks the same PlayerUpgradeManager, the one of the pawn that
// woke up last, so all players hit harder or softer with that one player's health. Use the attacker's own.
[HarmonyPatch(typeof(ManualAttack), nameof(ManualAttack.AttackDamageMultiplyer), MethodType.Getter)]
internal static class RiskTakerPatch
{
    private static bool Prefix(Hp ___hpPlayer, PlayerUpgradeManager ___upgradeManager, ref float __result)
    {
        var perks = PerkManager.instance;
        if (!perks.RiskTakerEquipped || ___hpPlayer == null || ___upgradeManager == null)
        {
            return true;
        }

        __result = Mathf.Lerp(perks.riskTakerMaxBonusDamageMultiplyer, 1f, ___hpPlayer.HpPercentage) *
                   Traverse.Create(___upgradeManager).Field<float>("playerDamageMultiplyer").Value;
        return false;
    }
}
