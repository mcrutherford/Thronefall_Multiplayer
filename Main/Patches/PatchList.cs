using System;

namespace ThronefallMP.Patches;

// All On.* hooks, in the order they are attached. The classes with [HarmonyPatch] come between the two lists.
//
// A method of a few instructions is built into whatever calls it once that is compiled, and a patched caller is compiled
// when it is patched. So a tiny method has to be patched before the methods that call it, or its patch never runs: no
// error, it just does nothing. Within a file the order of the classes counts. test.sh looks for this.
internal static class PatchList
{
    public static readonly Action[] BeforeHarmony =
    {
        // Hp.SetHpToMaxHp is called by the spawner and the temples.
        HpPatch.Apply
    };

    public static readonly Action[] AfterHarmony =
    {
        BuildingInteractorPatch.Apply,
        BuildSlotPatch.Apply,
        CameraRigPatch.Apply,
        CommandUnitsPatch.Apply,
        CostDisplayPatch.Apply,
        DayNightCyclePatch.Apply,
        EnemySpawnerPatch.Apply,
        GateOpenerPatch.Apply,
        InGameResignUIHelperPatch.Apply,
        LevelBorderPatch.Apply,
        NightCallPatch.Apply,
        PathFinderMovementEnemyPatch.Apply,
        PathfindMovementPlayerunitPatch.Apply,
        PerkHpModifyerPatch.Apply,
        PerkWeaponModifyerPatch.Apply,
        PlayerAttackPatch.Apply,
        PlayerInteractionPatch.Apply,
        PlayerMovementPatch.Apply,
        PlayerSceptPatch.Apply,
        RevivePanelPatch.Apply,
        SceneTransitionManagerPatch.Apply,
        SteamManagerPatch.Apply,
        TreasuryUIPatch.Apply,
        UIFrameManagerPatch.Apply,
        UIFramePatch.Apply,
        UnitRespawnerForBuildingsPatch.Apply,
        UpgradeAssassinsTrainingPatch.Apply,
        WeaponEquipperPatch.Apply
    };
}
