namespace ThronefallMP.Network.Packets.Game;

// "Send me the open loadout window": from a machine that can show it now and may have missed that it was opened.
public class LoadoutStateRequestPacket : BasePacket
{
    public const PacketId PacketID = PacketId.LoadoutStateRequest;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;

    public override void Send(Buffer writer) { }

    public override void Receive(Buffer reader) { }
}
