using System.Linq;
using HarmonyLib;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Patches;

// Powering Craaghelm's Ancient Cannon only happened on the machine of the player who paid. The host decides, like for
// the bridges in CutOpenPathPatch.
[HarmonyPatch(typeof(ScheduledActivationInteractor), "ToggleComplete")]
internal static class PowerUpPatch
{
    private static bool Prefix(ScheduledActivationInteractor __instance)
    {
        if (!Plugin.Instance.Network.Online || !__instance.IsPoweredUp)
        {
            return true;
        }

        // Another player powered it while this hold was filling: give the cores back instead.
        var traverse = Traverse.Create(__instance);
        traverse.Field<CostDisplay>("costDisplay").Value.CancelFill(PlayerInteraction.instance);
        traverse.Field<bool>("complete").Value = true;
        return false;
    }

    private static void Postfix(ScheduledActivationInteractor __instance, bool __runOriginal)
    {
        var network = Plugin.Instance.Network;
        if (!__runOriginal || !network.Online)
        {
            return;
        }

        var index = System.Array.IndexOf(All(), __instance);
        if (index >= 0)
        {
            network.Send(new PowerUpPacket
            {
                PlayerID = Plugin.Instance.PlayerManager.LocalId, Index = (ushort)index, PoweredUp = true
            });
        }
    }

    public static void Handle(PowerUpPacket packet)
    {
        var all = All();
        if (packet.Index >= all.Length)
        {
            return;
        }

        var interactor = all[packet.Index];
        var traverse = Traverse.Create(interactor);
        var cost = traverse.Field<int>("powerUpCost").Value;
        var network = Plugin.Instance.Network;
        if (network.Server)
        {
            if (!interactor.IsPoweredUp && interactor.targetBuilding.Level > 0 && interactor.CanInteractBySchedule &&
                traverse.Field<bool>("isDayTime").Value && GlobalData.EnergyCores >= cost)
            {
                GlobalData.EnergyCores -= cost;
                SetState(interactor, true);
            }

            network.Send(new PowerUpPacket
            {
                PlayerID = packet.PlayerID, Index = packet.Index, PoweredUp = interactor.IsPoweredUp
            });
            return;
        }

        if (packet.PlayerID == Plugin.Instance.PlayerManager.LocalId)
        {
            // Our prediction spent the cores locally; the host's number now holds the charge, or none if it refused.
            // Another answer may have cleared it already.
            GlobalData.LocalEnergyCoreDelta = Mathf.Min(0, GlobalData.LocalEnergyCoreDelta + cost);
        }

        SetState(interactor, packet.PoweredUp);
    }

    private static void SetState(ScheduledActivationInteractor interactor, bool poweredUp)
    {
        if (interactor.IsPoweredUp == poweredUp)
        {
            return;
        }

        if (!poweredUp)
        {
            interactor.SpendPower();
            interactor.UpdateScheduledVisuals();
            interactor.OnPoweredUp?.Invoke(false);
        }
        else
        {
            Traverse.Create(interactor).Field<bool>("isPoweredUp").Value = true;
            interactor.SetReadyVisuals(false);
            interactor.SetPoweredUpVisuals(true);
            interactor.OnPoweredUp?.Invoke(true);
        }

        if (TooltipManager.instance != null)
        {
            TooltipManager.instance.SetInteractorRefreshFlag();
        }
    }

    // Same order on every peer.
    private static ScheduledActivationInteractor[] All()
    {
        return Object.FindObjectsOfType<ScheduledActivationInteractor>(true)
            .OrderBy(i => Helpers.HierarchyKey(i.transform), System.StringComparer.Ordinal)
            .ToArray();
    }
}
