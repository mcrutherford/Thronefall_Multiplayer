using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathfinding;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.PlayerCommand;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ThronefallMP.Patches;

public static class CommandUnitsPatch
{
    public static void Apply()
    {
        On.CommandUnits.Awake += Awake;
        On.CommandUnits.OnUnitAdd += OnUnitAdd;
        On.CommandUnits.Update += Update;
        On.CommandUnits.PlaceCommandedUnitsAndCalculateTargetPositions += PlaceCommandedUnitsAndCalculateTargetPositions;
        On.CommandUnits.MakeUnitsInBufferHoldPosition += MakeUnitsInBufferHoldPosition;
    }

    // Vanilla code that reads the singleton (the unit type icons, among others) means the player at this machine, not
    // whichever pawn woke up last, and never the vanilla player, which the mod replaces.
    private static void Awake(On.CommandUnits.orig_Awake original, CommandUnits self)
    {
        var data = self.GetComponent<PlayerNetworkData>();
        if (data != null && data.IsLocal)
        {
            original(self);
        }
    }

    // The mod adds units itself, on the host's word. What is left are the scripts that clear a platform: they add the
    // units and place them right away on every machine. Clients cannot place, so the units stayed selected there.
    private static void OnUnitAdd(On.CommandUnits.orig_OnUnitAdd original, CommandUnits self, TaggedObject _t, bool _smartCommand)
    {
        if (Plugin.Instance.Network.Server)
        {
            original(self, _t, _smartCommand);
        }
    }

    private static void Update(On.CommandUnits.orig_Update original, CommandUnits self)
    {
        if (Time.timeScale == 0f)
        {
            return;
        }

        var units = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommanding");
        var data = self.GetComponent<PlayerNetworkData>();
        if (data == null)
        {
            return;
        }

        if (SceneTransitionManagerPatch.InLevelSelect)
        {
            self.commandingIndicator.SetActive(false);
            return;
        }

        units.Value.RemoveAll(unit => unit == null);
        // A commanding state with nobody left to command (units placed, died or lost an input edge) blocked
        // calling new units for good.
        if (self.commanding && units.Value.Count == 0 && !data.SharedData.CommandUnitsButton)
        {
            self.commanding = false;
            data.CommandUnitsButtonLast = false;
        }

        if (self.commanding)
        {
            HandleCommanding(self, data);
        }
        else
        {
            HandleNotCommanding(self, data);
        }

        for (var i = units.Value.Count - 1; i >= 0; i--)
        {
            var unit = units.Value[i];
            unit.HomePosition = self.transform.position;
            // Knocked-out units otherwise stayed in the list and counted as taken by this player after respawning.
            var unitHp = unit.GetComponent<Hp>();
            var dropped = DroppedByHost(unit);
            if (!unit.enabled || (unitHp != null && unitHp.KnockedOut) || dropped)
            {
                units.Value.RemoveAt(i);
                self.OnUnitRemove(unit);
            }

            if (dropped)
            {
                LetAttack(unit);
            }
        }

        self.commandingIndicator.SetActive(units.Value.Count > 0 && !data.SharedData.CommandUnitsButton);
        if (!data.SharedData.CommandUnitsButton && self.rangeIndicator.Active)
        {
            self.rangeIndicator.Deactivate();
        }

        BarracksCall.Update(self, data);

        // Updated AFTER both handlers so each consumes the rising edge exactly once.
        data.SelectAllArmyLast = data.SharedData.SelectAllArmy;
        data.SelectAllMeleeLast = data.SharedData.SelectAllMelee;
        data.SelectAllRangedLast = data.SharedData.SelectAllRanged;
        data.SelectAllHeroesLast = data.SharedData.SelectAllHeroes;
    }

    private static readonly Dictionary<PathfindMovementPlayerunit, float> NotLedSince = new();

    // The host drops a unit that an enemy throws back and says nothing, only the unit's own state tells. That arrives apart
    // from the message that a unit is led now, so a moment has to pass.
    private static bool DroppedByHost(PathfindMovementPlayerunit unit)
    {
        if (Plugin.Instance.Network.Server || unit.FollowingPlayer)
        {
            NotLedSince.Remove(unit);
            return false;
        }

        if (!NotLedSince.TryGetValue(unit, out var since))
        {
            NotLedSince[unit] = Time.time;
            return false;
        }

        if (Time.time - since < 1f)
        {
            return false;
        }

        NotLedSince.Remove(unit);
        return true;
    }

    private static bool GroupKeyPressed(PlayerNetworkData data)
    {
        return (data.SharedData.SelectAllArmy && !data.SelectAllArmyLast)
            || (data.SharedData.SelectAllMelee && !data.SelectAllMeleeLast)
            || (data.SharedData.SelectAllRanged && !data.SelectAllRangedLast)
            || (data.SharedData.SelectAllHeroes && !data.SelectAllHeroesLast);
    }

    // The game's keys for the whole army or one part of it. The host does it for every player, their input is synced.
    private static void SelectGroups(CommandUnits self, PlayerNetworkData data)
    {
        var input = data.SharedData;
        if (input.SelectAllArmy && !data.SelectAllArmyLast)
        {
            SelectGroup(self, data, null, null);
        }

        if (input.SelectAllMelee && !data.SelectAllMeleeLast)
        {
            SelectGroup(self, data, TagManager.ETag.MeeleFighter, TagManager.ETag.PlayerHeroUnit);
        }

        if (input.SelectAllRanged && !data.SelectAllRangedLast)
        {
            SelectGroup(self, data, TagManager.ETag.RangedFighter, TagManager.ETag.PlayerHeroUnit);
        }

        if (input.SelectAllHeroes && !data.SelectAllHeroesLast)
        {
            SelectGroup(self, data, TagManager.ETag.PlayerHeroUnit, null);
        }
    }

    private static void SelectGroup(CommandUnits self, PlayerNetworkData data, TagManager.ETag? with, TagManager.ETag? without)
    {
        var mustHave = new List<TagManager.ETag> { TagManager.ETag.PlayerUnit };
        var mayNotHave = new List<TagManager.ETag>();
        if (with.HasValue)
        {
            mustHave.Add(with.Value);
        }

        if (without.HasValue)
        {
            mayNotHave.Add(without.Value);
        }

        var units = new List<TaggedObject>();
        TagManager.instance.FindAllTaggedObjectsWithTags(units, mustHave, mayNotHave);
        AddUnits(self, data, units, false);
    }

    // Host only: puts the units that nobody commands yet under this player's command, on every peer.
    internal static void AddUnits(CommandUnits self, PlayerNetworkData data, IEnumerable<TaggedObject> candidates, bool smart)
    {
        // One challenge (Sturmklamm: Just The Way They Are) does not let players move their units.
        if (!Traverse.Create(self).Field<bool>("canCommandUnitsInThisMode").Value)
        {
            return;
        }

        // The "smart" button only takes units of one kind.
        var kind = smart && self.PlayerUnitsCommanding.Count > 0 ? self.PlayerUnitsCommanding[0].name : null;
        var toAdd = new List<IdentifierData>();
        foreach (var taggedObject in candidates)
        {
            if (taggedObject == null || taggedObject.Hp == null || !taggedObject.Hp.Alive)
            {
                continue;
            }

            var unit = taggedObject.GetComponent<PathfindMovementPlayerunit>();
            var identifier = taggedObject.GetComponent<Identifier>();
            // One that cannot move, like a Berserker in the air, would be dropped again right away.
            if (unit == null || identifier == null || !unit.enabled || IsCommandedByAnyPlayer(unit))
            {
                continue;
            }

            if (smart)
            {
                kind ??= unit.name;
                if (unit.name != kind)
                {
                    continue;
                }
            }

            toAdd.Add(new IdentifierData(identifier));
        }

        if (toAdd.Count > 0)
        {
            Plugin.Instance.Network.Send(new CommandAddPacket
            {
                Player = data.id,
                Units = toAdd
            }, true);
        }
    }

    private static bool InAttractRange(CommandUnits self, TagManager tagManager, TaggedObject unit)
    {
        var position = self.transform.position;
        if (tagManager.MeasureDistanceToTaggedObject(unit, position) <= self.attractRange)
        {
            return true;
        }

        // Flying units hover above the range; what counts is the distance on the ground.
        var offset = position - unit.transform.position;
        offset.y = 0f;
        return unit.Tags.Contains(TagManager.ETag.Flying) && offset.magnitude <= self.attractRange;
    }

    // Units belong to whoever has them in their commanding list. The followingPlayer flag is not reliable for
    // this: vanilla OnUnitRemove skips resetting it when canCommandUnitsInThisMode is off, and a stale flag made
    // placed units impossible to call again.
    private static bool IsCommandedByAnyPlayer(PathfindMovementPlayerunit unit)
    {
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            var command = player.Object != null ? player.Object.GetComponent<CommandUnits>() : null;
            if (command != null && command.PlayerUnitsCommanding.Contains(unit))
            {
                return true;
            }
        }

        return false;
    }

    private static void HandleNotCommanding(CommandUnits self, PlayerNetworkData data)
    {
        var pressed = data.SharedData.CommandUnitsButton;
        var alive = Traverse.Create(self).Field<Hp>("hpPlayer").Value.HpValue > 0f;
        // Still set for a player who was knocked out with the button held.
        data.CommandUnitsButtonLast &= pressed;
        if (pressed && !data.CommandUnitsButtonLast && !self.rangeIndicator.Active && alive)
        {
            self.rangeIndicator.Activate();
        }

        if (Plugin.Instance.Network.Server && alive)
        {
            SelectGroups(self, data);
        }

        if (!pressed || !alive)
        {
            self.commanding |= self.PlayerUnitsCommanding.Count > 0;
        }
        else if (Plugin.Instance.Network.Server)
        {
            var tagManager = Traverse.Create(self).Field<TagManager>("tagManager").Value;
            AddUnits(self, data, TagManager.instance.PlayerUnits.Where(unit => InAttractRange(self, tagManager, unit)).ToList(),
                data.SharedData.SmartCommandButton);
        }
    }

    private static void HandleCommanding(CommandUnits self, PlayerNetworkData data)
    {
        var pressed = data.SharedData.CommandUnitsButton;
        var alive = Traverse.Create(self).Field<Hp>("hpPlayer").Value.HpValue > 0f;
        var timeSincePlace = Traverse.Create(self).Field<float>("timeSincePlace");
        var switchedToHold = Traverse.Create(self).Field<bool>("switchedToHold");
        // A group key places the units as well, as in the game.
        if ((pressed && !data.CommandUnitsButtonLast) || GroupKeyPressed(data) || !alive)
        {
            self.PlaceCommandedUnitsAndCalculateTargetPositions(data.SharedData.SmartCommandButton);
            timeSincePlace.Value = 0f;
            switchedToHold.Value = false;
        }

        if (pressed && alive)
        {
            timeSincePlace.Value += Time.deltaTime;
            if (timeSincePlace.Value > self.holdToHoldPositionTime && !switchedToHold.Value)
            {
                switchedToHold.Value = true;
                self.MakeUnitsInBufferHoldPosition();
            }
        }

        if ((!pressed && data.CommandUnitsButtonLast) || !alive)
        {
            self.commanding = false;
            timeSincePlace.Value = 0f;
        }

        data.CommandUnitsButtonLast = pressed;
    }

    private static void PlaceCommandedUnitsAndCalculateTargetPositions(On.CommandUnits.orig_PlaceCommandedUnitsAndCalculateTargetPositions orig, CommandUnits self, bool _smartCommand)
    {
        if (!Plugin.Instance.Network.Server || !self.commanding)
        {
            return;
        }

        var commanding = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommanding").Value;
        commanding.RemoveAll(unit => unit == null);
        if (commanding.Count == 0)
        {
            return;
        }

        // The "smart" button only places the units of the first one's kind.
        var units = commanding.FindAll(unit => !_smartCommand || unit.name == commanding[0].name);
        SpreadOut(self, units);

        var unitBuffer = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommandingBuffer");
        unitBuffer.Value.Clear();
        unitBuffer.Value.AddRange(units);

        var id = self.GetComponent<Identifier>();
        var packet = new CommandPlacePacket { Player = id.Id };
        foreach (var unit in units)
        {
            packet.Units.Add(new CommandPlacePacket.UnitData
            {
                Unit = new IdentifierData(unit.GetComponent<Identifier>()),
                Home = unit.HomePosition
            });
        }

        Plugin.Instance.Network.Send(packet, true);
    }

    // As in the game: a circle around the player, then away from each other until nobody stands too close.
    private static void SpreadOut(CommandUnits self, List<PathfindMovementPlayerunit> units)
    {
#pragma warning disable CS0618 // The game itself still uses these.
        var astarPath = Traverse.Create(self).Field<AstarPath>("astarPath").Value;
        var groundConstraint = Traverse.Create(self).Field<NNConstraint>("nearestConstraint").Value;
        var airConstraint = Traverse.Create(self).Field<NNConstraint>("nearestConstraintAir").Value;
        for (var i = 0; i < units.Count; i++)
        {
            var vector =
                Quaternion.AngleAxis(360f * i / units.Count, Vector3.up) *
                Vector3.right * self.unitDistanceMoveStep;
            var randomVector = new Vector3(Random.value - 0.5f, 0f, Random.value - 0.5f);
            units[i].HomePosition = astarPath.GetNearest(
                self.transform.position + vector + randomVector * self.unitDistanceMoveStep * 0.1f,
                units[i].Flying ? airConstraint : groundConstraint
            ).position;
        }

        for (var j = 0; j < self.maxPositioningRepeats; j++)
        {
            var flag = false;
            for (var k = 0; k < units.Count; k++)
            {
                for (var l = k + 1; l < units.Count; l++)
                {
                    var difference = units[k].HomePosition - units[l].HomePosition;
                    if (difference.sqrMagnitude > self.unitDistanceFromEachOther * self.unitDistanceFromEachOther)
                    {
                        continue;
                    }

                    var vector2 = difference.normalized * self.unitDistanceMoveStep;
                    units[k].HomePosition = astarPath.GetNearest(
                        units[k].HomePosition + vector2, units[k].Flying ? airConstraint : groundConstraint).position;
                    units[l].HomePosition = astarPath.GetNearest(
                        units[l].HomePosition - vector2, units[l].Flying ? airConstraint : groundConstraint).position;
                    flag = true;
                }
            }

            if (!flag)
            {
                break;
            }
        }
#pragma warning restore CS0618
    }

    private static void MakeUnitsInBufferHoldPosition(On.CommandUnits.orig_MakeUnitsInBufferHoldPosition orig, CommandUnits self)
    {
        if (!Plugin.Instance.Network.Server)
        {
            return;
        }

        var data = self.GetComponent<PlayerNetworkData>();
        if (data == null)
        {
            return;
        }

        var packet = new CommandHoldPositionPacket();
        packet.Player = data.id;
        var unitBuffer = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommandingBuffer");
        foreach (var unit in unitBuffer.Value)
        {
            packet.Units.Add(
                new CommandHoldPositionPacket.UnitData
                {
                    Unit = new IdentifierData(unit.GetComponent<Identifier>()),
                    Home = unit.HomePosition
                }
            );
        }

        Plugin.Instance.Network.Send(packet, true);
    }

    public static void EmitWaypoint(CommandUnits self, bool playSound)
    {
        if (playSound)
        {
            PlaySound(self, set => set.PlaceCommandingUnits, 0.35f, 0.9f + Random.value * 0.2f, 10);
        }

        self.dropWaypointFx.Emit(self.drowWaypointParticleCount);
    }

    public static void PlayHoldSound(CommandUnits self)
    {
        PlaySound(self, set => set.HoldPosition, 0.45f, 0.9f + Random.value * 0.2f, 10);
    }

    private static void PlaySound(CommandUnits self, Func<AudioSet, AudioSet.ClipArray> sound, float volume, float pitch, int priority)
    {
        var audio = Traverse.Create(self).Field<ThronefallAudioManager>("audioManager").Value;
        audio.PlaySoundAsOneShot(sound(Traverse.Create(self).Field<AudioSet>("audioSet").Value), volume, pitch, audio.mgSFX, priority);
    }

    public static void PlaceUnit(PathfindMovementPlayerunit unit, Vector3 home)
    {
        // Scripts that clear a platform or lift hand the units to the host's player, also when somebody else commands
        // them. OnUnitRemove undoes the bonuses of being commanded, so it has to run once for each list the unit is in.
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            var command = player.Object != null ? player.Object.GetComponent<CommandUnits>() : null;
            if (command != null && command.PlayerUnitsCommanding.Remove(unit))
            {
                command.OnUnitRemove(unit);
            }
        }

        unit.FollowPlayer(false);
        LetAttack(unit);
        unit.HomePosition = home;
        if (DayNightCycle.Instance.CurrentTimestate == DayNightCycle.Timestate.Day)
        {
            unit.transform.position = home;
            unit.ClearCurrentPath();
        }
    }

    // It does not while it is led.
    private static void LetAttack(PathfindMovementPlayerunit unit)
    {
        foreach (var autoAttack in unit.GetComponents<AutoAttack>())
        {
            if (autoAttack.GetComponent<Hp>().HpValue > 0f)
            {
                autoAttack.enabled = true;
            }
        }
    }

    public static void HoldPosition(PathfindMovementPlayerunit unit, Vector3 home)
    {
        unit.HomePosition = home;
        unit.HoldPosition = true;
    }

    public static void AddUnit(CommandUnits self, PathfindMovementPlayerunit unit)
    {
        var units = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommanding");
        var upgradeManager = Traverse.Create(self).Field<PlayerUpgradeManager>("playerUPgradeManager");
        if (units.Value.Contains(unit))
        {
            return;
        }

        PlaySound(self, set => set.AddedUnitToCommanding, 0.55f, 0.7f + units.Value.Count * 0.025f, 50);
        units.Value.Add(unit);
        NotLedSince.Remove(unit);
        unit.FollowPlayer(true);
        var componentInChildren = unit.GetComponentInChildren<MaterialFlasherFX>();
        if (componentInChildren)
        {
            componentInChildren.SetSelected(true);
        }
        if (unit.TryGetComponent<UnitTypeDisplay>(out var typeDisplay))
        {
            typeDisplay.SetSelected(true);
        }
        unit.GetComponent<TaggedObject>().AddTag(TagManager.ETag.AUTO_Commanded);

        // Mirror vanilla OnUnitAdd; PlaceUnit calls vanilla OnUnitRemove which scales hp back
        // down by 1/royalProtectionHealthMulti, so skipping this permanently shrinks max hp.
        var royalProtectionEquipped = Traverse.Create(self).Field<bool>("royalProtectionEquipped");
        if (royalProtectionEquipped.Value)
        {
            var royalProtectionHealthMulti = Traverse.Create(self).Field<float>("royalProtectionHealthMulti");
            unit.GetComponent<Hp>().ScaleHp(royalProtectionHealthMulti.Value);
        }

        if (upgradeManager.Value.commander)
        {
             unit.movementSpeed *= self.commanderUnitMoveSpeedMulti;
             return;
        }

        foreach (var autoAttack in unit.GetComponents<AutoAttack>())
        {
            autoAttack.enabled = false;
        }
    }
}
