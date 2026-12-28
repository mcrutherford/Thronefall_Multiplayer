using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// MinimapRenderer.DrawPlayer dereferences the PlayerMovement.instance singleton. The mod sets that singleton on
// the local player, but there is a brief window during scene load (minimap coroutine ticks before the local
// player is instantiated) where it is still null. HookGen emits no On. hook for MinimapRenderer, so guard the
// private DrawPlayer via Harmony and skip it until a player exists.
[HarmonyPatch(typeof(MinimapRenderer), "DrawPlayer")]
internal static class MinimapRendererPatch
{
    private static bool Prefix()
    {
        return PlayerMovement.instance != null; // false => skip original (nothing to draw yet)
    }

    private static bool _drawingOthers;

    // The other players, in the colour of their markers.
    private static void Postfix(MinimapRenderer __instance, Material ___matPlayer)
    {
        if (_drawingOthers || !Plugin.Instance.Network.Online || PlayerMovement.instance == null)
        {
            return;
        }

        var own = PlayerMovement.instance;
        var color = ___matPlayer.color;
        var drawn = false;
        _drawingOthers = true;
        try
        {
            ___matPlayer.color = PartnerMarkers.PartnerColor;
            foreach (PlayerInteraction pawn in PawnCooldowns.All())
            {
                var other = pawn.GetComponent<PlayerMovement>();
                if (other != null && other != own)
                {
                    PlayerMovement.instance = other;
                    Traverse.Create(__instance).Method("DrawPlayer").GetValue();
                    drawn = true;
                }
            }

            if (drawn)
            {
                // The own one on top.
                PlayerMovement.instance = own;
                ___matPlayer.color = color;
                Traverse.Create(__instance).Method("DrawPlayer").GetValue();
            }
        }
        finally
        {
            PlayerMovement.instance = own;
            ___matPlayer.color = color;
            _drawingOthers = false;
        }
    }
}
