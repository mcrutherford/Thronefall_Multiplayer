using HarmonyLib;
using Pathfinding;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class PathFinderMovementEnemyPatch
{
    public static void Apply()
    {
        On.PathfindMovementEnemy.OriginalOnPathComplete += OriginalOnPathComplete;
        On.PathfindMovementEnemy.BackupOnPathComplete += BackupOnPathComplete;
        On.PathfindMovementEnemy.FindMoveToTarget += FindMoveToTarget;
    }

    private static void OriginalOnPathComplete(On.PathfindMovementEnemy.orig_OriginalOnPathComplete original, PathfindMovementEnemy self, Path p)
    {
        // We sync all path requests from the server.
        if (Plugin.Instance.Network.Server)
        {
            original(self, p);
        }
    }

    private static void BackupOnPathComplete(On.PathfindMovementEnemy.orig_BackupOnPathComplete original, PathfindMovementEnemy self, Path p)
    {
        // We sync all path requests from the server.
        if (Plugin.Instance.Network.Server)
        {
            original(self, p);
        }
    }

    private static Vector3 FindMoveToTarget(On.PathfindMovementEnemy.orig_FindMoveToTarget original, PathfindMovementEnemy self)
    {
        if (Plugin.Instance.Network.Server)
        {
            var position = original(self);
            return CrystalDragonHunt.Redirect(self) ?? position;
        }

        return Traverse.Create(self).Field<Vector3>("seekToTargetPos").Value;
    }
}
