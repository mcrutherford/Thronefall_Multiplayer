namespace ThronefallMP.Network.Packets.PlayerCommand;

public class CommandPlacePacket : UnitOrderPacket
{
    public const PacketId PacketID = PacketId.CommandPlace;

    public override PacketId TypeID => PacketID;
}
