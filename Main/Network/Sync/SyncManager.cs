using System.Collections.Generic;
using Steamworks;
using ThronefallMP.Network.Packets;

namespace ThronefallMP.Network.Sync;

// Everything that is kept the same by sending its state over and over, see BaseSync and BaseTargetSync. They register
// themselves when Plugin makes them.
public static class SyncManager
{
    private static readonly List<BaseSync> Syncs = new();
    private static readonly List<BaseTargetSync> TargetSyncs = new();

    public static void RegisterSync(BaseSync sync) => Syncs.Add(sync);
    public static void RegisterSync(BaseTargetSync sync) => TargetSyncs.Add(sync);

    public static void UpdateSyncs()
    {
        Syncs.ForEach(sync => sync.Update());
        TargetSyncs.ForEach(sync => sync.Update());
    }

    // A session has ended, or somebody has arrived who knows nothing yet.
    public static void SendAllAgain()
    {
        Syncs.ForEach(sync => sync.Reset());
        TargetSyncs.ForEach(sync => sync.Reset());
    }

    public static bool HandlePacket(CSteamID sender, BasePacket packet)
    {
        var sync = Syncs.Find(s => s.CanHandle(packet));
        sync?.Handle(sender, packet);
        var targetSync = sync == null ? TargetSyncs.Find(s => s.CanHandle(packet)) : null;
        targetSync?.Handle(sender, packet);
        return sync != null || targetSync != null;
    }
}
