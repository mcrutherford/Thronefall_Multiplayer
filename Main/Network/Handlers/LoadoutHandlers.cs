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

// The window before a level: opening it for everybody, perks, weapons and who is ready. See LoadoutWatcher.
internal static class LoadoutHandlers
{
    public static void Open(LoadoutOpenPacket packet)
    {
        if (!SceneTransitionManagerPatch.InLevelSelect || UIFrameManager.instance == null ||
            SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            // Still loading: the LoadoutWatcher asks for the popup's state once the level select is up.
            return;
        }

        if (Plugin.Instance.Network.Server)
        {
            // A client-opened popup never reaches the host's own open broadcast; refresh the unlocks here too. The save
            // decides whether that client is offered Continue or a new run.
            SaveSync.SendSave(packet.Scene);
            Plugin.Instance.Network.Send(HostUnlocks.BuildPacket());
        }

        var (info, canBePlayed, bonus) = OpenableLevels().FirstOrDefault(level => level.info.sceneName == packet.Scene);
        if (info == null || !canBePlayed)
        {
            // Vanilla InteractionBegin refuses locked levels; progress can differ per machine.
            Plugin.Log.LogInfo($"Loadout> not opening {(info == null ? "unknown" : "locked")} level '{packet.Scene}'");
            RefuseOpen();
        }
        else if (!LoadoutFrames.IsPopupFrame(UIFrameManager.instance.ActiveFrame))
        {
            OpenLevel(info, bonus);
        }
        else if (LevelInteractor.lastActiveLevelInfo != info)
        {
            SwitchToLevel(info, bonus);
        }

        // Otherwise it is open already, both players pressed at the same time. Nothing changes on screen, so the pending
        // flags must not be set: they would make the next popup opened here look like the other player's.
    }

    // Like vanilla LevelInteractor.InteractionBegin. A bonus mode goes through its mode picker first, as
    // BonusLevelInteractor.InteractionBegin does, so Back returns to the picker.
    private static void OpenLevel(LevelInfo info, BonusLevelInteractor bonus)
    {
        LoadoutState.RemoteOpenPending = true;
        SelectLevel(info, bonus);
        if (bonus != null)
        {
            UIFrameManager.TryOpenBonusLevelSelect();
        }

        OpenLevelSelectKeepingWeapon();
        if (!LoadoutFrames.PopupOpen)
        {
            // Another window is open. Nothing will use the flag up.
            LoadoutState.RemoteOpenPending = false;
            return;
        }

        OpenRemoteLoadoutGrid();
    }

    // The players opened different levels. Closing all frames first makes the level-select frame show itself again; going
    // back one frame would leave the old level's title and buttons. It closes and opens within this call, so the watcher
    // sees no change and only SuppressNextDiff is needed (building the grid can change the selection).
    private static void SwitchToLevel(LevelInfo info, BonusLevelInteractor bonus)
    {
        SelectLevel(info, bonus);
        LoadoutState.Ready.Clear();
        LoadoutState.SuppressNextDiff = true;
        LoadoutFrames.CloseAllPopupFrames();
        OpenLevelSelectKeepingWeapon();
        OpenRemoteLoadoutGrid();
        if (Plugin.Instance.Network.Server)
        {
            // The relay leaves the sender out, so the two opens cross and the machines swap levels. One that comes from
            // the host reaches everybody and changes nothing where the level is right already.
            Plugin.Instance.Network.Send(new LoadoutOpenPacket { Scene = info.sceneName });
        }
    }

    // Regular levels sit on LevelInteractors; bonus modes are listed by a map's BonusLevelInteractor and reached
    // through its mode picker, which then opens the same level-select frame.
    //
    // Not by way of LevelSelectManager.instance: its Awake never ran on a client that came here through the mod.
    private static IEnumerable<(LevelInfo info, bool canBePlayed, BonusLevelInteractor bonus)> OpenableLevels()
    {
        foreach (var interactor in Object.FindObjectsOfType<LevelInteractor>(true))
        {
            if (interactor != null && interactor.levelInfo != null)
            {
                yield return (interactor.levelInfo, interactor.CanBePlayed, null);
            }
        }

        foreach (var bonus in Object.FindObjectsOfType<BonusLevelInteractor>(true))
        {
            if (bonus == null || bonus.levelsToPick == null)
            {
                continue;
            }

            foreach (var info in bonus.levelsToPick)
            {
                if (info != null)
                {
                    yield return (info, bonus.CanBePlayed, bonus);
                }
            }
        }
    }

    private static void SelectLevel(LevelInfo info, BonusLevelInteractor bonus)
    {
        LevelInteractor.lastActiveLevelInfo = info;
        if (bonus != null)
        {
            // Backing out of the level-select frame returns to the mode picker, which reads these.
            BonusLevelInteractor.lastSelected = bonus;
            BonusLevelInteractor.lastActiveLevelInfo = bonus.baseLevelInfo;
        }
    }

    // The host starts the levels, so a client's popup for one it cannot show would wait for ever.
    private static void RefuseOpen()
    {
        if (Plugin.Instance.Network.Server)
        {
            LoadoutState.OpenRefused = true;
            Plugin.Instance.Network.SendServerMessage("The host has not unlocked this level.");
        }
    }

    // Opening the level loads its saved run here, and with it the weapon this machine's player used in it. That is
    // meant for the player who opened the level, not for those who follow.
    private static void OpenLevelSelectKeepingWeapon()
    {
        var weapon = Equip.LocalWeapon;
        UIFrameManager.ForceOpenLevelSelect();
        Equip.LocalWeapon = weapon;
    }

    private static void OpenRemoteLoadoutGrid()
    {
        var grid = LoadoutFrames.GridFrame;
        if (grid == null || UIFrameManager.instance.ActiveFrame == grid)
        {
            return;
        }

        // LoadoutUIHelper.OnShow() rebuilds the grid and can mutate CurrentlyEquipped
        // (auto-equip first weapon, etc.). Do not broadcast that rebuild as a local edit.
        LoadoutState.SuppressNextDiff = true;
        UIFrameManager.instance.ChangeActiveFrame(grid);
        UIFramePatch.PauseUntilReleased();
    }

    public static void Selection(LoadoutSelectionPacket packet)
    {
        if (PerkManager.instance == null || !SceneTransitionManagerPatch.InLevelSelect || !LoadoutFrames.PopupOpen)
        {
            // Never rewrite the live perk set mid-level (a toggle relayed during the level-start race
            // would otherwise strip and re-add perks during gameplay). Likewise a machine whose popup
            // isn't open (it ignored the Open: locked level / different scene) must not have its
            // session-persistent loadout silently rewritten by remote toggles.
            return;
        }

        if (Plugin.Instance.Network.Server)
        {
            LoadoutState.SelectionChanged();
        }

        if (Equip.SharedSelection().SequenceEqual(packet.Selection.OrderBy(e => e)))
        {
            // Nothing to change; a rebuild would only take the buttons away from under this player's cursor.
            return;
        }

        LoadoutState.GridShown = true;
        // Replace the non-weapon portion of CurrentlyEquipped; keep the local player's weapon entries untouched.
        var equipped = PerkManager.instance.CurrentlyEquipped;
        for (var i = equipped.Count - 1; i >= 0; --i)
        {
            if (!Equip.Weapons.Contains(Equip.Convert(equipped[i].name)))
            {
                equipped.RemoveAt(i);
            }
        }

        var requested = new List<Equipment>();
        foreach (var item in packet.Selection)
        {
            if (item == Equipment.Invalid || Equip.Weapons.Contains(item) || Equip.Convert(item) == null)
            {
                // Convert == null: unknown value from the wire — equipping it would throw deeper in.
                continue;
            }

            Equip.EquipEquipment(item);
            requested.Add(item);
        }

        LoadoutState.SuppressNextDiff = true;

        // The grid caches per-button state (TFUIEquippable.selectedForLoadout is only written on user
        // input, not derived per frame), so a remotely-applied selection must force a rebuild or the
        // visuals — and the max-perk eviction that reads them — go stale. OnShow destroys and rebuilds.
        // OnShow can itself clamp the selection (locked items, perk-count limits, weapon auto-equip);
        // when it does, the clamped result must NOT be suppressed — letting the watcher diff it
        // broadcasts the correction (the clamp is idempotent, so this converges instead of looping).
        if (RebuildOpenGrid())
        {
            requested.Sort();
            LoadoutState.SuppressNextDiff = Equip.SharedSelection().SequenceEqual(requested);
        }
    }

    public static void Weapon(LoadoutWeaponPacket packet)
    {
        // A pick means "has the popup open" to the level start; one that arrives after closing would linger. The host sends
        // everybody's to a new player, the own one included.
        if (LoadoutFrames.PopupOpen && packet.PlayerId != Plugin.Instance.PlayerManager.LocalId)
        {
            LoadoutState.WeaponPicks[packet.PlayerId] = packet.Weapon;
        }
    }

    public static void Ready(LoadoutReadyPacket packet)
    {
        if (!LoadoutFrames.PopupOpen || LevelInteractor.lastActiveLevelInfo == null ||
            LevelInteractor.lastActiveLevelInfo.sceneName != packet.Scene ||
            packet.PlayerId == Plugin.Instance.PlayerManager.LocalId)
        {
            return;
        }

        if (packet.Ready)
        {
            LoadoutState.Ready[packet.PlayerId] = packet.Choice;
        }
        else
        {
            LoadoutState.Ready.Remove(packet.PlayerId);
        }
    }

    public static void Close(LoadoutClosePacket _)
    {
        if (!SceneTransitionManagerPatch.InLevelSelect || UIFrameManager.instance == null)
        {
            return;
        }

        if (LoadoutFrames.IsPopupFrame(UIFrameManager.instance.ActiveFrame))
        {
            LoadoutState.RemoteClosePending = true;
            // Closing can revert the loadout to its on-open snapshot (ResetLoadoutOnCancel); the
            // re-snapshot guard keeps the watcher from broadcasting that revert as a local edit.
            LoadoutState.SuppressNextDiff = true;
            LoadoutFrames.CloseAllPopupFrames();
            if (!LoadoutState.OpenedLocally)
            {
                LoadoutFrames.CloseModePicker();
            }
        }

        LoadoutState.WeaponPicks.Clear();
        LoadoutState.Ready.Clear();
    }

    public static void StateRequest(CSteamID sender, LoadoutStateRequestPacket _)
    {
        if (!LoadoutFrames.PopupOpen || LevelInteractor.lastActiveLevelInfo == null)
        {
            return;
        }

        // A peer that finished joining (or returned to the overworld) while the popup is open missed
        // the original broadcasts — replay the full popup state to just that peer. The host asks too: a client can be
        // back in the level select and open a level before the host is.
        Plugin.Log.LogInfo("Loadout> sending the open window to a player who has just arrived");
        var network = Plugin.Instance.Network;
        var scene = LevelInteractor.lastActiveLevelInfo.sceneName;
        if (network.Server)
        {
            SaveSync.SendSave(scene);
        }

        network.SendSingle(new LoadoutOpenPacket { Scene = scene }, sender);
        if (network.Server)
        {
            network.SendSingle(HostUnlocks.BuildPacket(), sender);
        }

        network.SendSingle(new LoadoutSelectionPacket { Selection = Equip.SharedSelection() }, sender);
        foreach (var ready in LoadoutState.Ready)
        {
            network.SendSingle(
                new LoadoutReadyPacket { PlayerId = ready.Key, Scene = scene, Ready = true, Choice = ready.Value },
                sender);
        }

        foreach (var pick in LoadoutState.WeaponPicks)
        {
            network.SendSingle(new LoadoutWeaponPacket { PlayerId = pick.Key, Weapon = pick.Value }, sender);
        }
    }

    public static void Unlocks(CSteamID sender, HostUnlocksPacket packet)
    {
        if (Plugin.Instance.Network.IsServer(sender) && HostUnlocks.Adopt(packet))
        {
            RebuildOpenGrid();
        }
    }

    // The grid only reads the loadout when it is built. False when it is not on screen.
    private static bool RebuildOpenGrid()
    {
        var helper = LoadoutFrames.PopupOpen ? LoadoutFrames.HelperFor(UIFrameManager.instance.ActiveFrame) : null;
        if (helper == null)
        {
            return false;
        }

        LoadoutFrames.RebuildGrid(helper);
        return true;
    }
}
