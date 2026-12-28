using System.Collections.Generic;
using Steamworks;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Network.Packets.PlayerCommand;

// The host sends units somewhere for a player.
public abstract class UnitOrderPacket : BasePacket
{
    public struct UnitData
    {
        public IdentifierData Unit;
        public Vector3 Home;
    }

    public ushort Player;
    public List<UnitData> Units = new();

    public override Channel Channel => Channel.Player;
    public override bool CanHandle(CSteamID sender)
    {
        return Plugin.Instance.Network.IsServer(sender);
    }

    public void Add(IEnumerable<PathfindMovementPlayerunit> units)
    {
        foreach (var unit in units)
        {
            Units.Add(new UnitData
            {
                Unit = new IdentifierData(unit.GetComponent<Identifier>()),
                Home = unit.HomePosition
            });
        }
    }

    public override void Send(Buffer writer)
    {
        writer.Write(Player);
        writer.Write((ushort)Units.Count);
        foreach (var unit in Units)
        {
            writer.Write(unit.Unit);
            writer.Write(unit.Home);
        }
    }

    public override void Receive(Buffer reader)
    {
        Player = reader.ReadUInt16();
        var count = reader.ReadUInt16();
        Units.Clear();
        for (var i = 0; i < count; ++i)
        {
            Units.Add(new UnitData
            {
                Unit = reader.ReadIdentifierData(),
                Home = reader.ReadVector3()
            });
        }
    }
}
