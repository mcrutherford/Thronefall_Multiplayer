using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.PlayerCommand;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class BuildSlotPatch
{
    public struct UpgradeInfo
    {
        public int Cost;
        public int EnergyCoreCost;
        public int CurrentLevel;
    }
    
    private static bool _disableNetworkHook; 
    
    public static void Apply()
    {
        On.BuildSlot.Start += Start;
        On.BuildSlot.OnUpgradeChoiceComplete += OnUpgradeChoiceComplete;
    }

    private static void Start(On.BuildSlot.orig_Start original, BuildSlot self)
    {
        original(self);
        if (self.ActivatorBuilding == null)
        {
            BuildingIds.AddRoot(self);
        }
    }

    private static void OnUpgradeChoiceComplete(
        On.BuildSlot.orig_OnUpgradeChoiceComplete original,
        BuildSlot self,
        Choice choice)
    {
        var upgradeSelected = Traverse.Create(self).Field<BuildSlot.Upgrade>("upgradeSelected").Value;
        if (upgradeSelected == null)
        {
            // We happened to get here because we finished our choice after handling a ConfirmBuildPacket
            return;
        }

        if (self.GetComponent<Identifier>() == null)
        {
            // Ids are assigned at the end of the scene's first frame. Builds before that come from level-start scripts
            // (AncientShrinePerk builds every shrine for free) that run identically on every peer, so build locally.
            original(self, choice);
            return;
        }

        if (!_disableNetworkHook && choice != null && !Plugin.Instance.Network.Server &&
            Traverse.Create(self).Field<PlayerInteraction>("playerInteractionSelected").Value == null)
        {
            // A free build scripted by a perk (Outpost towers, Builders' Guild houses) with no player behind it. The
            // host runs the same script and confirms the build; a request from here would be charged as a purchase.
            return;
        }

        if (!_disableNetworkHook && choice != null && self.ActivatorUpgradesThis && !Plugin.Instance.Network.Server)
        {
            // Part of a group (wall pieces) that vanilla builds together with its activator. Only the activator is
            // requested and paid for; the host builds the whole group like its own build (UpgradeDependents).
            return;
        }

        if (!_disableNetworkHook && choice != null)
        {
            var buildingId = self.GetComponent<Identifier>().Id;
            var upgradeIndex = self.upgrades.IndexOf(upgradeSelected);
            var choiceIndex = upgradeSelected.upgradeBranches.FindIndex(b => b.choiceDetails == choice);
            if (Plugin.Instance.Network.Server)
            {
                var packet = new ConfirmBuildPacket()
                {
                    BuildingId = buildingId,
                    Level = (byte)upgradeIndex,
                    Choice = (byte)choiceIndex,
                    PlayerID = Plugin.Instance.PlayerManager.LocalId
                };
                
                Plugin.Instance.Network.Send(packet, true);
            }
            else
            {
                var packet = new BuildOrUpgradePacket
                {
                    BuildingId = buildingId,
                    Level = (byte)upgradeIndex,
                    Choice = (byte)choiceIndex
                };

                Plugin.Instance.Network.Send(packet);
            }
        }
        else
        {
            original(self, choice);
        }
    }
    
    public static BuildSlot FindSlot(ushort id)
    {
        var target = Identifier.GetGameObject(IdentifierType.BuildSlot, id);
        if (target == null)
        {
            return null;
        }

        // Craaghelm's Royal Forge has a second BuildSlot that is switched off. Built on that one, the forge itself stayed
        // empty: the first research could be bought again and again, and was gone after a reload.
        var slots = target.GetComponents<BuildSlot>();
        return System.Array.Find(slots, s => s.enabled) ?? (slots.Length > 0 ? slots[0] : null);
    }

    public static bool TryGetUpgradeInfo(ushort id, byte level, byte choice, out UpgradeInfo info)
    {
        info = default;
        var building = FindSlot(id);
        if (building == null || level >= building.upgrades.Count ||
            choice >= building.upgrades[level].upgradeBranches.Count)
        {
            return false;
        }

        var upgrade = building.upgrades[level];
        info = new UpgradeInfo()
        {
            Cost = upgrade.cost,
            EnergyCoreCost = upgrade.energyCoreCost,
            // Not building.Level: for group members that returns the activator's level, which rejected valid builds.
            CurrentLevel = Traverse.Create(building).Field<int>("level").Value
        };
        return true;
    }

    // With the hook off the build runs locally instead of being requested. Always switched back on, even when the
    // game throws while building: left off, every later purchase stayed on this machine only.
    private static void CompleteLocally(BuildSlot building, Choice choice)
    {
        _disableNetworkHook = true;
        try
        {
            building.OnUpgradeChoiceComplete(choice);
        }
        finally
        {
            _disableNetworkHook = false;
        }
    }

    public static void HandleUpgrade(ushort playerId, ushort id, byte level, byte choice)
    {
        var building = FindSlot(id);
        if (building == null)
        {
            Plugin.Log.LogWarning($"Unable to build {id}:{level}:{choice} for {playerId}");
            return;
        }

        if (building.buildingInteractor == null)
        {
            Plugin.Log.LogInfo($"Building interactor for {id}:{level}:{choice} inactive");
            building.buildingInteractor = building.GetComponentInChildren<BuildingInteractor>(true);
        }
        
        var upgrade = building.upgrades[level];
        var branch = upgrade.upgradeBranches[choice];
        if (playerId != Plugin.Instance.PlayerManager.LocalId)
        {
            OpenPurchases.GiveUp(building);
            OpenPurchases.TakeBackCoins(building);
        }

        var upgradeSelected = Traverse.Create(building).Field<BuildSlot.Upgrade>("upgradeSelected");
        upgradeSelected.Value = upgrade;
        building.buildingInteractor.MarkAsHarvested();
        // Walls and their towers stay switched off until the building they hang on is upgraded by this machine's player. Built
        // like that, the wall stayed invisible: its mesh is put together by a coroutine.
        if (!building.gameObject.activeSelf)
        {
            building.gameObject.SetActive(true);
        }
        CompleteLocally(building, branch.choiceDetails);
        upgradeSelected.Value = null;
        UpgradeDependents(building, id, choice);

        Plugin.Log.LogInfo($"Built '{building.name}' ({id}) to level {building.Level} for player {playerId}");

        var interactor = building.buildingInteractor;
        if (playerId == Plugin.Instance.PlayerManager.LocalId && OpenPurchases.Release(building))
        {
            // Our own choice, and nothing waits for it any more.
        }
        else if (interactor.IsWaitingForChoice)
        {
            // It has been built already.
            Plugin.Log.LogInfo("Cancel choice");
            UIFrameManager.instance.CloseActiveFrame();
            ChoiceManager.instance.CancelChoice();
        }
        else if (Traverse.Create(interactor).Field<bool>("focussed").Value)
        {
            if (playerId == Plugin.Instance.PlayerManager.LocalId)
            {
                Traverse.Create(interactor).Method("BuildComplete").GetValue();
            }
            else
            {
                ShowNextPrice(interactor);
            }
        }

        // Vanilla refreshes the upgrade cue (dashed outline) only on focus changes, dusk/dawn and the builder's own
        // BuildComplete. On the peer that did not build, a building upgraded to its last level kept its cue all day.
        interactor.UpdateInteractionState();
    }

    // Somebody else has built where our player stands. A new press is needed: holding on bought the next level with the
    // number of coins the last one had cost.
    private static void ShowNextPrice(BuildingInteractor interactor)
    {
        var player = Plugin.Instance.PlayerManager.LocalPlayer.Object.GetComponent<PlayerInteraction>();
        interactor.Unfocus(player);
        if (interactor.CanBeInteractedWith && player.FocussedInteractor == interactor)
        {
            interactor.Focus(player);
            Traverse.Create(interactor).Field<bool>("interactionStarted").Value = false;
        }
    }

    // Vanilla TryToBuildOrUpgradeAndPay also builds the slots its activator upgrades along with it (the gate in a
    // wall). The network path only built the wall itself, so peers that did not build it had a hole where the gate
    // should be and enemies walked straight to the castle.
    private static void UpgradeDependents(BuildSlot building, ushort id, byte choice)
    {
        var level = Traverse.Create(building).Field<int>("level").Value;
        var dependents = Traverse.Create(building).Field<List<BuildSlot>>("builtSlotsThatRelyOnThisBuilding").Value;
        if (dependents == null)
        {
            return;
        }

        foreach (var dependent in dependents)
        {
            if (dependent == null || !dependent.ActivatorUpgradesThis || dependent.ActivatorBuilding != building)
            {
                continue;
            }

            var dependentLevel = Traverse.Create(dependent).Field<int>("level").Value;
            if (dependentLevel >= level || dependentLevel >= dependent.upgrades.Count)
            {
                continue;
            }

            var upgrade = dependent.upgrades[dependentLevel];
            if (upgrade.upgradeBranches.Count == 0)
            {
                continue;
            }

            var branch = upgrade.upgradeBranches[Mathf.Min(choice, upgrade.upgradeBranches.Count - 1)];
            var selected = Traverse.Create(dependent).Field<BuildSlot.Upgrade>("upgradeSelected");
            dependent.gameObject.SetActive(true);
            selected.Value = upgrade;
            CompleteLocally(dependent, branch.choiceDetails);
            selected.Value = null;
            if (dependent.buildingInteractor != null)
            {
                dependent.buildingInteractor.UpdateInteractionState();
            }
            Plugin.Log.LogInfo($"Slot {id}: also built '{dependent.name}' to level {dependentLevel + 1}");
        }
    }

    public static void CancelBuild(ushort id)
    {
        FindSlot(id)?.OnUpgradeChoiceComplete(null);
    }
}
