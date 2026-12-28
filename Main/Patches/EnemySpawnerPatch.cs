using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Patches;

public class EnemySpawnerPatch
{
	private static int _nextEnemyId;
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
	    // Persist the AUTHORITATIVE shared gold (GlobalData.Internal.Balance) — the exact value the
	    // restore writes back into (EnemySpawnerPatch.Start) and the value shown on the gold counter.
	    // Previously this saved PlayerInteraction.instance.TrueBalance (the host pawn's balance), which
	    // only tracks the shared gold via a per-frame mirror; when that pawn's balance was stale/low the
	    // dawn save captured a tiny value (e.g. 8) and Retry Day wiped the team's accumulated economy.
	    // Saving GlobalData.Internal.Balance makes save and restore symmetric and removes the mirror
	    // dependency. (Host-only field, but it is also valid/zero on clients whose save we never restore.)
	    // The dawn save runs while the day's income is still in flight: buildings' CoinSpawners have not
	    // emitted every coin yet and spawned coins are still flying to a player. Vanilla saves
	    // PlayerInteraction.TrueBalance (balance + TagManager.coins + CoinSpawner.AllCoinsLeftToBeSpawned)
	    // for that reason; without the same pending terms Retry Day loses that day's income.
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

	    Plugin.Log.LogInfo($"[GoldDiag] saved mpSharedBalance={balance} (pending coins {pendingCoins}) wave={self.Wavenumber} score={(ScoreManager.Instance != null ? ScoreManager.Instance.CurrentScore : 0)}");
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
		    Identifier.Clear(IdentifierType.Enemy);
		    _nextEnemyId = 0;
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

    // Single id source for every synced enemy spawn (regular waves and boss minion waves) so the
    // two pipelines can never hand out colliding Identifier ids. Reset in OnStartOfTheDay together
    // with Identifier.Clear(Enemy).
    internal static ushort AllocateEnemyId()
    {
	    return (ushort)_nextEnemyId++;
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

    // Reserves count consecutive ids and returns the first.
    internal static ushort AllocateEnemyIds(int count)
    {
	    var first = AllocateEnemyId();
	    for (var i = 1; i < count; ++i)
	    {
		    AllocateEnemyId();
	    }

	    return first;
    }

    // A spawn whose root is a container rather than an enemy (Freifort MM1's reverse siege: each night activates an
    // "Enemy Base" holding archers and towers; the riders that jump off Craaghelm's Oliphaunts). Every enemy in it needs
    // its own id, or only the host's copies count: kills by other players never reached the host.
    private static List<GameObject> ContainerEnemies(GameObject root)
    {
	    if (root.GetComponent<Hp>() != null)
	    {
		    return new List<GameObject>();
	    }

	    // Some have two TaggedObjects.
	    return root.GetComponentsInChildren<Hp>(true).Select(hp => hp.gameObject)
		    .Where(e => e.GetComponents<TaggedObject>().Any(t => t.Tags.Contains(TagManager.ETag.EnemyOwned))).ToList();
    }

    internal static int SceneEnemyIdCount(Spawn self)
    {
	    return self.enemyPrefab.scene.isLoaded ? IdCount(self.enemyPrefab) : 1;
    }

    internal static int IdCount(GameObject enemy)
    {
	    return Mathf.Max(1, ContainerEnemies(enemy).Count);
    }

    // The host reserved IdCount ids. The order in the hierarchy is the same on every peer.
    internal static void GiveIds(GameObject spawned, ushort first)
    {
	    var members = ContainerEnemies(spawned);
	    if (members.Count == 0)
	    {
		    GiveId(spawned, first);
		    return;
	    }

	    for (var i = 0; i < members.Count; ++i)
	    {
		    GiveId(members[i], (ushort)(first + i));
	    }

	    Plugin.Log.LogInfo($"'{spawned.name}' has {members.Count} enemies, ids {first}..{first + members.Count - 1}");
    }

    private static void GiveId(GameObject enemy, ushort id)
    {
	    if (!enemy.TryGetComponent<Identifier>(out _))
	    {
		    enemy.AddComponent<Identifier>().SetIdentity(IdentifierType.Enemy, id);
	    }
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
	    if (self.enemyPrefab.GetComponent<Hp>() != null || ContainerEnemies(self.enemyPrefab).Count > 0)
	    {
		    GiveIds(self.enemyPrefab, firstId);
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
			Id = AllocateEnemyIds(SceneEnemyIdCount(self)),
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

    // Shared spawn implementation for HandleEnemySpawn (regular waves, difficultyMulti taken from
    // the wave) and HandleBossSpawn (boss minion waves, difficultyMulti as the boss passed it to
    // Spawn.Update: 1 for Ghostqueen, the private wave's difficultyMulti for KeyframedBoss).
    public static void SpawnEnemy(Spawn self, float difficultyMulti, Vector3 position, ushort id, int coins, bool elite)
    {
		if (IsSceneActivation(self))
		{
			ActivateSceneObject(self, id);
			return;
		}

		GameObject gameObject;
		// Vanilla's test for an enemy placed in the level (activate it in place). Checking spawnLine == own transform
		// missed bosses whose spawn line is a child (Freifort's Iron Castle, Sturmklamm's Eldermoles): an inactive
		// clone was instantiated instead, the wave counted it as spawned and the final night ended in instant victory.
		if (self.enemyPrefab.scene.isLoaded)
		{
			gameObject = self.enemyPrefab;
			gameObject.SetActive(true);
			GiveIds(gameObject, id);
		}
		else
		{
			gameObject = Object.Instantiate(self.enemyPrefab, position, Quaternion.identity);
			gameObject.AddComponent<Identifier>()
				.SetIdentity(IdentifierType.Enemy, id);
			var instance = EnemySpawnManager.instance;
			if (instance.weaponOnSpawn)
			{
				instance.weaponOnSpawn.Attack(
					position + Vector3.up * instance.weaponAttackHeight,
					null,
					Vector3.forward,
					gameObject.GetComponent<TaggedObject>()
				);
			}
		}

		var singleHp = gameObject.GetComponentInChildren<Hp>();
		singleHp.coinCount = coins;
		var tags = gameObject.GetComponentInChildren<TaggedObject>().Tags;

		// The game's own post-spawn pass handles all perk buffs (turtle/tiger/falcon taunts,
		// anti-air telescope, war gods, growth/range gods) and the elite hp/dmg/material upgrade.
		Spawn.AdjustEnemyParametersAfterSpawn(gameObject, elite);

		// AdjustEnemyParametersAfterSpawn does not take the per-wave difficulty; vanilla
		// Spawn.Update folds difficultyMulti into hp and Lerp(1, multi, 0.5) into damage.
		singleHp.maxHp *= difficultyMulti;
		singleHp.SetHpToMaxHp();

		var damageMulti = Mathf.Lerp(1f, difficultyMulti, 0.5f);
		// Vanilla god of chaos forces a 3 second initial attack cooldown on non-exploding enemies.
		var godOfChaos = PerkManager.instance.GodOfChaosEquipped && !tags.Contains(TagManager.ETag.Exploding);
		foreach (var attack in gameObject.GetComponentsInChildren<AutoAttack>())
		{
			if (godOfChaos)
			{
				attack.SetCooldownTo(3f);
			}

			attack.DamageMultiplyer *= damageMulti;
		}

		// Vanilla gives every 2nd humanoid a death spawn. Host only: clients replay deaths
		// through HpSync's gated TakeDamage, so assigning this on a client too would Instantiate
		// an identifier-less ghost copy there. The host-side death spawn is still unsynced.
		// TODO(boss-minion-sync follow-up): route death-spawned enemies through a spawn packet
		// with an Identifier.
		var spawnsOnDeathAlready = DlcConfiguration.IsDlcAvailable(IDlcProvider.DlcId.CRAAGHELM)
		    && tags.Contains(TagManager.ETag.OnDeathEnemySpawner);
		if (Plugin.Instance.Network.Server
		    && PerkManager.instance.GodOfAfterlifeEquipped
		    && !spawnsOnDeathAlready
		    && self.SpawnedUnits % 2 == 0
		    && tags.Contains(TagManager.ETag.Humanoid))
		{
			singleHp.enemyToSpawnOnDeath = PerkManager.instance.godOfAfterlifeEnemy;
		}

		// Advance the same bookkeeping vanilla Spawn.Update keeps so Spawn.Finished and
		// Wave.HasFinished() observe the wave completing on every peer (the boss minion loops in
		// Ghostqueen.SpawnGhosts and KeyframedBoss.Update depend on this).
		EnemySpawner.totalEnemiesSpawnedThisWave++;
		var spawnedUnits = Traverse.Create(self).Field<int>("spawnedUnits");
		spawnedUnits.Value++;
		if (spawnedUnits.Value >= self.count)
		{
			Traverse.Create(self).Field<bool>("finished").Value = true;
		}
    }
}
