using System;
using System.Collections.Generic;
using System.Linq;
using ThronefallMP.Network.Packets.Game;

namespace ThronefallMP.Network;

// Session-only set of equipment unlocked by the current MP host, per content pack. Joining clients can select these
// items in the shared loadout UI for the duration of the session without persisting anything to their save.
public static class HostUnlocks
{
    public static readonly HashSet<Equipment> Session = new();
    public static readonly HashSet<Equipment> CraaghelmSession = new();

    public static bool Contains(Equipment equipment) =>
        (Equippable.CurrentContentPack == Equippable.ContentPack.DLC_Craaghelm ? CraaghelmSession : Session)
        .Contains(equipment);

    // What this machine's player has unlocked, for the others.
    public static HostUnlocksPacket BuildPacket()
    {
        var packet = new HostUnlocksPacket();
        if (PerkManager.instance == null)
        {
            return packet;
        }

        foreach (var equippable in PerkManager.instance.allEquippables)
        {
            var equipment = Equip.Convert(equippable.name);
            if (equipment == Equipment.Invalid)
            {
                continue;
            }

            if (UnlockedIn(equippable, Equippable.ContentPack.BaseGame))
            {
                packet.Unlocks.Add(equipment);
            }

            if (UnlockedIn(equippable, Equippable.ContentPack.DLC_Craaghelm))
            {
                packet.CraaghelmUnlocks.Add(equipment);
            }
        }

        return packet;
    }

    private static bool UnlockedIn(Equippable equippable, Equippable.ContentPack pack)
    {
        try
        {
            return equippable.IsUnlockedInContentPack(pack);
        }
        catch (Exception)
        {
            // A required level the host's install does not have (no DLC).
            return false;
        }
    }

    // Whether anything has changed.
    public static bool Adopt(HostUnlocksPacket packet)
    {
        var baseGame = packet.Unlocks.Where(e => e != Equipment.Invalid).ToList();
        var craaghelm = packet.CraaghelmUnlocks.Where(e => e != Equipment.Invalid).ToList();
        if (Session.SetEquals(baseGame) && CraaghelmSession.SetEquals(craaghelm))
        {
            return false;
        }

        Reset();
        Session.UnionWith(baseGame);
        CraaghelmSession.UnionWith(craaghelm);
        return true;
    }

    public static void Reset()
    {
        Session.Clear();
        CraaghelmSession.Clear();
    }
}
