using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class PerkHpModifyerPatch
{
    public static void Apply()
    {
        On.PerkHpModifyer.Start += Start;
    }

    private static void Start(On.PerkHpModifyer.orig_Start original, PerkHpModifyer self)
    {
        HpPatch.WithHealthChangesAllowed(() => original(self));
    }
}

[HarmonyPatch(typeof(PerkHpModifyer), "Execute")]
internal static class HeroHpModifyerPatch
{
    private static bool Prefix(PerkHpModifyer __instance, bool heal, ref bool ___executed)
    {
        var hero = __instance.GetComponentInParent<PlayerMovement>(true);
        if (hero == null)
        {
            return true;
        }

        var pawn = hero.GetComponent<PlayerNetworkData>();
        if (pawn == null)
        {
            // The level's own hero, which every pawn is copied from. Loading a saved run gets here before the copying:
            // the copies took over the changed health and then changed it once more.
            return false;
        }

        var equipment = Equip.Convert(__instance.requiredPerk);
        if (!Plugin.Instance.Network.Online || !Equip.Weapons.Contains(equipment))
        {
            return true;
        }

        // A weapon's bonus (the Heavy Sword's) belongs to the pawn that carries it, not to everyone or no one
        // depending on this machine's own player.
        if (___executed)
        {
            return false;
        }

        ___executed = true;
        if (pawn.Player?.Weapon == equipment)
        {
            var hp = __instance.hp != null ? __instance.hp : __instance.GetComponentInParent<Hp>();
            hp.maxHp *= __instance.hpMultiplyer;
            if (heal)
            {
                hp.Heal(float.MaxValue);
            }
        }

        Object.Destroy(__instance);
        return false;
    }
}
