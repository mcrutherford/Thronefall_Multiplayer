using HarmonyLib;
using ThronefallMP.Components;

namespace ThronefallMP.Patches;

// Two of Craaghelm's castle upgrades wear out with use. The game has these mistakes alone too, where the mod leaves it as
// it is.

// Dwarven Tech weakens the Royal Spanner's ability once. The area comes from a pool, and was weakened again each time.
[HarmonyPatch(typeof(HealAndDamageArea), "OnDisable")]
internal static class SpannerAreaPatch
{
    private static void Postfix(HealAndDamageArea __instance)
    {
        if (Plugin.Instance.Network.Online)
        {
            __instance.DamageMultiplyer = 1f;
        }
    }
}

// Dwarven Nobility makes the hero faster. A Barrage gave back the speed from before the upgrade.
[HarmonyPatch(typeof(PlayerMovementExt), nameof(PlayerMovementExt.SetBarrageMovement))]
internal static class BarrageSpeedPatch
{
    private static void Prefix(PlayerMovementExt __instance, bool requestBarrage, bool ___barrageIntercepted)
    {
        if (requestBarrage && !___barrageIntercepted && __instance.TryGetComponent<PlayerNetworkData>(out var data))
        {
            data.SpeedBeforeBarrage = (__instance.speed, __instance.sprintSpeed);
        }
    }

    private static void Postfix(PlayerMovementExt __instance, bool requestBarrage)
    {
        if (!requestBarrage && Plugin.Instance.Network.Online &&
            __instance.TryGetComponent<PlayerNetworkData>(out var data) && data.SpeedBeforeBarrage is var (speed, sprintSpeed))
        {
            __instance.speed = speed;
            __instance.sprintSpeed = sprintSpeed;
            data.SpeedBeforeBarrage = null;
        }
    }
}
