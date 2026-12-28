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
                foreach (var enemy in Identifier.GetGameObjects(IdentifierType.Enemy))
                {
                    // A boss/minion that already died can linger in the Enemy identifier list as a
                    // destroyed (Unity fake-null) GameObject, or an enemy may have no Hp. Calling
                    // GetComponent on a destroyed object — or TakeDamage on a null Hp — throws, and
                    // that NRE escapes the whole handler so the day-transition coroutine below never
                    // starts: the host then re-sends DayNightPacket.Day every frame (observed after
                    // defeating a boss). Skip the dead/invalid entries.
                    if (enemy == null)
                    {
                        continue;
                    }

                    var hp = enemy.GetComponent<Hp>();
                    if (hp == null)
                    {
                        continue;
                    }

                    HpPatch.WithHealthChangesAllowed(() => hp.TakeDamage(9999, null, true));
                }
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

        // Spawns the minion with its authoritative Identifier id and advances the Spawn's
        // spawnedUnits/finished bookkeeping so the boss' wave loop terminates on this peer too.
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
        if (target == null)
        {
            return;
        }

        var hp = target.GetComponent<Hp>();
        if (hp != null)
        {
            hp.OnReceiveDamage?.Invoke(packet.CausedByPlayer);
        }
    }

    private static bool MatchIsOver =>
        LocalGamestate.Instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat;

    public static void Resign(ResignPacket _)
    {
        try
        {
            if (MatchIsOver)
            {
                return;
            }

            Plugin.Log.LogDebug("Resign");
            UIFrameManager.instance.CloseAllFrames();
            LocalGamestate.Instance.SetState(LocalGamestate.State.AfterMatchDefeat, false, true);
        }
        catch
        {
            Plugin.Log.LogError("InGameResignUIHelper: Bro we can not resign here.");
        }
    }

    public static void Victory(VictoryPacket _)
    {
        // Host-authoritative victory. The server auto-rebroadcasts this (ShouldPropagate) just like ResignPacket, so
        // we must NOT re-Send here. SetState early-returns if already in a post-match state, so it's idempotent with
        // the vanilla SwitchToDayCoroutine trigger and with the host's own loopback copy.
        try
        {
            if (MatchIsOver)
            {
                // Usually already won by its own sunrise, or lost during it. The end screen must stay open.
                return;
            }

            Plugin.Log.LogInfo("Victory, announced by the host");
            UIFrameManager.instance.CloseAllFrames();
            LocalGamestate.Instance.SetState(LocalGamestate.State.AfterMatchVictory);
        }
        catch
        {
            Plugin.Log.LogError("Could not transition to victory state.");
        }
    }
}
