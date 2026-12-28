using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// How much a player heals themselves with the Light Spear, the Pickaxe or the Falchion was taken from this machine's own
// player, whose Heavy Sword or temple counted for everybody.
internal static class OwnUpgrades
{
    public static PlayerUpgradeManager Use(Component player)
    {
        var before = PlayerUpgradeManager.instance;
        var own = player != null ? player.GetComponentInParent<PlayerUpgradeManager>() : null;
        if (own != null)
        {
            PlayerUpgradeManager.instance = own;
        }

        return before;
    }
}

[HarmonyPatch(typeof(HealBoostMA), nameof(HealBoostMA.Update))]
internal static class HealBoostPatch
{
    private static void Prefix(HealBoostMA __instance, out PlayerUpgradeManager __state)
    {
        __state = OwnUpgrades.Use(__instance);
    }

    private static void Finalizer(PlayerUpgradeManager __state)
    {
        PlayerUpgradeManager.instance = __state;
    }
}

[HarmonyPatch(typeof(HealOnKillWeaponEffect), nameof(HealOnKillWeaponEffect.Effect))]
internal static class HealOnKillPatch
{
    private static void Prefix(TaggedObject _attacker, out PlayerUpgradeManager __state)
    {
        __state = OwnUpgrades.Use(_attacker);
    }

    private static void Finalizer(PlayerUpgradeManager __state)
    {
        PlayerUpgradeManager.instance = __state;
    }
}

// The Royal Spanner's wrench flies back to the player who threw it.
[HarmonyPatch(typeof(BouncingProjectile), "ReturnToPlayer")]
internal static class SpannerReturnPatch
{
    private static void Prefix(TaggedObject ___firedBy, out PlayerMovement __state)
    {
        __state = PlayerMovement.instance;
        var thrower = ___firedBy != null ? ___firedBy.GetComponentInParent<PlayerMovement>() : null;
        if (thrower != null)
        {
            PlayerMovement.instance = thrower;
        }
    }

    private static void Finalizer(PlayerMovement __state)
    {
        PlayerMovement.instance = __state;
    }
}

// A new building can be walked through until "the player" has left it, which was the one closest to its middle: it closed
// around the other. Only the own pawn's collisions count on a machine, as its owner says where a pawn is.
[HarmonyPatch(typeof(SuspendPlayerCollisionUntilNoOverlap), nameof(SuspendPlayerCollisionUntilNoOverlap.Trigger))]
internal static class NewBuildingCollisionPatch
{
    private static void Postfix(ref CharacterController ___trackedTarget)
    {
        var own = Plugin.Instance.Network.Online ? Plugin.Instance.PlayerManager.LocalPlayer?.Controller : null;
        if (own != null)
        {
            ___trackedTarget = own;
        }
    }
}
