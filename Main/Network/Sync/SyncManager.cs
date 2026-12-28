using System.Collections.Generic;
using Steamworks;
using ThronefallMP.Network.Packets;

namespace ThronefallMP.Network.Sync;

// Everything that is kept the same by sending its state over and over, see BaseSync and BaseTargetSync. They register
// themselves when Plugin makes them.
public static class SyncManager
{
    private static readonly List<ISync> Syncs = new();

    public static void Register(ISync sync) => Syncs.Add(sync);

    public static void UpdateSyncs()
    {
        foreach (var sync in Syncs)
        {
            sync.Update();
        }
    }

    // A session has ended, or somebody has arrived who knows nothing yet.
    public static void SendAllAgain()
    {
        foreach (var sync in Syncs)
        {
            sync.Reset();
        }
    }

    // False when none of them knows the packet.
    public static bool Handle(CSteamID sender, BasePacket packet)
    {
        foreach (var sync in Syncs)
        {
            if (sync.CanHandle(packet))
            {
                sync.Handle(sender, packet);
                return true;
            }
        }

        return false;
    }
}
