using System.Collections.Generic;
using System.Linq;
using Steamworks;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using UnityEngine;

namespace ThronefallMP.Components;

// Drives the shared loadout popup: detects open/close edges by polling LoadoutFrames.PopupOpen,
// diff-watches PerkManager.CurrentlyEquipped for selection changes, broadcasts the loadout packets,
// and renders the weapon-pick status strip. Attached to the Plugin GameObject (always alive).
public class LoadoutWatcher : MonoBehaviour
{
    private bool _open;
    private bool _ready;
    private int _lastPlayerCount;
    private List<Equipment> _selectionSnapshot = new();
    private Equipment _weaponSnapshot = Equipment.Invalid;
    private float _diagHeartbeat;
    private float _absentTimer;

    // How long everyone else waits for a player whose popup isn't open (still loading, or their game cannot show the
    // level) before the level starts anyway. That player is asked for a weapon by dialog.
    private const float AbsentPlayerTimeout = 10f;
    private bool _lastOnline;
    private bool _lastInLevelSelect;
    private bool _lastPopupOpen;

    private void Update()
    {
        var network = Plugin.Instance.Network;
        var inLevelSelect = SceneTransitionManagerPatch.InLevelSelect;
        var online = network.Online;

        // Heartbeat + state-transition logging to disambiguate "no diag lines" cases.
        var popupOpen = LoadoutFrames.PopupOpen;
        if (online != _lastOnline || inLevelSelect != _lastInLevelSelect || popupOpen != _lastPopupOpen)
        {
            _lastOnline = online;
            _lastInLevelSelect = inLevelSelect;
            _lastPopupOpen = popupOpen;
            Plugin.Log.LogInfo($"[LoadoutDiag] state online={online} inLevelSelect={inLevelSelect} " +
                $"popupOpen={popupOpen} _open={_open} {LoadoutFrames.DebugState()}");
        }

        if (online || inLevelSelect)
        {
            _diagHeartbeat += Time.deltaTime;
            if (_diagHeartbeat >= 5f)
            {
                _diagHeartbeat = 0f;
                Plugin.Log.LogInfo($"[LoadoutDiag] heartbeat online={online} inLevelSelect={inLevelSelect} " +
                    $"popupOpen={popupOpen} _open={_open} server={network.Server} {LoadoutFrames.DebugState()}");
            }
        }
        else
        {
            _diagHeartbeat = 0f;
        }

        if (!network.Online || !SceneTransitionManagerPatch.InLevelSelect)
        {
            _ready = false;
            if (_open)
            {
                // Scene changed / went offline while the popup was open; clean up silently.
                _open = false;
                LoadoutStatusStrip.Hide();
            }

            // Also when it was opened and the level started within one frame: a leftover RemoteOpenPending would make
            // the next popup opened here look like somebody else's, and nobody else would see it.
            LoadoutState.Reset();
            return;
        }

        if (SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            // InLevelSelect is already true while the level select still loads.
            _ready = false;
        }
        else if (!_ready)
        {
            _ready = true;
            // Loadout packets are dropped while this machine loads, so the natural "open the popup while the friend's
            // screen is still fading in" flow loses the one-and-only open broadcast. Now that this machine can actually
            // show the popup, ask for a replay in case one is open.
            Plugin.Log.LogInfo("[LoadoutDiag] ready, requesting loadout state");
            network.Send(new LoadoutStateRequestPacket());
        }

        var open = LoadoutFrames.PopupOpen;
        if (open && (!_open || LoadoutState.RemoteOpenPending))
        {
            // With the flag set while already open: closed and opened again by packets of the same frame.
            OnOpened(network);
        }
        else if (!open && _open)
        {
            OnClosed(network);
        }
        _open = open;
        if (network.Server && LoadoutState.OpenRefused)
        {
            LoadoutState.OpenRefused = false;
            network.Send(new LoadoutClosePacket());
            if (open)
            {
                // That closed our own popup's copies as well. Opening those again would lose who chose a new run.
                LoadoutFrames.CloseAllPopupFrames();
                return;
            }
        }

        if (!open)
        {
            // Opened and closed by packets of the same frame: there was no edge to use these up.
            LoadoutState.RemoteOpenPending = false;
            LoadoutState.RemoteClosePending = false;
            return;
        }

        // Late join while the popup is open: the host re-broadcasts the full loadout context so the
        // new player's popup opens and converges.
        var playerCount = Plugin.Instance.PlayerManager.GetAllPlayers().Count();
        if (network.Server && _lastPlayerCount > 0 && playerCount > _lastPlayerCount)
        {
            BroadcastEverything(network);
        }
        _lastPlayerCount = playerCount;

        var active = UIFrameManager.instance.ActiveFrame;
        if (LoadoutState.Ready.TryGetValue(Plugin.Instance.PlayerManager.LocalId, out var choice) &&
            (choice == LoadoutState.RunChoice.Continue
                ? !LoadoutFrames.IsLevelSelectFrame(active)
                : LoadoutFrames.HelperFor(active) == null))
        {
            // Went back from the screen the button was on.
            SetLocalReady(false);
        }

        if (network.Server && EveryoneReady())
        {
            StartLevel();
            return;
        }

        // A local weapon click must never be absorbed by the selection-suppress below — remote
        // selections never touch weapon entries, so the weapon diff always runs.
        var (selection, weapon) = Capture();
        if (weapon != _weaponSnapshot)
        {
            _weaponSnapshot = weapon;
            LoadoutState.WeaponPicks[Plugin.Instance.PlayerManager.LocalId] = weapon;
            network.Send(new LoadoutWeaponPacket
            {
                PlayerId = Plugin.Instance.PlayerManager.LocalId,
                Weapon = weapon
            });
        }

        if (LoadoutState.SuppressNextDiff)
        {
            // A remote selection was just applied; re-snapshot without treating it as a local edit.
            _selectionSnapshot = selection;
            LoadoutState.SuppressNextDiff = false;
            UpdateStrip();
            return;
        }

        if (!selection.SequenceEqual(_selectionSnapshot))
        {
            _selectionSnapshot = selection;
            network.Send(new LoadoutSelectionPacket { Selection = new List<Equipment>(selection) });
        }
        else if (network.Server && LoadoutState.TakeSelectionConfirmation())
        {
            BroadcastSelection(network);
        }

        UpdateStrip();
    }

    private void OnOpened(Network.Network network)
    {
        CaptureSnapshot();
        _lastPlayerCount = Plugin.Instance.PlayerManager.GetAllPlayers().Count();
        LoadoutState.WeaponPicks[Plugin.Instance.PlayerManager.LocalId] = _weaponSnapshot;

        var remote = LoadoutState.RemoteOpenPending;
        LoadoutState.OpenedLocally = !remote;
        // Only the player who presses the button gets this from the game. The popup's levels are all classic ones.
        LocalGamestate.SelectedGameMode = LocalGamestate.GameMode.Classic;
        // Consume BOTH pendings: a remote open+close handled in the same packet pump produces no UI
        // edge, and a leaked flag would misclassify this (or a later) edge.
        LoadoutState.RemoteOpenPending = false;
        LoadoutState.RemoteClosePending = false;
        Plugin.Log.LogInfo($"[LoadoutDiag] open edge remote={remote} level=" +
            (LevelInteractor.lastActiveLevelInfo != null ? LevelInteractor.lastActiveLevelInfo.sceneName : "null"));
        if (remote)
        {
            // Opened because another player opened it: publish only our own weapon pick; the opener's
            // selection broadcast is authoritative for the shared perks/mutators.
            BroadcastWeapon(network);
        }
        else
        {
            // We initiated: tell everyone to open, and publish the full initial state.
            BroadcastOpen(network);
            BroadcastSelection(network);
            BroadcastWeapon(network);
        }

        LoadoutStatusStrip.Show();
        UpdateStrip();
    }

    // Called by the Play and Continue buttons (LevelStartGatePatch).
    public static void SetLocalReady(bool ready, LoadoutState.RunChoice choice = LoadoutState.RunChoice.None)
    {
        var id = Plugin.Instance.PlayerManager.LocalId;
        if (ready)
        {
            LoadoutState.Ready[id] = choice;
        }
        else
        {
            LoadoutState.Ready.Remove(id);
        }

        Plugin.Instance.Network.Send(new LoadoutReadyPacket
        {
            PlayerId = id,
            Scene = LevelInteractor.lastActiveLevelInfo.sceneName,
            Ready = ready,
            Choice = choice
        });
    }

    private bool EveryoneReady()
    {
        var absent = false;
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            if (LoadoutState.Ready.ContainsKey(player.Id))
            {
                continue;
            }

            if (player.Id == Plugin.Instance.PlayerManager.LocalId || LoadoutState.WeaponPicks.ContainsKey(player.Id))
            {
                _absentTimer = 0f;
                return false;
            }

            absent = true;
        }

        _absentTimer = absent ? _absentTimer + Time.unscaledDeltaTime : 0f;
        return !absent || _absentTimer >= AbsentPlayerTimeout;
    }

    // Only the host starts the level, so two players pressing Play together start it once, with one loadout.
    private void StartLevel()
    {
        _absentTimer = 0f;
        var info = LevelInteractor.lastActiveLevelInfo;
        var scene = info.sceneName;
        var newRun = LoadoutState.NewRunChosen;
        LoadoutState.Ready.Clear();
        if (DlcOwnership.BlockTransition(scene))
        {
            // Closes it for everyone, so nobody keeps waiting.
            LoadoutFrames.CloseAllPopupFrames();
            return;
        }

        if (!newRun)
        {
            // Continue, or nobody was asked (the player who opened the level left, or two levels were opened at once).
            // A saved run goes on with the perks it was played with, whatever was clicked in the grid meanwhile. The
            // weapon is this player's own choice.
            var chosen = new List<Equippable>(PerkManager.instance.CurrentlyEquipped);
            var weapon = Equip.LocalWeapon;
            MatchSaveLoadHandler.TryLoadRun(scene);
            var save = MatchSaveLoadHandler.CurrentSave;
            if (save != null && !save.runComplete && !info.ignoreSaves)
            {
                Equip.LocalWeapon = weapon;
            }
            else
            {
                newRun = true;
                PerkManager.instance.CurrentlyEquipped.Clear();
                PerkManager.instance.CurrentlyEquipped.AddRange(chosen);
            }
        }

        Plugin.Log.LogInfo($"[LoadoutDiag] everyone is ready, {(newRun ? "starting" : "continuing")} {scene}");
        MatchSaveLoadHandler.OverwriteCurrentSave = newRun;
        SceneTransitionManager.instance.TransitionFromLevelSelectToLevel(scene);
    }

    // ESC semantics: a local ESC from the grid only pops back to the level-select frame — no close edge, no packet.
    private void OnClosed(Network.Network network)
    {
        var remote = LoadoutState.RemoteClosePending;
        LoadoutState.RemoteClosePending = false;
        LoadoutState.RemoteOpenPending = false;
        Plugin.Log.LogInfo($"[LoadoutDiag] close edge remote={remote}");
        if (!remote)
        {
            network.Send(new LoadoutClosePacket());
        }

        LoadoutStatusStrip.Hide();
        LoadoutState.WeaponPicks.Clear();
        LoadoutState.Ready.Clear();
        // The close path never reaches the suppress block, so a flag set by HandleLoadoutClose would
        // otherwise leak into the next open.
        LoadoutState.SuppressNextDiff = false;
    }

    private void BroadcastOpen(Network.Network network)
    {
        var info = LevelInteractor.lastActiveLevelInfo;
        if (info != null)
        {
            if (network.Server)
            {
                SaveSync.SendSave(info.sceneName);
                // The join-time list goes stale as the host unlocks more during the session.
                network.Send(PacketHandler.BuildHostUnlocksPacket());
            }

            network.Send(new LoadoutOpenPacket { Scene = info.sceneName });
        }
    }

    private void BroadcastEverything(Network.Network network)
    {
        BroadcastOpen(network);
        BroadcastSelection(network);
        // The packet carries PlayerId, so the host can speak for everyone — re-send every known
        // pick, not just its own, or the joiner's strip misses the other clients' weapons.
        foreach (var pick in LoadoutState.WeaponPicks)
        {
            network.Send(new LoadoutWeaponPacket { PlayerId = pick.Key, Weapon = pick.Value });
        }
    }

    private void BroadcastSelection(Network.Network network)
    {
        network.Send(new LoadoutSelectionPacket { Selection = new List<Equipment>(_selectionSnapshot) });
    }

    private void BroadcastWeapon(Network.Network network)
    {
        network.Send(new LoadoutWeaponPacket
        {
            PlayerId = Plugin.Instance.PlayerManager.LocalId,
            Weapon = _weaponSnapshot
        });
    }

    // Snapshot = (sorted non-weapon Equipment list, the single local weapon or Invalid).
    private (List<Equipment> selection, Equipment weapon) Capture()
    {
        var selection = new List<Equipment>();
        var weapon = Equipment.Invalid;
        if (PerkManager.instance != null)
        {
            foreach (var item in PerkManager.instance.CurrentlyEquipped)
            {
                var equipment = Equip.Convert(item.name);
                if (equipment == Equipment.Invalid)
                {
                    continue;
                }

                if (Equip.Weapons.Contains(equipment))
                {
                    weapon = equipment;
                }
                else
                {
                    selection.Add(equipment);
                }
            }
        }

        selection.Sort();
        return (selection, weapon);
    }

    private void CaptureSnapshot()
    {
        (_selectionSnapshot, _weaponSnapshot) = Capture();
    }

    private void UpdateStrip()
    {
        var parts = new List<string>();
        var choosing = new List<string>();
        var localId = Plugin.Instance.PlayerManager.LocalId;
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            var name = SteamFriends.GetFriendPersonaName(player.SteamID);
            LoadoutState.WeaponPicks.TryGetValue(player.Id, out var pick);
            var weaponName = "—";
            if (pick != Equipment.Invalid)
            {
                var equippable = Equip.Convert(pick);
                weaponName = equippable != null ? equippable.displayName : pick.ToString();
            }

            var ready = LoadoutState.Ready.ContainsKey(player.Id);
            parts.Add($"{name}: {weaponName}{(ready ? " (ready)" : "")}");
            if (!ready && player.Id != localId)
            {
                choosing.Add(name);
            }
        }

        string hint;
        if (!LoadoutState.Ready.ContainsKey(localId))
        {
            hint = LoadoutState.Ready.Count > 0
                ? "The others are waiting for you. Pick your weapon, then press Play."
                : "The level starts when everyone has pressed Play.";
        }
        else
        {
            hint = choosing.Count > 0 ? $"Waiting for {string.Join(", ", choosing)} to press Play." : "Starting...";
        }

        LoadoutStatusStrip.SetText($"{string.Join("   ·   ", parts)}\n{hint}");
    }
}
