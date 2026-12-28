using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Patches;

// The mod's EnemySpawner.Update replacement routes every regular wave spawn through
// EnemySpawnPacket and never calls vanilla Spawn.Update, but the two bosses drive their minion
// waves through vanilla code on every peer: Ghostqueen's SpawnGhosts coroutine calls
// Spawn.Reset/Spawn.Update(1) on its private Spawn, and KeyframedBoss.Update (Eismoloch) calls
// Wave.Reset(true)/Wave.Update -> Spawn.Update on its private Wave. Left alone, every peer rolls
// its own Random spawn positions and Instantiates Identifier-less minions that are invisible to
// PositionSync/HpSync/EnemyPathfinderSync and survive the dawn cleanup. This prefix therefore only
// fires for boss-driven spawns: the host reimplements the vanilla timer flow and broadcasts a
// BossSpawnPacket (handled locally too, like EnemySpawnPacket), while clients suppress the
// original entirely and let HandleBossSpawn advance spawnedUnits/finished, so Ghostqueen's
// !Finished loop and KeyframedBoss' HasFinished()/waveRunning logic terminate once the
// authoritative spawns have arrived (termination lags by network latency, which is fine).
// The MMHOOK shipped with the game profile has no On.Spawn type, so this is a Harmony prefix in
// the same style as ManualAttackPatch.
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

        // Vanilla's TaggedObject-less branch just does enemyPrefab.SetActive(true) and marks the
        // spawn finished; it consumes no Random and Instantiates nothing, so it stays
        // deterministic when every peer runs it locally.
        if (__instance.enemyPrefab == null
            || __instance.enemyPrefab.GetComponentInChildren<TaggedObject>() == null)
        {
            return true;
        }

        var spawnRef = BossSpawnRegistry.GetRef(__instance);
        if (spawnRef < 0)
        {
            // Not reachable from any boss; fall back to the vanilla local (unsynced) spawn
            // rather than stalling the wave forever. Only Ghostqueen and KeyframedBoss call
            // Spawn.Update in the current game version, so this should not happen.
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

    // Vanilla Spawn.Update's timer flow, with the Random roll and Instantiate routed through
    // BossSpawnPacket. handleLocal makes the host spawn through the same HandleBossSpawn path as
    // the clients, which also advances this Spawn's spawnedUnits/finished bookkeeping.
    private static void UpdateOnHost(Spawn self, ushort spawnRef, float difficultyMulti)
    {
        if (Traverse.Create(self).Field<bool>("finished").Value)
        {
            return;
        }

        if (SceneTransitionManagerPatch.LeavingLevel)
        {
            // Nothing appears any more, but the wave has to end: Totend's dragon waits for its last one within a frame.
            Traverse.Create(self).Field<bool>("finished").Value = true;
            return;
        }

        var waitBeforeNextSpawn = Traverse.Create(self).Field<float>("waitBeforeNextSpawn");
        waitBeforeNextSpawn.Value -= Time.deltaTime;
        if (waitBeforeNextSpawn.Value > 0f)
        {
            return;
        }

        waitBeforeNextSpawn.Value = self.interval;
        // The dragon's on-death King is a scene object, so the position is free to carry where the host placed the
        // stage 2 spawner: clients would otherwise sample it from their own, differently animated, dragon.
        var stage2 = BossSpawnRegistry.DeathStage(self);
        var position = stage2 != null ? stage2.transform.position : EnemySpawnerPatch.RollSpawnPosition(self);

        var coins = 0;
        var spawnedUnits = Traverse.Create(self).Field<int>("spawnedUnits");
        var goldCoinsPerEnemy = Traverse.Create(self).Field<int[]>("goldCoinsPerEnemy");
        if (goldCoinsPerEnemy.Value.Length > spawnedUnits.Value)
        {
            coins = goldCoinsPerEnemy.Value[spawnedUnits.Value];
        }

        var packet = new BossSpawnPacket
        {
            SpawnRef = spawnRef,
            Id = EnemyIds.Reserve(EnemyIds.CountFor(self)),
            Position = position,
            Coins = coins,
            Elite = self.eliteEnemies,
            DifficultyMulti = difficultyMulti,
            Number = (byte)spawnedUnits.Value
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
    private const float SameWave = 1f;

    private static readonly ConditionalWeakTable<Spawn, Last> Counted = new();

    private class Last
    {
        public int Count;
        public float At;
    }

    public static void Set(Spawn spawn, int count)
    {
        var last = Counted.GetOrCreateValue(spawn);
        last.Count = count;
        last.At = Time.time;
        Apply(spawn, count);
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
            Counted.TryGetValue(__instance, out var last) && Time.time - last.At < SameWave)
        {
            Apply(__instance, last.Count);
        }
    }
}
