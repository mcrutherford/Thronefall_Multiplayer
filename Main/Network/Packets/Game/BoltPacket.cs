using UnityEngine;

namespace ThronefallMP.Network.Packets.Game;

// Where the host drops the next bolt of an Ice and Fire temple or of the Ghost Queen.
public class BoltPacket : BasePacket
{
    public const PacketId PacketID = PacketId.Bolt;

    public bool GhostQueen;
    public Vector3 Position;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;

    public override void Send(Buffer writer)
    {
        writer.Write(GhostQueen);
        writer.Write(Position);
    }

    public override void Receive(Buffer reader)
    {
        GhostQueen = reader.ReadBoolean();
        Position = reader.ReadVector3();
    }
}
