using HarmonyLib;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;

namespace ThronefallMP.Patches;

// The host decides a defeat. On a client the castle can look dead for a moment while its health is still arriving, and a
// player who had just joined saw the defeat screen.
[HarmonyPatch(typeof(LocalGamestate), "OnVitalObjectKill")]
public static class LocalGamestateDefeatPatch
{
    [HarmonyPrefix]
    private static bool OnVitalObjectKill()
    {
        var network = Plugin.Instance.Network;
        if (!network.Online)
        {
            return true; // Singleplayer: vanilla defeat as normal.
        }

        if (network.Server)
        {
            // The host runs the authoritative simulation, so its vital-object death is the real defeat.
            // Tell every client to follow (ResignPacket ends their match as well), then let
            // vanilla apply the host's own defeat. Only meaningful while InMatch — vanilla guards on that
            // too, so mirror it to avoid a spurious broadcast during teardown. Not from a level that is being left.
            if (LevelLoadQueue.Ready && LocalGamestate.Instance != null &&
                LocalGamestate.Instance.CurrentState == LocalGamestate.State.InMatch)
            {
                network.Send(new ResignPacket());
            }

            return true;
        }

        // Client: never self-declare defeat. The host broadcasts ResignPacket on a genuine loss; until
        // then a locally-dead-looking castle is just an un-synced HP value that HpSync will correct.
        return false;
    }
}
