using Steamworks;
using ThronefallMP.Network.Packets;

namespace ThronefallMP.Network.Sync;

public interface ISync
{
    void Update();
    // The next update sends everything to everybody.
    void Reset();
    bool CanHandle(BasePacket packet);
    void Handle(CSteamID peer, BasePacket packet);
}
