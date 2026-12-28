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

// Joining and leaving.
internal static class SessionHandlers
{
    public static void Approval(CSteamID sender, ApprovalPacket packet)
    {
        Plugin.Log.LogInfoFiltered("PacketHandler", $"Handling approval of {sender.m_SteamID}");
        if (!packet.SameVersion)
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"{sender.m_SteamID} has wrong version");
            Plugin.Instance.Network.KickPeer(sender, DisconnectPacket.Reason.WrongVersion);
        }
        else if (Plugin.Instance.Network.Authenticate(packet.Password))
        {
            if (!SceneTransitionManagerPatch.InLevelSelect || SceneTransitionManager.instance.SceneTransitionIsRunning)
            {
                // Pawns only exist once the level select has loaded. The player asks again every two seconds.
                return;
            }

            Plugin.Log.LogInfoFiltered("PacketHandler", $"{sender.m_SteamID} Authenticated");
            Plugin.Instance.Network.AddPlayer(sender);
        }
        else
        {
            Plugin.Log.LogInfoFiltered("PacketHandler", $"Authentication of {sender.m_SteamID} failed");
            Plugin.Instance.Network.KickPeer(sender, DisconnectPacket.Reason.WrongPassword);
        }
    }

    public static void PeerList(PeerListPacket packet)
    {
        var self = SteamUser.GetSteamID();
        // The host may go on with the progress of a group that somebody has left.
        var others = (packet.Group.Count > 0 ? packet.Group : packet.Players.Select(p => p.SteamId))
            .Where(id => id != self).ToList();
        if (Plugin.Instance.Network.AwaitingApproval)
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
            Plugin.Instance.Network.AwaitingApproval = false;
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

    public static void Disconnect(DisconnectPacket packet)
    {
        Plugin.Instance.Network.AwaitingApproval = false;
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
}
