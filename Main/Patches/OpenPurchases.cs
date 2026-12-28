using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// What this machine's player is in the middle of buying: coins already put in, an upgrade choice on screen, or a request
// the host has not answered yet.
internal static class OpenPurchases
{
    // Our own choice, already made: the choice coroutine has finished, so cancelling it does nothing. An interactor the
    // upgrade does not reach through OnUpgrade (a Craaghelm Royal Forge research; a group member, whose purchase goes
    // through its activator and fires OnParentUpgrade) stayed waiting for good, kept the focus and swallowed every
    // Interact press: no attack, no building.
    public static bool Release(BuildSlot building)
    {
        var released = false;
        foreach (var interactor in WaitingFor(building))
        {
            Plugin.Log.LogInfo($"Releasing the choice wait of {interactor.name}");
            Traverse.Create(interactor).Method("OnTargetUpgrade").GetValue();
            released = true;
        }

        return released;
    }

    // Somebody else was faster while we were choosing the same upgrade. Once it is built nothing waits for our choice
    // any more, and the coins paid for it would be gone.
    public static void GiveUp(BuildSlot building)
    {
        var waiting = WaitingFor(building);
        foreach (var interactor in waiting)
        {
            Plugin.Log.LogInfo($"Another player was faster at {interactor.name}, taking our coins back");
            Traverse.Create(interactor).Method("OnTargetUpgradeCanceled").GetValue();
        }

        var choices = ChoiceManager.instance;
        if (waiting.Count > 0 && choices != null && choices.ChoiceCoroutineRunning && choices.ChoiceCoroutineWaiting)
        {
            UIFrameManager.instance.CloseActiveFrame();
            choices.CancelChoice();
        }
    }

    // An upgrade shows the price of everything that hangs on the building anew, which empties the slots we are filling.
    public static void TakeBackCoins(BuildSlot building)
    {
        var pawn = Plugin.Instance.PlayerManager.LocalPlayer?.Object;
        var player = pawn != null ? pawn.GetComponent<PlayerInteraction>() : null;
        if (player == null || player.FocussedInteractor is not BuildingInteractor interactor ||
            interactor.IsWaitingForChoice || interactor.costDisplay.CompletelyEmpty)
        {
            return;
        }

        // The building itself as well: on Craaghelm the next step can cost energy cores, and gold would come back as those.
        var target = interactor.targetBuilding;
        if (target != null &&
            (target == building || building.IsRootOf.Contains(target) || target.ActivatorBuilding == building))
        {
            interactor.costDisplay.CancelFill(player);
        }
    }

    // The connection broke: the answer to a purchase may never come, and an interactor that waits for one keeps the focus
    // and swallows every press. If the answer does arrive, the building is built all the same.
    public static void Forget()
    {
        var choices = ChoiceManager.instance;
        if (TagManager.instance == null || (choices != null && choices.ChoiceCoroutineRunning))
        {
            return;
        }

        foreach (var interactor in TagManager.instance.playerBuildingInteractors)
        {
            if (interactor != null && interactor.IsWaitingForChoice)
            {
                Plugin.Log.LogInfo($"No longer waiting for an answer about {interactor.name}");
                Traverse.Create(interactor).Method("OnTargetUpgradeCanceled").GetValue();
            }
        }

        GlobalData.LocalBalanceDelta = 0;
        GlobalData.LocalEnergyCoreDelta = 0;
    }

    private static List<BuildingInteractor> WaitingFor(BuildSlot building)
    {
        var interactors = new HashSet<BuildingInteractor>();
        if (building.buildingInteractor != null)
        {
            interactors.Add(building.buildingInteractor);
        }

        if (TagManager.instance != null)
        {
            interactors.UnionWith(TagManager.instance.playerBuildingInteractors);
        }

        var waiting = new List<BuildingInteractor>();
        foreach (var interactor in interactors)
        {
            if (interactor == null || !interactor.IsWaitingForChoice)
            {
                continue;
            }

            // The castle is the activator of nearly everything, but only a group is upgraded along with it.
            var target = interactor.targetBuilding;
            if (interactor != building.buildingInteractor && target != building &&
                (target == null || !target.ActivatorUpgradesThis || target.ActivatorBuilding != building))
            {
                continue;
            }

            waiting.Add(interactor);
        }

        return waiting;
    }
}
