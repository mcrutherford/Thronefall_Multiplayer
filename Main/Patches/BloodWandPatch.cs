using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// Blood Wand active: the health cost and the slow go to PlayerMovement.instance, the local pawn of whichever machine
// runs the hit (the host), so the host paid for every player's casts and the caster for none. Point the singleton
// at the attacking pawn for the call.
[HarmonyPatch(typeof(BloodWandActiveAttEffect), nameof(BloodWandActiveAttEffect.Effect))]
internal static class BloodWandActivePatch
{
    private static void Prefix(TaggedObject _attacker, out PlayerMovement __state)
    {
        __state = PlayerMovement.instance;
        var caster = _attacker != null ? _attacker.GetComponentInParent<PlayerMovement>() : null;
        if (caster != null)
        {
            PlayerMovement.instance = caster;
        }
    }

    private static void Finalizer(PlayerMovement __state)
    {
        PlayerMovement.instance = __state;
    }
}

// Blood Wand passive: the "same target" damage ramp lives in statics (and one shared asset field), so two wand users
// hitting different enemies kept resetting each other's ramp. Keep the ramp per attacker.
[HarmonyPatch(typeof(BloodWandPassiveAttEffect), nameof(BloodWandPassiveAttEffect.Effect))]
internal static class BloodWandPassivePatch
{
    private class Ramp
    {
        public Hp LastHit;
        public float Multi = 1f;
        public float LastHitTime;
    }

    private static readonly Dictionary<TaggedObject, Ramp> Ramps = new();

    private static bool Prefix(
        BloodWandPassiveAttEffect __instance, Hp _hpHit, TaggedObject _attacker, float _damageMultiplyer,
        float _damageAmount)
    {
        if (_attacker == null || !Plugin.Instance.Network.Online)
        {
            return true;
        }

        foreach (var dead in Ramps.Keys.Where(k => k == null).ToList())
        {
            Ramps.Remove(dead);
        }

        if (!Ramps.TryGetValue(_attacker, out var ramp))
        {
            ramp = new Ramp();
            Ramps[_attacker] = ramp;
        }

        if (_hpHit == ramp.LastHit)
        {
            if (Time.time - ramp.LastHitTime > 0.5f)
            {
                Plugin.Log.LogInfo(
                    $"[WandDiag] '{_attacker.name}' paused {Time.time - ramp.LastHitTime:0.00}s on '{_hpHit.name}', keeps x{ramp.Multi:0.0}");
            }

            var elapsed = Mathf.Clamp(Time.time - ramp.LastHitTime, 0f, 0.22f);
            ramp.LastHitTime = Time.time;
            ramp.Multi = Mathf.Clamp(ramp.Multi * Mathf.Pow(__instance.dmgIncreasePerSecond, elapsed), 1f,
                __instance.maxDmgMulti);
            _hpHit.TakeDamage(_damageAmount * _damageMultiplyer * (ramp.Multi - 1f));
        }
        else
        {
            if (ramp.Multi > 1.5f && ramp.LastHit != null)
            {
                Plugin.Log.LogInfo(
                    $"[WandDiag] '{_attacker.name}' lost x{ramp.Multi:0.0}: from '{ramp.LastHit.name}' " +
                    $"({Vector3.Distance(ramp.LastHit.transform.position, _attacker.transform.position):0.0} away, " +
                    $"hp {ramp.LastHit.HpValue:0}) to '{_hpHit.name}' " +
                    $"({Vector3.Distance(_hpHit.transform.position, _attacker.transform.position):0.0} away) " +
                    $"after {Time.time - ramp.LastHitTime:0.00}s");
            }

            ramp.LastHit = _hpHit;
            ramp.Multi = 1f;
            ramp.LastHitTime = Time.time;
        }

        return false;
    }
}
