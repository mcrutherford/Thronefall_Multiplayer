using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Effects that ask where "the player" is, which is this machine's own pawn. Units and enemies are the host's, so only
// the host's player counted.
internal static class ClosestPawn
{
    public static PlayerInteraction To(Vector3 position, bool living = false)
    {
        PlayerInteraction closest = null;
        var best = float.MaxValue;
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            if (living && pawn.TryGetComponent<Hp>(out var hp) && hp.KnockedOut)
            {
                continue;
            }

            var distance = (pawn.transform.position - position).sqrMagnitude;
            if (distance < best)
            {
                best = distance;
                closest = pawn;
            }
        }

        return closest;
    }

    // One after the other, for things that are aimed at "the player" and keep their number that way.
    public static PlayerInteraction NextLiving(ref int turn)
    {
        var pawns = PawnCooldowns.All().Cast<PlayerInteraction>().ToList();
        var living = pawns.Where(p => p.TryGetComponent<Hp>(out var hp) && !hp.KnockedOut).ToList();
        if (living.Count > 0)
        {
            pawns = living;
        }

        return pawns.Count > 0 ? pawns[turn++ % pawns.Count] : null;
    }
}

// Lead by Example: units close to the player deal more damage.
[HarmonyPatch(typeof(PerkDamageModifyInPlayerRange), "UpdateDamageMultuplier")]
internal static class LeadByExamplePatch
{
    private static void Prefix(PerkDamageModifyInPlayerRange __instance, out PlayerMovement __state)
    {
        __state = PlayerMovement.instance;
        var closest = Plugin.Instance.Network.Online ? ClosestPawn.To(__instance.transform.position) : null;
        if (closest != null)
        {
            PlayerMovement.instance = closest.GetComponent<PlayerMovement>();
        }
    }

    private static void Finalizer(PlayerMovement __state)
    {
        PlayerMovement.instance = __state;
    }
}

// Moth God: enemies are faster away from light, and every player is one. The other players are added to the buildings'
// lights for the check.
[HarmonyPatch(typeof(MutatorMothGod), "RefreshEnemyStates")]
internal static class MothGodPatch
{
    private static void Prefix(
        ref Vector3[] ___lightPositions, ref float[] ___lightRadiiSqr, ref int ___lightSourceCount, float ___kingRadiusSqr,
        out int __state)
    {
        __state = ___lightSourceCount;
        if (!Plugin.Instance.Network.Online)
        {
            return;
        }

        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            if (!pawn.TryGetComponent<Hp>(out var hp) || hp.KnockedOut)
            {
                continue;
            }

            if (___lightSourceCount >= ___lightPositions.Length)
            {
                Array.Resize(ref ___lightPositions, ___lightSourceCount + 8);
                Array.Resize(ref ___lightRadiiSqr, ___lightSourceCount + 8);
            }

            ___lightPositions[___lightSourceCount] = pawn.transform.position;
            ___lightRadiiSqr[___lightSourceCount] = ___kingRadiusSqr;
            ++___lightSourceCount;
        }
    }

    private static void Finalizer(ref int ___lightSourceCount, int __state)
    {
        ___lightSourceCount = __state;
    }
}

// The angry Crystal Dragon hunts a player who is close to the castle, and goes for the castle once that one is gone.
internal static class CrystalDragonHunt
{
    // The living player closest to the castle.
    private static PlayerInteraction Prey()
    {
        var castle = CastleCenter.instance;
        return Plugin.Instance.Network.Online && castle != null ? ClosestPawn.To(castle.transform.position, true) : null;
    }

    // It takes the player closest to itself, alive or not. That one could lead it around for as long as the other player
    // stood near the castle.
    public static Vector3? Redirect(PathfindMovementEnemy enemy)
    {
        var target = enemy.SeekToTargetObj;
        if (target == null || !target.Tags.Contains(TagManager.ETag.Player) || !enemy.TryGetComponent<CrystalDragonPhasing>(out _))
        {
            return null;
        }

        var prey = Prey();
        if (prey == null || !prey.TryGetComponent<TaggedObject>(out var tagged))
        {
            return null;
        }

        Traverse.Create(enemy).Field<TaggedObject>("seekToTaggedObj").Value = tagged;
        return prey.transform.position;
    }

    // The game asks for this machine's player only.
    [HarmonyPatch(typeof(CrystalDragonPhasing), "UpdateAngerPhase")]
    private static class AngerPatch
    {
        private static void Prefix(CrystalDragonPhasing __instance, bool ___onPlayerHunt, out PlayerMovement __state)
        {
            __state = PlayerMovement.instance;
            var prey = Prey();
            if (prey != null)
            {
                PlayerMovement.instance = prey.GetComponent<PlayerMovement>();
            }
            else if (___onPlayerHunt && Plugin.Instance.Network.Online && Plugin.Instance.Network.Server)
            {
                // Nobody is left. It only noticed when the host's player fell.
                Traverse.Create(__instance).Method("OnPlayerKilled").GetValue();
            }
        }

        private static void Finalizer(PlayerMovement __state)
        {
            PlayerMovement.instance = __state;
        }
    }
}

// The Arc Pylon's beam slows the player it hits, not this machine's own.
[HarmonyPatch(typeof(BeamProjectile), nameof(BeamProjectile.OnHit))]
internal static class BeamSlowPatch
{
    private static void Prefix(TaggedObject ___targetTaggedObject, out PlayerMovement __state)
    {
        __state = PlayerMovement.instance;
        var target = Plugin.Instance.Network.Online && ___targetTaggedObject != null
            ? ___targetTaggedObject.GetComponentInParent<PlayerMovement>()
            : null;
        if (target != null)
        {
            PlayerMovement.instance = target;
        }
    }

    private static void Finalizer(PlayerMovement __state)
    {
        PlayerMovement.instance = __state;
    }
}
