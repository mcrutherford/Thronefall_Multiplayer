using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// ManualAttack.Tick reads the LOCAL Rewired input ("Lock Target") via its private 'input' field and mutates
// 'preferredTarget'/'preferredTargetPreviouslySet'. PlayerAttackPatch ticks EVERY pawn on every peer, so one
// machine's Lock Target press would retarget OTHER players' pawns simulated on that machine. For remote pawns we
// snapshot both fields before the original runs and restore them after, so their lock state is driven only by
// LockTargetPacket. HookGen emits no On. hook for ManualAttack, so use a Harmony prefix/postfix pair instead.
[HarmonyPatch(typeof(ManualAttack), nameof(ManualAttack.Tick))]
internal static class ManualAttackPatch
{
    private static void Prefix(ManualAttack __instance, out (bool restore, TaggedObject target, bool set) __state)
    {
        var pawn = __instance.GetComponentInParent<PlayerNetworkData>();
        if (pawn == null || pawn.IsLocal)
        {
            __state = (false, null, false);
            return;
        }

        WeaponSoundPatch.Partner = pawn.transform;
        var traverse = Traverse.Create(__instance);
        __state = (
            true,
            traverse.Field<TaggedObject>("preferredTarget").Value,
            traverse.Field<bool>("preferredTargetPreviouslySet").Value
        );
    }

    private static void Postfix(ManualAttack __instance, (bool restore, TaggedObject target, bool set) __state)
    {
        if (!__state.restore)
        {
            return;
        }

        var traverse = Traverse.Create(__instance);
        var chosen = traverse.Field<TaggedObject>("preferredTarget").Value;
        traverse.Field<TaggedObject>("preferredTarget").Value = __state.target;
        traverse.Field<bool>("preferredTargetPreviouslySet").Value = __state.set;
        if (chosen != __state.target)
        {
            LockedTargetTags.Refresh();
        }

        // The lock marker is for the player who pressed the button.
        if (__instance.preferredTargetMarkerPosition != null)
        {
            __instance.preferredTargetMarkerPosition.gameObject.SetActive(false);
        }
    }

    private static void Finalizer()
    {
        WeaponSoundPatch.Partner = null;
    }

    // What another player's weapon aims at looks like our own target. The markers themselves stay: the game moves them
    // and LockedTargetTags asks for them.
    public static void HideMarkers(GameObject pawn)
    {
        foreach (var attack in pawn.GetComponentsInChildren<ManualAttack>(true))
        {
            HideMarker(attack.attackMarkerPosition);
            HideMarker(attack.preferredTargetMarkerPosition);
        }
    }

    private static void HideMarker(Transform marker)
    {
        if (marker == null)
        {
            return;
        }

        foreach (var canvas in marker.GetComponentsInChildren<Canvas>(true))
        {
            canvas.enabled = false;
        }
    }
}
