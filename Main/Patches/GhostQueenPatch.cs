using System.Collections;
using HarmonyLib;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Patches;

// The Ghost Queen goes on to her next fire storm once all ghosts of a wave have appeared. Clients count the ghosts the
// host sends. The first one could arrive before a client had started the wave, which set the count back to zero: it
// waited for a ghost that never came and left out the fire storm, while the host's still did its damage.
[HarmonyPatch(typeof(Ghostqueen), "SpawnGhosts")]
internal static class GhostQueenPatch
{
    // Only if a ghost got lost altogether.
    private const float Patience = 5f;

    private static bool Prefix(Spawn ___waveToSpawn, ref IEnumerator __result)
    {
        var network = Plugin.Instance.Network;
        if (!network.Online || network.Server)
        {
            return true;
        }

        __result = WaitForGhosts(___waveToSpawn);
        return false;
    }

    private static IEnumerator WaitForGhosts(Spawn wave)
    {
        var left = wave.delay + wave.count * wave.interval + Patience;
        while (!wave.Finished && left > 0f)
        {
            left -= Time.deltaTime;
            yield return null;
        }

        // For the next time. By then the count may have started already.
        BossWaveCount.Forget(wave);
        wave.Reset();
    }
}

// Her fire bolts fall around "the player", at random. Every machine showed its own, but only those around the host did
// damage. The host's now count for everybody and fall around the living players in turn.
[HarmonyPatch(typeof(Ghostqueen), "SpawnFireBolt")]
internal static class GhostQueenBoltPatch
{
    private static int _turn;
    private static bool _showing;

    private static bool Prefix(ref Vector3 _position)
    {
        var network = Plugin.Instance.Network;
        if (!network.Online)
        {
            return true;
        }

        if (!network.Server)
        {
            return _showing;
        }

        var pawn = ClosestPawn.NextLiving(ref _turn);
        if (pawn != null && PlayerMovement.instance != null)
        {
            // Keeps the game's random distance.
            _position += pawn.transform.position - PlayerMovement.instance.transform.position;
        }

        network.Send(new BoltPacket { GhostQueen = true, Position = _position });
        return true;
    }

    public static void Show(Vector3 position)
    {
        var queen = Object.FindObjectOfType<Ghostqueen>();
        if (queen == null)
        {
            return;
        }

        _showing = true;
        try
        {
            Traverse.Create(queen).Method("SpawnFireBolt", position).GetValue();
        }
        finally
        {
            _showing = false;
        }
    }
}
