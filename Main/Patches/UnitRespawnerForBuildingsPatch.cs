namespace ThronefallMP.Patches;

public static class UnitRespawnerForBuildingsPatch
{
    public static void Apply()
    {
        On.UnitRespawnerForBuildings.RespawnAKnockedOutUnit += RespawnAKnockedOutUnit;
    }

    private static int RespawnAKnockedOutUnit(On.UnitRespawnerForBuildings.orig_RespawnAKnockedOutUnit original, UnitRespawnerForBuildings self)
    {
        if (!Plugin.Instance.Network.Server)
        {
            // "No unit revived". 0 means the first unit, which Craaghelm's barracks then counted as alive again.
            return -1;
        }

        return original(self);
    }
}
