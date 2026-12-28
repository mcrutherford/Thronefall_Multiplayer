using Steamworks;

namespace ThronefallMP.Network.Packets.PlayerCommand;

// Craaghelm's Ancient Cannon, powered with energy cores for one night. Client -> server: a request for the state the
// client already switched to locally. Server -> clients: the authoritative state, also as the answer to a request.
public class PowerUpPacket : BasePacket
{
    public const PacketId PacketID = PacketId.PowerUp;

    public ushort PlayerID;
    public ushort Index;
    public bool PoweredUp;

    public override PacketId TypeID => PacketID;
    public override int DeliveryMask => Constants.k_nSteamNetworkingSend_Reliable;
    public override Channel Channel => Channel.Resources;

    public override void Send(Buffer writer)
    {
        writer.Write(PlayerID);
        writer.Write(Index);
        writer.Write(PoweredUp);
    }

    public override void Receive(Buffer reader)
    {
        PlayerID = reader.ReadUInt16();
        Index = reader.ReadUInt16();
        PoweredUp = reader.ReadBoolean();
    }
}
