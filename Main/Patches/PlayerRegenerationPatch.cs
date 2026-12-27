using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ThronefallMP.Components;

namespace ThronefallMP.Patches;

// Each pawn heals itself with the multiplier of its own PlayerUpgradeManager, but upgrades only raise it on
// PlayerUpgradeManager.instance, the pawn that woke up last. Give every pawn the same change.
[HarmonyPatch]
internal static class PlayerRegenerationPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(UpgradePlayerHp), "OnEnable");
        yield return AccessTools.Method(typeof(TempleBlessing), nameof(TempleBlessing.EnableEffectAtDusk));
        yield return AccessTools.Method(typeof(TempleBlessing), nameof(TempleBlessing.DisableEffectAtDawn));
        yield return AccessTools.Method(typeof(RoyalForgeUpgrade), nameof(RoyalForgeUpgrade.PlayerHealthMulti));
    }

    private static void Prefix(out float __state)
    {
        var upgrades = PlayerUpgradeManager.instance;
        __state = upgrades != null ? upgrades.PlayerHealthRegenerationMultiplyer : 0f;
    }

    private static void Postfix(float __state)
    {
        var changed = PlayerUpgradeManager.instance;
        if (changed == null || __state == 0f)
        {
            return;
        }

        var multiplier = changed.PlayerHealthRegenerationMultiplyer / __state;
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            if (pawn.TryGetComponent<PlayerUpgradeManager>(out var upgrades) && upgrades != changed)
            {
                upgrades.PlayerHealthRegenerationMultiplyer *= multiplier;
            }
        }
    }
}

// The Heavy Sword's faster healing was given to one pawn, and only if this machine's own player held the sword.
[HarmonyPatch(typeof(PerkPlayerHealthRegen), "Execute")]
internal static class HeavySwordRegenerationPatch
{
    private static bool Prefix(PerkPlayerHealthRegen __instance, ref bool ___executed)
    {
        var pawn = __instance.GetComponentInParent<PlayerNetworkData>();
        var equipment = Equip.Convert(__instance.requiredPerk.name);
        if (!Plugin.Instance.Network.Online || pawn == null || !Equip.Weapons.Contains(equipment))
        {
            return true;
        }

        if (___executed)
        {
            return false;
        }

        ___executed = true;
        if (pawn.Player?.Weapon == equipment && pawn.TryGetComponent<PlayerUpgradeManager>(out var upgrades))
        {
            upgrades.PlayerHealthRegenerationMultiplyer *= __instance.hpRegenMultiplyer;
            UnityEngine.Object.Destroy(__instance);
        }

        return false;
    }
}
