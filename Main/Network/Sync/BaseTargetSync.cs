using System.Collections.Generic;
using System.Linq;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Network.Sync;

// Something every player, enemy, unit or building has. Sent for each of them whenever it has changed.
public abstract class BaseTargetSync
{
    private class State
    {
        public BasePacket LastPacket;
        public float SinceLast;
    }

    // From then on they travel as one message.
    private const int CombineThreshold = 10;

    private readonly Dictionary<IdentifierData, State> _states = new();
    private float _elapsed;

    protected BaseTargetSync()
    {
        SyncManager.RegisterSync(this);
    }

    protected virtual bool ShouldUpdate => Plugin.Instance.Network.Server;
    protected virtual bool HandleDisabledTargets => false;
    // Sent again after this many seconds, changed or not.
    protected virtual float ForceUpdateTimer => float.MaxValue;
    // How often all targets are looked at, and the most often one is sent. Looking costs much more than sending.
    protected virtual float UpdateInterval => 0f;
    protected abstract IEnumerable<(IdentifierData id, GameObject target)> Targets();
    protected abstract BasePacket CreateSyncPacket(IdentifierData id, GameObject target);
    protected abstract bool Compare(IdentifierData id, GameObject target, BasePacket current, BasePacket last);

    public abstract bool CanHandle(BasePacket packet);
    public abstract void Handle(CSteamID peer, BasePacket packet);

    // True when this player does not need to know, because it came from them.
    protected virtual bool Filter(CSteamID peer, IdentifierData id, GameObject target)
    {
        return false;
    }

    public void Update()
    {
        if (!ShouldUpdate)
        {
            return;
        }

        _elapsed += Time.unscaledDeltaTime;
        if (_elapsed < UpdateInterval)
        {
            return;
        }

        var toSend = Plugin.Instance.Network.Peers.ToDictionary(peer => peer, _ => new List<BasePacket>());
        foreach (var (id, target) in Targets())
        {
            if (!HandleDisabledTargets && (target == null || !target.activeInHierarchy))
            {
                continue;
            }

            var packet = PacketToSend(id, target);
            if (packet == null)
            {
                continue;
            }

            foreach (var (peer, packets) in toSend)
            {
                if (!Filter(peer, id, target))
                {
                    packets.Add(packet);
                }
            }
        }

        _elapsed = 0f;
        foreach (var (peer, packets) in toSend)
        {
            if (packets.Count > CombineThreshold)
            {
                Plugin.Instance.Network.SendSingle(
                    new CombinedPacket { InnerPacketType = packets[0].TypeID, Packets = packets }, peer);
                continue;
            }

            foreach (var packet in packets)
            {
                Plugin.Instance.Network.SendSingle(packet, peer);
            }
        }
    }

    // Null when nothing has changed.
    private BasePacket PacketToSend(IdentifierData id, GameObject target)
    {
        if (!_states.TryGetValue(id, out var state))
        {
            state = new State();
            _states[id] = state;
        }

        state.SinceLast += _elapsed;
        var current = CreateSyncPacket(id, target);
        if (state.SinceLast < ForceUpdateTimer && state.LastPacket != null && Compare(id, target, current, state.LastPacket))
        {
            return null;
        }

        state.LastPacket = current;
        state.SinceLast = 0f;
        return current;
    }

    // The next update sends all of them to everybody.
    public void Reset()
    {
        _states.Clear();
    }
}
