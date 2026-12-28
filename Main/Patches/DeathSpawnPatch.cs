using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Patches;

// Every death spawn goes through EnemySpawner.SpawnDeathSpawn. Online, each peer would otherwise spawn its own
// identifier-less copy when its replica of the enemy dies, so the host rolls the spawn and broadcasts it, and
// clients only spawn what the host sends.
[HarmonyPatch(typeof(EnemySpawner), "SpawnDeathSpawn")]
internal static class DeathSpawnPatch
{
    private static readonly Dictionary<string, GameObject> KnownPrefabs = new();

    private static bool Prefix(GameObject prefab, Vector3 position, Quaternion rotation, bool elite)
    {
        if (prefab != null)
        {
            KnownPrefabs[prefab.name] = prefab;
        }

        var network = Plugin.Instance.Network;
        if (!network.Online)
        {
            return true;
        }

        if (network.Server && prefab != null && !SceneTransitionManagerPatch.LeavingLevel)
        {
            network.Send(new DeathSpawnPacket
            {
                PrefabName = prefab.name,
                Id = EnemySpawnerPatch.AllocateEnemyIds(EnemySpawnerPatch.IdCount(prefab)),
                Position = position,
                Rotation = rotation,
                Elite = elite
            }, true);
        }

        return false;
    }

    public static void Handle(DeathSpawnPacket packet)
    {
        var prefab = FindPrefab(packet.PrefabName);
        if (prefab == null || EnemySpawner.instance == null)
        {
            Plugin.Log.LogWarning($"Death spawn prefab '{packet.PrefabName}' not found");
            return;
        }

        // The game's SpawnDeathSpawn, which does not hand out what it has made.
        var spawned = Object.Instantiate(prefab, packet.Position, packet.Rotation, null);
        Spawn.AdjustEnemyParametersAfterSpawn(spawned, packet.Elite);
        EnemySpawnerPatch.GiveIds(spawned, packet.Id);
    }

    private static GameObject FindPrefab(string name)
    {
        if (KnownPrefabs.TryGetValue(name, out var known) && known != null)
        {
            return known;
        }

        foreach (var candidate in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (candidate.name == name && !candidate.scene.IsValid())
            {
                KnownPrefabs[name] = candidate;
                return candidate;
            }
        }

        return null;
    }
}
