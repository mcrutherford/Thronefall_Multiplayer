using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Perks that every king brings to the same tower or the same units, which made them worth more with every player. Each king
// now brings a share: half with two kings, a third with three. A perk that only changes the king, or that cannot add up
// (Royal Protection: a unit follows one king), keeps its full strength.
//
// The kings are counted every time, as players come and go during a level.

// Power Tower: the tower closest to each king attacks faster. Two kings at the same tower give it the whole bonus.
[HarmonyPatch(typeof(PowerTowerPerk), "Update")]
internal static class PowerTowerPatch
{
    private static void Prefix(ref float ___attackSpeedBonus)
    {
        ___attackSpeedBonus = PerkManager.instance.powerTower_attackSpeedBonus / Pawns.Count;
    }
}

// Lead by Example: units close to a king deal more damage. The game knows one king and switches the bonus on and off.
[HarmonyPatch(typeof(PerkDamageModifyInPlayerRange))]
internal static class LeadByExamplePatch
{
    // What the damage of a unit is multiplied with at the moment. Only units that have met more than one king are here;
    // the others are left to the game.
    private static readonly ConditionalWeakTable<PerkDamageModifyInPlayerRange, StrongBox<float>> Strengths = new();

    public static float Strength(float perk, int kingsNearby, int kings) => 1f + (perk - 1f) * kingsNearby / kings;

    [HarmonyPatch("UpdateDamageMultuplier")]
    [HarmonyPrefix]
    private static bool CountKings(
        PerkDamageModifyInPlayerRange __instance, PerkLeadByExampleData ___perkData, Hp ___hp,
        Dictionary<AutoAttack, float> ___originalAttackMultiplyer, ref bool ___isModified)
    {
        var kings = Pawns.Count;
        if (!Strengths.TryGetValue(__instance, out var strength))
        {
            if (kings == 1)
            {
                return true;
            }

            strength = new StrongBox<float>(___isModified ? ___perkData.damageMultiplier : 1f);
            Strengths.Add(__instance, strength);
        }

        var nearby = Pawns.All().Count(pawn =>
            TagManager.instance.MeasureDistanceToTaggedObject(___hp.TaggedObj, pawn.transform.position) <= ___perkData.range);
        Change(strength, Strength(___perkData.damageMultiplier, nearby, kings), ___originalAttackMultiplyer.Keys);
        ___isModified = nearby > 0;
        return false;
    }

    // A unit that falls loses the bonus.
    [HarmonyPatch("ResetDamageMultiplier")]
    [HarmonyPrefix]
    private static bool Reset(
        PerkDamageModifyInPlayerRange __instance, Dictionary<AutoAttack, float> ___originalAttackMultiplyer, ref bool ___isModified)
    {
        if (!Strengths.TryGetValue(__instance, out var strength))
        {
            return true;
        }

        Change(strength, 1f, ___originalAttackMultiplyer.Keys);
        ___isModified = false;
        return false;
    }

    // The game goes back to the damage from the start of the level, and forgets what the unit has gained since (Experience
    // Gain, the Commander upgrade). With two kings the bonus changes far more often, so only the bonus itself is changed.
    internal static void Change(StrongBox<float> strength, float wanted, IEnumerable<AutoAttack> attacks)
    {
        if (Mathf.Approximately(strength.Value, wanted))
        {
            return;
        }

        foreach (var attack in attacks)
        {
            attack.DamageMultiplyer *= wanted / strength.Value;
        }

        strength.Value = wanted;
    }
}

// Ring of Resurrection: the first time a king falls in a night it is back at once, and all units with it. Every king keeps
// the quick revival, but only the first one of a night brings the units back.
[HarmonyPatch]
internal static class RingOfResurrectionPatch
{
    private static AutoRevive _reviving;

    [HarmonyPatch(typeof(AutoRevive), "Update")]
    [HarmonyPrefix]
    private static void Begin(AutoRevive __instance) => _reviving = __instance;

    [HarmonyPatch(typeof(AutoRevive), "Update")]
    [HarmonyFinalizer]
    private static void End() => _reviving = null;

    [HarmonyPatch(typeof(Hp), nameof(Hp.ReviveAllUnitsWithTag))]
    [HarmonyPrefix]
    private static bool ReviveUnits() => _reviving == null || !AnotherKingWasFirst(_reviving);

    // Every king's quick revival is there again after sunrise.
    private static bool AnotherKingWasFirst(AutoRevive king)
    {
        return Pawns.All().Any(pawn =>
            pawn.TryGetComponent<AutoRevive>(out var other) && other != king &&
            !Traverse.Create(other).Field<bool>("quickReviveAvailable").Value);
    }
}
