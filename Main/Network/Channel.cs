namespace ThronefallMP.Network;

// What a packet has to wait for: within a channel they arrive in the order they were sent.
public enum Channel
{
    NetworkManagement,
    Player,
    SyncPlayer,
    SyncUnit,
    SyncPositions,
    Resources,
    Game,
}

// Messages that are not packets: they are read before joining, by other versions, or are much larger.
internal static class RawChannel
{
    public const int UpdateRequest = 90;
    public const int Update = 91;
    public const int Partners = 92;
    public const int Saves = 93;
    public const int Progress = 94;
}
