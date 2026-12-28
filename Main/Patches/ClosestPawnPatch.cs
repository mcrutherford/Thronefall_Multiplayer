using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Lead by Example: units close to the player deal more damage.
[HarmonyPatch(typeof(PerkDamageModifyInPlayerRange), "UpdateDamageMultuplier")]
internal static class LeadByExamplePatch
{
    private static void Prefix(PerkDamageModifyInPlayerRange __instance, out PlayerMovement __state)
    {
        __state = Pawns.Pretend(Plugin.Instance.Network.Online ? Pawns.Of(Pawns.Closest(__instance.transform.position)) : null);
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

        foreach (var pawn in Pawns.All())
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
        return Plugin.Instance.Network.Online && castle != null ? Pawns.Closest(castle.transform.position, true) : null;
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
            var prey = Prey();
            __state = Pawns.Pretend(Pawns.Of(prey));
            if (prey == null && ___onPlayerHunt && Plugin.Instance.Network.IsHost)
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
        __state = Pawns.Pretend(Plugin.Instance.Network.Online ? Pawns.Of(___targetTaggedObject) : null);
    }

    private static void Finalizer(PlayerMovement __state)
    {
        PlayerMovement.instance = __state;
    }
}
