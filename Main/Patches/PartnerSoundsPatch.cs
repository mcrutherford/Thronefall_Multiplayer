using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// Falling and coming back share their sources with the hits and the weapon, which get quieter with distance for the other
// players' pawns. See PartnerSounds.
[HarmonyPatch]
internal static class FallAndReviveSoundPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(PlayerCharacterAudio), "OnDeath");
        yield return AccessTools.DeclaredMethod(typeof(PlayerCharacterAudioCraaghelm), "OnDeath");
        yield return AccessTools.DeclaredMethod(typeof(PlayerCharacterAudio), "OnRevive");
    }

    private static void Prefix(PlayerCharacterAudio __instance, out (AudioSource fx, AudioSource dmg) __state)
    {
        __state = (__instance.fxAudioSource, __instance.dmgAudioSource);
        if (__instance.TryGetComponent<PartnerSounds>(out var sounds))
        {
            __instance.fxAudioSource = sounds.Everywhere;
            __instance.dmgAudioSource = sounds.Everywhere;
        }
    }

    private static void Finalizer(PlayerCharacterAudio __instance, (AudioSource fx, AudioSource dmg) __state)
    {
        (__instance.fxAudioSource, __instance.dmgAudioSource) = __state;
    }
}

// Active abilities, their cooldown and the Long Bow's stab are not played by the pawn but by the game's shared sources,
// without a place.
[HarmonyPatch]
internal static class WeaponSoundPatch
{
    // The pawn of another player whose weapon is at work right now, set by ManualAttackPatch.
    public static Transform Partner;

    // The game's priorities for the sounds of weapons. What dies from the hit, like a boss, has a lower one (a higher
    // number) and stays as loud as it is.
    private const int FirstWeaponPriority = 1;
    private const int LastWeaponPriority = 5;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        return AccessTools.GetDeclaredMethods(typeof(ThronefallAudioManager))
            .Where(m => m.Name == nameof(ThronefallAudioManager.PlaySoundAsOneShot));
    }

    private static void Prefix(int priority, ref bool worldspace, ref Vector3 position)
    {
        if (Partner == null || priority < FirstWeaponPriority || priority > LastWeaponPriority)
        {
            return;
        }

        // The Lightning Wand's is played at a place, but the game does not say which.
        if (!worldspace || position == Vector3.zero)
        {
            worldspace = true;
            position = Partner.position;
        }
    }
}
