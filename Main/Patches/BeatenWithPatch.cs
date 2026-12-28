using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace ThronefallMP.Patches;

// Quests like "win with the Light Spear" look at the loadout a level was won with. Each machine noted its own player's
// weapon, and then took over the host's progress, so only the host's weapon ever counted. Now every machine notes the
// shared perks and the weapons of all players: "with" counts when somebody carried it, "without" when nobody did.
[HarmonyPatch]
internal static class BeatenWithPatch
{
    // From the moment of the victory: the next level's loadout can arrive while the end screen still counts.
    private static List<Equippable> _wonWith;

    [HarmonyPatch(typeof(LocalGamestate), nameof(LocalGamestate.SetState))]
    [HarmonyPrefix]
    private static void BeforeState(LocalGamestate __instance, out LocalGamestate.State __state)
    {
        __state = __instance.CurrentState;
    }

    [HarmonyPatch(typeof(LocalGamestate), nameof(LocalGamestate.SetState))]
    [HarmonyPostfix]
    private static void AfterState(LocalGamestate __instance, LocalGamestate.State __state)
    {
        if (__instance.CurrentState == __state)
        {
            return;
        }

        _wonWith = null;
        if (__instance.CurrentState != LocalGamestate.State.AfterMatchVictory || !Plugin.Instance.Network.Online)
        {
            return;
        }

        _wonWith = new List<Equippable>(PerkManager.instance.CurrentlyEquipped);
        _wonWith.AddRange(Plugin.Instance.PlayerManager.GetAllPlayers()
            .Select(player => Equip.Convert(player.Weapon))
            .Where(weapon => weapon != null && !_wonWith.Contains(weapon))
            .Distinct().ToArray());
    }

    [HarmonyPatch(typeof(LevelData), nameof(LevelData.SaveScoreAndStatsToBestIfBest))]
    [HarmonyPrefix]
    private static void BeforeSave(LevelData __instance, out int __state)
    {
        __state = __instance.levelHasBeenBeatenWith.Count;
    }

    [HarmonyPatch(typeof(LevelData), nameof(LevelData.SaveScoreAndStatsToBestIfBest))]
    [HarmonyPostfix]
    private static void AfterSave(LevelData __instance, int __state)
    {
        var beatenWith = __instance.levelHasBeenBeatenWith;
        if (_wonWith != null && beatenWith.Count > __state)
        {
            beatenWith[beatenWith.Count - 1] = _wonWith;
            _wonWith = null;
        }
    }
}
