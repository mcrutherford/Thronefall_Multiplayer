namespace ThronefallMP.Network.Packets.Game;

// The host has survived the last night, see DayNightCyclePatch.
public class VictoryPacket : BasePacket
{
    public const PacketId PacketID = PacketId.Victory;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;
    public override bool ShouldPropagate => true;

    public override void Send(Buffer writer) { }

    public override void Receive(Buffer reader) { }
}
