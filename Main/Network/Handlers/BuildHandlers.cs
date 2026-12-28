using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Administration;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network.Handlers;

// Building, upgrading and everything else that is paid for.
internal static class BuildHandlers
{
    public static void BuildOrUpgrade(CSteamID sender, BuildOrUpgradePacket packet)
    {
        if (!Plugin.Instance.Network.Server)
        {
            return;
        }

        if (LevelLoadQueue.Defer("a build request", () => BuildOrUpgrade(sender, packet)))
        {
            return;
        }
        
        var buyer = Plugin.Instance.PlayerManager.Get(sender);
        if (buyer == null || !BuildSlotPatch.TryGetUpgradeInfo(packet.BuildingId, packet.Level, packet.Choice, out var info) ||
            GlobalData.Balance < info.Cost || GlobalData.EnergyCores < info.EnergyCoreCost || info.CurrentLevel > packet.Level)
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"Cancel building {packet.BuildingId}:{packet.Level}:{packet.Choice}");
            Plugin.Instance.Network.SendSingle(new CancelBuildPacket()
            {
                BuildingId = packet.BuildingId
            }, sender);
        }
        else
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"Confirmed building {packet.BuildingId}:{packet.Level}:{packet.Choice} for {info.Cost}");
            // Charged first, so an exception while building here does not make the building free.
            GlobalData.Balance -= info.Cost;
            GlobalData.EnergyCores -= info.EnergyCoreCost;
            Plugin.Instance.Network.Send(new ConfirmBuildPacket()
            {
                BuildingId = packet.BuildingId,
                Level = packet.Level,
                Choice = packet.Choice,
                PlayerID = buyer.Id
            }, true);
        }
    }

    public static void CancelBuild(CancelBuildPacket packet)
    {
        Plugin.Log.LogInfoFiltered("PacketHandler", $"Local build of {packet.BuildingId} cancelled");
        BuildSlotPatch.CancelBuild(packet.BuildingId);
        GlobalData.LocalBalanceDelta = 0;
        GlobalData.LocalEnergyCoreDelta = 0;
    }

    public static void ConfirmBuild(ConfirmBuildPacket packet)
    {
        if (LevelLoadQueue.Defer($"building {packet.BuildingId}:{packet.Level}", () => ConfirmBuild(packet)))
        {
            return;
        }

        if (packet.PlayerID == Plugin.Instance.PlayerManager.LocalId)
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"Local build of {packet.BuildingId}:{packet.Level}:{packet.Choice} confirmed");
            GlobalData.LocalBalanceDelta = 0;
            GlobalData.LocalEnergyCoreDelta = 0;
        }
        else
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"Building {packet.BuildingId}:{packet.Level}:{packet.Choice}");
        }
        
        HpPatch.WithHealthChangesAllowed(() => BuildSlotPatch.HandleUpgrade(
            packet.PlayerID,
            packet.BuildingId,
            packet.Level,
            packet.Choice
        ));
    }

    // Requests from the clients, and the host's answers.
    public static void BoostBuilding(CSteamID sender, BoostBuildingPacket packet)
    {
        if (!LevelLoadQueue.Defer("a building boost", () => BoostBuilding(sender, packet)))
        {
            BuildingBoostPatch.Handle(sender, packet);
        }
    }

    public static void TogglePath(CSteamID sender, TogglePathPacket packet)
    {
        if (!LevelLoadQueue.Defer("a bridge", () => TogglePath(sender, packet)))
        {
            CutOpenPathPatch.Handle(sender, packet);
        }
    }

    public static void PowerUp(PowerUpPacket packet)
    {
        if (!LevelLoadQueue.Defer("a power up", () => PowerUp(packet)))
        {
            PowerUpPatch.Handle(packet);
        }
    }
}
