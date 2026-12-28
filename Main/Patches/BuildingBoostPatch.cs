using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.PlayerCommand;
using UnityEngine;

namespace ThronefallMP.Patches;

[HarmonyPatch(typeof(BuildSlot), nameof(BuildSlot.ApplyBoost))]
internal static class BuildingBoostPatch
{
    private static bool _applyingFromNetwork;

    private static void Prefix(BuildSlot __instance)
    {
        var network = Plugin.Instance.Network;
        if (_applyingFromNetwork || !network.Online || !__instance.IsBoostAvailable)
        {
            return;
        }

        var identifier = __instance.GetComponent<Identifier>();
        if (identifier == null)
        {
            return;
        }

        network.Send(new BoostBuildingPacket
        {
            PlayerID = Plugin.Instance.PlayerManager.LocalId,
            BuildingId = identifier.Id
        });
    }

    public static void Handle(CSteamID sender, BoostBuildingPacket packet)
    {
        var slot = BuildSlotPatch.FindSlot(packet.BuildingId);
        if (slot == null)
        {
            return;
        }

        var network = Plugin.Instance.Network;
        if (network.Server)
        {
            if (!slot.IsBoostAvailable)
            {
                // Somebody else boosted it first. The sender already spent its cores locally; the answer undoes that.
                var id = new SteamNetworkingIdentity();
                id.SetSteamID(sender);
                network.SendSingle(packet, id);
                return;
            }

            var boost = Traverse.Create(slot).Field<BuildSlot.Upgrade>("boostUpgrade").Value;
            // Two players can spend the last core at once. Both buildings are boosted on their machines by now.
            GlobalData.EnergyCores = Mathf.Max(0, GlobalData.EnergyCores - (boost?.energyCoreCost ?? 0));
            network.Send(packet);
        }
        else if (packet.PlayerID == Plugin.Instance.PlayerManager.LocalId)
        {
            GlobalData.LocalEnergyCoreDelta = 0;
        }

        _applyingFromNetwork = true;
        try
        {
            slot.ApplyBoost();
            if (slot.buildingInteractor != null)
            {
                // The game does this for the player who has paid.
                slot.buildingInteractor.UpdateInteractionState();
            }
        }
        finally
        {
            _applyingFromNetwork = false;
        }
    }
}
