using Steamworks;
using UnityEngine;

namespace ThronefallMP.Network.Packets.Game;

// An enemy of a boss's own wave, see SpawnPatch. BossSpawnRegistry knows which Spawn is meant.
public class BossSpawnPacket : BasePacket
{
    public const PacketId PacketID = PacketId.BossSpawn;

    public ushort SpawnRef;
    public ushort Id;
    public Vector3 Position;
    public int Coins;
    public bool Elite;
    public float DifficultyMulti;
    // Which one of this Spawn it is.
    public byte Number;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;
    public override bool CanHandle(CSteamID sender)
    {
        return Plugin.Instance.Network.IsServer(sender);
    }

    public override void Send(Buffer writer)
    {
        writer.Write(SpawnRef);
        writer.Write(Id);
        writer.Write(Position);
        writer.Write(Coins);
        writer.Write(Elite);
        writer.Write(DifficultyMulti);
        writer.Write(Number);
    }

    public override void Receive(Buffer reader)
    {
        SpawnRef = reader.ReadUInt16();
        Id = reader.ReadUInt16();
        Position = reader.ReadVector3();
        Coins = reader.ReadInt32();
        Elite = reader.ReadBoolean();
        DifficultyMulti = reader.ReadFloat();
        Number = reader.ReadByte();
    }
}
