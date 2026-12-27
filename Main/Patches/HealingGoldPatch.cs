using HarmonyLib;

namespace ThronefallMP.Patches;

// Healing Gold heals PlayerMovement.instance, the host's own pawn on the machine where health counts, no matter who
// picked the coin up. Point the singletons at the collecting pawn for the call.
[HarmonyPatch(typeof(Coin), "OnCurrencyCollected")]
internal static class HealingGoldPatch
{
    private static void Prefix(PlayerInteraction ___target, out (PlayerMovement, PlayerUpgradeManager) __state)
    {
        __state = (PlayerMovement.instance, PlayerUpgradeManager.instance);
        if (___target == null)
        {
            return;
        }

        if (___target.TryGetComponent<PlayerMovement>(out var movement))
        {
            PlayerMovement.instance = movement;
        }

        if (___target.TryGetComponent<PlayerUpgradeManager>(out var upgrades))
        {
            PlayerUpgradeManager.instance = upgrades;
        }
    }

    private static void Finalizer((PlayerMovement, PlayerUpgradeManager) __state)
    {
        (PlayerMovement.instance, PlayerUpgradeManager.instance) = __state;
    }
}
