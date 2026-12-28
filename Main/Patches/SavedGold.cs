using System.Linq;
using UnityEngine;

namespace ThronefallMP.Patches;

// The gold and the energy cores in a run's file. Our own entries sit with the EnemySpawner. The game reads its entries from
// the player, and they are kept as well, so that a run played alone goes on without the mod.
internal static class SavedGold
{
    // The last one of each: what the game's entry was when we saved.
    private static readonly (string Ours, string Games, string GamesThen) Gold =
        ("mpSharedBalance", "balance", "mpGameBalance");
    private static readonly (string Ours, string Games, string GamesThen) Cores =
        ("mpSharedEnergyCores", "energyCoreBalance", "mpGameEnergyCores");

    public static void Save(EnemySpawner spawner, string guid, int gold, int cores)
    {
        var player = PlayerEntry(spawner);
        Save(Gold, guid, player, gold);
        Save(Cores, guid, player, cores);
    }

    // Null when the run has none.
    public static (int? gold, int? cores) Load(EnemySpawner spawner, string guid)
    {
        var player = PlayerEntry(spawner);
        return (Load(Gold, guid, player), Load(Cores, guid, player));
    }

    // Whoever saved last counts. Without the mod only the game's entry changes, and versions up to 1.3.9.12 only changed ours.
    internal static int? Last(int? ours, int? games, int? gamesThen)
    {
        var savedWithoutUs = gamesThen != null && games != null && games != gamesThen;
        return savedWithoutUs ? games : ours ?? games;
    }

    private static void Save((string Ours, string Games, string GamesThen) entry, string guid, string player, int value)
    {
        MatchSaveLoadHandler.SaveValue(guid, entry.Ours, value);
        if (player != null)
        {
            MatchSaveLoadHandler.SaveValue(player, entry.Games, value);
            MatchSaveLoadHandler.SaveValue(guid, entry.GamesThen, value);
        }
    }

    private static int? Load((string Ours, string Games, string GamesThen) entry, string guid, string player) =>
        Last(Value(guid, entry.Ours), Value(player, entry.Games), Value(guid, entry.GamesThen));

    private static int? Value(string guid, string name)
    {
        var value = 0;
        return guid != null && MatchSaveLoadHandler.TryLoadValue(guid, name, ref value) ? value : null;
    }

    // What the player is called in a save, which differs from level to level. The pawns have it from the level's own player.
    // A save is loaded before those are made: the prefab of the last level is still there then, outside of this one.
    private static string PlayerEntry(EnemySpawner spawner)
    {
        var player = Object.FindObjectsOfType<PlayerInteraction>(true)
            .FirstOrDefault(p => p.gameObject.scene == spawner.gameObject.scene);
        return player != null && player.TryGetComponent<SaveLoadEntity>(out var entity) ? entity.GUID : null;
    }
}
