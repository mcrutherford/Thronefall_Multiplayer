using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Riding into a long spear (and into Craaghelm's lancers) hurts and slows "the player", which was the host's pawn on every
// machine: everybody else rode through them. The host takes the health away, each machine slows its own pawn.
[HarmonyPatch(typeof(DamagePlayerWhenEnteringRange), "Update")]
internal static class SpearPatch
{
    private static readonly ConditionalWeakTable<DamagePlayerWhenEnteringRange, HashSet<PlayerInteraction>> InRange = new();

    private static readonly Action<DamagePlayerWhenEnteringRange> ApplyDamage =
        AccessTools.MethodDelegate<Action<DamagePlayerWhenEnteringRange>>(
            AccessTools.DeclaredMethod(typeof(DamagePlayerWhenEnteringRange), "ApplyDamage"));

    private static bool Prefix(
        DamagePlayerWhenEnteringRange __instance, float ___range,
        ref Hp ___playerHp, ref PlayerMovement ___playerMovement)
    {
        if (!Plugin.Instance.Network.Online)
        {
            return true;
        }

        var inRange = InRange.GetOrCreateValue(__instance);
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            var toPawn = pawn.transform.position - __instance.transform.position;
            if (toPawn.magnitude > ___range)
            {
                inRange.Remove(pawn);
                continue;
            }

            if (!inRange.Add(pawn) || !pawn.TryGetComponent<PlayerMovement>(out var movement) ||
                !pawn.TryGetComponent<Hp>(out var hp) || Vector3.Dot(movement.Velocity, toPawn.normalized) >= 0f)
            {
                continue;
            }

            ___playerHp = hp;
            ___playerMovement = movement;
            ApplyDamage(__instance);
        }

        return false;
    }
}
