namespace ThronefallMP.Network.Packets.Game;

public class RestartLevelPacket : BasePacket
{
    public const PacketId PacketID = PacketId.RestartLevel;

    public string Level;
    public bool OverwriteSave;
    public int EndlessSeed;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;

    public override void Send(Buffer writer)
    {
        writer.Write(Level);
        writer.Write(OverwriteSave);
        writer.Write(EndlessSeed);
    }

    public override void Receive(Buffer reader)
    {
        Level = reader.ReadString();
        OverwriteSave = reader.ReadBoolean();
        EndlessSeed = reader.ReadInt32();
    }
}
