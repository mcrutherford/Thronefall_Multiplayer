using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// Holding the command button next to a barracks for a second calls all of its units, however far away they are.
internal static class BarracksCall
{
    private static readonly Dictionary<ushort, (UnitProductionSelector selector, float progress)> Progress = new();

    // The local pawn runs the game's own version, which also draws the progress; the host counts for the other pawns.
    public static void Update(CommandUnits self, PlayerNetworkData data)
    {
        if (!data.IsLocal && !Plugin.Instance.Network.Server)
        {
            return;
        }

        var selector = UnitProductionSelector.FindClosestToPoint(self.transform.position, out var distance);
        if (distance > 4f || self.commanding)
        {
            selector = null;
        }

        var pressed = data.SharedData.CommandUnitsButton && !self.commanding;
        if (data.IsLocal)
        {
            UnitProductionSelector.CustomUpdate(selector, pressed, data.SharedData.SmartCommandButton);
            return;
        }

        if (selector == null)
        {
            Progress.Remove(data.id);
            return;
        }

        var progress = Progress.TryGetValue(data.id, out var last) && last.selector == selector ? last.progress : 0f;
        var next = Mathf.Clamp01(progress + (pressed ? Time.deltaTime : -1.5f * Time.deltaTime));
        Progress[data.id] = (selector, next);
        if (progress < 1f && next >= 1f)
        {
            AddUnitsOf(self, data, selector, data.SharedData.SmartCommandButton);
        }
    }

    private static void AddUnitsOf(CommandUnits self, PlayerNetworkData data, UnitProductionSelector selector, bool smart)
    {
        var units = new List<TaggedObject>();
        foreach (Transform child in selector.transform)
        {
            if (child.gameObject.activeInHierarchy && child.TryGetComponent<TaggedObject>(out var unit))
            {
                units.Add(unit);
            }
        }

        CommandUnitsPatch.AddUnits(self, data, units, smart);
    }

    // The game's version adds the units on this machine only. Clients do nothing: the host counts for them as well.
    [HarmonyPatch(typeof(UnitProductionSelector), "CommandAllMyUnits")]
    private static class CommandAllMyUnitsPatch
    {
        private static bool Prefix(UnitProductionSelector __instance, bool _smartCommand)
        {
            var data = Plugin.Instance.PlayerManager.LocalPlayer?.Data;
            if (Plugin.Instance.Network.Server && data != null)
            {
                AddUnitsOf(data.GetComponent<CommandUnits>(), data, __instance, _smartCommand);
            }

            return false;
        }
    }
}
