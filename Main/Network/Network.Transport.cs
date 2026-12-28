using System;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network;

// Packets: sending them to the others, and handling what arrives. A client only talks to the host.
public partial class Network
{
    // Indexed by Channel.
    private readonly SteamChannel[] _channels = Enum.GetValues(typeof(Channel)).Cast<Channel>()
        .Select(channel => new SteamChannel((int)channel, "Network", 100)).ToArray();
    private readonly Dictionary<(int player, Channel channel), int> _lastOrdered = new();
    private Action<CSteamID, byte[]> _onMessage;
    private float _lastPeerMessage;

    public void Send(BasePacket packet, bool handleLocal = false, CSteamID except = new())
    {
        if (Online && _peers.Count > 0)
        {
            var buffer = Write(packet);
            foreach (var peer in _peers)
            {
                if (peer != except)
                {
                    Send(buffer, peer, packet);
                }
            }
        }

        if (handleLocal)
        {
            PacketHandler.Handle(SteamManager.Initialized ? SteamId : CSteamID.Nil, packet);
        }
    }

    public void SendSingle(BasePacket packet, CSteamID target)
    {
        Send(Write(packet), target, packet);
    }

    private static Buffer Write(BasePacket packet)
    {
        var buffer = new Buffer();
        buffer.Write(packet.TypeID);
        packet.Send(buffer);
        return buffer;
    }

    private void Send(Buffer buffer, CSteamID target, BasePacket packet)
    {
        if (!target.IsValid())
        {
            Plugin.Log.LogWarningFiltered("Network", $"No receiver for {packet.TypeID}\n{Environment.StackTrace}");
            return;
        }

        _channels[(int)packet.Channel].Send(target, buffer.Data, buffer.WriteHead, packet.DeliveryMask);
    }

    private void ReceiveMessages()
    {
        foreach (var channel in _channels)
        {
            while (channel.Receive(_onMessage)) {}
        }
    }

    private void OnMessage(CSteamID sender, byte[] data)
    {
        var admitted = _peers.Contains(sender);
        if (admitted)
        {
            _lastPeerMessage = Time.realtimeSinceStartup;
        }
        else if (!_pendingPeers.Contains(sender) && !AdmitLobbyMember(sender))
        {
            return;
        }

        var buffer = new Buffer { Data = data };
        var type = buffer.ReadPacketId();
        var packet = PacketHandler.MayBeSentBy(admitted, type) ? PacketHandler.Create(type) : null;
        if (packet == null)
        {
            Plugin.Log.LogInfoFiltered("Network", $"Received unknown packet (type: '{type}', size: {data.Length})");
            return;
        }

        packet.Receive(buffer);
        if (packet is not CombinedPacket combined)
        {
            Handle(sender, packet);
            return;
        }

        foreach (var inner in combined.Packets)
        {
            try
            {
                Handle(sender, inner);
            }
            catch (Exception e)
            {
                // The others in it have nothing to do with this one.
                Plugin.Log.LogError($"Exception handling combined packet {inner.TypeID}: {e}");
            }
        }
    }

    private void Handle(CSteamID sender, BasePacket packet)
    {
        if (packet is BaseOrderedPacket ordered)
        {
            var (player, count) = ordered.GetOrder();
            if (_lastOrdered.TryGetValue((player, packet.Channel), out var last) && last >= count)
            {
                // Overtaken by a newer one.
                return;
            }

            _lastOrdered[(player, packet.Channel)] = count;
        }

        if (packet.CanHandle(sender))
        {
            PacketHandler.Handle(sender, packet);
        }
        else
        {
            Plugin.Log.LogInfoFiltered("Network", $"Received unauthorized packet from '{sender.m_SteamID}' (type: '{packet.TypeID}')");
        }

        if (Server && packet.ShouldPropagate)
        {
            Send(packet, false, sender);
        }
    }
}
