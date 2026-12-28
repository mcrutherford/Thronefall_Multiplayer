using Steamworks;
using ThronefallMP.Network.Packets;
using UnityEngine;

namespace ThronefallMP.Network.Sync;

// Something there is one of, sent by the host whenever it has changed.
public abstract class BaseSync
{
    private BasePacket _lastPacket;
    private float _sinceLast;

    protected BaseSync()
    {
        SyncManager.RegisterSync(this);
    }

    protected virtual bool ShouldUpdate => Plugin.Instance.Network.Server;
    // Sent again after this many seconds, changed or not.
    protected virtual float ForceUpdateTimer => float.MaxValue;
    protected abstract BasePacket CreateSyncPacket();
    protected abstract bool Compare(BasePacket current, BasePacket last);

    public abstract bool CanHandle(BasePacket packet);
    public abstract void Handle(CSteamID peer, BasePacket packet);

    public void Update()
    {
        if (!ShouldUpdate)
        {
            return;
        }

        _sinceLast += Time.unscaledDeltaTime;
        var current = CreateSyncPacket();
        var send = _sinceLast >= ForceUpdateTimer || _lastPacket == null || !Compare(current, _lastPacket);
        _lastPacket = current;
        if (send)
        {
            _sinceLast = 0f;
            Plugin.Instance.Network.Send(current);
        }
    }

    // The next update sends it to everybody.
    public void Reset()
    {
        _sinceLast = 0f;
        _lastPacket = null;
    }
}
