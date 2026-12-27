using System.Collections.Generic;
using System.Data.Common;
using HarmonyLib;
using Pathfinding;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Utils;
using UnityEngine;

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
        if (Plugin.Instance.Network.Server && data.SharedData.CommandUnitsButton && !_diagPressed.Contains(data.id))
        {
            _diagPressed.Add(data.id);
            LogCommandDiag(self, data);
        }
        else if (!data.SharedData.CommandUnitsButton)
        {
            _diagPressed.Remove(data.id);
        }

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
            HandleNotCommanding(self, units.Value, data);
        }
        
        for (var i = units.Value.Count - 1; i >= 0; i--)
        {
            var unit = units.Value[i];
            unit.HomePosition = self.transform.position;
            // Knocked-out units otherwise stayed in the list and counted as taken by this player after respawning.
            var unitHp = unit.GetComponent<Hp>();
            if (!unit.enabled || (unitHp != null && unitHp.KnockedOut))
            {
                units.Value.RemoveAt(i);
                self.OnUnitRemove(unit);
            }
        }
        
        self.commandingIndicator.SetActive(units.Value.Count > 0 && !data.SharedData.CommandUnitsButton);
        if (!data.SharedData.CommandUnitsButton && self.rangeIndicator.Active)
        {
            self.rangeIndicator.Deactivate();
        }

        UpdateBarracks(self, data);

        // Updated AFTER both handlers so each consumes the rising edge exactly once.
        data.SelectAllArmyLast = data.SharedData.SelectAllArmy;
        data.SelectAllMeleeLast = data.SharedData.SelectAllMelee;
        data.SelectAllRangedLast = data.SharedData.SelectAllRanged;
        data.SelectAllHeroesLast = data.SharedData.SelectAllHeroes;
    }

    private static bool GroupKeyPressed(PlayerNetworkData data)
    {
        return (data.SharedData.SelectAllArmy && !data.SelectAllArmyLast)
            || (data.SharedData.SelectAllMelee && !data.SelectAllMeleeLast)
            || (data.SharedData.SelectAllRanged && !data.SelectAllRangedLast)
            || (data.SharedData.SelectAllHeroes && !data.SelectAllHeroesLast);
    }

    // Mirrors the vanilla group-select hotkeys (Update's "Select All Army/Melee/Ranged/Heroes"
    // branches): tag-filter the whole map's units and route them through the same host-authoritative
    // CommandAddPacket the attract flow uses. Runs on the SERVER for every pawn (inputs are synced).
    private static void TrySelectGroups(CommandUnits self, PlayerNetworkData data, List<PathfindMovementPlayerunit> commanding)
    {
        if (data.SharedData.SelectAllArmy && !data.SelectAllArmyLast)
        {
            SelectGroup(self, data, commanding, null, null);
        }

        if (data.SharedData.SelectAllMelee && !data.SelectAllMeleeLast)
        {
            SelectGroup(self, data, commanding, TagManager.ETag.MeeleFighter, TagManager.ETag.PlayerHeroUnit);
        }

        if (data.SharedData.SelectAllRanged && !data.SelectAllRangedLast)
        {
            SelectGroup(self, data, commanding, TagManager.ETag.RangedFighter, TagManager.ETag.PlayerHeroUnit);
        }

        if (data.SharedData.SelectAllHeroes && !data.SelectAllHeroesLast)
        {
            SelectGroup(self, data, commanding, TagManager.ETag.PlayerHeroUnit, null);
        }
    }

    private static readonly List<TagManager.ETag> GroupMustHave = new();
    private static readonly List<TagManager.ETag> GroupMayNotHave = new();
    private static readonly List<TaggedObject> GroupResults = new();

    private static void SelectGroup(
        CommandUnits self,
        PlayerNetworkData data,
        List<PathfindMovementPlayerunit> commanding,
        TagManager.ETag? mustAlsoHave,
        TagManager.ETag? mayNotHave)
    {
        GroupMustHave.Clear();
        GroupMayNotHave.Clear();
        GroupResults.Clear();
        GroupMustHave.Add(TagManager.ETag.PlayerUnit);
        if (mustAlsoHave != null)
        {
            GroupMustHave.Add(mustAlsoHave.Value);
        }

        if (mayNotHave != null)
        {
            GroupMayNotHave.Add(mayNotHave.Value);
        }

        TagManager.instance.FindAllTaggedObjectsWithTags(GroupResults, GroupMustHave, GroupMayNotHave);
        AddUnits(self, data, GroupResults, false);
    }

    // Host only: puts the units that nobody commands yet under this player's command, on every peer.
    private static void AddUnits(CommandUnits self, PlayerNetworkData data, IEnumerable<TaggedObject> candidates, bool smart)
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
            if (unit == null || identifier == null || IsCommandedByAnyPlayer(unit))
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

    private static readonly Dictionary<ushort, (UnitProductionSelector selector, float progress)> BarracksProgress = new();

    // Holding the command button next to a barracks for a second calls all of its units, however far away they are.
    // The local pawn runs the game's own version, which also draws the progress; the host counts for the other pawns.
    private static void UpdateBarracks(CommandUnits self, PlayerNetworkData data)
    {
        if (!data.IsLocal && !Plugin.Instance.Network.Server)
        {
            return;
        }

        var selector = UnitProductionSelector.FindClosestToPoint(self.transform.position, out var distance);
        if (distance > 4f || self.commanding)
        {
            selector = null;
        }

        var pressed = data.SharedData.CommandUnitsButton && !self.commanding;
        if (data.IsLocal)
        {
            UnitProductionSelector.CustomUpdate(selector, pressed, data.SharedData.SmartCommandButton);
            return;
        }

        if (selector == null)
        {
            BarracksProgress.Remove(data.id);
            return;
        }

        var progress = BarracksProgress.TryGetValue(data.id, out var last) && last.selector == selector ? last.progress : 0f;
        var next = Mathf.Clamp01(progress + (pressed ? Time.deltaTime : -1.5f * Time.deltaTime));
        BarracksProgress[data.id] = (selector, next);
        if (progress < 1f && next >= 1f)
        {
            AddBarracksUnits(self, data, selector, data.SharedData.SmartCommandButton);
        }
    }

    private static void AddBarracksUnits(CommandUnits self, PlayerNetworkData data, UnitProductionSelector selector, bool smart)
    {
        var units = new List<TaggedObject>();
        foreach (Transform child in selector.transform)
        {
            if (child.gameObject.activeInHierarchy && child.TryGetComponent<TaggedObject>(out var unit))
            {
                units.Add(unit);
            }
        }

        AddUnits(self, data, units, smart);
    }

    // The game's version adds the units on this machine only. Clients do nothing: the host counts for them as well.
    [HarmonyPatch(typeof(UnitProductionSelector), "CommandAllMyUnits")]
    private static class CommandAllMyUnitsPatch
    {
        private static bool Prefix(UnitProductionSelector __instance, bool _smartCommand)
        {
            var data = Plugin.Instance.PlayerManager.LocalPlayer?.Data;
            if (Plugin.Instance.Network.Server && data != null)
            {
                AddBarracksUnits(data.GetComponent<CommandUnits>(), data, __instance, _smartCommand);
            }

            return false;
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

    private static readonly HashSet<ushort> _diagPressed = new();

    // DIAGNOSTIC (client could not call units): what the host sees when a player presses the command button.
    private static void LogCommandDiag(CommandUnits self, PlayerNetworkData data)
    {
        var hp = Traverse.Create(self).Field<Hp>("hpPlayer").Value;
        var tagManager = Traverse.Create(self).Field<TagManager>("tagManager").Value;
        int inRange = 0, owned = 0, noMovement = 0;
        foreach (var taggedObject in TagManager.instance.PlayerUnits)
        {
            if (tagManager.MeasureDistanceToTaggedObject(taggedObject, self.transform.position) > self.attractRange)
            {
                continue;
            }

            inRange++;
            var unit = taggedObject.GetComponent<PathfindMovementPlayerunit>();
            if (unit == null)
            {
                noMovement++;
            }
            else if (IsCommandedByAnyPlayer(unit))
            {
                owned++;
            }
        }

        Plugin.Log.LogInfo($"[CommandDiag] player {data.id} pressed: hp={(hp != null ? hp.HpValue : -1f)} " +
                           $"commanding={self.commanding} list={self.PlayerUnitsCommanding.Count} inRange={inRange} " +
                           $"owned={owned} noMovement={noMovement} range={self.attractRange} units={TagManager.instance.PlayerUnits.Count}");
    }

    private static void HandleNotCommanding(CommandUnits self, List<PathfindMovementPlayerunit> commanding, PlayerNetworkData data)
    {
        var tagManager = Traverse.Create(self).Field<TagManager>("tagManager");
        var hpPlayer = Traverse.Create(self).Field<Hp>("hpPlayer");
        if (data.SharedData.CommandUnitsButton && !data.CommandUnitsButtonLast && !self.rangeIndicator.Active)
        {
            self.rangeIndicator.Activate();
        }
        
        var units = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommanding");
        if (Plugin.Instance.Network.Server && hpPlayer.Value.HpValue > 0f)
        {
            // Group-select hotkeys (1/2/3/4) — vanilla handles these in Update; the replacement above
            // dropped them, so they never worked in multiplayer.
            TrySelectGroups(self, data, units.Value);
        }

        if (data.SharedData.CommandUnitsButton && hpPlayer.Value.HpValue > 0f)
        {
            if (!Plugin.Instance.Network.Server)
            {
                return;
            }
            
            var inRange = new List<TaggedObject>();
            foreach (var taggedObject in TagManager.instance.PlayerUnits)
            {
                if (InAttractRange(self, tagManager.Value, taggedObject))
                {
                    inRange.Add(taggedObject);
                }
            }

            AddUnits(self, data, inRange, data.SharedData.SmartCommandButton);
        }
        else if (units.Value.Count > 0)
        {
            self.commanding = true;
        }
    }

    private static void HandleCommanding(CommandUnits self, PlayerNetworkData data)
    {
        var hpPlayer = Traverse.Create(self).Field<Hp>("hpPlayer");
        var timeSincePlace = Traverse.Create(self).Field<float>("timeSincePlace");
        var switchedToHold = Traverse.Create(self).Field<bool>("switchedToHold");
        // A group-select key while commanding places the units (vanilla TryToSelectUnits's toggle-off).
        if (data.SharedData.CommandUnitsButton && !data.CommandUnitsButtonLast || GroupKeyPressed(data) ||
            hpPlayer.Value.HpValue <= 0f)
        {
            self.PlaceCommandedUnitsAndCalculateTargetPositions(data.SharedData.SmartCommandButton);
            timeSincePlace.Value = 0f;
            switchedToHold.Value = false;
        }
        
        if (data.SharedData.CommandUnitsButton && hpPlayer.Value.HpValue > 0f)
        {
            // Maybe need to explicitly handle this by sending a hold position packet?
            timeSincePlace.Value += Time.deltaTime;
            if (timeSincePlace.Value > self.holdToHoldPositionTime && !switchedToHold.Value)
            {
                switchedToHold.Value = true;
                self.MakeUnitsInBufferHoldPosition();
            }
        }
        
        if ((!data.SharedData.CommandUnitsButton && data.CommandUnitsButtonLast) || hpPlayer.Value.HpValue <= 0f)
        {
            self.commanding = false;
            timeSincePlace.Value = 0f;
        }
        
        data.CommandUnitsButtonLast = data.SharedData.CommandUnitsButton;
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
        var units = _smartCommand ? commanding.FindAll(unit => unit.name == commanding[0].name) : new List<PathfindMovementPlayerunit>(commanding);
        var astarPath = Traverse.Create(self).Field<AstarPath>("astarPath");
        var groundConstraint = Traverse.Create(self).Field<NNConstraint>("nearestConstraint").Value;
        var airConstraint = Traverse.Create(self).Field<NNConstraint>("nearestConstraintAir").Value;
	    for (var i = 0; i < units.Count; i++)
	    {
		    var vector = 
                Quaternion.AngleAxis(360f * i / units.Count, Vector3.up) *
                Vector3.right * self.unitDistanceMoveStep;
            var randomVector = new Vector3(Random.value - 0.5f, 0f, Random.value - 0.5f);
            units[i].HomePosition = astarPath.Value.GetNearest(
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
                    var difference =
                        units[k].HomePosition -
                        units[l].HomePosition;
                    
                    if (!(difference.sqrMagnitude <= (self.unitDistanceFromEachOther * self.unitDistanceFromEachOther)))
                    {
                        continue;
                    }
                    
                    var vector2 = (units[k].HomePosition - units[l].HomePosition).normalized * self.unitDistanceMoveStep;
                    units[k].HomePosition = astarPath.Value.GetNearest(
                        units[k].HomePosition + vector2, units[k].Flying ? airConstraint : groundConstraint).position;
                    units[l].HomePosition = astarPath.Value.GetNearest(
                        units[l].HomePosition - vector2, units[l].Flying ? airConstraint : groundConstraint).position;
                    flag = true;
                }
		    }
            
		    if (!flag)
		    {
			    break;
		    }
	    }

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
        var audioManager = Traverse.Create(self).Field<ThronefallAudioManager>("audioManager");
        if (playSound)
        {
            var audioSet = Traverse.Create(self).Field<AudioSet>("audioSet");
            audioManager.Value.PlaySoundAsOneShot(
                audioSet.Value.PlaceCommandingUnits,
                0.35f,
                0.9f + Random.value * 0.2f,
                audioManager.Value.mgSFX,
                10
            );
        }
        
        self.dropWaypointFx.Emit(self.drowWaypointParticleCount);
    }
    
    public static void PlaceUnit(CommandUnits self, PathfindMovementPlayerunit unit, Vector3 home)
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
        foreach (var autoAttack in unit.GetComponents<AutoAttack>())
        {
            if (autoAttack.GetComponent<Hp>().HpValue > 0f)
            {
                autoAttack.enabled = true;
            }
        }

        unit.HomePosition = home;
        if (DayNightCycle.Instance.CurrentTimestate == DayNightCycle.Timestate.Day)
        {
            unit.transform.position = home;
            unit.ClearCurrentPath();
        }
    }

    public static void PlayHoldSound(CommandUnits self)
    {
        var audioManager = Traverse.Create(self).Field<ThronefallAudioManager>("audioManager");
        var audioSet = Traverse.Create(self).Field<AudioSet>("audioSet");
        audioManager.Value.PlaySoundAsOneShot(
            audioSet.Value.HoldPosition,
            0.45f,
            0.9f + Random.value * 0.2f,
            audioManager.Value.mgSFX,
            10
        );
    }

    public static void HoldPosition(PathfindMovementPlayerunit unit, Vector3 home)
    {
        unit.HomePosition = home;
        unit.HoldPosition = true;
    }

    public static void AddUnit(CommandUnits self, PathfindMovementPlayerunit unit)
    {
        var audioManager = Traverse.Create(self).Field<ThronefallAudioManager>("audioManager");
        var audioSet = Traverse.Create(self).Field<AudioSet>("audioSet");
        var units = Traverse.Create(self).Field<List<PathfindMovementPlayerunit>>("playerUnitsCommanding");
        var upgradeManager = Traverse.Create(self).Field<PlayerUpgradeManager>("playerUPgradeManager");
        if (units.Value.Contains(unit))
        {
            return;
        }
        
        audioManager.Value.PlaySoundAsOneShot(
            audioSet.Value.AddedUnitToCommanding,
            0.55f,
            0.7f + units.Value.Count * 0.025f,
            audioManager.Value.mgSFX,
            50
        );
        
        units.Value.Add(unit);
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