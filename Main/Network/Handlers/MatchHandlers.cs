using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Administration;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Patches;
using ThronefallMP.UI;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network.Handlers;

// Day and night, enemies, and the end of a match.
internal static class MatchHandlers
{
    // The host's own spawns are never held back: its spawner counts them as they are handled.
    private static bool WaitsForLevel(string what, System.Action apply) =>
        !Plugin.Instance.Network.Server && LevelLoadQueue.Defer(what, apply);

    public static void DayNight(CSteamID sender, DayNightPacket packet)
    {
        if (LevelLoadQueue.Defer($"the {packet.Timestate}", () => DayNight(sender, packet)))
        {
            return;
        }

        if (packet.Timestate == DayNightCycle.Instance.CurrentTimestate)
        {
            return;
        }
        
        // Alone there may be no Steam to ask who we are.
        if (Plugin.Instance.Network.Online && Plugin.Instance.Network.Server && sender != Network.SteamId)
        {
            Plugin.Instance.Network.Send(packet);
        }
        
        if (packet.Timestate == DayNightCycle.Timestate.Night)
        {
            // Nobody asked before an automatic night: close an upgrade choice that is still open, like vanilla.
            var choices = ChoiceManager.instance;
            if (DayNightCycle.Instance.AutomatedDaytime && choices != null && choices.ChoiceCoroutineRunning &&
                choices.ChoiceCoroutineWaiting)
            {
                choices.CancelChoice();
                UIFrameManager.instance.CloseAllFrames();
            }

            NightCallPatch.TriggerNightFall();
        }
        else
        {
            if (!packet.TimedOut && TagManager.instance != null && EnemySpawner.instance != null)
            {
                EnemySpawner.instance.StopSpawnAfterWaveAndReset();
                KillRemainingEnemies();
            }

            Traverse.Create(DayNightCycle.Instance).Field<float>("currentNightLength").Value = packet.NightLength;
            if (EnemySpawner.instance != null)
            {
                Traverse.Create(EnemySpawner.instance).Field<float>("lastSpawnPeriodDuration").Value = packet.SpawnPeriod;
            }

            var switchToDayCoroutine = Traverse.Create(DayNightCycle.Instance).Method("SwitchToDayCoroutine");
            DayNightCycle.Instance.StartCoroutine(switchToDayCoroutine.GetValue<IEnumerator>());
        }
    }

    private static void KillRemainingEnemies()
    {
        foreach (var enemy in Identifier.GetGameObjects(IdentifierType.Enemy))
        {
            // A boss that has just died can still be in the list although its object is gone. An exception here would keep
            // the day from starting, and the host would announce it again every frame.
            var hp = enemy != null ? enemy.GetComponent<Hp>() : null;
            if (hp != null)
            {
                HpPatch.WithHealthChangesAllowed(() => hp.TakeDamage(9999, null, true));
            }
        }
    }

    public static void EnemySpawn(EnemySpawnPacket packet)
    {
        if (WaitsForLevel($"enemy {packet.Id}", () => EnemySpawn(packet)))
        {
            return;
        }

        EnemySpawnerPatch.SpawnEnemy(packet.Wave, packet.Spawn, packet.Position, packet.Id, packet.Coins, packet.Elite);
    }

    public static void BossSpawn(BossSpawnPacket packet)
    {
        if (WaitsForLevel($"boss enemy {packet.Id}", () => BossSpawn(packet)))
        {
            return;
        }

        var spawn = BossSpawnRegistry.Resolve(packet.SpawnRef);
        if (spawn == null)
        {
            Plugin.Log.LogWarningFiltered("PacketHandler", $"No boss spawn registered for ref {packet.SpawnRef}");
            return;
        }

        var stage2 = BossSpawnRegistry.DeathStage(spawn);
        if (stage2 != null)
        {
            FinalBossDragonPatch.ActivateStage2(stage2, packet.Position);
        }

        // Also counts it for the Spawn, so the boss's waves come to an end here too.
        EnemySpawnerPatch.SpawnEnemy(spawn, packet.DifficultyMulti, packet.Position, packet.Id, packet.Coins, packet.Elite);
    }

    public static void DeathSpawn(DeathSpawnPacket packet)
    {
        if (!WaitsForLevel("a death spawn", () => DeathSpawn(packet)))
        {
            DeathSpawnPatch.Handle(packet);
        }
    }

    public static void Bolt(BoltPacket packet)
    {
        if (packet.GhostQueen)
        {
            GhostQueenBoltPatch.Show(packet.Position);
        }
        else
        {
            TemplePatch.Show(packet.Position);
        }
    }

    public static void DamageFeedback(DamageFeedbackPacket packet)
    {
        var target = packet.Target.Get();
        var hp = target != null ? target.GetComponent<Hp>() : null;
        if (hp != null)
        {
            hp.OnReceiveDamage?.Invoke(packet.CausedByPlayer);
        }
    }

    private static bool MatchIsOver =>
        LocalGamestate.Instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat;

    public static void Resign(ResignPacket _)
    {
        EndMatch(LocalGamestate.State.AfterMatchDefeat, true);
    }

    // The game decides a victory on each machine by its own count of the waves, which can be one behind on a client.
    public static void Victory(VictoryPacket _)
    {
        EndMatch(LocalGamestate.State.AfterMatchVictory, false);
    }

    private static void EndMatch(LocalGamestate.State result, bool immediate)
    {
        if (LocalGamestate.Instance == null || UIFrameManager.instance == null || MatchIsOver)
        {
            // Usually already won by its own sunrise, or lost during it. The end screen must stay open.
            return;
        }

        Plugin.Log.LogInfo($"The match is over: {result}");
        UIFrameManager.instance.CloseAllFrames();
        LocalGamestate.Instance.SetState(result, false, immediate);
    }
}
