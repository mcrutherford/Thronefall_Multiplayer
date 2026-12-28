using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.Sync;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using ThronefallMP.UI.Dialogs;
using UnityEngine;

namespace ThronefallMP.Network.Sync;

public class LevelDataSync : BaseSync
{
    private class LevelRequest
    {
        public string To;
        public string From;
        public readonly Dictionary<int, Equipment> SelectedWeapons = new();
        public List<Equipment> Perks;
        public bool OverwriteSave;
        // Start Over in a level, rather than entering one.
        public bool Restart;
        // The one who asked has chosen weapons as well.
        public bool PickWeapons;
    }

    private const float ResendWeaponRequestTime = 4f;
    // Nobody can leave the level while a restart waits, so a player who is away keeps their weapon.
    private const float RestartWeaponTimeout = 30f;
    // Normally everyone has a weapon when a level starts. Somebody whose machine stopped answering keeps the last one.
    private const float StartWeaponTimeout = 60f;
    // A repeated request can cross the answer to the first one; asking again would leave a dialog open in the level.
    private const float RepeatAnswerTime = 10f;
    
    private LevelRequest _activeRequest;
    // Where the host said it is, on a client.
    private static string _hostLevel;
    private static string _freshLevel;
    private static WeaponDialog _activeDialog;
    private static Equipment _answer;
    private static float _answeredAt = float.MinValue;
    
    protected override bool ShouldUpdate =>
        Plugin.Instance.Network.Server &&
        SceneTransitionManagerPatch.CurrentScene != "_StartMenu";
    
    protected override BasePacket CreateSyncPacket(CSteamID peer)
    {
        var packet = new SyncLevelDataPacket
        {
            Level = SceneTransitionManagerPatch.CurrentScene,
            FreshStart = _freshLevel != null && _freshLevel == SceneTransitionManagerPatch.CurrentScene,
            EndlessSeed = EndlessWavesPatch.Seed
        };
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            packet.PlayerData.Add(new SyncLevelDataPacket.Player
            {
                PlayerId = player.Id,
                SpawnId = player.SpawnID,
                Weapon = player.Weapon
            });
        }
            
        foreach (var item in PerkManager.instance.CurrentlyEquipped)
        {
            var equipment = Equip.Convert(item.name);
            // Weapons are per player (PlayerData); the host's own must not reach the clients as a shared perk.
            if (Equip.Weapons.Contains(equipment))
            {
                continue;
            }
            
            packet.Perks.Add(equipment);
        }
        
        return packet;
    }

    protected override bool Compare(CSteamID peer, BasePacket current, BasePacket last)
    {
        var a = (SyncLevelDataPacket)current;
        var b = (SyncLevelDataPacket)last;
        if (a.FreshStart != b.FreshStart || a.Perks.Count != b.Perks.Count || a.PlayerData.Count != b.PlayerData.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Perks.Count; ++i)
        {
            if (a.Perks[i] != b.Perks[i])
            {
                return false;
            }
        }

        for (var i = 0; i < a.PlayerData.Count; ++i)
        {
            var pa = a.PlayerData[i];
            var pb = b.PlayerData[i];
            if ((pa.PlayerId, pa.SpawnId, pa.Weapon) != (pb.PlayerId, pb.SpawnId, pb.Weapon))
            {
                return false;
            }
        }
        
        return a.Level == b.Level;
    }

    public override bool CanHandle(BasePacket packet)
    {
        return packet.TypeID is
            SyncLevelDataPacket.PacketID or
            RequestLevelPacket.PacketID or
            RestartLevelPacket.PacketID or
            WeaponRequestPacket.PacketID or
            WeaponResponsePacket.PacketID;
    }

    private void HandleRequestPacket(CSteamID peer, RequestLevelPacket packet)
    {
        if (_activeRequest != null)
        {
            if (_activeRequest.PickWeapons && packet.PickWeapons)
            {
                // Two players confirmed Start Over together. The first one's perks count, and each one's own weapon.
                SelectWeaponFrom(packet, peer);
            }

            return;
        }
        
        if (packet.From != SceneTransitionManagerPatch.CurrentScene)
        {
            var id = new SteamNetworkingIdentity();
            id.SetSteamID(peer);
            Plugin.Instance.Network.SendSingle(CreateSyncPacket(peer), id);
            return;
        }

        if (packet.To == packet.From && SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            // Two players pressed Retry at the same time; the level is already loading.
            return;
        }

        if (DlcOwnership.BlockTransition(packet.To))
        {
            return;
        }

        if (DlcOwnership.IsLevelSelect(packet.To))
        {
            SceneTransitionManagerPatch.Transition(packet.To, packet.From);
            return;
        }

        if (packet.To == packet.From)
        {
            // The restart path skips the weapon-request handshake, but the pressing machine just
            // re-applied its loadout (RestartLastDay's ApplyLoadout / the Start Over perk re-pick),
            // which only mutated PerkManager on THAT machine. Difficulty getters and the win bonus
            // read the host's PerkManager, so adopt the presser's perks here; the regular
            // SyncLevelDataPacket diff then propagates them to everyone else.
            var restart = new LevelRequest
            {
                To = packet.To,
                From = packet.From,
                Perks = packet.Perks,
                OverwriteSave = packet.OverwriteSave,
                Restart = true,
                PickWeapons = packet.PickWeapons
            };
            var info = LevelProgressManager.instance.GetLevelInfoFromSceneName(packet.To);
            if (!packet.PickWeapons || info == null || info.HasFixedLoadout)
            {
                Restart(restart);
                return;
            }

            // Start Over shows the presser the loadout grid, weapons included. Everyone else gets to pick a weapon too.
            _activeRequest = restart;
            SelectWeaponFrom(packet, peer);
            AnnounceMissingWeapons();
            RequestMissingWeapons();
            Plugin.Instance.StartCoroutine(RequestHandler());
            return;
        }
        
        _activeRequest = new LevelRequest
        {
            To = packet.To,
            From = packet.From,
            Perks = packet.Perks,
            OverwriteSave = packet.OverwriteSave
        };
        EndlessWavesPatch.PickSeed();
        // The presser chose Continue or Start New in level select; the host must load the same way and
        // must not hand clients the old save when starting over.
        MatchSaveLoadHandler.OverwriteCurrentSave = packet.OverwriteSave;
        _freshLevel = packet.OverwriteSave ? packet.To : null;
        SaveSync.SendSave(packet.To, packet.OverwriteSave);
        Equip.ClearEquipments();
        SelectWeaponFrom(packet, peer);
        foreach (var perk in packet.Perks)
        {
            if (!Equip.Weapons.Contains(perk))
            {
                // Re-equip non-weapon perks AND mutators on the authoritative host. The game's difficulty getters
                // (PerkManager.*Active -> IsEquipped -> currentlyEquipped.Contains) and the win reward
                // (ScoreManager.VictoryMutatorBonus, which iterates PerkManager.CurrentlyEquipped and multiplies by
                // EquippableMutation.scoreMultiplyerOnWin) both read CurrentlyEquipped on the host. Without this the
                // host enters the level with only weapons equipped, so mutator difficulty never applies and the win
                // bonus computes as 0. Clients already do this in HandleSyncPacket; this restores host parity.
                Equip.EquipEquipment(perk);
            }
        }

        // Pre-fill weapon picks made in the shared loadout popup so the legacy weapon-request dialog is
        // skipped. (The popup's Start gate guarantees picks exist for popup-initiated starts; the dialog
        // below remains as a fallback for start paths that bypass the popup, e.g. the Continue button.)
        foreach (var pick in LoadoutState.WeaponPicks)
        {
            if (pick.Value != Equipment.Invalid && !_activeRequest.SelectedWeapons.ContainsKey(pick.Key))
            {
                _activeRequest.SelectedWeapons[pick.Key] = pick.Value;
            }
        }

        var level = LevelProgressManager.instance.GetLevelInfoFromSceneName(packet.To);
        if (level != null && level.HasFixedLoadout)
        {
            // Everyone gets the level's weapon, also a player who continued the run without seeing the grid. Some levels
            // have none; Invalid makes every peer destroy its weapon equippers like vanilla does.
            var fixedWeapon = level.fixedLoadout.Find(e => e is EquippableWeapon);
            var weapon = fixedWeapon != null ? Equip.Convert(fixedWeapon) : Equipment.Invalid;
            foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
            {
                _activeRequest.SelectedWeapons[player.Id] = weapon;
            }
        }

        var allPicked = Plugin.Instance.PlayerManager.GetAllPlayers()
            .All(p => _activeRequest.SelectedWeapons.ContainsKey(p.Id));
        if (!allPicked)
        {
            Plugin.Log.LogInfo("Sending weapon request.");
            AnnounceMissingWeapons();
            RequestMissingWeapons();
        }

        Plugin.Instance.StartCoroutine(RequestHandler());
    }

    private void SelectWeaponFrom(RequestLevelPacket packet, CSteamID peer)
    {
        var player = Plugin.Instance.PlayerManager.Get(peer);
        foreach (var perk in packet.Perks)
        {
            if (player != null && Equip.Weapons.Contains(perk))
            {
                _activeRequest.SelectedWeapons[player.Id] = perk;
            }
        }
    }

    // The others would start the level at once, while this machine, which runs it, is still on the end screen.
    private IEnumerator RestartAfterEndScreen(LevelRequest request)
    {
        var ending = SceneTransitionManagerPatch.FinishEndScreen();
        while (ending.MoveNext())
        {
            yield return ending.Current;
        }

        if (_activeRequest != request)
        {
            yield break;
        }

        _activeRequest = null;
        var network = Plugin.Instance.Network;
        if (network.Online && network.Server && SceneTransitionManagerPatch.CurrentScene == request.To &&
            !SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            Restart(request);
        }
    }

    // A restart of a level that the host has left while the others picked their weapons.
    private static bool LeftBehind(LevelRequest request)
    {
        return request != null && request.Restart && request.To != SceneTransitionManagerPatch.CurrentScene;
    }

    // After leaving the lobby nobody answers any more.
    public void ForgetRequest()
    {
        _activeRequest = null;
        _hostLevel = null;
    }

    private void Restart(LevelRequest request)
    {
        if (SceneTransitionManagerPatch.WaitingForAfterMatchSave)
        {
            _activeRequest = request;
            Plugin.Instance.Network.SendServerMessage("The host is still on the end screen.");
            Plugin.Instance.StartCoroutine(RestartAfterEndScreen(request));
            return;
        }

        foreach (var pick in request.SelectedWeapons)
        {
            var player = Plugin.Instance.PlayerManager.Get(pick.Key);
            if (player != null && pick.Value != Equipment.Invalid)
            {
                player.Weapon = UsableWeapon(pick.Value, request.To);
            }
        }

        Equip.ClearEquipments();
        foreach (var perk in request.Perks)
        {
            if (perk != Equipment.Invalid && !Equip.Weapons.Contains(perk))
            {
                Equip.EquipEquipment(perk);
            }
        }

        Equip.EquipEquipment(Plugin.Instance.PlayerManager.LocalPlayer.Weapon);
        EndlessWavesPatch.PickSeed();
        // The new weapons have to be there before the pawns of the restarted level arm themselves.
        Plugin.Instance.Network.Send(CreateSyncPacket(CSteamID.Nil));
        Plugin.Instance.Network.Send(new RestartLevelPacket
        {
            Level = request.To,
            OverwriteSave = request.OverwriteSave,
            EndlessSeed = EndlessWavesPatch.Seed
        }, true);
    }

    // The others have nothing on screen while they wait.
    private void AnnounceMissingWeapons()
    {
        var names = Plugin.Instance.PlayerManager.GetAllPlayers()
            .Where(p => !_activeRequest.SelectedWeapons.ContainsKey(p.Id))
            .Select(p => SteamFriends.GetFriendPersonaName(p.SteamID)).ToList();
        if (names.Count > 0)
        {
            Plugin.Instance.Network.SendServerMessage($"Waiting for {string.Join(", ", names)} to pick a weapon.");
        }
    }

    // Asks only the players who have not picked, so nobody who already did is asked twice.
    private void RequestMissingWeapons()
    {
        var id = new SteamNetworkingIdentity();
        var request = new WeaponRequestPacket();
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            if (_activeRequest.SelectedWeapons.ContainsKey(player.Id))
            {
                continue;
            }

            if (player.Id == Plugin.Instance.PlayerManager.LocalId)
            {
                HandleWeaponRequestPacket();
                continue;
            }

            id.SetSteamID(player.SteamID);
            Plugin.Instance.Network.SendSingle(request, id);
        }
    }

    private IEnumerator RequestHandler()
    {
        var timer = 0f;
        var waited = 0f;
        while (
            _activeRequest != null &&
            waited < (_activeRequest.Restart ? RestartWeaponTimeout : StartWeaponTimeout) &&
            !Plugin.Instance.PlayerManager.GetAllPlayers().All(
                p => _activeRequest.SelectedWeapons.ContainsKey(p.Id)
            ))
        {
            // Unscaled: the presser of Start Over may have the game paused.
            timer += Time.unscaledDeltaTime;
            waited += Time.unscaledDeltaTime;
            if (timer > ResendWeaponRequestTime)
            {
                RequestMissingWeapons();
                timer = 0f;
            }
            
            yield return null;
            if (!Plugin.Instance.Network.Online || LeftBehind(_activeRequest))
            {
                _activeRequest = null;
            }
        }

        if (_activeRequest == null || LeftBehind(_activeRequest))
        {
            _activeRequest = null;
            yield break;
        }

        if (_activeRequest.Restart)
        {
            var restart = _activeRequest;
            _activeRequest = null;
            Restart(restart);
            yield break;
        }

        if (waited > 0f && LocalGamestate.SelectedGameMode == LocalGamestate.GameMode.Classic)
        {
            // While this waited, somebody may have opened a level again, which loads that level's save and its loadout.
            MatchSaveLoadHandler.TryLoadRun(_activeRequest.To);
            MatchSaveLoadHandler.OverwriteCurrentSave = _activeRequest.OverwriteSave;
            Equip.ClearEquipments();
            foreach (var perk in _activeRequest.Perks)
            {
                if (!Equip.Weapons.Contains(perk))
                {
                    Equip.EquipEquipment(perk);
                }
            }
        }
        
        foreach (var weapon in _activeRequest.SelectedWeapons)
        {
            var player = Plugin.Instance.PlayerManager.Get(weapon.Key);
            if (player == null)
            {
                // A pick can outlive its player (disconnect while the loadout popup was open).
                continue;
            }

            player.Weapon = UsableWeapon(weapon.Value, _activeRequest.To);
            Plugin.Log.LogInfo($"Player {player.Id} enters '{_activeRequest.To}' with {(int)player.Weapon} = {Equip.Convert(player.Weapon)?.name}");
            if (player.Id == Plugin.Instance.PlayerManager.LocalId)
            {
                Equip.EquipEquipment(player.Weapon);
            }
        }

        // First, so that nothing can keep the next level from being started.
        var (to, from) = (_activeRequest.To, _activeRequest.From);
        _activeRequest = null;
        SceneTransitionManagerPatch.Transition(to, from);
    }

    // A pick left over from the other content pack (a base game weapon in Craaghelm, e.g. a client's stale pick when the
    // run was continued without the grid) has no equipper on that pack's pawn, so the player entered unarmed: no
    // active, no passive. Fall back to the first weapon of the level's pack that the host has unlocked.
    private static Equipment UsableWeapon(Equipment weapon, string level)
    {
        // Only Craaghelm is checked: base game equippables may predate the content pack field.
        if (weapon == Equipment.Invalid || !DlcConfiguration.IsDlcMap(IDlcProvider.DlcId.CRAAGHELM, level))
        {
            return weapon;
        }

        const Equippable.ContentPack pack = Equippable.ContentPack.DLC_Craaghelm;
        var equippable = Equip.Convert(weapon);
        if (equippable != null && equippable.IsAvailableInContentPack(pack))
        {
            return weapon;
        }

        foreach (var candidate in PerkManager.instance.allEquippables)
        {
            if (candidate is EquippableWeapon && candidate.IsAvailableInContentPack(pack) && UnlockedIn(candidate, pack))
            {
                var replacement = Equip.Convert(candidate);
                if (replacement != Equipment.Invalid)
                {
                    Plugin.Log.LogWarning($"Weapon {equippable?.name} is not in {pack}, using {candidate.name}");
                    return replacement;
                }
            }
        }

        return weapon;
    }

    private static bool UnlockedIn(Equippable equippable, Equippable.ContentPack pack)
    {
        try
        {
            return equippable.IsUnlockedInContentPack(pack);
        }
        catch (System.Exception)
        {
            return false;
        }
    }

    private static void HandleSyncPacket(SyncLevelDataPacket packet)
    {
        _hostLevel = packet.Level;
        EndlessWavesPatch.Seed = packet.EndlessSeed;
        SceneTransitionManagerPatch.HostIsAt(packet.Level);
        // In the level select the players still choose. Player.Weapon is the last level's weapon there, and equipping it
        // took away the weapon just picked, each time somebody changed a perk. While the loadout popup is open its own
        // packets carry the perks too; an older set from here would undo the latest click.
        var choosing = SceneTransitionManagerPatch.InLevelSelect && packet.Level == SceneTransitionManagerPatch.CurrentScene;
        var pick = choosing ? Equip.LocalWeapon : Equipment.Invalid;
        var applyLoadout = !choosing || !LoadoutFrames.PopupOpen;
        if (applyLoadout)
        {
            Equip.ClearEquipments();
            foreach (var perk in packet.Perks)
            {
                Equip.EquipEquipment(perk);
            }
        }

        foreach (var data in packet.PlayerData)
        {
            var player = Plugin.Instance.PlayerManager.Get(data.PlayerId);
            if (player == null)
            {
                continue;
            }

            player.SpawnID = data.SpawnId;
            player.Weapon = data.Weapon;
            if (applyLoadout && player.Id == Plugin.Instance.PlayerManager.LocalId)
            {
                Equip.EquipEquipment(pick != Equipment.Invalid ? pick : player.Weapon);
            }
        }
        
        if (DlcOwnership.RequiresCraaghelm(packet.Level) && !DlcOwnership.LocalOwnsCraaghelm)
        {
            // The host comes back to the other map for us.
            return;
        }

        // Where this machine is going counts: from its end screen to the map, while the host starts the same level again.
        if (packet.Level != (SceneTransitionManagerPatch.PendingLevel ?? SceneTransitionManagerPatch.CurrentScene))
        {
            if (packet.FreshStart)
            {
                // Arrives with the transition itself; the separate save message can come too late, and the
                // client then loaded its own stale copy of the old run.
                MatchSaveLoadHandler.OverwriteCurrentSave = true;
                SaveSync.ForgetHostSave(packet.Level);
            }
            else if (!DlcOwnership.IsLevelSelect(packet.Level))
            {
                // The host continues: a flag left set by an earlier fresh start that never reached a dawn save
                // would make this client skip the host's save.
                MatchSaveLoadHandler.OverwriteCurrentSave = false;
            }
            SceneTransitionManagerPatch.Transition(packet.Level, SceneTransitionManagerPatch.CurrentScene);
        }
    }

    public static void CloseWeaponDialog()
    {
        _answeredAt = float.MinValue;
        if (_activeDialog != null)
        {
            Object.Destroy(_activeDialog.gameObject);
        }

        _activeDialog = null;
    }

    // Called by the dialog's Confirm button.
    public static void AnswerWeaponRequest(Equipment weapon)
    {
        _activeDialog = null;
        _answer = weapon;
        _answeredAt = Time.unscaledTime;
        var response = new WeaponResponsePacket { Weapon = weapon };
        if (Plugin.Instance.Network.Server)
        {
            var id = new SteamNetworkingIdentity();
            id.SetSteamID(Plugin.Instance.PlayerManager.LocalPlayer.SteamID);
            PacketHandler.HandlePacket(id, response);
        }
        else
        {
            Plugin.Instance.Network.Send(response);
        }
    }

    private static void HandleWeaponRequestPacket()
    {
        if (_activeDialog != null)
        {
            return;
        }

        if (Time.unscaledTime - _answeredAt < RepeatAnswerTime)
        {
            AnswerWeaponRequest(_answer);
            return;
        }
        
        _activeDialog = UIManager.CreateWeaponDialog();
    }

    private void HandleWeaponResponsePacket(CSteamID peer, WeaponResponsePacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(peer);
        if (_activeRequest == null || player == null)
        {
            return;
        }
        
        _activeRequest.SelectedWeapons[player.Id] = packet.Weapon;
    }
    
    protected override void HandlePacket(CSteamID peer, BasePacket packet)
    {
        switch (packet.TypeID)
        {
            case SyncLevelDataPacket.PacketID:
                HandleSyncPacket((SyncLevelDataPacket)packet);
                break;
            case RequestLevelPacket.PacketID:
                HandleRequestPacket(peer, (RequestLevelPacket)packet);
                break;
            case RestartLevelPacket.PacketID:
                // Mirror the presser's fresh-vs-continue choice so every peer's save-load pass agrees
                // (vanilla only ever set it on the machine that clicked the button).
                var restart = (RestartLevelPacket)packet;
                if (!Plugin.Instance.Network.Server && _hostLevel != null && restart.Level != _hostLevel)
                {
                    // Both arrived together after a gap in the connection: the host has gone on to another level since.
                    break;
                }

                MatchSaveLoadHandler.OverwriteCurrentSave = restart.OverwriteSave;
                if (restart.OverwriteSave && !Plugin.Instance.Network.Server)
                {
                    // A Retry before the first dawn would otherwise bring the abandoned run back.
                    SaveSync.ForgetHostSave(restart.Level);
                }

                EndlessWavesPatch.Seed = restart.EndlessSeed;
                // Whatever still waits was meant for the start before this one.
                LevelLoadQueue.Forget();
                // Not this machine's current one: it can still be on the end screen of the level before.
                SceneTransitionManagerPatch.Transition(restart.Level, restart.Level);
                break;
            case WeaponRequestPacket.PacketID:
                HandleWeaponRequestPacket();
                break;
            case WeaponResponsePacket.PacketID:
                HandleWeaponResponsePacket(peer, (WeaponResponsePacket)packet);
                break;
        }
    }
}