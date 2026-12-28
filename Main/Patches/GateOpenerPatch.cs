using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class GateOpenerPatch
{
    public static void Apply()
    {
        On.GateOpener.Update += Update;
    }

    private static void Update(On.GateOpener.orig_Update original, GateOpener self)
    {
        if (!TagManager.instance)
        {
            return;
        }

        var tm = TagManager.instance;

        // The game's own Update, with the players of the mod and only those units it can handle: siege weapons and destroyed
        // units have no movement, which it does not check.
        var safeUnits = MovingUnits(tm);
        Traverse.Create(self).Field<IReadOnlyList<TaggedObject>>("players").Value = tm.Players;
        Traverse.Create(self).Field<IReadOnlyList<TaggedObject>>("playerUnits").Value = safeUnits;

        var bufferedPlayerUnits = Traverse.Create(tm).Field<List<TaggedObject>>("bufferedPlayerUnits");
        var savedBuffer = bufferedPlayerUnits.Value;
        bufferedPlayerUnits.Value = safeUnits;
        try
        {
            original(self);
        }
        catch (System.Exception e)
        {
            // Still throws with the lists sanitized — most likely the door transform refs dying when
            // the gate's wall is upgraded (mesh swap). Log the gate's state once instead of flooding;
            // the gate simply doesn't animate while broken.
            if (_loggedGates.Add(self.GetInstanceID()))
            {
                var t = Traverse.Create(self);
                var doorL = t.Field<UnityEngine.Transform>("doorL").Value;
                var doorR = t.Field<UnityEngine.Transform>("doorR").Value;
                Plugin.Log.LogWarning(
                    $"{e.GetType().Name} in gate '{self.gameObject.name}' " +
                    $"mode={t.Field("mode").GetValue()} open={t.Field("open").GetValue()} " +
                    $"doorL={(doorL != null ? "ok" : "null/destroyed")} " +
                    $"doorR={(doorR != null ? "ok" : "null/destroyed")} " +
                    $"players={(tm.Players != null ? tm.Players.Count : -1)} units={safeUnits.Count}: {e.Message}");
            }
        }
        finally
        {
            bufferedPlayerUnits.Value = savedBuffer;
        }
    }

    private static readonly HashSet<int> _loggedGates = new();
    private static readonly List<TaggedObject> _movingUnits = new();
    private static int _movingUnitsFrom = -1;

    // Once for all gates of a frame.
    private static List<TaggedObject> MovingUnits(TagManager tags)
    {
        if (_movingUnitsFrom == Time.frameCount)
        {
            return _movingUnits;
        }

        _movingUnitsFrom = Time.frameCount;
        _movingUnits.Clear();
        foreach (var unit in tags.PlayerUnits)
        {
            if (unit != null && unit.TryGetComponent<PathfindMovementPlayerunit>(out _))
            {
                _movingUnits.Add(unit);
            }
        }

        return _movingUnits;
    }
}
