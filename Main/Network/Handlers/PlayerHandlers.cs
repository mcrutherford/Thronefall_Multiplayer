using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Patches;
using UnityEngine;

namespace ThronefallMP.Network.Handlers;

// What the other players do: abilities, targets, units, clothes.
internal static class PlayerHandlers
{
    public static void Teleport(TeleportPlayerPacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(packet.PlayerId);
        if (player?.Object != null)
        {
            player.MoveTo(packet.Position);
        }
    }

    public static void Outfit(OutfitPacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(packet.PlayerId);
        if (player != null)
        {
            // OutfitSync puts it on.
            player.Outfit = packet;
        }
    }

    public static void SelectUnits(CSteamID sender, SelectUnitsPacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(sender);
        if (player?.Data == null || !LevelLoadQueue.Ready)
        {
            return;
        }

        var units = packet.Units
            .Select(unit => unit.Get())
            .Where(unit => unit != null)
            .Select(unit => unit.GetComponent<TaggedObject>());
        ControlGroupPatch.Select(player.Data.GetComponent<CommandUnits>(), player.Data, units);
    }

    public static void CommandAdd(CommandAddPacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(packet.Player);
        if (player?.Object == null)
        {
            return;
        }

        var command = player.Object.GetComponent<CommandUnits>();
        foreach (var unit in packet.Units)
        {
            var component = unit.Get()?.GetComponent<PathfindMovementPlayerunit>();
            if (component != null)
            {
                CommandUnitsPatch.AddUnit(command, component);
            }
        }
    }

    public static void CommandPlace(CommandPlacePacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(packet.Player);
        if (player?.Object == null)
        {
            return;
        }

        var command = player.Object.GetComponent<CommandUnits>();
        CommandUnitsPatch.EmitWaypoint(command, packet.Units.Count > 0);
        if (player.Data != null)
        {
            player.Data.CommandUnitsToggledOn = false;
        }

        foreach (var unit in packet.Units)
        {
            var component = unit.Unit.Get()?.GetComponent<PathfindMovementPlayerunit>();
            if (component != null)
            {
                CommandUnitsPatch.PlaceUnit(component, unit.Home);
            }
        }
    }

    public static void CommandHoldPosition(CommandHoldPositionPacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(packet.Player);
        if (player?.Object == null)
        {
            return;
        }

        var command = player.Object.GetComponent<CommandUnits>();
        if (packet.Units.Count > 0)
        {
            CommandUnitsPatch.PlayHoldSound(command);
        }

        foreach (var unit in packet.Units)
        {
            var component = unit.Unit.Get()?.GetComponent<PathfindMovementPlayerunit>();
            if (component != null)
            {
                CommandUnitsPatch.HoldPosition(component, unit.Home);
            }
        }
    }

    private const float SameUse = 0.5f;

    public static void ManualAttack(ManualAttackPacket packet)
    {
        var player = Plugin.Instance.PlayerManager.Get(packet.Player)?.Object;
        if (player == null)
        {
            return;
        }

        var attack = player.GetComponent<PlayerInteraction>().ManualAttack;
        if (attack == null)
        {
            Plugin.Log.LogWarning($"ManualAttack missing on player {packet.Player}, ability not replayed");
            return;
        }

        if (packet.Player != Plugin.Instance.PlayerManager.LocalId)
        {
            // Every machine counts the cooldowns of all players, and they drift apart: how long some take depends on the
            // target's health, or on one press more. The host then ignored a client whose ability was ready.
            var data = player.GetComponent<PlayerNetworkData>();
            if (packet.Cooldown <= 0f && attack.Cooldown > 0f && Time.time - data.AbilityUsedAt < SameUse)
            {
                // On its own machine nothing was in range for the last press. Here it was, so it has hit already.
                return;
            }

            data.AbilityUsedAt = Time.time;
            attack.Cooldown = packet.Cooldown;
        }

        attack.TryToAttack();
    }

    public static void LockTarget(LockTargetPacket packet)
    {
        if (packet.PlayerId == Plugin.Instance.PlayerManager.LocalId)
        {
            // Our own lock state is authoritative locally; ignore the echo.
            return;
        }

        var player = Plugin.Instance.PlayerManager.Get(packet.PlayerId)?.Object;
        if (player == null)
        {
            return;
        }

        var interaction = player.GetComponent<PlayerInteraction>();
        var attack = packet.Automatic ? interaction.AutoAttack : interaction.ManualAttack;
        if (attack == null)
        {
            return;
        }

        var target = packet.Target.Get()?.GetComponent<TaggedObject>();
        var traverse = Traverse.Create(attack);
        traverse.Field<TaggedObject>("preferredTarget").Value = target;
        traverse.Field<bool>("preferredTargetPreviouslySet").Value = target != null;
    }
}
