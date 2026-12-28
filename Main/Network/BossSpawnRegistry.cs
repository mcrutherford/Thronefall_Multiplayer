using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Utils;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThronefallMP.Network;

// The waves of bosses belong to the bosses, not to the EnemySpawner's list, so they need numbers of their own. Every machine
// makes the same list when it first needs it: sorted by the names above the boss, by its place among those with the same
// names, and by the place in its wave.
public static class BossSpawnRegistry
{
    // Keep the numbers of one boss's different waves apart.
    private const int SpawnsPerWave = 1000;
    private const int DeathWave = 1000 * SpawnsPerWave;
    private const int TriggeredWaves = 2 * DeathWave;

    private static List<Spawn> _spawns;
    private static readonly Dictionary<Spawn, GameObject> DragonDeathSpawns = new();

    static BossSpawnRegistry()
    {
        SceneManager.sceneLoaded += (_, _) => _spawns = null;
    }

    // The final dragon's on-death wave (Totend's Corrupt King) lives inside its stage 2 spawner, which has to be
    // active before the King can be spawned on a peer. The spawner object is kept rather than the dragon: the dragon
    // is destroyed the frame it dies, often before a client receives the King's packet.
    public static GameObject DeathStage(Spawn spawn)
    {
        EnsureBuilt();
        return DragonDeathSpawns.TryGetValue(spawn, out var stage) ? stage : null;
    }

    // Returns the deterministic index of a boss-owned Spawn, or -1 if the Spawn is not reachable
    // from any boss (i.e. some other vanilla code is driving it).
    public static int GetRef(Spawn spawn)
    {
        EnsureBuilt();
        return _spawns.IndexOf(spawn);
    }

    public static Spawn Resolve(int index)
    {
        EnsureBuilt();
        return index >= 0 && index < _spawns.Count ? _spawns[index] : null;
    }

    private static void EnsureBuilt()
    {
        if (_spawns != null)
        {
            return;
        }

        DragonDeathSpawns.Clear();
        var entries = new List<(string path, string place, int index, Spawn spawn)>();
        foreach (var boss in All<Ghostqueen>())
        {
            var spawn = Traverse.Create(boss).Field<Spawn>("waveToSpawn").Value;
            if (spawn != null)
            {
                entries.Add((Helpers.GetPath(boss.transform), Helpers.HierarchyKey(boss.transform), 0, spawn));
            }
        }

        foreach (var boss in All<KeyframedBoss>())
        {
            Add(boss, 0, Traverse.Create(boss).Field<Wave>("waveToSpawn").Value);
        }

        // Craaghelm's Crystal Dragon and Construct Colossus.
        foreach (var spawner in All<InstantEnemySpawn>())
        {
            Add(spawner, 0, Traverse.Create(spawner).Field<Wave>("wave").Value);
        }

        // Freifort's Iron Castle calls for help at 75, 50 and 25% health.
        foreach (var spawner in All<IronCastleEnemySpawning>())
        {
            AddAll(spawner, 0, Traverse.Create(spawner).Field<List<Wave>>("waves").Value);
        }

        // Craaghelm's Scrapper and Construct Colossus do the same.
        foreach (var spawner in All<SpawnerWithTrigger>())
        {
            AddAll(spawner, TriggeredWaves, Traverse.Create(spawner).Field<List<Wave>>("waves").Value);
        }

        // Totend's dragon calls a wave with each health segment it loses, and the Corrupt King when it dies.
        foreach (var dragon in All<FinalBossDragon>())
        {
            AddAll(dragon, 0, Traverse.Create(dragon).Field<List<Wave>>("waves").Value);
            var onDeath = Traverse.Create(dragon).Field<Wave>("immediateWaveOnDeath").Value;
            Add(dragon, DeathWave, onDeath);
            foreach (var spawn in onDeath?.spawns ?? new List<Spawn>())
            {
                DragonDeathSpawns[spawn] = Traverse.Create(dragon).Field<GameObject>("stage2SpawnerObj").Value;
            }
        }

        entries.Sort((a, b) =>
        {
            var order = string.CompareOrdinal(a.path, b.path);
            order = order != 0 ? order : string.CompareOrdinal(a.place, b.place);
            return order != 0 ? order : a.index.CompareTo(b.index);
        });

        _spawns = entries.ConvertAll(entry => entry.spawn);

        // Bosses are switched off until their moment comes.
        T[] All<T>() where T : Component => Object.FindObjectsOfType<T>(true);

        void AddAll(Component owner, int first, List<Wave> waves)
        {
            for (var i = 0; i < (waves?.Count ?? 0); ++i)
            {
                Add(owner, first + i * SpawnsPerWave, waves[i]);
            }
        }

        void Add(Component owner, int first, Wave wave)
        {
            for (var i = 0; i < (wave?.spawns?.Count ?? 0); ++i)
            {
                entries.Add((Helpers.GetPath(owner.transform), Helpers.HierarchyKey(owner.transform), first + i, wave.spawns[i]));
            }
        }
    }
}
