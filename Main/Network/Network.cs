using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
using Steamworks;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Administration;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Network.Packets.Sync;
using ThronefallMP.Network.Sync;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using ThronefallMP.Utils;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThronefallMP.Network;

public partial class Network : MonoBehaviour
{
    public delegate void OwnerChangedHandler(CSteamID owner);

    public IEnumerable<CSteamID> Peers => _peers;
    public event OwnerChangedHandler OnOwnerChanged;
    
    [UsedImplicitly] private Callback<LobbyChatUpdate_t> _lobbyChatUpdate;
    [UsedImplicitly] private Callback<GameLobbyJoinRequested_t> _lobbyJoinRequested;
    [UsedImplicitly] private Callback<LobbyChatMsg_t> _lobbyChatMessage;
    
    [UsedImplicitly] private Callback<SteamNetworkingMessagesSessionRequest_t> _sessionRequestCallback;
    [UsedImplicitly] private Callback<SteamNetworkingMessagesSessionFailed_t> _sessionFailed;
    
    private CallResult<LobbyEnter_t> _lobbyEnterResult;
    // The lobby Steam was asked to join and has not answered for yet.
    private CSteamID _joining = CSteamID.Nil;

    private readonly HashSet<CSteamID> _pendingPeers = new();
    private readonly HashSet<CSteamID> _peers = new();

    public bool Server { get; private set; }
    public bool Online { get; private set; }
    public CSteamID Owner { get; private set; }
    public CSteamID Lobby { get; private set; }
    public static CSteamID SteamId => SteamUser.GetSteamID();

    private string _password;

    public void Awake()
    {
        _onMessage = OnMessage;
        _sessionRequestCallback = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
        _sessionFailed = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(OnSessionFailed);
        _lobbyChatUpdate = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
        _lobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
        _lobbyEnterResult = CallResult<LobbyEnter_t>.Create(OnLobbyEntered);
        _lobbyChatMessage = Callback<LobbyChatMsg_t>.Create(OnChatMessageReceived);
        SceneManager.sceneLoaded += OnSceneChanged;
    }

    public bool Authenticate(string password)
    {
        return string.IsNullOrEmpty(_password) || _password == password;
    }

    public void AddPlayer(CSteamID id)
    {
        SyncManager.OnConnected(id);
        _peers.Add(id);
        _pendingPeers.Remove(id);
        // Somebody who reconnects would otherwise be in the list twice, and level starts wait for every entry's weapon.
        var known = Plugin.Instance.PlayerManager.Get(id);
        if (known != null)
        {
            Plugin.Instance.PlayerManager.Remove(known.Id);
        }

        var player = Plugin.Instance.PlayerManager.CreateOrGet(id, Plugin.Instance.PlayerManager.GenerateID());
        player.SpawnID = (byte)(Plugin.Instance.PlayerManager.GetAllPlayers().Max(p => p.SpawnID) + 1);
        Plugin.Instance.PlayerManager.InstantiatePlayer(player, player.SpawnLocation);

        var username = SteamFriends.GetFriendPersonaName(id);
        HandleMessage("Server", $"{username} joined");
        
        var groupChanged = PartnerProgress.UseForSession(_peers.Where(p => p != SteamUser.GetSteamID()));
        var packet = new PeerListPacket();
        packet.Group.AddRange(PartnerProgress.Members);
        Plugin.Log.LogInfoFiltered("Network", $"Building peer sync");
        foreach (var data in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            var position = data.Object != null ? data.Object.transform.position : data.SpawnLocation;
            Plugin.Log.LogInfoFiltered("Network", $" {data.SteamID}:{data.Id} -> {position}");
            packet.Players.Add(new PeerListPacket.PlayerData
            {
                Id = data.Id,
                SteamId = data.SteamID,
                SpawnId = data.SpawnID,
                Position = position
            });
        }
        
        Plugin.Log.LogInfoFiltered("Network", $"Sending peer sync");
        Send(packet);

        if (groupChanged && SceneTransitionManagerPatch.InLevelSelect)
        {
            // The overworld reads beaten levels when it loads, so reload it with the group's progress.
            SceneTransitionManagerPatch.Transition(SceneTransitionManagerPatch.CurrentScene, SceneTransitionManagerPatch.CurrentScene);
        }

        ProgressSync.Push();
        StartCoroutine(LeaveCraaghelmWithout(id));

        var unlocks = HostUnlocks.BuildPacket();
        if (unlocks.Unlocks.Count > 0 || unlocks.CraaghelmUnlocks.Count > 0)
        {
            SendSingle(unlocks, id);
        }
    }

    // Hosting can start on Craaghelm's map. Somebody without the DLC cannot follow there.
    private IEnumerator LeaveCraaghelmWithout(CSteamID player)
    {
        for (var waited = 0f; waited < 5f && !DlcOwnership.HasPublished(Lobby, player); waited += Time.unscaledDeltaTime)
        {
            yield return null;
        }

        var manager = SceneTransitionManager.instance;
        if (!Online || !Server || !_peers.Contains(player) || DlcOwnership.OwnsCraaghelm(Lobby, player) ||
            SceneTransitionManagerPatch.CurrentScene != manager.levelSelectSceneCraaghelm)
        {
            yield break;
        }

        manager.SetLastLevelSelectEntered(manager.levelSelectScene);
        SceneTransitionManagerPatch.Transition(manager.levelSelectScene, SceneTransitionManagerPatch.CurrentScene);
        UIManager.CreateMessageDialog("Craaghelm DLC required",
            $"{SteamFriends.GetFriendPersonaName(player)} does not have the Craaghelm DLC, so you go on together on the other map.");
    }

    public void KickPeer(CSteamID id, DisconnectPacket.Reason reason)
    {
        var player = Plugin.Instance.PlayerManager.Get(id);
        if (player != null)
        {
            Plugin.Log.LogInfoFiltered("Network", $"Player {id.m_SteamID} kicked with reason {reason}");
            Plugin.Instance.PlayerManager.Remove(player.Id);
        }
        
        _peers.Remove(id);
        _pendingPeers.Remove(id);
        SendSingle(new DisconnectPacket { DisconnectReason = reason }, id);
    }
    
    private void OnSessionFailed(SteamNetworkingMessagesSessionFailed_t failed)
    {
        var id = failed.m_info.m_identityRemote.GetSteamID();
        if (Online && _peers.Contains(id) && IsLobbyMember(id))
        {
            // The connection broke but the player has not left the lobby. The next message restarts the session
            // (AutoRestartBrokenSession), so keep the peer and send it the full state again. Whoever is really gone
            // leaves the lobby and is removed then.
            Plugin.Log.LogWarning($"Connection to {id.m_SteamID} was interrupted, trying again");
            SyncManager.OnConnected(id);
            if (!Server)
            {
                BuildSlotPatch.ForgetRequests();
            }

            return;
        }

        _peers.Remove(id);
        if (!Server && Online && id != Owner)
        {
            // Not our host: another player, or a remembered partner who is offline and was asked for a lobby before we
            // joined this one. That must not make us a second host.
            return;
        }

        if (!Server && Online && id == Owner && Lobby.IsValid())
        {
            // The host dropped. Stay online so the lobby's owner change can hand hosting to someone who is left.
            var owner = SteamMatchmaking.GetLobbyOwner(Lobby);
            if (owner.IsValid() && owner != Owner)
            {
                MigrateServer();
            }
            return;
        }

        if (!Server)
        {
            // TODO: Show an error
            Online = _peers.Count != 0;
            Server = true;
        }
        else
        {
            // Steam does not count this player as a member any more, so nothing else will tell us.
            RemovePlayer(id);
        }
    }

    private void Update()
    {
        CheckOwnMembership();
        if (_peers.Count > 0 || _pendingPeers.Count > 0 || (Online && Server))
        {
            ReceiveMessages();
        }
    }

    private void LateUpdate()
    {
        // We want to do the syncing at the end of a frame, so we catch any objects marked for destruction.
        if (Online)
        {
            SyncManager.UpdateSyncs();
        }
    }

    private void CloseLobby()
    {
        SyncManager.ResetSyncs();
        Plugin.Instance.LevelDataSync.ForgetRequest();
        // WeaponPicks would otherwise survive into the next session while player ids are regenerated,
        // polluting the next level-start weapon pre-fill with stale picks.
        LoadoutState.Reset();
        // Session-only host unlocks must not leak into offline play or the next lobby.
        HostUnlocks.Reset();
        if (AwaitingApproval)
        {
            UIManager.LobbyListPanel.CloseConnectingDialog();
            AwaitingApproval = false;
        }
        
        if (Lobby.IsValid())
        {
            Plugin.Log.LogInfoFiltered("Network", $"Leaving lobby {Lobby.m_SteamID}");
            SteamMatchmaking.LeaveLobby(Lobby);
            foreach (var peer in _peers)
            {
                var sid = new SteamNetworkingIdentity();
                sid.SetSteamID(peer);
                SteamNetworkingMessages.CloseSessionWithUser(ref sid);
            }
            
            _peers.Clear();
            // Lobby.Clear() would only clear a copy: CSteamID is a struct.
            Lobby = CSteamID.Nil;
        }

        _pendingPeers.Clear();
        _password = null;
        _joining = CSteamID.Nil;
        _failedLobbyChecks = 0;
        SaveSync.ForgetHostSaves();
        _lastOrdered.Clear();
    }
    
    // In the lobby, and waiting for the host to let us in.
    public bool AwaitingApproval { get; set; }

    // Asked to join a lobby and not let in yet.
    public bool IsJoining => _joining != CSteamID.Nil || AwaitingApproval;

    public void Local()
    {
        // An open popup holds the co-op run, which playing on offline would write to the singleplayer save.
        LoadoutFrames.CloseAllPopupFrames();
        CloseLobby();
        SceneTransitionManagerPatch.ForgetPending();
        PartnerProgress.Restore();
        
        Plugin.Log.LogInfoFiltered("Network", "Switched to Local");
        Server = true;
        Online = false;
        
        Plugin.Instance.PlayerManager.Clear();
        Plugin.Instance.PlayerManager.LocalId = Plugin.Instance.PlayerManager.GenerateID();
        var player = Plugin.Instance.PlayerManager.CreateOrGet(CSteamID.Nil, Plugin.Instance.PlayerManager.LocalId);
        player.SpawnID = 0;
        Owner = CSteamID.Nil;
        Plugin.Instance.PlayerManager.InstantiatePlayer(player, player.SpawnLocation);
        if (SceneTransitionManagerPatch.LeftOnlineLevel && SceneTransitionManagerPatch.CurrentScene != "_StartMenu")
        {
            // Going on alone in the group's level would not be saved anywhere.
            SceneTransitionManagerPatch.Transition("_StartMenu", SceneTransitionManagerPatch.CurrentScene);
        }
    }

    public void Host(CSteamID lobby, string password)
    {
        CloseLobby();
        
        Plugin.Log.LogInfoFiltered("Network", $"Switched to Host in lobby {lobby.m_SteamID} server {SteamUser.GetSteamID()}");
        _password = password;
        Lobby = lobby;
        Owner = SteamUser.GetSteamID();
        Server = true;
        Online = true;
        PlayAtNormalSpeed();
        Plugin.Instance.PlayerManager.Clear();
        Plugin.Instance.PlayerManager.LocalId = Plugin.Instance.PlayerManager.GenerateID();
        var player = Plugin.Instance.PlayerManager.CreateOrGet(Owner, Plugin.Instance.PlayerManager.LocalId);
        player.SpawnID = 0;
        Plugin.Instance.PlayerManager.InstantiatePlayer(player, player.SpawnLocation);
        SteamMatchmaking.SetLobbyJoinable(lobby, true);
        DlcOwnership.Publish(lobby);
    }

    // The game's double speed, which only works alone, stays on until it is switched off.
    private static void PlayAtNormalSpeed()
    {
        PlayerMovement.gameplayTimeScale = 1f;
        if (Time.timeScale != 0f)
        {
            Time.timeScale = 1f;
        }
    }

    public void ConnectLobby(CSteamID lobby, string password)
    {
        CloseLobby();
        _password = password;
        _joining = lobby;
        _lobbyEnterResult.Set(SteamMatchmaking.JoinLobby(lobby));
    }

    // Given up or not let in. Somebody who was playing alone goes on with that: Local() would put a new pawn into the level.
    public void CancelJoin()
    {
        if (Online)
        {
            Local();
            return;
        }

        _joining = CSteamID.Nil;
        _password = null;
    }

    private void Connect(CSteamID lobby, string password)
    {
        Plugin.Log.LogInfoFiltered("Network", "Switched to Connect");
        _password = password;
        Lobby = lobby;
        Server = false;
        Online = true;
        PlayAtNormalSpeed();
        DlcOwnership.Publish(lobby);
        Plugin.Instance.PlayerManager.Clear();
        Owner = SteamMatchmaking.GetLobbyOwner(lobby);
        
        Plugin.Log.LogInfoFiltered("Network", $"Sending approval packet to server {Owner.m_SteamID}");
        AwaitingApproval = true;
        _peers.Add(Owner);
        StartCoroutine(GetApproval(password));
    }

    private IEnumerator GetApproval(string password)
    {
        var approvalPacket = new ApprovalPacket()
        {
            Password = password
        };
            
        var host = Owner;
        var waited = 0f;
        while (AwaitingApproval)
        {
            if (SceneTransitionManagerPatch.WaitingForAfterMatchSave && waited < 60f)
            {
                // Being let in ends the end screen, which has not saved the match yet.
                waited += Time.unscaledDeltaTime;
                if (waited > 10f)
                {
                    SceneTransitionManagerPatch.AcceptUnlock();
                }

                yield return null;
                continue;
            }

            SendSingle(approvalPacket, host);
            // Realtime: an invite can be accepted from a paused singleplayer game.
            yield return new WaitForSecondsRealtime(2f);
        }
    }

    private void OnSceneChanged(Scene scene, LoadSceneMode mode)
    {
        Plugin.Log.LogInfoFiltered("Network", $"Scene loaded '{scene.name}'");
        if (scene.name == "_StartMenu")
        {
            Plugin.Instance.PlayerManager.SetPrefab(null);
            Local();
            return;
        }
        
        if (!Server || !Online || !Lobby.IsValid())
        {
            return;
        }

        var manager = SceneTransitionManager.instance;
        var joinable = SceneManager.GetSceneByName("_LevelSelect").isLoaded
            || (manager != null && SceneManager.GetSceneByName(manager.levelSelectSceneCraaghelm).isLoaded);
        Plugin.Log.LogInfoFiltered("Network", $"Can join lobby: {joinable}");
        SteamMatchmaking.SetLobbyJoinable(Lobby, joinable);
    }

    private void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
    {
        Plugin.Log.LogInfoFiltered("Network", $"Received session request {request.m_identityRemote.GetSteamID().m_SteamID}");
        var id = request.m_identityRemote.GetSteamID();
        if (_peers.Contains(id))
        {
            // We are already connected to the peer, session timed out.
            SteamNetworkingMessages.AcceptSessionWithUser(ref request.m_identityRemote);
            SyncManager.OnConnected(id);
            return;
        }
        
        if (!Server)
        {
            Plugin.Log.LogInfoFiltered("Network", $"Not a Server");
            return;
        }

        if (!IsLobbyMember(id))
        {
            Plugin.Log.LogInfoFiltered("Network", $"Not in lobby");
            return;
        }

        Plugin.Log.LogInfoFiltered("Network", $"Accepted {id.m_SteamID}");
        _pendingPeers.Add(id);
        SteamNetworkingMessages.AcceptSessionWithUser(ref request.m_identityRemote);
    }

    // The session may already be open (the partner list and updater talk to the same SteamID),
    // in which case Steam never raises a session request and the joiner would be ignored.
    private bool AdmitLobbyMember(CSteamID id)
    {
        if (!Online || !Server || !IsLobbyMember(id))
        {
            return false;
        }

        Plugin.Log.LogInfoFiltered("Network", $"Admitting lobby member {id.m_SteamID} on existing session");
        _pendingPeers.Add(id);
        return true;
    }

    private void RemovePlayer(CSteamID id)
    {
        var player = Plugin.Instance.PlayerManager.Get(id);
        if (player == null)
        {
            return;
        }

        Plugin.Log.LogInfoFiltered("Network", $"Destroying player {player.Id}");
        Plugin.Instance.PlayerManager.Remove(player.Id);
        HandleMessage("Server", $"Player {SteamFriends.GetFriendPersonaName(id)} left");
    }

    private void MigrateServer()
    {
        Owner = SteamMatchmaking.GetLobbyOwner(Lobby);
        Plugin.Log.LogInfoFiltered("Network", $"Host disconnected migrating server to {Owner.m_SteamID}");
        if (Owner == SteamUser.GetSteamID() && AwaitingApproval)
        {
            // Not let in yet: there is no pawn here and no game to take over.
            Local();
            UIManager.CreateMessageDialog("Could not join", "The host has left.");
            return;
        }

        if (Owner == SteamUser.GetSteamID())
        {
            // We are now the host.
            HandleMessage("Server", "You are hosting now");
            Server = true;
            AwaitingApproval = false;
            DlcOwnership.Publish(Lobby);
            // Being the only one left and ready would start the level right away.
            LoadoutFrames.CloseAllPopupFrames();
            LoadoutState.Reset();
            // The other players connect again and get new ids. Entries of those who don't would block level starts.
            foreach (var other in Plugin.Instance.PlayerManager.GetAllPlayers()
                         .Where(p => p.Id != Plugin.Instance.PlayerManager.LocalId).ToArray())
            {
                Plugin.Instance.PlayerManager.Remove(other.Id);
            }

            // Every dawn the old host sent its match save; keep it so the run continues from the last dawn.
            SaveSync.AdoptHostSaves();
            UIManager.CreateMessageDialog("You are now the host",
                (SceneTransitionManagerPatch.InLevelSelect
                    ? "The host left.\n"
                    : "The host left. Pick the level and press Continue to go on from the last dawn.\n") +
                "The old host can join again from Recent players in the Multiplayer menu.");
            if (!SceneTransitionManagerPatch.InLevelSelect)
            {
                // Mid-level state (enemies, units, pathing) only existed on the old host, and players can only
                // join in level select.
                if (DlcOwnership.MembersMissingCraaghelm(Lobby).Count > 0)
                {
                    SceneTransitionManager.instance.SetLastLevelSelectEntered(SceneTransitionManager.instance.levelSelectScene);
                    SceneTransitionManager.instance.TransitionFromNullToLevelSelect();
                }
                else
                {
                    // The level's own map. The last one entered is only known on the machine that went through the gate.
                    SceneTransitionManager.instance.TransitionToLevelSelect();
                }
            }
            else
            {
                SteamMatchmaking.SetLobbyJoinable(Lobby, true);
            }
        }
        else
        {
            // Connect to new host.
            HandleMessage("Server", $"The host left. {SteamFriends.GetFriendPersonaName(Owner)} is hosting now");
            Connect(Lobby, _password);
        }

        OnOwnerChanged?.Invoke(Owner);
    }

    public bool IsServer(CSteamID id)
    {
        return SteamMatchmaking.GetLobbyOwner(Lobby) == id;
    }
}
