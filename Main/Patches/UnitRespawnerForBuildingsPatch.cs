namespace ThronefallMP.Patches;

public class UnitRespawnerForBuildingsPatch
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

        var result = original(self);
        Plugin.Log.LogInfo($"[UnitDiag] respawn {self.name}: unit {result}");
        return result;
    }
}