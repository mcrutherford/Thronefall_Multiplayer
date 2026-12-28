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

public enum Channel
{
    NetworkManagement,
    Player,
    SyncPlayer,
    SyncUnit,
    SyncPositions,
    Resources,
    Game,
}

public class Network : MonoBehaviour
{
    public delegate void OwnerChangedHandler(CSteamID owner);
    public delegate bool ChatMessageHandler(string user, string message);

    public IEnumerable<CSteamID> Peers => _peers;
    public event OwnerChangedHandler OnOwnerChanged;
    
    private const int MaxMessages = 100;
    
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
    private readonly Dictionary<(int player, Channel channel), int> _lastOrderedPackages = new();
    private readonly IntPtr[] _messages = new IntPtr[MaxMessages];
    private List<(int priority, ChatMessageHandler handler)> _messageHandlers = new();

    public bool Authority => Server || !Online;
    public bool Server { get; private set; }
    public bool Online { get; private set; }
    public CSteamID Owner { get; private set; }
    public CSteamID Lobby { get; private set; }
    public static CSteamID SteamId => SteamUser.GetSteamID();

    // A joinlobby link pasted into Win+R reaches a running game as GameLobbyJoinRequested, which also
    // works when lobby search and friends' game info fail (players set to Invisible on Steam).
    public static string InviteLink(CSteamID lobby) =>
        $"steam://joinlobby/{SteamUtils.GetAppID()}/{lobby.m_SteamID}/{SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID}";

    public static bool TryParseInvite(string text, out CSteamID lobby)
    {
        lobby = CSteamID.Nil;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        text = text.Trim();
        const string prefix = "steam://joinlobby/";
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var parts = text.Substring(prefix.Length).Split('/');
            if (parts.Length < 2)
            {
                return false;
            }
            text = parts[1];
        }

        if (!ulong.TryParse(text, out var id))
        {
            return false;
        }

        lobby = new CSteamID(id);
        return lobby.IsLobby();
    }

    private string _password;
    private byte[] _chatBuffer = new byte[4096];
    
    public void Awake()
    {
        _sessionRequestCallback = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
        _sessionFailed = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(OnSessionFailed);
        _lobbyChatUpdate = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
        _lobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
        _lobbyEnterResult = CallResult<LobbyEnter_t>.Create(OnLobbyEntered);
        _lobbyChatMessage = Callback<LobbyChatMsg_t>.Create(OnChatMessageReceived);
        SceneManager.sceneLoaded += OnSceneChanged;
    }

    private void OnChatMessageReceived(LobbyChatMsg_t chat)
    {
        var type = (EChatEntryType)chat.m_eChatEntryType;
        if (type != EChatEntryType.k_EChatEntryTypeChatMsg)
        {
            return;
        }

        var length = SteamMatchmaking.GetLobbyChatEntry(
            new CSteamID(chat.m_ulSteamIDLobby),
            (int)chat.m_iChatID,
            out var user,
            _chatBuffer,
            _chatBuffer.Length,
            out type
        );

        var buffer = new Buffer() { Data = _chatBuffer };
        var messageType = buffer.ReadByte();
        var message = buffer.ReadString();
        if (buffer.ReadHead != length)
        {
            Plugin.Log.LogWarningFiltered("Network", "Received chat message of invalid length.");
        }
        
        if (messageType == 0)
        {
            var username = SteamFriends.GetFriendPersonaName(user);
            HandleMessage(username, message);
        }
        else if (messageType == 1 && user == Owner)
        {
            HandleMessage("Server", message);
        }
    }

    private void HandleMessage(string user, string message)
    {
        foreach (var entry in _messageHandlers)
        {
            if (entry.handler.Invoke(user, message))
            {
                break;
            }
        }
    }
    
    public void SendChatMessage(string message)
    {
        if (!Lobby.IsValid())
        {
            return;
        }

        var buffer = new Buffer();
        buffer.Write((byte)0);
        buffer.Write(message);
        SteamMatchmaking.SendLobbyChatMsg(Lobby, buffer.Data, buffer.WriteHead);
    }
    
    public void SendServerMessage(string message)
    {
        if (!Lobby.IsValid() || !Server)
        {
            return;
        }

        var buffer = new Buffer();
        buffer.Write((byte)1);
        buffer.Write(message);
        SteamMatchmaking.SendLobbyChatMsg(Lobby, buffer.Data, buffer.WriteHead);
    }

    public void AddChatMessageHandler(int priority, ChatMessageHandler handler)
    {
        _messageHandlers.Add((priority, handler));
        _messageHandlers.Sort((a, b) => b.priority.CompareTo(a.priority));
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

        var unlocks = PacketHandler.BuildHostUnlocksPacket();
        if (unlocks.Unlocks.Count > 0 || unlocks.CraaghelmUnlocks.Count > 0)
        {
            var sid = new SteamNetworkingIdentity();
            sid.SetSteamID(id);
            SendSingle(unlocks, sid);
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
        var sid = new SteamNetworkingIdentity();
        sid.SetSteamID(id);
        var packet = new DisconnectPacket()
        {
            DisconnectReason = reason
        };
        SendSingle(packet, sid);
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

    private bool HandleChannel(Channel channel)
    {
        var received = SteamNetworkingMessages.ReceiveMessagesOnChannel(
            (int)channel,
            _messages,
            MaxMessages
        );

        for (var i = 0; i < received; ++i)
        {
            try
            {
                var message = Marshal.PtrToStructure<SteamNetworkingMessage_t>(_messages[i]);
                if (_peers.Contains(message.m_identityPeer.GetSteamID()))
                {
                    _lastPeerMessage = Time.realtimeSinceStartup;
                    var buffer = new Buffer(message.m_cbSize);
                    Marshal.Copy(message.m_pData, buffer.Data, 0, buffer.Data.Length);
                    HandlePacket(ref message.m_identityPeer, buffer, PacketTypes);
                }
                else if (_pendingPeers.Contains(message.m_identityPeer.GetSteamID()) || AdmitLobbyMember(message.m_identityPeer.GetSteamID()))
                {
                    var buffer = new Buffer(message.m_cbSize);
                    Marshal.Copy(message.m_pData, buffer.Data, 0, buffer.Data.Length);
                    HandlePacket(ref message.m_identityPeer, buffer, PendingPeerPacketTypes);
                }
            }
            catch (Exception e)
            {
                // A handler throwing must not abort the batch or — via the skipped Release below —
                // leak the native Steam message. A per-frame handler exception that leaks handles
                // exhausts native memory and hard-crashes the process, so the Release is in finally.
                Plugin.Log.LogError($"Exception handling packet on channel {channel}: {e}");
            }
            finally
            {
                SteamNetworkingMessage_t.Release(_messages[i]);
            }
        }

        return received != 0;
    }
    
    private const float LobbyCheckInterval = 1f;
    private const int LobbyChecksUntilLost = 10;
    private float _nextLobbyCheck;
    private float _lastPeerMessage;
    private int _failedLobbyChecks;

    // Steam drops a machine from the lobby when it loses its connection, for example a Steam Deck that was asleep. The
    // others are told that it left; nobody tells the machine itself.
    private void CheckOwnMembership()
    {
        if (!Online || !Lobby.IsValid() || Time.realtimeSinceStartup < _nextLobbyCheck)
        {
            return;
        }

        _nextLobbyCheck = Time.realtimeSinceStartup + LobbyCheckInterval;
        if (SceneTransitionManagerPatch.WaitingForAfterMatchSave || (Server && !SceneTransitionManagerPatch.InLevelSelect))
        {
            // The end screen still saves the group's progress. And a host's level needs nobody else; without a lobby it
            // ends on the way back to the level select.
            _failedLobbyChecks = 0;
            return;
        }

        // As long as the others still talk to us the game goes on, whatever Steam says about the lobby.
        if (IsLobbyMember(SteamUser.GetSteamID()) || Time.realtimeSinceStartup - _lastPeerMessage < LobbyChecksUntilLost)
        {
            _failedLobbyChecks = 0;
            return;
        }

        if (++_failedLobbyChecks < LobbyChecksUntilLost)
        {
            return;
        }

        _failedLobbyChecks = 0;
        Plugin.Log.LogWarning($"Network> no longer in lobby {Lobby.m_SteamID}, leaving the game");
        Local();
        SceneTransitionManagerPatch.Transition("_StartMenu", SceneTransitionManagerPatch.CurrentScene);
        UIManager.CreateMessageDialog("Connection lost",
            "Steam lost the connection to the lobby.\nOpen Multiplayer to join or host again.");
    }

    private void Update()
    {
        CheckOwnMembership();
        if (_peers.Count > 0 || _pendingPeers.Count > 0 || (Online && Server))
        {
            foreach (var channel in Enum.GetValues(typeof(Channel)))
            {
                while (HandleChannel((Channel)channel)) {}
            }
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
        if (PacketHandler.AwaitingConnectionApproval)
        {
            UIManager.LobbyListPanel.CloseConnectingDialog();
            PacketHandler.AwaitingConnectionApproval = false;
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
        _lastOrderedPackages.Clear();
    }
    
    // Asked to join a lobby and not let in yet.
    public bool IsJoining => _joining != CSteamID.Nil || PacketHandler.AwaitingConnectionApproval;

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

    // Players can only join on the map. OnSceneChanged opens the lobby again there.
    public void CloseLobbyToOthers()
    {
        if (Lobby.IsValid())
        {
            SteamMatchmaking.SetLobbyJoinable(Lobby, false);
        }
    }

    // Everybody the group's saves and progress go to. Steam can lose a lobby while the players are still connected.
    public IEnumerable<CSteamID> Partners
    {
        get
        {
            var partners = new HashSet<CSteamID>(_peers);
            for (int i = 0, count = SteamMatchmaking.GetNumLobbyMembers(Lobby); i < count; ++i)
            {
                partners.Add(SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i));
            }

            partners.Remove(SteamUser.GetSteamID());
            return partners;
        }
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
        PacketHandler.AwaitingConnectionApproval = true;
        _peers.Add(Owner);
        StartCoroutine(GetApproval(password));
    }

    private IEnumerator GetApproval(string password)
    {
        var approvalPacket = new ApprovalPacket()
        {
            Password = password
        };
            
        var id = new SteamNetworkingIdentity();
        id.SetSteamID(Owner);
        var waited = 0f;
        while (PacketHandler.AwaitingConnectionApproval)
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

            SendSingle(approvalPacket, id);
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

    public void Send(BasePacket basePacket, bool handleLocal = false, CSteamID except = new())
    {
        if (basePacket is LoadoutOpenPacket openPacket)
        {
            Plugin.Log.LogInfo($"[LoadoutDiag] tx LoadoutOpen scene={openPacket.Scene} peers={_peers.Count} handleLocal={handleLocal} except={except.m_SteamID}");
        }

        if (Online && _peers.Count > 0)
        {
            var buffer = new Buffer();
            buffer.Write(basePacket.TypeID);
            basePacket.Send(buffer);
            var sid = new SteamNetworkingIdentity();
            foreach (var peer in _peers)
            {
                if (peer == except)
                {
                    continue;
                }
                
                sid.SetSteamID(peer);
                Send(buffer, sid, basePacket.DeliveryMask, basePacket.Channel);
            }
        }

        if (handleLocal)
        {
            var id = new SteamNetworkingIdentity();
            if (SteamManager.Initialized)
            {
                id.SetSteamID(SteamUser.GetSteamID());
            }
            
            PacketHandler.HandlePacket(id, basePacket);
        }
    }

    public void SendSingle(BasePacket basePacket, SteamNetworkingIdentity target)
    {
        var buffer = new Buffer();
        buffer.Write(basePacket.TypeID);
        basePacket.Send(buffer);
        Send(buffer, target, basePacket.DeliveryMask, basePacket.Channel);
    }

    private static void Send(Buffer buffer, SteamNetworkingIdentity target, int flags, Channel channel)
    {
        if (target.IsInvalid())
        {
            Plugin.Log.LogInfoFiltered("Network", $"Trying to send with an invalid id '{target.GetSteamID().m_SteamID}'");
            Plugin.Log.LogInfoFiltered("Network", Environment.StackTrace);
            return;
        }

        var handle = GCHandle.Alloc(buffer.Data, GCHandleType.Pinned);
        var pointer = handle.AddrOfPinnedObject();
        
        var result = SteamNetworkingMessages.SendMessageToUser(
            ref target,
            pointer,
            (uint)buffer.WriteHead,
            flags | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession,
            (int)channel
        );
        handle.Free();

        if (result != EResult.k_EResultOK)
        {
            Plugin.Log.LogWarningFiltered("Network", $"SendMessage to {target.GetSteamID().m_SteamID} returned error '{result}'");
        }
    }

    internal static readonly Dictionary<PacketId, Type> PendingPeerPacketTypes = new()
    {
        { ApprovalPacket.PacketID, typeof(ApprovalPacket) },
    };

    internal static readonly Dictionary<PacketId, Type> PacketTypes = new()
    {
        { DisconnectPacket.PacketID, typeof(DisconnectPacket) },
        { PeerListPacket.PacketID, typeof(PeerListPacket) },
        
        { SyncPingPacket.PacketID, typeof(SyncPingPacket) },
        { SyncPongPacket.PacketID, typeof(SyncPongPacket) },
        { SyncPingInfoPacket.PacketID, typeof(SyncPingInfoPacket) },
        { SyncAllyPathfinderPacket.PacketID, typeof(SyncAllyPathfinderPacket) },
        { SyncEnemyPathfinderPacket.PacketID, typeof(SyncEnemyPathfinderPacket) },
        { SyncHpPacket.PacketID, typeof(SyncHpPacket) },
        { SyncLevelDataPacket.PacketID, typeof(SyncLevelDataPacket) },
        { SyncPlayerInputPacket.PacketID, typeof(SyncPlayerInputPacket) },
        { SyncPositionPacket.PacketID, typeof(SyncPositionPacket) },
        { SyncResourcePacket.PacketID, typeof(SyncResourcePacket) },
        
        { BossSpawnPacket.PacketID, typeof(BossSpawnPacket) },
        { LoadoutOpenPacket.PacketID, typeof(LoadoutOpenPacket) },
        { LoadoutSelectionPacket.PacketID, typeof(LoadoutSelectionPacket) },
        { LoadoutWeaponPacket.PacketID, typeof(LoadoutWeaponPacket) },
        { LoadoutClosePacket.PacketID, typeof(LoadoutClosePacket) },
        { LoadoutReadyPacket.PacketID, typeof(LoadoutReadyPacket) },
        { OutfitPacket.PacketID, typeof(OutfitPacket) },
        { BoltPacket.PacketID, typeof(BoltPacket) },
        { EnemyMovePacket.PacketID, typeof(EnemyMovePacket) },
        { LoadoutStateRequestPacket.PacketID, typeof(LoadoutStateRequestPacket) },
        { HostUnlocksPacket.PacketID, typeof(HostUnlocksPacket) },
        { CombinedPacket.PacketID, typeof(CombinedPacket) },
        { DamageFeedbackPacket.PacketID, typeof(DamageFeedbackPacket) },
        { DayNightPacket.PacketID, typeof(DayNightPacket) },
        { EnemySpawnPacket.PacketID, typeof(EnemySpawnPacket) },
        { LockTargetPacket.PacketID, typeof(LockTargetPacket) },
        { RequestLevelPacket.PacketID, typeof(RequestLevelPacket)},
        { RestartLevelPacket.PacketID, typeof(RestartLevelPacket)},
        { ResignPacket.PacketID, typeof(ResignPacket)},
        { VictoryPacket.PacketID, typeof(VictoryPacket)},
        { TeleportPlayerPacket.PacketID, typeof(TeleportPlayerPacket) },
        { WeaponRequestPacket.PacketID, typeof(WeaponRequestPacket) },
        { WeaponResponsePacket.PacketID, typeof(WeaponResponsePacket) },
        
        { BuildOrUpgradePacket.PacketID, typeof(BuildOrUpgradePacket) },
        { CancelBuildPacket.PacketID, typeof(CancelBuildPacket) },
        { CommandAddPacket.PacketID, typeof(CommandAddPacket) },
        { CommandPlacePacket.PacketID, typeof(CommandPlacePacket) },
        { CommandHoldPositionPacket.PacketID, typeof(CommandHoldPositionPacket) },
        { ConfirmBuildPacket.PacketID, typeof(ConfirmBuildPacket) },
        { BoostBuildingPacket.PacketID, typeof(BoostBuildingPacket) },
        { TogglePathPacket.PacketID, typeof(TogglePathPacket) },
        { PowerUpPacket.PacketID, typeof(PowerUpPacket) },
        { DeathSpawnPacket.PacketID, typeof(DeathSpawnPacket) },
        { ManualAttackPacket.PacketID, typeof(ManualAttackPacket) },
    };

    private int GetLastOrderedPackage(int player, Channel channel)
    {
        return _lastOrderedPackages.TryGetValue((player, channel), out var value) ? value : -1;
    }

    private void SetLastOrderedPackage(int player, Channel channel, int value)
    {
        _lastOrderedPackages[(player, channel)] = value;
    }

    public static BasePacket CreatePacket(PacketId id)
    {
        return CreatePacket(id, PacketTypes);
    }

    // For every position of every enemy, 20 times a second: Activator remembers the constructors.
    private static BasePacket CreatePacket(PacketId id, Dictionary<PacketId, Type> types)
    {
        return types.TryGetValue(id, out var type) ? (BasePacket)Activator.CreateInstance(type) : null;
    }
    
    private void HandlePacket(ref SteamNetworkingIdentity sender, Buffer buffer, Dictionary<PacketId, Type> types)
    {
        var type = buffer.ReadPacketId();
        var basePacket = CreatePacket(type, types);
        if (basePacket == null)
        {
            Plugin.Log.LogInfoFiltered("Network", $"Received unknown packet (type: '{type}', size: {buffer.Data.Length})");
            return;
        }
        
        basePacket.Receive(buffer);

        if (type == PacketId.Combined)
        {
            foreach (var innerPacket in ((CombinedPacket)basePacket).Packets)
            {
                try
                {
                    HandlePacket(ref sender, innerPacket);
                }
                catch (Exception e)
                {
                    // The others in it have nothing to do with this one.
                    Plugin.Log.LogError($"Exception handling combined packet {innerPacket.TypeID}: {e}");
                }
            }
        }
        else
        {
            if (basePacket is LoadoutOpenPacket openPacket)
            {
                Plugin.Log.LogInfo($"[LoadoutDiag] rx LoadoutOpen scene={openPacket.Scene} from={sender.GetSteamID().m_SteamID}");
            }
            HandlePacket(ref sender, basePacket);
        }
    }

    private void HandlePacket(ref SteamNetworkingIdentity sender, BasePacket packet)
    {
        if (packet is BaseOrderedPacket orderedPacket)
        {
            var order = orderedPacket.GetOrder();
            var lastCount = GetLastOrderedPackage(order.player, orderedPacket.Channel);
            if (lastCount >= order.count)
            {
                // Packet arrived late, discard it.
                return;
            }

            SetLastOrderedPackage(order.player, orderedPacket.Channel, order.count);
        }
        
        if (packet.CanHandle(sender.GetSteamID()))
        {
            PacketHandler.HandlePacket(sender, packet);
        }
        else
        {
            Plugin.Log.LogInfoFiltered("Network", $"Received unauthorized packet from '{sender.GetSteamID().m_SteamID}' (type: '{packet.TypeID}')");
        }

        if (Server && packet.ShouldPropagate)
        {
            Send(packet, false, sender.GetSteamID());
        }
    }

    private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t request)
    {
        Plugin.Log.LogInfoFiltered("Network", $"Got lobby join request {request.m_steamIDLobby} : {request.m_steamIDFriend}");
        if (Online && request.m_steamIDLobby == Lobby)
        {
            // Joining starts with leaving, and inside a level nobody is let in again.
            return;
        }

        var friend = request.m_steamIDFriend.IsValid()
            ? SteamFriends.GetFriendPersonaName(request.m_steamIDFriend)
            : "the invited lobby";
        UIManager.LobbyListPanel.Join(request.m_steamIDLobby, friend);
    }

    private void OnLobbyEntered(LobbyEnter_t entered, bool ioFailure)
    {
        if (_joining == CSteamID.Nil)
        {
            // Cancelled while Steam was still working on it.
            if (!ioFailure && entered.m_EChatRoomEnterResponse == (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                Plugin.Log.LogInfoFiltered("Network", $"Leaving lobby {entered.m_ulSteamIDLobby}, joining it was cancelled");
                SteamMatchmaking.LeaveLobby(new CSteamID(entered.m_ulSteamIDLobby));
            }

            return;
        }

        _joining = CSteamID.Nil;
        if (ioFailure)
        {
            UIManager.LobbyListPanel.CloseConnectingDialog();
            Plugin.Log.LogInfoFiltered("Network", "IO error encountered");
            CancelJoin();
            UIManager.CreateMessageDialog("Could not join", "Steam did not answer. Please try again.");
            return;
        }
        
        if (entered.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
        {
            UIManager.LobbyListPanel.CloseConnectingDialog();
            Plugin.Log.LogInfoFiltered("Network", $"Failed to join lobby with code {entered.m_EChatRoomEnterResponse}");
            CancelJoin();
            UIManager.CreateMessageDialog("Could not join",
                entered.m_EChatRoomEnterResponse == (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseFull
                    ? "The game is full."
                    : "The game no longer exists, or the host is inside a level.\nPlayers can only join while the host is on the map.");
            return;
        }

        var id = new CSteamID(entered.m_ulSteamIDLobby);
        if (Plugin.Instance.Updater.HandleVersionMismatch(id))
        {
            return;
        }

        if (SteamMatchmaking.GetLobbyData(id, "password") == "yes" && _password == null)
        {
            UIManager.LobbyListPanel.ShowHideConnectingDialog(false);
            UIManager.CreatePasswordDialog(
                (password) =>
                {
                    UIManager.LobbyListPanel.ShowHideConnectingDialog(true);
                    _password = password;
                    Connect(id, _password);
                },
                () =>
                {
                    // Steam already counts us as a member of this lobby.
                    SteamMatchmaking.LeaveLobby(id);
                    UIManager.LobbyListPanel.CloseConnectingDialog();
                    CancelJoin();
                }
            );
        }
        else
        {
            Connect(id, _password);
        }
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

    private bool IsLobbyMember(CSteamID id)
    {
        for (int i = 0, count = SteamMatchmaking.GetNumLobbyMembers(Lobby); i < count; ++i)
        {
            if (SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i) == id)
            {
                return true;
            }
        }

        return false;
    }

    private void OnLobbyChatUpdate(LobbyChatUpdate_t update)
    {
        if (!Online)
        {
            return;
        }

        if ((update.m_rgfChatMemberStateChange & (uint)EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0)
        {
            return;
        }
        
        Plugin.Log.LogInfoFiltered("Network", $"{update.m_ulSteamIDUserChanged} left");

        var id = new CSteamID(update.m_ulSteamIDUserChanged);
        RemovePlayer(id);
        _peers.Remove(id);
        if (Owner == id)
        {
            MigrateServer();
        }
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
        if (Owner == SteamUser.GetSteamID() && PacketHandler.AwaitingConnectionApproval)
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
            PacketHandler.AwaitingConnectionApproval = false;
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