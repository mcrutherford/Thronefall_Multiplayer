using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// Shadow Codex (Cursed Blowpipe): the passive hit registers the cursed enemy on the static CurseBlastMA.instance,
// which is whichever player pawn woke last. With several pawns every peer filed all curses under one pawn, so the
// other player's active blast found an empty list. Register the curse on the attacking pawn's own CurseBlastMA.
[HarmonyPatch(typeof(CurseEffect), nameof(CurseEffect.Effect))]
internal static class CurseEffectPatch
{
    private static bool Prefix(
        Hp _hpHit, TaggedObject _attacked, TaggedObject _attacker, float _damageMultiplyer,
        Weapon ___weaponToDamageEverybody)
    {
        var pawn = _attacker != null ? _attacker.GetComponentInParent<PlayerNetworkData>() : null;
        var blast = pawn != null ? pawn.GetComponentInChildren<CurseBlastMA>() : null;
        if (blast == null)
        {
            return true;
        }

        blast.AddCursedHp(_hpHit, ___weaponToDamageEverybody, _attacked, _damageMultiplyer);
        return false;
    }
}

// The circle on a cursed enemy tells whom your own blast will hit. With two Shadow Codexes nobody could tell the circles
// apart, so each player sees only their own. The curse itself is not touched.
[HarmonyPatch(typeof(CurseBlastMA), nameof(CurseBlastMA.AddCursedHp))]
internal static class CurseMarkPatch
{
    private static void Postfix(CurseBlastMA __instance, List<GameObject> ___cursedMarkers)
    {
        var pawn = __instance.GetComponentInParent<PlayerNetworkData>(true);
        if (pawn == null || pawn.IsLocal || ___cursedMarkers.Count == 0)
        {
            return;
        }

        // The newest one; those before it were hidden when they were added.
        var marker = ___cursedMarkers[___cursedMarkers.Count - 1];
        if (marker != null)
        {
            marker.SetActive(false);
        }
    }
}
