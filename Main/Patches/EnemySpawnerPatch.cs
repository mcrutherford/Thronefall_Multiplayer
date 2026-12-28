using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class EnemySpawnerPatch
{
    private static int? _loadedBalance;
    private static int _loadedEnergyCores;

    public static void Apply()
    {
        On.EnemySpawner.Start += Start;
        On.EnemySpawner.Update += Update;
        On.EnemySpawner.OnStartOfTheDay += OnStartOfTheDay;
        On.EnemySpawner.OnSave += OnSave;
        On.EnemySpawner.OnLoad += OnLoad;
    }

    private static void OnSave(On.EnemySpawner.orig_OnSave original, EnemySpawner self, string guid)
    {
        original(self, guid);
        // The shared gold, not what a pawn carries: that is only a copy and was sometimes behind. The save at dawn runs while
        // the day's income is still on its way, so coins that are flying or not even thrown yet belong to it, like in the
        // game's own PlayerInteraction.TrueBalance.
        var pendingCoins = 0;
        var pendingCores = 0;
        if (TagManager.instance)
        {
            pendingCoins = TagManager.instance.coins.Count + CoinSpawner.AllCoinsLeftToBeSpawned;
            pendingCores = TagManager.instance.energyCores.Count + EnergyCoreSpawner.AllAllEnergyCoresLeftToBeSpawned;
        }

        var balance = GlobalData.Internal.Balance + pendingCoins;
        MatchSaveLoadHandler.SaveValue(guid, "mpSharedBalance", balance);
        MatchSaveLoadHandler.SaveValue(guid, "mpSharedEnergyCores", GlobalData.Internal.EnergyCores + pendingCores);
        // Where the game itself keeps it, so that a run played alone goes on without the mod as well.
        var player = PlayerEntry(self);
        if (player != null)
        {
            MatchSaveLoadHandler.SaveValue(player, "balance", balance);
            MatchSaveLoadHandler.SaveValue(player, "energyCoreBalance", GlobalData.Internal.EnergyCores + pendingCores);
        }

        Plugin.Log.LogInfo($"Saved {balance} gold ({pendingCoins} of it still on its way), wave {self.Wavenumber}, " +
                           $"score {(ScoreManager.Instance != null ? ScoreManager.Instance.CurrentScore : 0)}");
    }

    private static void OnLoad(On.EnemySpawner.orig_OnLoad original, EnemySpawner self, string guid)
    {
        original(self, guid);
        // A run saved without the mod has the game's own entries only, and one from an older version of the mod only ours.
        var player = PlayerEntry(self);
        _loadedBalance = Load(player, "balance") ?? Load(guid, "mpSharedBalance");
        _loadedEnergyCores = Load(player, "energyCoreBalance") ?? Load(guid, "mpSharedEnergyCores") ?? 0;
    }

    private static int? Load(string guid, string name)
    {
        var value = 0;
        return guid != null && MatchSaveLoadHandler.TryLoadValue(guid, name, ref value) ? value : null;
    }

    // What the player is called in a save, which differs from level to level. The pawns have it from the level's own player.
    // A save is loaded before those are made: the prefab of the last level is still there then, outside of this one.
    private static string PlayerEntry(EnemySpawner self)
    {
        var player = Object.FindObjectsOfType<PlayerInteraction>(true)
            .FirstOrDefault(p => p.gameObject.scene == self.gameObject.scene);
        return player != null && player.TryGetComponent<SaveLoadEntity>(out var entity) ? entity.GUID : null;
    }

    private static void Start(On.EnemySpawner.orig_Start original, EnemySpawner self)
    {
        // EnemySpawner.OnLoad (Awake-time save-load pass) zeroes goldBalanceAtStart and sets
        // loadedBalanceFromSave on retry/continue, so both must be read before original.
        var loadedBalanceFromSave = Traverse.Create(self).Field<bool>("loadedBalanceFromSave").Value;
        // Generated waves (the endless challenge, Eternal Trials) bring their own starting gold: the generator overwrites
        // the level's value during original. The mode is the one that was chosen; the spawner's own is only set in original.
        // Until then it is what the level was made with: Nordfels Siege says Eternal Trials there, and began with no gold.
        var mode = LocalGamestate.GameModeSet
            ? LocalGamestate.SelectedGameMode
            : Traverse.Create(self).Field<LocalGamestate.GameMode>("currentMode").Value;
        var generatesWaves = EndlessWavesPatch.IsEndless(self) ||
            self.waveGeneratorScript != null && mode == LocalGamestate.GameMode.EternalTrial;
        var captured = generatesWaves ? 0 : self.goldBalanceAtStart;
        var restored = _loadedBalance;
        _loadedBalance = null;

        // Zero the field so the per-player AddCoin grant only carries vanilla's start bonuses
        // (Loan, and Royal Mint on fresh runs). On the server those still reach GlobalData once
        // per registered player via the AddCoin hook — harmless ONLY because the branches below
        // assign (not add) the final Balance/NetWorth, overwriting the inflated values.
        self.goldBalanceAtStart = 0;
        original(self);
        var vanillaBonuses = self.goldBalanceAtStart;
        self.goldBalanceAtStart = captured + vanillaBonuses;
        // The end screen's graph starts with what original saw.
        var netWorth = LevelProgressManager.instance.GetLevelDataForActiveScene(self.gameObject.scene.name)?.dayToDayNetworth;
        if (netWorth?.Count > 0)
        {
            netWorth[netWorth.Count - 1] = self.goldBalanceAtStart;
        }

        GlobalData.LocalBalanceDelta = 0;
        GlobalData.LocalEnergyCoreDelta = 0;
        var restoredEnergyCores = _loadedEnergyCores;
        _loadedEnergyCores = 0;
        if (!Plugin.Instance.Network.Server)
        {
            return;
        }

        if (loadedBalanceFromSave)
        {
            // Retry/continue: vanilla grants no start gold or mint bonus and instead restores the
            // dawn-save balance (persisted on this entity by the OnSave hook above).
            if (restored == null)
            {
                Plugin.Log.LogWarning("Level loaded from save but no restored balance was captured.");
            }

            Plugin.Log.LogInfo($"Restoring dawn-save balance {restored ?? 0}");
            GlobalData.Internal.Balance = restored ?? 0;
            GlobalData.Internal.NetWorth = 0;
            GlobalData.Internal.EnergyCores = restoredEnergyCores;
        }
        else
        {
            var balance = captured + vanillaBonuses + TreasureHunterBonus(self);
            Plugin.Log.LogInfo($"Give starting balance {balance}");
            GlobalData.Internal.Balance = balance;
            GlobalData.Internal.NetWorth = balance;
            GlobalData.Internal.EnergyCores = 0;
        }
    }

    private static int TreasureHunterBonus(EnemySpawner self)
    {
        return Traverse.Create(self).Field<bool>("treasureHunterActive").Value &&
               self.GetTreasureHunterBonus(self.Wavenumber, out var bonus) ? bonus : 0;
    }

    private static bool IsAliveEnemy(GameObject enemy)
    {
        var hp = enemy.GetComponent<Hp>();
        return enemy.activeInHierarchy && hp != null && hp.HpValue > 0f;
    }

    private static void OnStartOfTheDay(On.EnemySpawner.orig_OnStartOfTheDay original, EnemySpawner self)
    {
        // Enemies that outlive a night with a time limit keep their ids, or they would stop being synced and new
        // enemies would get the same ids.
        if (!Identifier.GetGameObjects(IdentifierType.Enemy).Any(IsAliveEnemy))
        {
            EnemyIds.StartAgain();
        }

        var treasureHunterActive = Traverse.Create(self).Field<bool>("treasureHunterActive");
        var old = treasureHunterActive.Value;
        treasureHunterActive.Value = false;
        original(self);
        treasureHunterActive.Value = old;
        // game 2024+ replaced the single PerkManager.treasureHunterGoldAmount with per-wave amounts surfaced
        // through EnemySpawner.GetTreasureHunterBonus(wave, out amount) (covers the two-before/one-before/final
        // waves). Route the bonus through the synced GlobalData.Balance on the server, as before.
        if (Plugin.Instance.Network.Server)
        {
            var bonus = TreasureHunterBonus(self);
            GlobalData.Internal.Balance += bonus;
            GlobalData.Internal.NetWorth += bonus;
        }
    }

    private static void Update(On.EnemySpawner.orig_Update original, EnemySpawner self)
    {
        var numberOfEnemiesOnTheMap = Traverse.Create(self).Field<int>("numberOfEnemiesOnTheMap");
        Traverse.Create(self).Field<float>("lastSpawnPeriodClock").Value += Time.deltaTime;
        Traverse.Create(self).Method("SpawnPendingDeathSpawns").GetValue();
        if (!self.SpawningInProgress)
        {
            // Vanilla keeps the enemy count fresh while idle so the pacing gate below
            // does not act on a stale value when the next wave starts.
            numberOfEnemiesOnTheMap.Value =
                TagManager.instance.CountAllTaggedObjectsWithTag(TagManager.ETag.EnemyOwned);
            Traverse.Create(self).Field<float>("timeSinceSpaningEnded").Value += Time.deltaTime;
            return;
        }

        var lastSpawnPeriodDuration = Traverse.Create(self).Field<float>("lastSpawnPeriodDuration");
        lastSpawnPeriodDuration.Value += Time.deltaTime;
        // Vanilla pacing gate: hold back wave processing while too many enemies are alive.
        if (numberOfEnemiesOnTheMap.Value < Traverse.Create(self).Field<int>("pauseSpawningAtEnemyCount").Value)
        {
            if (Plugin.Instance.Network.Server && !SceneTransitionManagerPatch.LeavingLevel)
            {
                for (var i = 0; i < self.waves[self.Wavenumber].spawns.Count; i++)
                {
                    UpdateSpawn(self.waves[self.Wavenumber].spawns[i], self.Wavenumber, i);
                }
            }

            if (self.waves[self.Wavenumber].HasFinished())
            {
                if (!self.InfinitelySpawning)
                {
                    self.StopSpawnAfterWaveAndReset();
                }
                else if (TagManager.instance.CountAllTaggedObjectsWithTag(TagManager.ETag.EnemyOwned) <= 0)
                {
                    foreach (var spawn in self.waves[self.Wavenumber].spawns)
                    {
                        spawn.Reset(false);
                    }
                }
            }
        }

        numberOfEnemiesOnTheMap.Value =
            TagManager.instance.CountAllTaggedObjectsWithTag(TagManager.ETag.EnemyOwned);
        if (numberOfEnemiesOnTheMap.Value <= 0)
        {
            self.waves[self.Wavenumber].ReduceMaxDelayTillNextSpawn();
        }
    }

    // Shared by the regular pipeline (UpdateSpawn) and the boss minion pipeline (SpawnPatch).
    // game 2024+ added a required NNConstraint param to GetRandomPointOnSpawnLine; pick the constraint with
    // the same 3-way priority as vanilla Spawn.Update (LargeUnit > Flying > ground).
    internal static Vector3 RollSpawnPosition(Spawn self)
    {
        var tags = self.enemyPrefab.GetComponentInChildren<TaggedObject>().Tags;
        var flying = tags.Contains(TagManager.ETag.Flying);
        var large = tags.Contains(TagManager.ETag.LargeUnit);
        var randomPointOnSpawnLine = self.GetRandomPointOnSpawnLine(
            flying,
            large
                ? EnemySpawner.instance.groundConstraintLarge
                : (flying ? EnemySpawner.instance.flyingConstraint : EnemySpawner.instance.groundConstraint));

        // Vanilla god of chaos drags every spawn point toward the castle in a 5 step cycle,
        // except for exploding enemies. Spawn.godOfChaos is just a cached GodOfChaosEquipped.
        if (PerkManager.instance.GodOfChaosEquipped && !tags.Contains(TagManager.ETag.Exploding))
        {
            randomPointOnSpawnLine = Vector3.Lerp(
                randomPointOnSpawnLine,
                CastleCenter.CastleCenterPosition + (flying ? Vector3.up * 5f : Vector3.zero),
                self.SpawnedUnits % 5 / 5f);
        }

        return randomPointOnSpawnLine;
    }

    internal static bool IsSceneActivation(Spawn self)
    {
        return self.enemyPrefab != null && self.enemyPrefab.GetComponentInChildren<TaggedObject>() == null;
    }

    // Vanilla's TaggedObject-less branch of Spawn.Update: activate the scene object and finish the spawn, with no
    // position roll, coins or buffs. Runs on every peer from the host's packet so the activation happens together.
    // The object can be an inactive container whose enemies only become visible once enabled: Totend's FINAL BOSS FIGHT holds
    // the dragon, and each base of Freifort's reverse siege hundreds of enemies and buildings.
    private static void ActivateSceneObject(Spawn self, ushort firstId)
    {
        self.enemyPrefab.SetActive(true);
        Traverse.Create(self).Field<bool>("finished").Value = true;
        Plugin.Log.LogInfo($"Activated scene object '{self.enemyPrefab.name}'");
        // Not every one has enemies in it: a camera animation, a screen shake.
        if (self.enemyPrefab.GetComponent<Hp>() != null || EnemyIds.HasMembers(self.enemyPrefab))
        {
            EnemyIds.Give(self.enemyPrefab, firstId);
        }
    }

    private static void UpdateSpawn(Spawn self, int waveNumber, int spawnIndex)
    {
        var finished = Traverse.Create(self).Field<bool>("finished");
        if (finished.Value)
        {
            return;
        }

        var waitBeforeNextSpawn = Traverse.Create(self).Field<float>("waitBeforeNextSpawn");
        waitBeforeNextSpawn.Value -= Time.deltaTime;
        if (waitBeforeNextSpawn.Value > 0f)
        {
            return;
        }

        waitBeforeNextSpawn.Value = self.interval;
        // Boss waves also "spawn" plain scene objects with no TaggedObject (Moorweg's final wave: the intro camera
        // animation, a screen shake and an empty delay before Elara herself). Rolling a position for them threw,
        // they never finished, so the wave never ended and killing the boss did not bring dawn or victory.
        var randomPointOnSpawnLine = IsSceneActivation(self)
            ? self.enemyPrefab.transform.position
            : RollSpawnPosition(self);

        var coins = 0;
        var spawnedUnits = Traverse.Create(self).Field<int>("spawnedUnits");
        var goldCoinsPerEnemy = Traverse.Create(self).Field<int[]>("goldCoinsPerEnemy");
        if (goldCoinsPerEnemy.Value == null)
        {
            // Bought after nightfall: Moorweg's summoning circles add to the wave that is already running. Without its gold
            // the wave never ended.
            self.Reset();
            return;
        }

        if (goldCoinsPerEnemy.Value.Length > spawnedUnits.Value)
        {
            coins = goldCoinsPerEnemy.Value[spawnedUnits.Value];
        }

        var packet = new EnemySpawnPacket
        {
            Wave = (byte)waveNumber,
            Spawn = (byte)spawnIndex,
            Id = EnemyIds.Reserve(EnemyIds.CountFor(self)),
            Position = randomPointOnSpawnLine,
            Coins = (byte)coins,
            Elite = self.eliteEnemies
        };

        Plugin.Instance.Network.Send(packet, true);
    }

    public static void SpawnEnemy(int waveNumber, int spawnIndex, Vector3 position, ushort id, int coins, bool elite)
    {
        var wave = EnemySpawner.instance.waves[waveNumber];
        SpawnEnemy(wave.spawns[spawnIndex], wave.difficultyMulti, position, id, coins, elite);
    }

    // Also for bosses' own waves, whose difficulty is not that of a wave of the level.
    public static void SpawnEnemy(Spawn self, float difficultyMulti, Vector3 position, ushort id, int coins, bool elite)
    {
        if (IsSceneActivation(self))
        {
            ActivateSceneObject(self, id);
            return;
        }

        var enemy = PlaceEnemy(self, position, id);
        var hp = enemy.GetComponentInChildren<Hp>();
        hp.coinCount = coins;
        var tags = enemy.GetComponentInChildren<TaggedObject>().Tags;

        // The game's own part: the perks that make enemies stronger, and elites.
        Spawn.AdjustEnemyParametersAfterSpawn(enemy, elite);
        ApplyDifficulty(enemy, hp, difficultyMulti);
        if (PerkManager.instance.GodOfChaosEquipped && !tags.Contains(TagManager.ETag.Exploding))
        {
            // They appear close to the castle.
            foreach (var attack in enemy.GetComponentsInChildren<AutoAttack>())
            {
                attack.SetCooldownTo(3f);
            }
        }

        if (Plugin.Instance.Network.Server && LeavesAnother(self, tags))
        {
            // The host only: it announces what a dying enemy leaves behind (DeathSpawnPatch).
            hp.enemyToSpawnOnDeath = PerkManager.instance.godOfAfterlifeEnemy;
        }

        // Counted on every machine, or a boss's waves would never end there.
        EnemySpawner.totalEnemiesSpawnedThisWave++;
        var spawnedUnits = Traverse.Create(self).Field<int>("spawnedUnits");
        spawnedUnits.Value++;
        if (spawnedUnits.Value >= self.count)
        {
            Traverse.Create(self).Field<bool>("finished").Value = true;
        }
    }

    private static GameObject PlaceEnemy(Spawn self, Vector3 position, ushort id)
    {
        // The game's test for an enemy that stands in the level and only has to be switched on. Bosses are such: with a copy
        // of the switched off one the wave counted as spawned, and the last night was won at once.
        if (self.enemyPrefab.scene.isLoaded)
        {
            self.enemyPrefab.SetActive(true);
            EnemyIds.Give(self.enemyPrefab, id);
            return self.enemyPrefab;
        }

        var enemy = Object.Instantiate(self.enemyPrefab, position, Quaternion.identity);
        enemy.AddComponent<Identifier>().SetIdentity(IdentifierType.Enemy, id);
        var manager = EnemySpawnManager.instance;
        if (manager.weaponOnSpawn)
        {
            manager.weaponOnSpawn.Attack(
                position + Vector3.up * manager.weaponAttackHeight, null, Vector3.forward, enemy.GetComponent<TaggedObject>());
        }

        return enemy;
    }

    // As in the game's Spawn.Update.
    private static void ApplyDifficulty(GameObject enemy, Hp hp, float multiplier)
    {
        hp.maxHp *= multiplier;
        hp.SetHpToMaxHp();
        foreach (var attack in enemy.GetComponentsInChildren<AutoAttack>())
        {
            attack.DamageMultiplyer *= Mathf.Lerp(1f, multiplier, 0.5f);
        }
    }

    // God of the Afterlife: every second humanoid.
    private static bool LeavesAnother(Spawn self, List<TagManager.ETag> tags)
    {
        return PerkManager.instance.GodOfAfterlifeEquipped &&
               self.SpawnedUnits % 2 == 0 &&
               tags.Contains(TagManager.ETag.Humanoid) &&
               !(DlcConfiguration.IsDlcAvailable(IDlcProvider.DlcId.CRAAGHELM) &&
                 tags.Contains(TagManager.ETag.OnDeathEnemySpawner));
    }
}
