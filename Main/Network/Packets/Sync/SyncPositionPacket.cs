using Steamworks;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Network.Packets.Sync;

public class SyncPositionPacket : BasePacket
{
    public const PacketId PacketID = PacketId.SyncPosition;

    public IdentifierData Target;
    public Vector3 Position;

    public override PacketId TypeID => PacketID;

    public override Channel Channel => Channel.SyncPositions;

    // The next one is on its way. Sent reliably, all that had piled up in a gap was replayed first, and everything else
    // waited for that.
    public override int DeliveryMask => Constants.k_nSteamNetworkingSend_UnreliableNoNagle;

    public override void Send(Buffer writer)
    {
        writer.Write(Target);
        writer.Write(Position);
    }

    public override void Receive(Buffer reader)
    {
        Target = reader.ReadIdentifierData();
        Position = reader.ReadVector3();
    }
}
