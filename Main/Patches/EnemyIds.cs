using System.Collections.Generic;
using System.Linq;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// The numbers of the enemies. The host hands them out, for waves, bosses and what dying enemies leave behind alike, and
// sends them along; without one an enemy exists on its own machine only.
internal static class EnemyIds
{
    private static ushort _next;

    // At dawn, once the last night's enemies are gone.
    public static void StartAgain()
    {
        Identifier.Clear(IdentifierType.Enemy);
        _next = 0;
    }

    public static ushort Reserve()
    {
        return _next++;
    }

    // Reserves count consecutive ids and returns the first.
    public static ushort Reserve(int count)
    {
        var first = Reserve();
        for (var i = 1; i < count; ++i)
        {
            Reserve();
        }

        return first;
    }

    // A spawn whose root is a container rather than an enemy (Freifort MM1's reverse siege: each night activates an
    // "Enemy Base" holding archers and towers; the riders that jump off Craaghelm's Oliphaunts). Every enemy in it needs
    // its own id, or only the host's copies count: kills by other players never reached the host.
    private static List<GameObject> Members(GameObject root)
    {
        if (root.GetComponent<Hp>() != null)
        {
            return new List<GameObject>();
        }

        // Some have two TaggedObjects.
        return root.GetComponentsInChildren<Hp>(true).Select(hp => hp.gameObject)
            .Where(e => e.GetComponents<TaggedObject>().Any(t => t.Tags.Contains(TagManager.ETag.EnemyOwned))).ToList();
    }

    public static bool HasMembers(GameObject root) => Members(root).Count > 0;

    public static int CountFor(Spawn self)
    {
        return self.enemyPrefab.scene.isLoaded ? CountFor(self.enemyPrefab) : 1;
    }

    public static int CountFor(GameObject enemy)
    {
        return Mathf.Max(1, Members(enemy).Count);
    }

    // The host reserved CountFor ids. The order in the hierarchy is the same on every peer.
    public static void Give(GameObject spawned, ushort first)
    {
        var members = Members(spawned);
        if (members.Count == 0)
        {
            GiveOne(spawned, first);
            return;
        }

        for (var i = 0; i < members.Count; ++i)
        {
            GiveOne(members[i], (ushort)(first + i));
        }

        Plugin.Log.LogInfo($"'{spawned.name}' has {members.Count} enemies, ids {first}..{first + members.Count - 1}");
    }

    private static void GiveOne(GameObject enemy, ushort id)
    {
        if (!enemy.TryGetComponent<Identifier>(out _))
        {
            enemy.AddComponent<Identifier>().SetIdentity(IdentifierType.Enemy, id);
        }
    }
}
