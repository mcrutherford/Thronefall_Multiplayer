using System;
using System.Collections.Generic;
using Steamworks;
using ThronefallMP.Network.Handlers;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Administration;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.Network.Packets.Sync;
using ThronefallMP.Network.Sync;
using ThronefallMP.Patches;
using ThronefallMP.Utils;

namespace ThronefallMP.Network;

// Every message there is: its class, and what happens when it arrives.
// A new one needs a number at the end of PacketId and a line here.
public static class PacketHandler
{
    private static readonly Dictionary<PacketId, (Type Type, Action<CSteamID, BasePacket> Handle)> Packets = new();

    static PacketHandler()
    {
        Register<ApprovalPacket>(SessionHandlers.Approval);
        Register<DisconnectPacket>(SessionHandlers.Disconnect);
        Register<PeerListPacket>(SessionHandlers.PeerList);

        RegisterForSync<SyncPingPacket>();
        RegisterForSync<SyncPongPacket>();
        RegisterForSync<SyncPingInfoPacket>();
        RegisterForSync<SyncLevelDataPacket>();
        RegisterForSync<RequestLevelPacket>();
        RegisterForSync<RestartLevelPacket>();
        RegisterForSync<WeaponRequestPacket>();
        RegisterForSync<WeaponResponsePacket>();
        RegisterForSync<SyncResourcePacket>();
        RegisterForSync<SyncPlayerInputPacket>();
        RegisterForSync<SyncAllyPathfinderPacket>();
        RegisterForSync<SyncEnemyPathfinderPacket>();
        RegisterForSync<SyncPositionPacket>();
        RegisterForSync<SyncHpPacket>();

        // Taken apart by the network, which handles what is inside.
        Register<CombinedPacket>((_, _) => { });

        Register<DayNightPacket>(MatchHandlers.DayNight);
        Register<EnemySpawnPacket>(MatchHandlers.EnemySpawn);
        Register<BossSpawnPacket>(MatchHandlers.BossSpawn);
        Register<DeathSpawnPacket>(MatchHandlers.DeathSpawn);
        Register<EnemyMovePacket>(EnemyMoves.Show);
        Register<BoltPacket>(MatchHandlers.Bolt);
        Register<DamageFeedbackPacket>(MatchHandlers.DamageFeedback);
        Register<ResignPacket>(MatchHandlers.Resign);
        Register<VictoryPacket>(MatchHandlers.Victory);

        Register<BuildOrUpgradePacket>(BuildHandlers.BuildOrUpgrade);
        Register<CancelBuildPacket>(BuildHandlers.CancelBuild);
        Register<ConfirmBuildPacket>(BuildHandlers.ConfirmBuild);
        Register<BoostBuildingPacket>(BuildHandlers.BoostBuilding);
        Register<TogglePathPacket>(BuildHandlers.TogglePath);
        Register<PowerUpPacket>(BuildHandlers.PowerUp);

        Register<TeleportPlayerPacket>(PlayerHandlers.Teleport);
        Register<OutfitPacket>(PlayerHandlers.Outfit);
        Register<SelectUnitsPacket>(PlayerHandlers.SelectUnits);
        Register<CommandAddPacket>(PlayerHandlers.CommandAdd);
        Register<CommandPlacePacket>(PlayerHandlers.CommandPlace);
        Register<CommandHoldPositionPacket>(PlayerHandlers.CommandHoldPosition);
        Register<ManualAttackPacket>(PlayerHandlers.ManualAttack);
        Register<LockTargetPacket>(PlayerHandlers.LockTarget);

        Register<LoadoutOpenPacket>(LoadoutHandlers.Open);
        Register<LoadoutSelectionPacket>(LoadoutHandlers.Selection);
        Register<LoadoutWeaponPacket>(LoadoutHandlers.Weapon);
        Register<LoadoutReadyPacket>(LoadoutHandlers.Ready);
        Register<LoadoutClosePacket>(LoadoutHandlers.Close);
        Register<LoadoutStateRequestPacket>(LoadoutHandlers.StateRequest);
        Register<HostUnlocksPacket>(LoadoutHandlers.Unlocks);
    }

    private static void Register<T>(Action<T> handle) where T : BasePacket, new()
    {
        Register<T>((_, packet) => handle(packet));
    }

    private static void Register<T>(Action<CSteamID, T> handle) where T : BasePacket, new()
    {
        Packets.Add(new T().TypeID, (typeof(T), (sender, packet) => handle(sender, (T)packet)));
    }

    // One of the syncs says that it can handle these.
    private static void RegisterForSync<T>() where T : BasePacket, new()
    {
        Packets.Add(new T().TypeID, (typeof(T), null));
    }

    internal static IEnumerable<PacketId> Known => Packets.Keys;
    internal static bool HasHandler(PacketId id) => Packets[id].Handle != null;

    // An approval is all that somebody can say before being let in, and nobody needs it twice.
    public static bool MayBeSentBy(bool admitted, PacketId id) => admitted == (id != PacketId.Approval);

    // Null for a number this version does not know. For every position of every enemy, 20 times a second: Activator
    // remembers the constructors.
    public static BasePacket Create(PacketId id) =>
        Packets.TryGetValue(id, out var known) ? (BasePacket)Activator.CreateInstance(known.Type) : null;

    public static void Handle(CSteamID sender, BasePacket packet)
    {
        if (SyncManager.Handle(sender, packet))
        {
            return;
        }

        if (Packets.TryGetValue(packet.TypeID, out var known) && known.Handle != null)
        {
            known.Handle(sender, packet);
        }
        else
        {
            Plugin.Log.LogWarningFiltered("PacketHandler", $"No handler for packet {packet.TypeID}.");
        }
    }
}
