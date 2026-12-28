using Steamworks;

namespace ThronefallMP.Network.Packets.Game;

public class DayNightPacket : BasePacket
{
    public const PacketId PacketID = PacketId.DayNight;

    public DayNightCycle.Timestate Timestate;
    public float NightLength;
    // How long enemies kept arriving; the time bonus of the night's score, and with it the XP, counts from there.
    public float SpawnPeriod;
    // The night's time limit ran out: the enemies still alive stay on the map instead of being removed.
    public bool TimedOut;

    public override PacketId TypeID => PacketID;
    public override Channel Channel => Channel.Game;

    public override void Send(Buffer writer)
    {
        writer.Write(Timestate == DayNightCycle.Timestate.Day);
        if (Timestate == DayNightCycle.Timestate.Day)
        {
            writer.Write(NightLength);
            writer.Write(SpawnPeriod);
            writer.Write(TimedOut);
        }
    }

    public override void Receive(Buffer reader)
    {
        Timestate = reader.ReadBoolean() ? DayNightCycle.Timestate.Day : DayNightCycle.Timestate.Night;
        if (Timestate == DayNightCycle.Timestate.Day)
        {
            NightLength = reader.ReadFloat();
            SpawnPeriod = reader.ReadFloat();
            TimedOut = reader.ReadBoolean();
        }
    }
}