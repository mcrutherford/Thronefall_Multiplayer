using Steamworks;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Network.Packets.Game;

// A mole starts to dig, or the Corrupt King to jump. See EnemyMovePatch.
public class EnemyMovePacket : BasePacket
{
    public const PacketId PacketID = PacketId.EnemyMove;

    public ushort Enemy;
    public Vector3 Position;
    // What the Corrupt King jumps at.
    public IdentifierData Target;
    // The mole's dice.
    public int Seed;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;

    public override bool CanHandle(CSteamID sender)
    {
        return Plugin.Instance.Network.IsServer(sender);
    }

    public override void Send(Buffer writer)
    {
        writer.Write(Enemy);
        writer.Write(Position);
        writer.Write(Target);
        writer.Write(Seed);
    }

    public override void Receive(Buffer reader)
    {
        Enemy = reader.ReadUInt16();
        Position = reader.ReadVector3();
        Target = reader.ReadIdentifierData();
        Seed = reader.ReadInt32();
    }
}
