using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Snow, rain and embers hang on the level's own player, which PlayerMovementPatch replaces with a pawn per player.
[HarmonyPatch]
internal static class WeatherPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(ColorAndLightManager), "Start");
        yield return AccessTools.DeclaredMethod(
            typeof(ColorAndLightManager), nameof(ColorAndLightManager.EasySwitchEntireColorSchemeTo));
    }

    private static void Prefix(ref Transform ___playerTransform)
    {
        var pawn = Plugin.Instance.PlayerManager.LocalPlayer?.Object;
        if (pawn != null)
        {
            ___playerTransform = pawn.transform;
        }
    }
}
