using System.Collections;
using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Patches;

// Moles dig and the Corrupt King jumps on their own clock, and moles to a random place. Every machine did that by itself:
// on a client a mole was gone while the real one stood there and attacked, its fire burned where nobody saw it, and the
// circle on the ground was not where the king came down. Now the host starts each move and the clients show the same one.
internal static class EnemyMoves
{
    public static bool AreOurs => !Plugin.Instance.Network.Online || Plugin.Instance.Network.Server;

    public static void Announce(Component enemy, EnemyMovePacket move)
    {
        if (enemy.TryGetComponent<Identifier>(out var identifier))
        {
            move.Enemy = identifier.Id;
            Plugin.Instance.Network.Send(move);
        }
    }

    public static void Show(EnemyMovePacket move)
    {
        var enemy = Identifier.GetGameObject(IdentifierType.Enemy, move.Enemy);
        if (enemy == null)
        {
            return;
        }

        if (enemy.TryGetComponent<Moleman>(out var mole))
        {
            MoleDigPatch.Show(mole, move);
        }
        else if (enemy.TryGetComponent<UnitDashJumpEnemy>(out var jumper))
        {
            KingJumpPatch.Show(jumper, move);
        }
    }
}

[HarmonyPatch(typeof(Moleman), "TeleportAnimation")]
internal static class MoleDigPatch
{
    private static void Postfix(Moleman __instance, PathfindMovementEnemy ___enemyMovement, ref IEnumerator __result)
    {
        if (!Plugin.Instance.Network.Online || !Plugin.Instance.Network.Server)
        {
            return;
        }

        var move = new EnemyMovePacket
        {
            Position = ___enemyMovement.SeekToTargetPosSnappedtoNavmesh,
            Seed = Random.Range(int.MinValue, int.MaxValue)
        };
        EnemyMoves.Announce(__instance, move);
        __result = AsAnnounced(__result, ___enemyMovement, move);
    }

    public static void Show(Moleman mole, EnemyMovePacket move)
    {
        var fields = Traverse.Create(mole);
        if (fields.Field<bool>("teleportAnimRunning").Value)
        {
            return;
        }

        var dig = fields.Method("TeleportAnimation").GetValue<IEnumerator>();
        var movement = fields.Field<PathfindMovementEnemy>("enemyMovement").Value;
        mole.StartCoroutine(AsAnnounced(dig, movement, move));
    }

    // Where to and how far off is decided in the middle of the animation, in a single step.
    private static IEnumerator AsAnnounced(IEnumerator dig, PathfindMovementEnemy movement, EnemyMovePacket move)
    {
        var aim = Traverse.Create(movement).Field<Vector3>("seekToTargetPosSnappedtoNavmesh");
        while (true)
        {
            aim.Value = move.Position;
            var dice = Random.state;
            Random.InitState(move.Seed);
            bool goesOn;
            try
            {
                goesOn = dig.MoveNext();
            }
            finally
            {
                Random.state = dice;
            }

            if (!goesOn)
            {
                yield break;
            }

            yield return dig.Current;
        }
    }
}

// After MoleDigPatch, see PatchList.
[HarmonyPatch(typeof(Moleman), "Update")]
internal static class MoleClockPatch
{
    private static bool Prefix() => EnemyMoves.AreOurs;
}

[HarmonyPatch(typeof(UnitDashJumpEnemy), "Update")]
internal static class KingClockPatch
{
    private static bool Prefix() => EnemyMoves.AreOurs;
}

[HarmonyPatch(typeof(UnitDashJumpEnemy), "DashJumpAnimation")]
internal static class KingJumpPatch
{
    private static void Postfix(UnitDashJumpEnemy __instance, TaggedObject _objToAttack)
    {
        if (Plugin.Instance.Network.Online && Plugin.Instance.Network.Server)
        {
            EnemyMoves.Announce(__instance, new EnemyMovePacket
            {
                Position = _objToAttack.transform.position,
                Target = new IdentifierData(_objToAttack.GetComponent<Identifier>())
            });
        }
    }

    public static void Show(UnitDashJumpEnemy jumper, EnemyMovePacket move)
    {
        var target = move.Target.Get();
        var fields = Traverse.Create(jumper);
        if (target == null || !target.TryGetComponent<TaggedObject>(out var tagged) ||
            fields.Field<bool>("dashJumpAnimRunning").Value)
        {
            return;
        }

        var distance = (move.Position - jumper.transform.position).magnitude;
        var jump = fields.Method("DashJumpAnimation", tagged, distance).GetValue<IEnumerator>();
        jumper.StartCoroutine(LandingAt(jump, target.transform, move.Position));
    }

    // The jump goes to where the target stands when it starts, which is not quite the same place on every machine.
    private static IEnumerator LandingAt(IEnumerator jump, Transform target, Vector3 position)
    {
        var place = target.position;
        target.position = position;
        bool goesOn;
        try
        {
            goesOn = jump.MoveNext();
        }
        finally
        {
            target.position = place;
        }

        while (goesOn)
        {
            yield return jump.Current;
            goesOn = jump.MoveNext();
        }
    }
}
