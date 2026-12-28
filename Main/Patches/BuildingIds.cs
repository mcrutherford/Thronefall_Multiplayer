using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// Numbers the build slots, the buildings and the units of a level, the same way on every machine.
internal static class BuildingIds
{
    private static readonly List<BuildSlot> Roots = new();

    // Nearly every level has one building that all others hang on. In Frostsee's Great Wall the houses stand alone.
    public static void AddRoot(BuildSlot root)
    {
        Roots.RemoveAll(r => r == null);
        Roots.Add(root);
        if (Roots.Count == 1)
        {
            Plugin.Instance.StartCoroutine(ProcessBuildings());
        }
    }

    private static IEnumerator ProcessBuildings()
    {
        yield return new WaitForEndOfFrame();
        var slots = new List<BuildSlot>(Roots);
        Roots.Clear();
        slots.RemoveAll(r => r == null);
        if (slots.Count == 0)
        {
            yield break;
        }

        Identifier.Clear(IdentifierType.BuildSlot);
        Identifier.Clear(IdentifierType.Building);
        Identifier.Clear(IdentifierType.Ally);
        
        Plugin.Log.LogInfo("Processing buildings");
        // In the order in which they hang on each other, which is the same on every machine. The place in the hierarchy is not
        // enough: Craaghelm nests slots in groups.
        var visited = new HashSet<BuildSlot>();
        ushort nextId = 0;
        // Several Craaghelm slots share respawners in their subtree; number each respawner's units once.
        var processedRespawners = new HashSet<UnitRespawnerForBuildings>();
        ushort nextAllyId = 0;
        while (slots.Count > 0)
        {
            var current = slots[0];
            slots.RemoveAt(0);
            if (!visited.Add(current))
            {
                continue;
            }
            slots.AddRange(current.IsRootOf);
            var buildingId = nextId++;
            AssignId(current, buildingId);
            foreach (var respawn in current.GetComponentsInChildren<UnitRespawnerForBuildings>(true))
            {
                if (processedRespawners.Add(respawn))
                {
                    ProcessUnits(respawn, ref nextAllyId);
                }
            }
        }

        ForgetDestroyedPlayers();
    }

    // A pawn that is destroyed while switched off never leaves this list, and the gates of the next level fail over it.
    private static void ForgetDestroyedPlayers()
    {
        if (TagManager.instance != null)
        {
            Traverse.Create(TagManager.instance).Field<List<TaggedObject>>("bufferedPlayers").Value?.RemoveAll(o => o == null);
        }
    }

    private static void AssignId(BuildSlot self, ushort id)
    {
        self.gameObject.AddComponent<Identifier>().SetIdentity(IdentifierType.BuildSlot, id);
        // The slot's own building. The first one found below the slot can belong to a nested slot or be a unit, and a new wall
        // then got the health of another building.
        var building = Traverse.Create(self).Field<Hp>("hpParent").Value ?? self.GetComponentInChildren<Hp>(true);
        if (building == null)
        {
            return;
        }

        if (building.GetComponents<Identifier>().Any(i => i.Type == IdentifierType.Building))
        {
            Plugin.Log.LogWarning($"'{building.name}' belongs to more than one build slot, '{self.name}' ({id}) is the second");
            return;
        }

        building.gameObject.AddComponent<Identifier>().SetIdentity(IdentifierType.Building, id);
    }

    private static void ProcessUnits(UnitRespawnerForBuildings respawn, ref ushort nextAllyId)
    {
        for (var i = 0; i < respawn.transform.childCount; ++i)
        {
            var unit = respawn.transform.GetChild(i);
            var identifier = unit.gameObject.AddComponent<Identifier>();
            identifier.SetIdentity(IdentifierType.Ally, nextAllyId++);
        }
    }
}
