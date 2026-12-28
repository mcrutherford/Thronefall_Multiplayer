using System;
using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.UI;

namespace ThronefallMP.Patches;

// The game's control groups, which can be switched on in its settings. A unit's group is a tag that is set on this machine
// only, so every player has groups of their own.
[HarmonyPatch(typeof(CommandUnits), "TryToSelectUnits")]
internal static class ControlGroupPatch
{
    private static readonly Action<CommandUnits, bool> ControlGroupUpdate =
        AccessTools.MethodDelegate<Action<CommandUnits, bool>>(
            AccessTools.DeclaredMethod(typeof(CommandUnits), "ControlGroupUpdate"));

    // The game's keys, sounds and flags. It reads this machine's input, so only for our own pawn.
    public static void Update(CommandUnits self, PlayerNetworkData data)
    {
        if (data.IsLocal && !MenuNavigator.BlocksWorldButtons &&
            SettingsManager.Instance != null && SettingsManager.Instance.EnableControlGroups)
        {
            ControlGroupUpdate(self, data.SharedData.CommandUnitsButton);
        }
    }

    // A group's key was pressed. The game leads its units on this machine only; the host decides who leads what.
    private static bool Prefix(CommandUnits __instance, List<TaggedObject> _select)
    {
        var data = __instance.GetComponent<PlayerNetworkData>();
        if (data == null)
        {
            return false;
        }

        if (Plugin.Instance.Network.Server)
        {
            Select(__instance, data, _select);
            return false;
        }

        var packet = new SelectUnitsPacket();
        foreach (var unit in _select)
        {
            if (unit != null && unit.TryGetComponent<Identifier>(out var identifier))
            {
                packet.Units.Add(new IdentifierData(identifier));
            }
        }

        if (packet.Units.Count > 0 || __instance.commanding)
        {
            Plugin.Instance.Network.Send(packet);
        }

        return false;
    }

    // Host only. As in the game, the key puts down the units that are being led, whichever they are.
    public static void Select(CommandUnits self, PlayerNetworkData data, IEnumerable<TaggedObject> units)
    {
        if (self.commanding)
        {
            self.PlaceCommandedUnitsAndCalculateTargetPositions(false);
        }
        else
        {
            CommandUnitsPatch.AddUnits(self, data, units, false);
        }
    }
}
