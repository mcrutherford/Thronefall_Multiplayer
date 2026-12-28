using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Craaghelm's platforms and drawbridges move whoever stands on them to safety first, but only one player, which could be
// another machine's. Every machine now looks after its own; the teleport is sent to the others.
internal static class PlatformPatch
{
    private static PlayerMovement OwnPawnOn(Collider area, LayerMask layer)
    {
        var pawn = Plugin.Instance.PlayerManager.LocalPlayer?.Object;
        if (pawn == null)
        {
            return null;
        }

        // The game's own box around the platform.
        var extents = area.bounds.extents + new Vector3(0.5f, 3f, 0.5f);
        foreach (var collider in Physics.OverlapBox(area.bounds.center, extents, Quaternion.identity, layer))
        {
            if (collider.transform.IsChildOf(pawn.transform))
            {
                return pawn.GetComponent<PlayerMovement>();
            }
        }

        return null;
    }

    [HarmonyPatch(typeof(PlatformMover), nameof(PlatformMover.GetOccupants))]
    private static class Platform
    {
        private static void Postfix(ref PlayerMovement player, Collider ___platformCollider, LayerMask ___playerLayer)
        {
            if (Plugin.Instance.Network.Online)
            {
                player = OwnPawnOn(___platformCollider, ___playerLayer);
            }
        }
    }

    [HarmonyPatch(typeof(OccupancyCleaner), "GetOccupants")]
    private static class Drawbridge
    {
        private static void Postfix(ref PlayerMovement player, Collider ___occupancyCollider, LayerMask ___unitLayer)
        {
            if (Plugin.Instance.Network.Online)
            {
                player = OwnPawnOn(___occupancyCollider, ___unitLayer);
            }
        }
    }
}

// A tunnel builds its other entrance along with it. The game refuses that while an upgrade choice is open, which can be
// the case on the machine of a player who is not building it.
[HarmonyPatch(typeof(Tunnel), nameof(Tunnel.BuildMeToo))]
internal static class TunnelPatch
{
    private static void Prefix(out bool __state)
    {
        var choices = ChoiceManager.instance;
        __state = Plugin.Instance.Network.Online && choices != null && choices.ChoiceCoroutineRunning;
        if (__state)
        {
            Traverse.Create(choices).Field<bool>("choiceCoroutineRunning").Value = false;
        }
    }

    private static void Finalizer(bool __state)
    {
        if (__state)
        {
            Traverse.Create(ChoiceManager.instance).Field<bool>("choiceCoroutineRunning").Value = true;
        }
    }
}
