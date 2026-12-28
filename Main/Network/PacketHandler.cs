using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Administration;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Network.Sync;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network;

public enum PacketId
{
    // These 3 will always have the same packetid between versions.
    Approval,
    Disconnect,
    PeerSync,
    
    SyncPing,
    SyncPong,
    SyncPingInfo,
    SyncLevelData,
    SyncResource,
    // Not used any more. The numbers of the others must not change.
    SyncPlayer,
    SyncPlayerInput,
    SyncAllyPathfinder,
    SyncEnemyPathfinder,
    SyncPosition,
    SyncHp,
    
    Combined,
    DayNight,
    EnemySpawn,
    DamageFeedback,
    RequestLevel,
    RestartLevel,
    Resign,
    TeleportPlayer,
    WeaponRequest,
    WeaponResponse,
    
    BuildOrUpgrade,
    CancelBuild,
    CommandAdd,
    CommandHoldPosition,
    CommandPlace,
    ConfirmBuild,
    ManualAttack,
    Victory,
    LockTarget,
    BossSpawn,
    LoadoutOpen,
    LoadoutSelection,
    LoadoutWeapon,
    LoadoutClose,
    LoadoutStateRequest,
    HostUnlocks,
    BoostBuilding,
    DeathSpawn,
    TogglePath,
    LoadoutReady,
    Outfit,
    PowerUp,
    Bolt,
    EnemyMove,
}

public static class PacketHandler
{
    public static bool AwaitingConnectionApproval;
    
    internal static readonly Dictionary<PacketId, Action<SteamNetworkingIdentity, BasePacket>> Handlers = new()
    {
        { ApprovalPacket.PacketID, HandleApproval },
        { DisconnectPacket.PacketID, HandleDisconnect },
        { PeerListPacket.PacketID, HandlePeerList },
        
        { BossSpawnPacket.PacketID, HandleBossSpawn },
        { LoadoutOpenPacket.PacketID, HandleLoadoutOpen },
        { LoadoutSelectionPacket.PacketID, HandleLoadoutSelection },
        { LoadoutWeaponPacket.PacketID, HandleLoadoutWeapon },
        { LoadoutClosePacket.PacketID, HandleLoadoutClose },
        { LoadoutReadyPacket.PacketID, HandleLoadoutReady },
        { OutfitPacket.PacketID, HandleOutfit },
        { LoadoutStateRequestPacket.PacketID, HandleLoadoutStateRequest },
        { HostUnlocksPacket.PacketID, HandleHostUnlocks },
        { DamageFeedbackPacket.PacketID, HandleDamageFeedback },
        { DayNightPacket.PacketID, HandleDayNight },
        { EnemySpawnPacket.PacketID, HandleEnemySpawn },
        { DeathSpawnPacket.PacketID, HandleDeathSpawn },
        { BoltPacket.PacketID, HandleBolt },
        { EnemyMovePacket.PacketID, (_, packet) => EnemyMoves.Show((EnemyMovePacket)packet) },
        { LockTargetPacket.PacketID, HandleLockTarget },
        { TeleportPlayerPacket.PacketID, HandlePlayerTeleport },
        { ResignPacket.PacketID, HandleResign },
        { VictoryPacket.PacketID, HandleVictory },

        { BuildOrUpgradePacket.PacketID, HandleBuildOrUpgrade },
        { CancelBuildPacket.PacketID, HandleCancelBuild },
        { CommandAddPacket.PacketID, HandleCommandAdd },
        { CommandPlacePacket.PacketID, HandleCommandPlace },
        { CommandHoldPositionPacket.PacketID, HandleCommandHoldPosition },
        { ConfirmBuildPacket.PacketID, HandleConfirmBuild },
        { BoostBuildingPacket.PacketID, HandleBoostBuilding },
        { TogglePathPacket.PacketID, HandleTogglePath },
        { PowerUpPacket.PacketID, HandlePowerUp },
        { ManualAttackPacket.PacketID, HandleManualAttack },
    };

    public static void HandlePacket(SteamNetworkingIdentity sender, BasePacket packet)
    {
        if (SyncManager.HandlePacket(sender, packet))
        {
            return;
        }
        
        var found = Handlers.TryGetValue(packet.TypeID, out var handler);
        if (found)
        {
            handler(sender, packet);
        }
        else
        {
            Plugin.Log.LogWarningFiltered("PacketHandler", $"No handler for packet {packet.TypeID}.");
        }
    }

    private static void HandlePeerList(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (PeerListPacket)ipacket;

        var self = SteamUser.GetSteamID();
        // The host may go on with the progress of a group that somebody has left.
        var others = (packet.Group.Count > 0 ? packet.Group : packet.Players.Select(p => p.SteamId))
            .Where(id => id != self).ToList();
        if (AwaitingConnectionApproval)
        {
            PartnerProgress.Use(others);
            // Currently we only allow joining a lobby if we are in level select.
            var manager = SceneTransitionManager.instance;
            if (SceneTransitionManagerPatch.InLevelSelect)
            {
                // An invite accepted on the map: it reads beaten levels when it loads, and still shows our own.
                SceneTransitionManagerPatch.Transition(SceneTransitionManagerPatch.CurrentScene, SceneTransitionManagerPatch.CurrentScene);
            }
            else
            {
                if (DlcOwnership.MembersMissingCraaghelm(Plugin.Instance.Network.Lobby).Count > 0)
                {
                    // Where we were last. The host says which map it is right after.
                    manager.SetLastLevelSelectEntered(manager.levelSelectScene);
                }

                manager.TransitionFromNullToLevelSelect();
            }

            UIManager.LobbyListPanel.CloseConnectingDialog();
            UIManager.CloseAllPanels();
            AwaitingConnectionApproval = false;
        }
        else
        {
            PartnerProgress.SwitchWhenPossible(others);
        }
        
        Plugin.Log.LogInfoFiltered("PacketHandler", "Received player list");
        var steamId = SteamUser.GetSteamID();
        // Before any pawn is made: who is the local player decides what a pawn gets.
        Plugin.Instance.PlayerManager.LocalId = packet.Players.FirstOrDefault(p => p.SteamId == steamId).Id;
        foreach (var data in packet.Players)
        {
            var player = Plugin.Instance.PlayerManager.CreateOrGet(data.SteamId, data.Id);
            player.SpawnID = data.SpawnId;
            if (player.Object == null && !Plugin.Instance.PlayerManager.InstantiatePlayer(player, data.Position))
            {
                continue;
            }
            
            player.Controller.enabled = false;
            player.Object.transform.position = data.Position;
            player.Controller.enabled = true;
        }
    }

    private static void HandleDayNight(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (DayNightPacket)ipacket;
        if (LevelLoadQueue.Defer($"the {packet.Timestate}", () => HandleDayNight(sender, ipacket)))
        {
            return;
        }

        if (packet.Timestate == DayNightCycle.Instance.CurrentTimestate)
        {
            return;
        }
        
        // Alone there may be no Steam to ask who we are.
        if (Plugin.Instance.Network.Online && Plugin.Instance.Network.Server && sender.GetSteamID() != Network.SteamId)
        {
            Plugin.Instance.Network.Send(packet);
        }
        
        if (packet.Timestate == DayNightCycle.Timestate.Night)
        {
            // Nobody asked before an automatic night: close an upgrade choice that is still open, like vanilla.
            var choices = ChoiceManager.instance;
            if (DayNightCycle.Instance.AutomatedDaytime && choices != null && choices.ChoiceCoroutineRunning &&
                choices.ChoiceCoroutineWaiting)
            {
                choices.CancelChoice();
                UIFrameManager.instance.CloseAllFrames();
            }

            NightCallPatch.TriggerNightFall();
        }
        else
        {
            if (!packet.TimedOut && TagManager.instance != null && EnemySpawner.instance != null)
            {
                EnemySpawner.instance.StopSpawnAfterWaveAndReset();
                foreach (var enemy in Identifier.GetGameObjects(IdentifierType.Enemy))
                {
                    // A boss/minion that already died can linger in the Enemy identifier list as a
                    // destroyed (Unity fake-null) GameObject, or an enemy may have no Hp. Calling
                    // GetComponent on a destroyed object — or TakeDamage on a null Hp — throws, and
                    // that NRE escapes the whole handler so the day-transition coroutine below never
                    // starts: the host then re-sends DayNightPacket.Day every frame (observed after
                    // defeating a boss). Skip the dead/invalid entries.
                    if (enemy == null)
                    {
                        continue;
                    }

                    var hp = enemy.GetComponent<Hp>();
                    if (hp == null)
                    {
                        continue;
                    }

                    HpPatch.WithHealthChangesAllowed(() => hp.TakeDamage(9999, null, true));
                }
            }
            
            Traverse.Create(DayNightCycle.Instance).Field<float>("currentNightLength").Value = packet.NightLength;
            if (EnemySpawner.instance != null)
            {
                Traverse.Create(EnemySpawner.instance).Field<float>("lastSpawnPeriodDuration").Value = packet.SpawnPeriod;
            }

            var switchToDayCoroutine = Traverse.Create(DayNightCycle.Instance).Method("SwitchToDayCoroutine");
            DayNightCycle.Instance.StartCoroutine(switchToDayCoroutine.GetValue<IEnumerator>());
        }
    }

    // The host's own spawns are never held back: its spawner counts them as they are handled.
    private static bool WaitsForLevel(string what, System.Action apply) =>
        !Plugin.Instance.Network.Server && LevelLoadQueue.Defer(what, apply);

    private static void HandleDeathSpawn(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!WaitsForLevel("a death spawn", () => HandleDeathSpawn(sender, ipacket)))
        {
            DeathSpawnPatch.Handle((DeathSpawnPacket)ipacket);
        }
    }

    private static void HandleBolt(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (BoltPacket)ipacket;
        if (packet.GhostQueen)
        {
            GhostQueenBoltPatch.Show(packet.Position);
        }
        else
        {
            TemplePatch.Show(packet.Position);
        }
    }

    // Requests from the clients, and the host's answers.
    private static void HandleBoostBuilding(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!LevelLoadQueue.Defer("a building boost", () => HandleBoostBuilding(sender, ipacket)))
        {
            BuildingBoostPatch.Handle(sender.GetSteamID(), (BoostBuildingPacket)ipacket);
        }
    }

    private static void HandleTogglePath(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!LevelLoadQueue.Defer("a bridge", () => HandleTogglePath(sender, ipacket)))
        {
            CutOpenPathPatch.Handle(sender.GetSteamID(), (TogglePathPacket)ipacket);
        }
    }

    private static void HandlePowerUp(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!LevelLoadQueue.Defer("a power up", () => HandlePowerUp(sender, ipacket)))
        {
            PowerUpPatch.Handle((PowerUpPacket)ipacket);
        }
    }

    private static void HandleEnemySpawn(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (EnemySpawnPacket)ipacket;
        if (WaitsForLevel($"enemy {packet.Id}", () => HandleEnemySpawn(sender, ipacket)))
        {
            return;
        }

        EnemySpawnerPatch.SpawnEnemy(packet.Wave, packet.Spawn, packet.Position, packet.Id, packet.Coins, packet.Elite);
    }

    private static void HandleBossSpawn(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (BossSpawnPacket)ipacket;
        if (WaitsForLevel($"boss enemy {packet.Id}", () => HandleBossSpawn(sender, ipacket)))
        {
            return;
        }

        var spawn = BossSpawnRegistry.Resolve(packet.SpawnRef);
        if (spawn == null)
        {
            Plugin.Log.LogWarningFiltered("PacketHandler", $"No boss spawn registered for ref {packet.SpawnRef}");
            return;
        }

        var stage2 = BossSpawnRegistry.DeathStage(spawn);
        if (stage2 != null)
        {
            FinalBossDragonPatch.ActivateStage2(stage2, packet.Position);
        }

        // Spawns the minion with its authoritative Identifier id and advances the Spawn's
        // spawnedUnits/finished bookkeeping so the boss' wave loop terminates on this peer too.
        EnemySpawnerPatch.SpawnEnemy(spawn, packet.DifficultyMulti, packet.Position, packet.Id, packet.Coins, packet.Elite);
    }

    // Regular levels sit on LevelInteractors; bonus modes are listed by a map's BonusLevelInteractor and reached
    // through its mode picker, which then opens the same level-select frame.
    private static IEnumerable<(LevelInfo info, bool canBePlayed, BonusLevelInteractor bonus)> OpenableLevels(
        LevelInteractor[] interactors)
    {
        foreach (var interactor in interactors)
        {
            if (interactor != null && interactor.levelInfo != null)
            {
                yield return (interactor.levelInfo, interactor.CanBePlayed, null);
            }
        }

        foreach (var bonus in UnityEngine.Object.FindObjectsOfType<BonusLevelInteractor>(true))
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

    private static void HandleLoadoutOpen(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (LoadoutOpenPacket)ipacket;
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
            Plugin.Instance.Network.Send(BuildHostUnlocksPacket());
        }

        // Find the interactors by scanning the scene rather than via LevelSelectManager.instance.
        // On a client that joined through the mod's networked transition that singleton is NULL (its
        // Awake never ran), which silently broke remote auto-open for the whole life of the feature —
        // the old `LevelSelectManager.instance == null` guard bailed on the first line of every
        // received open. The interactors themselves are present and functional (manual open works),
        // so FindObjectsOfType resolves them on both host and client.
        var interactors = UnityEngine.Object.FindObjectsOfType<LevelInteractor>(true);
        Plugin.Log.LogInfo($"[LoadoutDiag] open rx scene={packet.Scene} interactors={interactors.Length}");
        foreach (var (info, canBePlayed, bonus) in OpenableLevels(interactors))
        {
            if (info.sceneName != packet.Scene)
            {
                continue;
            }

            if (!canBePlayed)
            {
                // Vanilla InteractionBegin refuses locked levels; progress can differ per machine.
                Plugin.Log.LogInfo($"LoadoutOpen for locked level '{packet.Scene}', ignoring");
                RefuseOpen();
                return;
            }

            var ui = UIFrameManager.instance;
            if (LoadoutFrames.IsPopupFrame(ui.ActiveFrame))
            {
                if (LevelInteractor.lastActiveLevelInfo == info)
                {
                    // Already open on the same level (simultaneous open). No UI edge will occur, so the
                    // pending flags must NOT be set — they would leak and misclassify the next genuine
                    // local open as remote.
                    return;
                }

                // Open on a DIFFERENT level (possible with mixed progression, not just a race):
                // rebuild for the arbitrated level. Close the whole family so the reopen genuinely
                // re-shows the level-select frame (CloseActiveFrame alone pops grid->level-select and
                // ForceOpenLevelSelect would early-return, leaving the old level's title/buttons).
                // The close+reopen completes inside this call — no UI edge — so set only
                // SuppressNextDiff (the reopen's OnShow can mutate the selection).
                SelectLevel(info, bonus);
                LoadoutState.Ready.Clear();
                LoadoutState.SuppressNextDiff = true;
                LoadoutFrames.CloseAllPopupFrames();
                OpenLevelSelectKeepingWeapon();
                OpenRemoteLoadoutGrid();
                if (Plugin.Instance.Network.Server)
                {
                    // The relay excludes the original sender, so when two machines opened different
                    // levels their Open packets cross and they end up swapped. A fresh host-origin
                    // packet reaches everyone (same-level receivers no-op), converging on the host's
                    // adopted level.
                    Plugin.Instance.Network.Send(new LoadoutOpenPacket { Scene = packet.Scene });
                }
                return;
            }

            // Replicate vanilla LevelInteractor.InteractionBegin for this level. A bonus mode goes through its mode
            // picker first, as BonusLevelInteractor.InteractionBegin does, so Back returns to the picker.
            LoadoutState.RemoteOpenPending = true;
            SelectLevel(info, bonus);
            if (bonus != null)
            {
                UIFrameManager.TryOpenBonusLevelSelect();
            }
            OpenLevelSelectKeepingWeapon();
            if (!LoadoutFrames.PopupOpen)
            {
                // The frame didn't actually open (unexpected active frame) — don't leak the flag.
                LoadoutState.RemoteOpenPending = false;
                return;
            }

            OpenRemoteLoadoutGrid();
            return;
        }

        Plugin.Log.LogInfo($"LoadoutOpen for unknown level '{packet.Scene}', ignoring");
        RefuseOpen();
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

    private static void HandleLoadoutSelection(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (LoadoutSelectionPacket)ipacket;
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

        var current = CaptureNonWeaponSelection();
        if (current.SequenceEqual(packet.Selection.OrderBy(e => e)))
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
        var active = UIFrameManager.instance != null ? UIFrameManager.instance.ActiveFrame : null;
        var helper = LoadoutFrames.HelperFor(active);
        if (helper != null)
        {
            LoadoutFrames.RebuildGrid(helper);
            var applied = CaptureNonWeaponSelection();
            requested.Sort();
            if (!applied.SequenceEqual(requested))
            {
                LoadoutState.SuppressNextDiff = false;
            }
        }
    }

    // The non-weapon part of CurrentlyEquipped, sorted (mirrors the LoadoutWatcher's Capture filter).
    private static List<Equipment> CaptureNonWeaponSelection()
    {
        var selection = new List<Equipment>();
        foreach (var item in PerkManager.instance.CurrentlyEquipped)
        {
            var equipment = Equip.Convert(item.name);
            if (equipment != Equipment.Invalid && !Equip.Weapons.Contains(equipment))
            {
                selection.Add(equipment);
            }
        }

        selection.Sort();
        return selection;
    }

    private static void HandleLoadoutWeapon(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (LoadoutWeaponPacket)ipacket;
        if (!LoadoutFrames.PopupOpen)
        {
            // A pick means "has the popup open" to the level start; one that arrives after closing would linger.
            return;
        }

        if (packet.PlayerId == Plugin.Instance.PlayerManager.LocalId)
        {
            // Defensive: the relay excludes the sender, so this only fires via handleLocal sends or a
            // spoofed PlayerId — the local pick is already authoritative in WeaponPicks.
            return;
        }

        LoadoutState.WeaponPicks[packet.PlayerId] = packet.Weapon;
    }

    private static void HandleOutfit(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (OutfitPacket)ipacket;
        var player = Plugin.Instance.PlayerManager.Get(packet.PlayerId);
        if (player != null)
        {
            // OutfitSync puts it on.
            player.Outfit = packet;
        }
    }

    private static void HandleLoadoutReady(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (LoadoutReadyPacket)ipacket;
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

    private static void HandleLoadoutStateRequest(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!LoadoutFrames.PopupOpen || LevelInteractor.lastActiveLevelInfo == null)
        {
            return;
        }

        // A peer that finished joining (or returned to the overworld) while the popup is open missed
        // the original broadcasts — replay the full popup state to just that peer. The host asks too: a client can be
        // back in the level select and open a level before the host is.
        Plugin.Log.LogInfo("[LoadoutDiag] replaying loadout state to a late peer");
        var network = Plugin.Instance.Network;
        var scene = LevelInteractor.lastActiveLevelInfo.sceneName;
        if (network.Server)
        {
            SaveSync.SendSave(scene);
        }

        network.SendSingle(new LoadoutOpenPacket { Scene = scene }, sender);
        if (network.Server)
        {
            network.SendSingle(BuildHostUnlocksPacket(), sender);
        }

        network.SendSingle(new LoadoutSelectionPacket { Selection = CaptureNonWeaponSelection() }, sender);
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

    internal static HostUnlocksPacket BuildHostUnlocksPacket()
    {
        var packet = new HostUnlocksPacket();
        if (PerkManager.instance == null)
        {
            return packet;
        }

        foreach (var equippable in PerkManager.instance.allEquippables)
        {
            var equipment = Equip.Convert(equippable.name);
            if (equipment == Equipment.Invalid)
            {
                continue;
            }

            if (UnlockedIn(equippable, Equippable.ContentPack.BaseGame))
            {
                packet.Unlocks.Add(equipment);
            }

            if (UnlockedIn(equippable, Equippable.ContentPack.DLC_Craaghelm))
            {
                packet.CraaghelmUnlocks.Add(equipment);
            }
        }

        return packet;
    }

    private static bool UnlockedIn(Equippable equippable, Equippable.ContentPack pack)
    {
        try
        {
            return equippable.IsUnlockedInContentPack(pack);
        }
        catch (System.Exception)
        {
            // A required level the host's install does not have (no DLC).
            return false;
        }
    }

    private static void HandleHostUnlocks(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!Plugin.Instance.Network.IsServer(sender.GetSteamID()))
        {
            return;
        }

        var packet = (HostUnlocksPacket)ipacket;
        if (HostUnlocks.Session.SetEquals(packet.Unlocks.Where(e => e != Equipment.Invalid)) &&
            HostUnlocks.CraaghelmSession.SetEquals(packet.CraaghelmUnlocks.Where(e => e != Equipment.Invalid)))
        {
            return;
        }

        HostUnlocks.Reset();
        foreach (var equipment in packet.Unlocks)
        {
            if (equipment != Equipment.Invalid)
            {
                HostUnlocks.Session.Add(equipment);
            }
        }

        foreach (var equipment in packet.CraaghelmUnlocks)
        {
            if (equipment != Equipment.Invalid)
            {
                HostUnlocks.CraaghelmSession.Add(equipment);
            }
        }

        if (LoadoutFrames.PopupOpen && UIFrameManager.instance != null)
        {
            var helper = LoadoutFrames.HelperFor(UIFrameManager.instance.ActiveFrame);
            if (helper != null)
            {
                LoadoutFrames.RebuildGrid(helper);
            }
        }
    }

    private static void HandleLoadoutClose(SteamNetworkingIdentity sender, BasePacket ipacket)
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

    private static void HandlePlayerTeleport(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (TeleportPlayerPacket)ipacket;
        var player = Plugin.Instance.PlayerManager.Get(packet.PlayerId);
        if (player?.Object == null)
        {
            return;
        }
        
        player.Controller.enabled = false;
        player.Object.transform.position = packet.Position;
        player.Controller.enabled = true;
    }

    private static bool MatchIsOver =>
        LocalGamestate.Instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat;

    private static void HandleResign(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        try
        {
            if (MatchIsOver)
            {
                return;
            }

            Plugin.Log.LogDebug("Resign");
            UIFrameManager.instance.CloseAllFrames();
            LocalGamestate.Instance.SetState(LocalGamestate.State.AfterMatchDefeat, false, true);
        }
        catch
        {
            Plugin.Log.LogError("InGameResignUIHelper: Bro we can not resign here.");
        }
    }

    private static void HandleVictory(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        // Host-authoritative victory. The server auto-rebroadcasts this (ShouldPropagate) just like ResignPacket, so
        // we must NOT re-Send here. SetState early-returns if already in a post-match state, so it's idempotent with
        // the vanilla SwitchToDayCoroutine trigger and with the host's own loopback copy.
        try
        {
            if (MatchIsOver)
            {
                // Usually already won by its own sunrise, or lost during it. The end screen must stay open.
                return;
            }

            Plugin.Log.LogInfo("Victory, announced by the host");
            UIFrameManager.instance.CloseAllFrames();
            LocalGamestate.Instance.SetState(LocalGamestate.State.AfterMatchVictory);
        }
        catch
        {
            Plugin.Log.LogError("Could not transition to victory state.");
        }
    }

    private static void HandleCommandAdd(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (CommandAddPacket)ipacket;
        var player = Plugin.Instance.PlayerManager.Get(packet.Player);
        if (player?.Object == null)
        {
            return;
        }
        
        var command = player.Object.GetComponent<CommandUnits>();
        foreach (var unit in packet.Units)
        {
            var component = unit.Get()?.GetComponent<PathfindMovementPlayerunit>();
            if (component != null)
            {
                CommandUnitsPatch.AddUnit(command, component);
            }
        }
    }

    private static void HandleCommandPlace(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (CommandPlacePacket)ipacket;
        var player = Plugin.Instance.PlayerManager.Get(packet.Player);
        if (player?.Object == null)
        {
            return;
        }
        
        var command = player.Object.GetComponent<CommandUnits>();
        CommandUnitsPatch.EmitWaypoint(command, packet.Units.Count > 0);
        if (player.Data != null)
        {
            player.Data.CommandUnitsToggledOn = false;
        }

        foreach (var unit in packet.Units)
        {
            var component = unit.Unit.Get()?.GetComponent<PathfindMovementPlayerunit>();
            if (component != null)
            {
                CommandUnitsPatch.PlaceUnit(command, component, unit.Home);
            }
        }
    }

    private static void HandleCommandHoldPosition(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (CommandHoldPositionPacket)ipacket;
        var player = Plugin.Instance.PlayerManager.Get(packet.Player);
        if (player?.Object == null)
        {
            return;
        }
        
        var command = player.Object.GetComponent<CommandUnits>();
        if (packet.Units.Count > 0)
        {
            CommandUnitsPatch.PlayHoldSound(command);
        }
        
        foreach (var unit in packet.Units)
        {
            var component = unit.Unit.Get()?.GetComponent<PathfindMovementPlayerunit>();
            if (component != null)
            {
                CommandUnitsPatch.HoldPosition(component, unit.Home);
            }
        }
    }

    private const float SameUse = 0.5f;

    private static void HandleManualAttack(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (ManualAttackPacket)ipacket;
        var player = Plugin.Instance.PlayerManager.Get(packet.Player)?.Object;
        if (player == null)
        {
            return;
        }
        
        var attack = player.GetComponent<PlayerInteraction>().ManualAttack;
        if (attack == null)
        {
            Plugin.Log.LogWarning($"ManualAttack missing on player {packet.Player}, ability not replayed");
            return;
        }

        if (packet.Player != Plugin.Instance.PlayerManager.LocalId)
        {
            // Every machine counts the cooldowns of all players, and they drift apart: how long some take depends on the
            // target's health, or on one press more. The host then ignored a client whose ability was ready.
            var data = player.GetComponent<PlayerNetworkData>();
            if (packet.Cooldown <= 0f && attack.Cooldown > 0f && Time.time - data.AbilityUsedAt < SameUse)
            {
                // On its own machine nothing was in range for the last press. Here it was, so it has hit already.
                return;
            }

            data.AbilityUsedAt = Time.time;
            attack.Cooldown = packet.Cooldown;
        }

        attack.TryToAttack();
    }

    private static void HandleLockTarget(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (LockTargetPacket)ipacket;
        if (packet.PlayerId == Plugin.Instance.PlayerManager.LocalId)
        {
            // Our own lock state is authoritative locally; ignore the echo.
            return;
        }

        var player = Plugin.Instance.PlayerManager.Get(packet.PlayerId)?.Object;
        if (player == null)
        {
            return;
        }

        var interaction = player.GetComponent<PlayerInteraction>();
        var attack = packet.Automatic ? interaction.AutoAttack : interaction.ManualAttack;
        if (attack == null)
        {
            return;
        }

        var target = packet.Target.Get()?.GetComponent<TaggedObject>();
        var traverse = Traverse.Create(attack);
        traverse.Field<TaggedObject>("preferredTarget").Value = target;
        traverse.Field<bool>("preferredTargetPreviouslySet").Value = target != null;
    }

    private static void HandleApproval(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (ApprovalPacket)ipacket;
        Plugin.Log.LogInfoFiltered("PacketHandler", $"Handling approval of {sender.GetSteamID64()}");
        if (!packet.SameVersion)
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"{sender.GetSteamID64()} has wrong version");
            Plugin.Instance.Network.KickPeer(sender.GetSteamID(), DisconnectPacket.Reason.WrongVersion);
        }
        else if (Plugin.Instance.Network.Authenticate(packet.Password))
        {
            if (!SceneTransitionManagerPatch.InLevelSelect || SceneTransitionManager.instance.SceneTransitionIsRunning)
            {
                // Pawns only exist once the level select has loaded. The player asks again every two seconds.
                return;
            }

            Plugin.Log.LogInfoFiltered("PacketHandler", $"{sender.GetSteamID64()} Authenticated");
            Plugin.Instance.Network.AddPlayer(sender.GetSteamID());
        }
        else
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"Authentication of {sender.GetSteamID64()} failed");
            Plugin.Instance.Network.KickPeer(sender.GetSteamID(), DisconnectPacket.Reason.WrongPassword);
        }
    }

    private static void HandleDisconnect(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (DisconnectPacket)ipacket;
        AwaitingConnectionApproval = false;
        Plugin.Log.LogInfoFiltered("PacketHandler", $"Disconnected with reason {packet.DisconnectReason}");
        var message = packet.DisconnectReason switch
        {
            DisconnectPacket.Reason.Kicked => "You were kicked!",
            DisconnectPacket.Reason.WrongPassword => "You gave the wrong password.",
            DisconnectPacket.Reason.WrongVersion => "Different multiplayer mod version.",
            _ => "Unknown"
        };
            
        UIManager.LobbyListPanel.CloseConnectingDialog();
        UIManager.CreateMessageDialog("Disconnected", message);
        if (!Plugin.Instance.Network.Server)
        {
            // Leave the lobby and get an own pawn back; otherwise we stay a client without a host.
            Plugin.Instance.Network.Local();
        }
    }

    private static void HandleBuildOrUpgrade(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        if (!Plugin.Instance.Network.Server)
        {
            return;
        }

        if (LevelLoadQueue.Defer("a build request", () => HandleBuildOrUpgrade(sender, ipacket)))
        {
            return;
        }
        
        var packet = (BuildOrUpgradePacket)ipacket;
        var buyer = Plugin.Instance.PlayerManager.Get(sender.GetSteamID());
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

    private static void HandleCancelBuild(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (CancelBuildPacket)ipacket;
        Plugin.Log.LogInfoFiltered("PacketHandler", $"Local build of {packet.BuildingId} cancelled");
        BuildSlotPatch.CancelBuild(packet.BuildingId);
        GlobalData.LocalBalanceDelta = 0;
        GlobalData.LocalEnergyCoreDelta = 0;
    }

    private static void HandleConfirmBuild(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (ConfirmBuildPacket)ipacket;
        if (LevelLoadQueue.Defer($"building {packet.BuildingId}:{packet.Level}", () => HandleConfirmBuild(sender, ipacket)))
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

    private static void HandleDamageFeedback(SteamNetworkingIdentity sender, BasePacket ipacket)
    {
        var packet = (DamageFeedbackPacket)ipacket;
        var target = packet.Target.Get();
        if (target == null)
        {
            return;
        }

        var hp = target.GetComponent<Hp>();
        if (hp != null)
        {
            hp.OnReceiveDamage?.Invoke(packet.CausedByPlayer);
        }
    }
}