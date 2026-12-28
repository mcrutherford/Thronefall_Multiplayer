using System.Collections.Generic;
using Steamworks;
using ThronefallMP.Components;

namespace ThronefallMP.Network.Packets.PlayerCommand;

// A client has used one of its control groups. Only its own machine knows which units are in it.
public class SelectUnitsPacket : BasePacket
{
    public const PacketId PacketID = PacketId.SelectUnits;

    public List<IdentifierData> Units = new();

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Player;
    public override bool CanHandle(CSteamID sender)
    {
        return Plugin.Instance.Network.Server;
    }

    public override void Send(Buffer writer)
    {
        writer.Write((ushort)Units.Count);
        foreach (var unit in Units)
        {
            writer.Write(unit);
        }
    }

    public override void Receive(Buffer reader)
    {
        var count = reader.ReadUInt16();
        Units.Clear();
        for (var i = 0; i < count; ++i)
        {
            Units.Add(reader.ReadIdentifierData());
        }
    }
}
