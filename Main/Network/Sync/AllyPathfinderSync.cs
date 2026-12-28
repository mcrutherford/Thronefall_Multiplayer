using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Sync;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network.Sync;

public class AllyPathfinderSync : BaseTargetSync
{
    // Paths change rarely (only on repath); cap to ~10 Hz instead of riding the host frame rate.
    protected override float UpdateInterval => 0.1f;
    // A machine that was still loading has missed who is led or holds a position.
    protected override float ForceUpdateTimer => 3f;

    protected override IEnumerable<(IdentifierData id, GameObject target)> Targets()
    {
        foreach (var data in Identifier.GetIdentifiers(IdentifierType.Ally))
        {
            // Skip ally identifiers whose target isn't a movable player unit (destroyed, or a structure without a
            // PathfindMovementPlayerunit); CreateSyncPacket dereferences that component and would NRE otherwise.
            if (data.target == null || data.target.GetComponent<PathfindMovementPlayerunit>() == null)
            {
                continue;
            }

            yield return (new IdentifierData { Type = IdentifierType.Ally, Id = data.id }, data.target);
        }
    }

    protected override BasePacket CreateSyncPacket(CSteamID peer, IdentifierData id, GameObject target)
    {
        var pathfinder = target.GetComponent<PathfindMovementPlayerunit>();
        var nextPathPointIndex = Traverse.Create(pathfinder).Field<int>("nextPathPointIndex");
        var path = Traverse.Create(pathfinder).Field<List<Vector3>>("path");
        var followingPlayer = Traverse.Create(pathfinder).Field<bool>("followingPlayer");
        var seekToTaggedObj = Traverse.Create(pathfinder).Field<TaggedObject>("seekToTaggedObj");
        return new SyncAllyPathfinderPacket
        {
            Ally = id.Id,
            TargetObject = seekToTaggedObj.Value != null
                ? new IdentifierData(seekToTaggedObj.Value.GetComponent<Identifier>())
                : IdentifierData.Invalid,
            FollowingPlayer = followingPlayer.Value,
            HomePosition = pathfinder.HomePosition,
            Slowed = pathfinder.IsSlowed,
            HoldPosition = pathfinder.HoldPosition,
            PathIndex = (ushort)nextPathPointIndex.Value,
            Path = path.Value
        };
    }

    protected override bool Compare(CSteamID peer, IdentifierData id, GameObject target, BasePacket current, BasePacket last)
    {
        var a = (SyncAllyPathfinderPacket)current;
        var b = (SyncAllyPathfinderPacket)last;

        if (a.Path.Count != b.Path.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Path.Count; ++i)
        {
            // BUGFIX: was '< EpsilonSqr' (≈0), which flagged identical paths as changed and resent the whole
            // path every frame (flooding the reliable channel). A point counts as changed when it DIFFERS.
            if ((a.Path[i] - b.Path[i]).sqrMagnitude > Helpers.PositionEpsilonSqr)
            {
                return false;
            }
        }

        return a.TargetObject.Equals(b.TargetObject)
               && a.FollowingPlayer == b.FollowingPlayer
               // Everywhere the player it follows is its home, which moves all the time.
               && (a.FollowingPlayer || (a.HomePosition - b.HomePosition).sqrMagnitude < Helpers.PositionEpsilonSqr)
               && a.Slowed == b.Slowed
               && a.HoldPosition == b.HoldPosition;
    }

    public override bool CanHandle(BasePacket packet)
    {
        return packet.TypeID == SyncAllyPathfinderPacket.PacketID;
    }

    public override void Handle(CSteamID peer, BasePacket packet)
    {
        var sync = (SyncAllyPathfinderPacket)packet;
        var ally = Identifier.GetGameObject(IdentifierType.Ally, sync.Ally);
        if (ally == null)
        {
            Plugin.Log.LogInfoFiltered("PathfindingAllySync", $"Ally {sync.Ally} not found, discarding");
            return;
        }
        
        var pathfinder = ally.GetComponent<PathfindMovementPlayerunit>();
        if (pathfinder == null)
        {
            return;
        }

        var targetPosition = Traverse.Create(pathfinder).Field<Vector3>("seekToTargetPos");
        var walkingHome = Traverse.Create(pathfinder).Field<bool>("currentlyWalkingHome");
        var followingPlayer = Traverse.Create(pathfinder).Field<bool>("followingPlayer");
        var slowedFor = Traverse.Create(pathfinder).Field<float>("slowedFor");
        var nextPathPointIndex = Traverse.Create(pathfinder).Field<int>("nextPathPointIndex");
        var path = Traverse.Create(pathfinder).Field<List<Vector3>>("path");
        var seekToTaggedObj = Traverse.Create(pathfinder).Field<TaggedObject>("seekToTaggedObj");
        // A target that already died here (the packet was sent before the kill arrived) counts as none.
        var target = sync.FollowingPlayer ? null : sync.TargetObject.Get();
        var targetTag = target != null ? target.GetComponent<TaggedObject>() : null;
        
        pathfinder.HomePosition = sync.HomePosition;
        if (pathfinder.HoldPosition != sync.HoldPosition && PlayerUpgradeManager.instance != null)
        {
            // The host ends the holding every morning; the marker stayed behind here.
            pathfinder.HoldPosition = sync.HoldPosition;
        }

        followingPlayer.Value = sync.FollowingPlayer;
        targetPosition.Value = target == null ? pathfinder.HomePosition : target.transform.position;
        seekToTaggedObj.Value = targetTag;
        walkingHome.Value = !sync.FollowingPlayer && target == null;
        if (pathfinder is PathfindMovementPlayerunitHealer)
        {
            // Craaghelm's Bootleggers also go to wounded players and units. The healing itself is the host's.
            Traverse.Create(pathfinder).Field<TaggedObject>("healingTarget").Value =
                sync.TargetObject.Type == IdentifierType.Enemy ? null : targetTag;
        }

        // While it is on its way home a unit does not look for enemies. The host does that.
        pathfinder.HasReachedHomePositionAlready = false;
        slowedFor.Value = sync.Slowed ? float.MaxValue : float.MinValue;
        nextPathPointIndex.Value = sync.PathIndex;
        path.Value = sync.Path;
    }
}