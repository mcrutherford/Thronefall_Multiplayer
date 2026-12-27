using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

// The endless challenge generates its waves from a random seed when the level starts, and every machine rolled its own.
// The host's spawn messages point into the wave list, so clients spawned different enemies than the host. The host
// now picks the seed and sends it along with the level.
[HarmonyPatch(typeof(EndlessModeWaveGen), nameof(EndlessModeWaveGen.GenerateWaves))]
internal static class EndlessWavesPatch
{
    public static int Seed;

    public static void PickSeed()
    {
        Seed = Random.Range(-1000000, 1000000);
    }

    public static bool IsEndless(EnemySpawner spawner)
    {
        return spawner.endlessModeWaveGeneratorScript != null && Traverse.Create(spawner).Field<bool>("endlessMode").Value;
    }

    private static void Prefix(ref int _seed)
    {
        var spawner = EnemySpawner.instance;
        if (!Plugin.Instance.Network.Online || spawner == null || !IsEndless(spawner))
        {
            return;
        }

        // A continued run keeps the seed from the save, which clients get from the host.
        var fields = Traverse.Create(spawner);
        if (!MatchSaveLoadHandler.OverwriteCurrentSave && fields.Field<bool>("endlessSeedLoadedFromSave").Value)
        {
            return;
        }

        _seed = Seed;
        fields.Field<int>("endlessSeed").Value = Seed;
    }
}
