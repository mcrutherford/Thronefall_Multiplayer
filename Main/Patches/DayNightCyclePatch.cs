using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class DayNightCyclePatch
{
    public static void Apply()
    {
        On.DayNightCycle.Update += Update;
        On.DayNightCycle.DawnCallAfterSunrise += DawnCallAfterSunrise;
        On.DayNightCycle.DawnCallBeforeSunrise += DawnCallBeforeSunrise;
        On.DayNightCycle.DuskCall += DuskCall;
    }

    private static void Update(On.DayNightCycle.orig_Update original, DayNightCycle self)
    {
        if (LocalGamestate.Instance.CurrentState != LocalGamestate.State.InMatch)
        {
            return;
        }

        if (self.CurrentTimestate == DayNightCycle.Timestate.Day)
        {
            UpdateAutomaticDay(self);
            return;
        }

        var nightTimedOut = AutomaticNightIsOver(self);
        if (!Plugin.Instance.Network.Server)
        {
            return;
        }

        var currentNightLength = Traverse.Create(self).Field<float>("currentNightLength");
        currentNightLength.Value += Time.deltaTime;
        var shouldSwitchToDay = 
            TagManager.instance && EnemySpawner.instance &&
            !EnemySpawner.instance.SpawningInProgress &&
            TagManager.instance.CountAllTaggedObjectsWithTag(TagManager.ETag.EnemyOwned) < 1 &&
            // Also counts enemies a dying one still has to spawn (at most two appear per frame).
            EnemySpawner.instance.NumberOfEnemiesOnTheMap <= 0 &&
            self.gameObject.activeInHierarchy;

        if (!shouldSwitchToDay && !nightTimedOut)
        {
            return;
        }
        
        EndNight(self, !shouldSwitchToDay);
    }

    private static void EndNight(DayNightCycle self, bool timedOut)
    {
        Plugin.Log.LogInfo("Sending DayNightPacket.Day");
        Plugin.Instance.Network.Send(new DayNightPacket()
        {
            Timestate = DayNightCycle.Timestate.Day,
            NightLength = self.CurrentNightLength,
            SpawnPeriod = EnemySpawner.instance.LastSpawnPeriodDuration,
            TimedOut = timedOut
        }, true);

        // Vanilla decides victory locally inside SwitchToDayCoroutine off the private, unsynced EnemySpawner
        // wavenumber, so a peer whose wave count lags never transitions and its victory screen sticks. When this
        // (the host) clears the final wave, broadcast victory authoritatively, like defeat's ResignPacket, so all
        // peers transition together. MatchOver == wavenumber >= waves.Count-1 && !SpawningInProgress, so this only
        // fires on the genuinely final day.
        if (EnemySpawner.instance.MatchOver)
        {
            self.StartCoroutine(AnnounceVictory(self));
        }
    }

    // Freifort's Reversed Siege ends the night when a hero falls. Every machine did that by itself, and a client scored the
    // night as if it had taken no time at all.
    [HarmonyPatch(typeof(DayNightCycle), nameof(DayNightCycle.SwithToDay))]
    private static class NightCutShortPatch
    {
        private static bool Prefix(DayNightCycle __instance)
        {
            if (!Plugin.Instance.Network.Online)
            {
                return true;
            }

            if (Plugin.Instance.Network.Server && __instance.CurrentTimestate == DayNightCycle.Timestate.Night)
            {
                // Timed out: the enemies that are left stay where they are instead of dropping their gold.
                EndNight(__instance, true);
            }

            return false;
        }
    }

    // After the sunrise and its harvest, like vanilla: the income of the last morning counts for the score.
    private static IEnumerator AnnounceVictory(DayNightCycle self)
    {
        yield return new WaitForSeconds(self.sunriseTime + 0.2f);
        if (LocalGamestate.Instance.CurrentState != LocalGamestate.State.AfterMatchDefeat)
        {
            Plugin.Instance.Network.Send(new VictoryPacket(), true);
        }
    }

    // Levels with an AutoDayNight (Durststein Speedrun) start the night by themselves when the day's timer runs out,
    // and calling the night by hand is blocked there. Every peer counts down for the on-screen timer; the host decides.
    private static void UpdateAutomaticDay(DayNightCycle self)
    {
        if (!self.AutomatedDaytime || TagManager.instance.CountObjectsWithTag(TagManager.ETag.CastleCenter) <= 0)
        {
            return;
        }

        var remaining = Traverse.Create(self).Field<float>("remainingAutoDayTime");
        remaining.Value = Mathf.Max(0f, remaining.Value - Time.deltaTime);
        // A level that is being left would start the night in the one that follows.
        if (remaining.Value > 0f || !Plugin.Instance.Network.Server || !LevelLoadQueue.Ready)
        {
            return;
        }

        Plugin.Instance.Network.Send(new DayNightPacket { Timestate = DayNightCycle.Timestate.Night }, true);
    }

    // The same for levels whose night has a time limit (Freifort MM1, Wildbach MM3).
    private static bool AutomaticNightIsOver(DayNightCycle self)
    {
        if (!self.AutomatedNighttime)
        {
            return false;
        }

        var remaining = Traverse.Create(self).Field<float>("remainingAutoNightTime");
        remaining.Value = Mathf.Max(0f, remaining.Value - Time.deltaTime);
        return remaining.Value <= 0f;
    }

    // One object that throws must not cancel the rest of the sunrise (income, saving, the next day): vanilla catches
    // and logs per object as well.
    private static void CallAll(DayNightCycle self, System.Action<DayNightCycle.IDaytimeSensitive> call)
    {
        var objects = Traverse.Create(self).Field<List<DayNightCycle.IDaytimeSensitive>>("daytimeSensitiveObjects").Value;
        objects.RemoveAll(o => !Helpers.UnityNullCheck(o));
        for (var i = objects.Count - 1; i >= 0; i--)
        {
            try
            {
                call(objects[i]);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogError(e);
            }
        }
    }

    private static void DawnCallAfterSunrise(On.DayNightCycle.orig_DawnCallAfterSunrise original, DayNightCycle self)
    {
        Traverse.Create(self).Field<bool>("afterSunrise").Value = true;
        Hp.ReviveAllKnockedOutPlayerUnitsAndBuildings();
        CallAll(self, o => o.OnDawn_AfterSunrise());
        ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.BuildingRepair);
        var levelDataForActiveScene = LevelProgressManager.instance.GetLevelDataForActiveScene(null);
        var num = GlobalData.NetWorth;
        num += TagManager.instance.freeCoins.Count;
        num += self.CoinCountToBeHarvested;
        levelDataForActiveScene.dayToDayNetworth.Add(num);
        var players = Plugin.Instance.PlayerManager.GetAllPlayerData()
            .Where(x => x != null)
            .Select(x => x.GetComponent<PlayerInteraction>())
            .ToArray();
        foreach (var coin in TagManager.instance.freeCoins)
        {
            var closest = Helpers.FindClosest(players, coin.transform.position);
            if (coin.IsFree)
            {
                coin.SetTarget(closest);
            }
        }

        if (DlcConfiguration.IsDlcAvailable(IDlcProvider.DlcId.CRAAGHELM))
        {
            foreach (var core in TagManager.instance.freeEnergyCores)
            {
                if (core.IsFree)
                {
                    core.SetTarget(Helpers.FindClosest(players, core.transform.position));
                }
            }
        }
    }

    private static void DawnCallBeforeSunrise(On.DayNightCycle.orig_DawnCallBeforeSunrise original, DayNightCycle self)
    {
        var traverse = Traverse.Create(self);
        traverse.Field<float>("remainingAutoDayTime").Value = traverse.Field<float>("autoDayCycleLength").Value;
        traverse.Field<bool>("afterSunrise").Value = false;
        CallAll(self, o => o.OnDawn_BeforeSunrise());
        ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.NightSurvived);
    }
    
    // Ally units without an Identifier are invisible to AllyPathfinderSync/HpSync. New unit types (Craaghelm) may
    // spawn outside the paths BuildSlotPatch tags, so list them once per night to find the gaps.
    private static void LogUnidentifiedAllies()
    {
        var missing = Object.FindObjectsOfType<PathfindMovementPlayerunit>()
            .Where(unit => unit.GetComponentInParent<ThronefallMP.Components.Identifier>() == null)
            .GroupBy(unit => unit.GetType().Name + "/" + unit.gameObject.name)
            .Select(group => $"{group.Key} x{group.Count()}")
            .ToList();
        if (missing.Count > 0)
        {
            Plugin.Log.LogWarning("[AllyDiag] Units without Identifier: " + string.Join(", ", missing));
        }
    }

    // Only prepares for the game's own dusk, which calls OnDuskEarly and OnDusk on every object. Calling OnDusk here
    // as well ran it twice per night: interest paid double, and temple blessings were added twice but removed once.
    private static void DuskCall(On.DayNightCycle.orig_DuskCall original, DayNightCycle self)
    {
        Traverse.Create(self).Field<List<DayNightCycle.IDaytimeSensitive>>("daytimeSensitiveObjects").Value
            .RemoveAll(o => !Helpers.UnityNullCheck(o));
        LogUnidentifiedAllies();
        original(self);
    }
}
