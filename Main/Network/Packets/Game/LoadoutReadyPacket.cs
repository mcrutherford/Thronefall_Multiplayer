namespace ThronefallMP.Network.Packets.Game;

// "This player is done choosing" (pressed Play or Continue), or went back and is choosing again.
public class LoadoutReadyPacket : BasePacket
{
    public const PacketId PacketID = PacketId.LoadoutReady;

    public ushort PlayerId;
    public string Scene;
    public bool Ready;
    public LoadoutState.RunChoice Choice;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;
    public override bool ShouldPropagate => true;

    public override void Send(Buffer writer)
    {
        writer.Write(PlayerId);
        writer.Write(Scene);
        writer.Write(Ready);
        writer.Write((byte)Choice);
    }

    public override void Receive(Buffer reader)
    {
        PlayerId = reader.ReadUInt16();
        Scene = reader.ReadString();
        Ready = reader.ReadBoolean();
        Choice = (LoadoutState.RunChoice)reader.ReadByte();
    }
}
