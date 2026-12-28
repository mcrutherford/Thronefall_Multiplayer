using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Network;

namespace ThronefallMP.Patches;

// Each time the screen with Continue and New Run shows, the game loads the saved run and with it its perks. That is fine
// when the level is opened. But going back there from the grid, also only to take back a Play, replaced everybody's perks
// with those of the last run. Continue loads the run again anyway.
[HarmonyPatch(typeof(LevelSelectUIFrameHelper), nameof(LevelSelectUIFrameHelper.OnShow))]
internal static class LevelSelectLoadoutPatch
{
    private static void Prefix(out List<Equippable> __state)
    {
        __state = Plugin.Instance.Network.Online && LoadoutState.GridShown
            ? new List<Equippable>(PerkManager.instance.CurrentlyEquipped)
            : null;
    }

    private static void Postfix(List<Equippable> __state)
    {
        if (__state != null)
        {
            PerkManager.instance.CurrentlyEquipped.Clear();
            PerkManager.instance.CurrentlyEquipped.AddRange(__state);
        }
    }
}
