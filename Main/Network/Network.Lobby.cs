using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network;

// The Steam lobby: who is in it, entering it, invites and chat.
public partial class Network
{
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

    public static IEnumerable<CSteamID> LobbyMembers(CSteamID lobby)
    {
        for (int i = 0, count = SteamMatchmaking.GetNumLobbyMembers(lobby); i < count; ++i)
        {
            yield return SteamMatchmaking.GetLobbyMemberByIndex(lobby, i);
        }
    }

    private bool IsLobbyMember(CSteamID id) => LobbyMembers(Lobby).Contains(id);

    // Everybody the group's saves and progress go to. Steam can lose a lobby while the players are still connected.
    public IEnumerable<CSteamID> Partners
    {
        get
        {
            var partners = new HashSet<CSteamID>(_peers);
            partners.UnionWith(LobbyMembers(Lobby));
            partners.Remove(SteamUser.GetSteamID());
            return partners;
        }
    }

    // Players can only join on the map. OnSceneChanged opens the lobby again there.
    public void CloseLobbyToOthers()
    {
        if (Lobby.IsValid())
        {
            SteamMatchmaking.SetLobbyJoinable(Lobby, false);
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
        StartCoroutine(JoinInvited(request.m_steamIDLobby, friend));
    }

    // On the way to the title screen the session is closed once more, which would end the new one as well.
    private static IEnumerator JoinInvited(CSteamID lobby, string friend)
    {
        while (SceneTransitionManagerPatch.CurrentScene == "_StartMenu" && SceneTransitionManager.instance != null &&
               SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            yield return null;
        }

        UIManager.LobbyListPanel.Join(lobby, friend);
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

    private const float LobbyCheckInterval = 1f;
    private const int LobbyChecksUntilLost = 10;
    private float _nextLobbyCheck;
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
        if (AfterMatchSave.Pending || (Server && !SceneTransitionManagerPatch.InLevelSelect))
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

    public delegate bool ChatMessageHandler(string user, string message);

    private readonly List<(int priority, ChatMessageHandler handler)> _messageHandlers = new();
    private readonly byte[] _chatBuffer = new byte[4096];
    private const byte FromPlayer = 0;
    private const byte FromServer = 1;

    private void OnChatMessageReceived(LobbyChatMsg_t chat)
    {
        if ((EChatEntryType)chat.m_eChatEntryType != EChatEntryType.k_EChatEntryTypeChatMsg)
        {
            return;
        }

        var length = SteamMatchmaking.GetLobbyChatEntry(
            new CSteamID(chat.m_ulSteamIDLobby),
            (int)chat.m_iChatID,
            out var user,
            _chatBuffer,
            _chatBuffer.Length,
            out _
        );

        var buffer = new Buffer() { Data = _chatBuffer };
        var messageType = buffer.ReadByte();
        var message = buffer.ReadString();
        if (buffer.ReadHead != length)
        {
            Plugin.Log.LogWarningFiltered("Network", "Received chat message of invalid length.");
        }

        if (messageType == FromPlayer)
        {
            var username = SteamFriends.GetFriendPersonaName(user);
            HandleMessage(username, message);
        }
        else if (messageType == FromServer && user == Owner)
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
        SendChat(FromPlayer, message);
    }

    public void SendServerMessage(string message)
    {
        if (Server)
        {
            SendChat(FromServer, message);
        }
    }

    private void SendChat(byte type, string message)
    {
        if (!Lobby.IsValid())
        {
            return;
        }

        var buffer = new Buffer();
        buffer.Write(type);
        buffer.Write(message);
        SteamMatchmaking.SendLobbyChatMsg(Lobby, buffer.Data, buffer.WriteHead);
    }

    public void AddChatMessageHandler(int priority, ChatMessageHandler handler)
    {
        _messageHandlers.Add((priority, handler));
        _messageHandlers.Sort((a, b) => b.priority.CompareTo(a.priority));
    }
}
