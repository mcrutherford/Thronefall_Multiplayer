using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Patches;

// The waves that bosses call run through the game's own Spawn.Update, unlike those of the level (EnemySpawnerPatch). Left
// alone, every machine placed its own enemies at random, and nobody else knew about them. The host keeps the time and sends
// a BossSpawnPacket for each one; clients wait for that.
[HarmonyPatch(typeof(Spawn), nameof(Spawn.Update))]
internal static class SpawnPatch
{
    private static readonly HashSet<Spawn> WarnedUnknownSpawns = new();

    private static bool Prefix(Spawn __instance, float difficultyMulti)
    {
        var network = Plugin.Instance.Network;
        if (!network.Online)
        {
            return true;
        }

        // Something of the scene that is only switched on, without an enemy in it: the same everywhere.
        if (__instance.enemyPrefab == null
            || __instance.enemyPrefab.GetComponentInChildren<TaggedObject>() == null)
        {
            return true;
        }

        var spawnRef = BossSpawnRegistry.GetRef(__instance);
        if (spawnRef < 0)
        {
            // Of a boss that BossSpawnRegistry does not know. Better an enemy of our own than a wave that never ends.
            if (WarnedUnknownSpawns.Add(__instance))
            {
                Plugin.Log.LogWarningFiltered(
                    "SpawnPatch", $"Unregistered Spawn of '{__instance.enemyPrefab.name}', spawning unsynced");
            }

            return true;
        }

        if (network.Server)
        {
            UpdateOnHost(__instance, (ushort)spawnRef, difficultyMulti);
        }

        // Clients count what the host sends, see BossWaveCount.
        return false;
    }

    // The game's Spawn.Update up to the point where the enemy appears.
    private static void UpdateOnHost(Spawn self, ushort spawnRef, float difficultyMulti)
    {
        if (SceneTransitionManagerPatch.LeavingLevel)
        {
            // Nothing appears any more, but the wave has to end: Totend's dragon waits for its last one within a frame.
            Traverse.Create(self).Field<bool>("finished").Value = true;
            return;
        }

        if (!EnemySpawnerPatch.NextIsDue(self, out var coins))
        {
            return;
        }

        // The dragon's on-death King is a scene object, so the position is free to carry where the host placed the
        // stage 2 spawner: clients would otherwise sample it from their own, differently animated, dragon.
        var stage2 = BossSpawnRegistry.DeathStage(self);
        var position = stage2 != null ? stage2.transform.position : EnemySpawnerPatch.RollSpawnPosition(self);

        var packet = new BossSpawnPacket
        {
            SpawnRef = spawnRef,
            Id = EnemyIds.Reserve(EnemyIds.CountFor(self)),
            Position = position,
            Coins = coins,
            Elite = self.eliteEnemies,
            DifficultyMulti = difficultyMulti,
            Number = (byte)self.SpawnedUnits
        };

        Plugin.Instance.Network.Send(packet, true);
    }
}

// How many of a boss's wave have appeared. On a client the boss starts its wave by its own clock, often after the first ones
// have arrived, and starting it sets the count to zero. The wave then never ended there: Eismoloch went on calling, and the
// Scrapper's later waves came without their dust.
[HarmonyPatch(typeof(Spawn), nameof(Spawn.Reset))]
internal static class BossWaveCount
{
    // Between the first enemy and our boss's own start of the wave, which comes late on a slow machine. No boss calls two
    // waves within 6 seconds.
    private const float SameWave = 3f;

    private static readonly ConditionalWeakTable<Spawn, Wave> Waves = new();

    private class Wave
    {
        public int Count;
        public float StartedAt;
    }

    // An enemy has appeared, the count-th of its wave.
    public static void Set(Spawn spawn, int count)
    {
        var wave = Waves.GetOrCreateValue(spawn);
        wave.Count = count;
        if (count == 1)
        {
            wave.StartedAt = Time.time;
        }

        Apply(spawn, count);
    }

    // The wave is over, the next one counts from zero.
    public static void Forget(Spawn spawn)
    {
        Waves.Remove(spawn);
    }

    private static void Apply(Spawn spawn, int count)
    {
        var state = Traverse.Create(spawn);
        state.Field<int>("spawnedUnits").Value = count;
        state.Field<bool>("finished").Value = count >= spawn.count;
    }

    private static void Postfix(Spawn __instance)
    {
        if (Plugin.Instance.Network.Online && !Plugin.Instance.Network.Server &&
            Waves.TryGetValue(__instance, out var wave) && Time.time - wave.StartedAt < SameWave)
        {
            Apply(__instance, wave.Count);
        }
    }
}
