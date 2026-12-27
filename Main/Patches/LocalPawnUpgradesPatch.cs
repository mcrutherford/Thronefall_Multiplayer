using System.Collections.Generic;
using HarmonyLib;

namespace ThronefallMP.Patches;

// Castle upgrades that change "the player's" weapons only change PlayerInteraction.instance, the local pawn. Damage is
// decided on the host, whose copy of every other pawn then kept its old cooldown and damage. Run them for every pawn.
[HarmonyPatch]
internal static class PlayerWeaponUpgradesPatch
{
    private static bool _running;

    [HarmonyPatch(typeof(UpgradeDwarvenTech), "OnEnable")]
    [HarmonyPrefix]
    private static bool DwarvenTech(UpgradeDwarvenTech __instance)
    {
        return RunForEveryPawn(__instance);
    }

    [HarmonyPatch(typeof(UpgradeWeaponSavvy), "OnEnable")]
    [HarmonyPrefix]
    private static bool WeaponSavvy(UpgradeWeaponSavvy __instance)
    {
        return RunForEveryPawn(__instance);
    }

    private static bool RunForEveryPawn(object upgrade)
    {
        if (_running || !Plugin.Instance.Network.Online)
        {
            return true;
        }

        var local = PlayerInteraction.instance;
        _running = true;
        try
        {
            foreach (PlayerInteraction pawn in PawnCooldowns.All())
            {
                PlayerInteraction.instance = pawn;
                Traverse.Create(upgrade).Method("OnEnable").GetValue();
            }
        }
        finally
        {
            PlayerInteraction.instance = local;
            _running = false;
        }

        return false;
    }
}

// Absolute Order and Tower Order speed up units and towers while "the player" has a target locked, but only watched the
// local pawn's weapons, so on the host nobody else's target counted.
[HarmonyPatch]
internal static class TargetLockUpgradesPatch
{
    [HarmonyPatch(typeof(UpgradeAbsoluteOrder), "OnEnable")]
    [HarmonyPostfix]
    private static void AbsoluteOrder(ref ManualAttack[] ___manualAttacks)
    {
        ___manualAttacks = AllWeapons(___manualAttacks);
    }

    [HarmonyPatch(typeof(UpgradeTowerOrder), "OnEnable")]
    [HarmonyPostfix]
    private static void TowerOrder(ref ManualAttack[] ___manualAttacks)
    {
        ___manualAttacks = AllWeapons(___manualAttacks);
    }

    private static ManualAttack[] AllWeapons(ManualAttack[] own)
    {
        if (!Plugin.Instance.Network.Online)
        {
            return own;
        }

        var weapons = new List<ManualAttack>();
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            weapons.AddRange(pawn.GetComponentsInChildren<ManualAttack>(true));
        }

        return weapons.ToArray();
    }
}

// The Commander upgrade makes commanded units faster: added when a unit is called, removed when it is placed. Vanilla
// first places the player's units. Units following another player were never made faster, so placing them later left
// them slower for good.
[HarmonyPatch(typeof(UpgradeCommander), "OnEnable")]
internal static class UpgradeCommanderPatch
{
    private static void Prefix()
    {
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            // Only does something on the host, which tells the others.
            var command = pawn.GetComponent<CommandUnits>();
            command.PlaceCommandedUnitsAndCalculateTargetPositions(false);
            command.commanding = false;
        }
    }

    // On a client the units are still in the lists until the host's message arrives.
    private static void Postfix()
    {
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            var command = pawn.GetComponent<CommandUnits>();
            foreach (var unit in command.PlayerUnitsCommanding)
            {
                if (unit != null)
                {
                    unit.movementSpeed *= command.commanderUnitMoveSpeedMulti;
                }
            }
        }
    }
}
