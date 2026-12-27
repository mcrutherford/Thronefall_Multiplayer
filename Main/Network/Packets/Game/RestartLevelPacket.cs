namespace ThronefallMP.Network.Packets.Game;

public class RestartLevelPacket : BasePacket
{
    public const PacketId PacketID = PacketId.RestartLevel;

    public bool OverwriteSave;
    public int EndlessSeed;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;

    public override void Send(Buffer writer)
    {
        writer.Write(OverwriteSave);
        writer.Write(EndlessSeed);
    }

    public override void Receive(Buffer reader)
    {
        OverwriteSave = reader.ReadBoolean();
        EndlessSeed = reader.ReadInt32();
    }
}