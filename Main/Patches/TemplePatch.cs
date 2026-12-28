using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Patches;

// The Ice and Fire temple drops a bolt on the enemy closest to "the player". Every machine did that around its own
// player, but only the host's bolts did damage. The host now decides, taking the living players in turn, and the others
// show the same bolts.
[HarmonyPatch(typeof(TempleIceAndFire), "SpawnIceBolt")]
internal static class TemplePatch
{
    private static int _turn;

    private static bool Prefix(
        TempleIceAndFire __instance, List<TagManager.ETag> ___targetMustHaveTags, List<TagManager.ETag> ___targetMayNotHaveTags)
    {
        var network = Plugin.Instance.Network;
        if (!network.Online)
        {
            return true;
        }

        if (!network.Server)
        {
            return false;
        }

        var pawn = ClosestPawn.NextLiving(ref _turn);
        if (pawn == null)
        {
            return false;
        }

        var position = pawn.transform.position;
        var closest = new TaggedObject[1];
        TagManager.instance.FindClosestTaggedObjectsWithTags(
            position, ___targetMustHaveTags, ___targetMayNotHaveTags, closest, 10000000f);
        if (closest[0] != null)
        {
            position = closest[0].transform.position;
        }

        Drop(__instance, position);
        network.Send(new BoltPacket { Position = position });
        return false;
    }

    public static void Show(Vector3 position)
    {
        var temple = Object.FindObjectOfType<TempleIceAndFire>();
        if (temple != null)
        {
            Drop(temple, position);
        }
    }

    private static void Drop(TempleIceAndFire temple, Vector3 position)
    {
        var traverse = Traverse.Create(temple);
        Object.Instantiate(traverse.Field<GameObject>("iceBolt").Value, position, Quaternion.identity)
            .GetComponent<SpawnAttackAfter>().damageMultiplyer *= traverse.Field<float>("boltDamage").Value;
    }
}
