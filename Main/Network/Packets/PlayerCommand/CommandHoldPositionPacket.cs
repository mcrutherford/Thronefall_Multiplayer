namespace ThronefallMP.Network.Packets.PlayerCommand;

public class CommandHoldPositionPacket : UnitOrderPacket
{
    public const PacketId PacketID = PacketId.CommandHoldPosition;

    public override PacketId TypeID => PacketID;
}
