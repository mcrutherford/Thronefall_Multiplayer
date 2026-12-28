namespace ThronefallMP.Network.Packets.Game;

// What a player wears, as chosen in the wardrobe. Every game only knows its own player's choice.
public class OutfitPacket : BasePacket
{
    public const PacketId PacketID = PacketId.Outfit;

    public ushort PlayerId;
    // The DLC realm has its own wardrobe with its own numbering.
    public bool Craaghelm;
    // Crown, armour, cape and mount, then the material of each; -1 is not set.
    public readonly int[] Parts = new int[8];

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;
    public override bool ShouldPropagate => true;

    public override void Send(Buffer writer)
    {
        writer.Write(PlayerId);
        writer.Write(Craaghelm);
        foreach (var part in Parts)
        {
            writer.Write(part);
        }
    }

    public override void Receive(Buffer reader)
    {
        PlayerId = reader.ReadUInt16();
        Craaghelm = reader.ReadBoolean();
        for (var i = 0; i < Parts.Length; ++i)
        {
            Parts[i] = reader.ReadInt32();
        }
    }
}
