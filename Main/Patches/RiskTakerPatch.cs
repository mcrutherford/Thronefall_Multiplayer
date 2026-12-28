using System.Runtime.CompilerServices;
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

// Traps, mines, lightning strikes, burning ground, riding and the Twin Bastions' explosion ask for "the player's" damage
// themselves. What a player places starts where that player stands.
[HarmonyPatch]
internal static class PlacedAttackRiskTakerPatch
{
    private static readonly ConditionalWeakTable<Component, Hp> Owners = new();
    private static readonly ConditionalWeakTable<Component, StrongBox<float>> MineBonus = new();
    private static Hp _owner;
    private static bool _withoutBonus;

    [HarmonyPatch(typeof(PlayerUpgradeManager), nameof(PlayerUpgradeManager.PlayerDamageMultiplyer), MethodType.Getter)]
    [HarmonyPrefix]
    private static bool DamageOfOwner(float ___playerDamageMultiplyer, ref float __result)
    {
        if (_owner == null && !_withoutBonus)
        {
            return true;
        }

        __result = ___playerDamageMultiplyer * (_withoutBonus ? 1f : Bonus(_owner));
        return false;
    }

    private static float Bonus(Hp owner)
    {
        var perks = PerkManager.instance;
        return owner != null && perks != null && perks.RiskTakerEquipped
            ? Mathf.Lerp(perks.riskTakerMaxBonusDamageMultiplyer, 1f, owner.HpPercentage)
            : 1f;
    }

    private static Hp OwnerOf(Component attack)
    {
        var pawn = Plugin.Instance.Network.Online ? ClosestPawn.To(attack.transform.position, true) : null;
        return pawn != null ? pawn.GetComponent<Hp>() : null;
    }

    private static void Done()
    {
        _owner = null;
        _withoutBonus = false;
    }

    [HarmonyPatch(typeof(SpawnAttackOnCollision), "Start")]
    [HarmonyPrefix]
    private static void Trap(SpawnAttackOnCollision __instance) => _owner = OwnerOf(__instance);

    [HarmonyPatch(typeof(SpawnAttackOnCollision), "Start")]
    [HarmonyFinalizer]
    private static void TrapDone() => Done();

    [HarmonyPatch(typeof(SpawnAttackAfter), "Start")]
    [HarmonyPrefix]
    private static void Strike(SpawnAttackAfter __instance) => _owner = OwnerOf(__instance);

    [HarmonyPatch(typeof(SpawnAttackAfter), "Start")]
    [HarmonyFinalizer]
    private static void StrikeDone() => Done();

    [HarmonyPatch(typeof(PlayerShiledExtMA), "AttackTargets")]
    [HarmonyPrefix]
    private static void Shield(PlayerShiledExtMA __instance) => _owner = OwnerOf(__instance);

    [HarmonyPatch(typeof(PlayerShiledExtMA), "AttackTargets")]
    [HarmonyFinalizer]
    private static void ShieldDone() => Done();

    [HarmonyPatch(typeof(RidingDamager), "DealWithColliderHit")]
    [HarmonyPrefix]
    private static void Riding(Hp ___playerHp) => _owner = Plugin.Instance.Network.Online ? ___playerHp : null;

    [HarmonyPatch(typeof(RidingDamager), "DealWithColliderHit")]
    [HarmonyFinalizer]
    private static void RidingDone() => Done();

    // Works for a few seconds, while its player walks on.
    [HarmonyPatch(typeof(HealAndDamageArea), "OnEnable")]
    [HarmonyPrefix]
    private static void AreaPlaced(HealAndDamageArea __instance)
    {
        Owners.Remove(__instance);
        var owner = OwnerOf(__instance);
        if (owner != null)
        {
            Owners.Add(__instance, owner);
        }
    }

    [HarmonyPatch(typeof(HealAndDamageArea), "EffectTick")]
    [HarmonyPrefix]
    private static void Area(HealAndDamageArea __instance) =>
        _owner = Owners.TryGetValue(__instance, out var owner) ? owner : null;

    [HarmonyPatch(typeof(HealAndDamageArea), "EffectTick")]
    [HarmonyFinalizer]
    private static void AreaDone() => Done();

    // Mines are used again and again, by all players, and the game sets their damage only the first time. The bonus is
    // kept apart from it: taken when a mine is laid, added when it goes off.
    [HarmonyPatch(typeof(AttackByTimeOrCollision), "OnEnable")]
    [HarmonyPrefix]
    private static void MineLaid(AttackByTimeOrCollision __instance, bool ___isPlayerAttack)
    {
        MineBonus.Remove(__instance);
        if (___isPlayerAttack && Plugin.Instance.Network.Online)
        {
            MineBonus.Add(__instance, new StrongBox<float>(Bonus(OwnerOf(__instance))));
        }
    }

    [HarmonyPatch(typeof(AttackByTimeOrCollision), "Start")]
    [HarmonyPrefix]
    private static void MineDamage() => _withoutBonus = Plugin.Instance.Network.Online;

    [HarmonyPatch(typeof(AttackByTimeOrCollision), "Start")]
    [HarmonyFinalizer]
    private static void MineDamageDone() => Done();

    [HarmonyPatch(typeof(AttackByTimeOrCollision), "Detonate")]
    [HarmonyPrefix]
    private static void MineGoesOff(AttackByTimeOrCollision __instance, out float __state)
    {
        __state = __instance.damageMultiplyer;
        if (MineBonus.TryGetValue(__instance, out var bonus))
        {
            __instance.damageMultiplyer *= bonus.Value;
        }
    }

    [HarmonyPatch(typeof(AttackByTimeOrCollision), "Detonate")]
    [HarmonyFinalizer]
    private static void MineWentOff(AttackByTimeOrCollision __instance, float __state) =>
        __instance.damageMultiplyer = __state;
}
