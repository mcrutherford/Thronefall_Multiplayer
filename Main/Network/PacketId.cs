namespace ThronefallMP.Network;

// The number is what is sent. Players with different versions still have to understand the first three, so new packets go
// to the end and nothing is ever taken out.
public enum PacketId
{
    Approval,
    Disconnect,
    PeerSync,
    
    SyncPing,
    SyncPong,
    SyncPingInfo,
    SyncLevelData,
    SyncResource,
    // Not used any more.
    SyncPlayer,
    SyncPlayerInput,
    SyncAllyPathfinder,
    SyncEnemyPathfinder,
    SyncPosition,
    SyncHp,
    
    Combined,
    DayNight,
    EnemySpawn,
    DamageFeedback,
    RequestLevel,
    RestartLevel,
    Resign,
    TeleportPlayer,
    WeaponRequest,
    WeaponResponse,
    
    BuildOrUpgrade,
    CancelBuild,
    CommandAdd,
    CommandHoldPosition,
    CommandPlace,
    ConfirmBuild,
    ManualAttack,
    Victory,
    LockTarget,
    BossSpawn,
    LoadoutOpen,
    LoadoutSelection,
    LoadoutWeapon,
    LoadoutClose,
    LoadoutStateRequest,
    HostUnlocks,
    BoostBuilding,
    DeathSpawn,
    TogglePath,
    LoadoutReady,
    Outfit,
    PowerUp,
    Bolt,
    EnemyMove,
}
