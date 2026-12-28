using System;
using System.Collections;
using System.Collections.Generic;
using ThronefallMP.Patches;
using UnityEngine;

namespace ThronefallMP.Network;

// Holds messages about a level that is still loading on this machine. The host can build and call the night as soon as
// its own level is up; on a slower machine there was nothing to apply that to yet, and it was lost for the whole level.
public static class LevelLoadQueue
{
    private static readonly List<(string Level, Action Apply)> Waiting = new();
    private static bool _ready = true;

    // Returns true if the action was kept for later.
    public static bool Defer(string what, Action apply)
    {
        var pending = SceneTransitionManagerPatch.PendingLevel;
        if (_ready && pending == null)
        {
            return false;
        }

        var level = pending ?? SceneTransitionManagerPatch.CurrentScene;
        Plugin.Log.LogInfo($"LevelLoadQueue> {what} waits for '{level}' to load");
        Waiting.Add((level, apply));
        return true;
    }

    public static void Forget()
    {
        Waiting.Clear();
    }

    public static void LevelLoading()
    {
        _ready = false;
    }

    // Called once the buildings have their ids, and for a level without any shortly after it was loaded.
    public static void LevelReady()
    {
        if (_ready)
        {
            return;
        }

        _ready = true;
        var pending = SceneTransitionManagerPatch.PendingLevel;
        if (pending != null)
        {
            // This level is about to be left again.
            Waiting.RemoveAll(w => w.Level != pending);
            return;
        }

        Apply();
    }

    public static void Apply()
    {
        var actions = Waiting.FindAll(w => w.Level == SceneTransitionManagerPatch.CurrentScene);
        Waiting.Clear();
        foreach (var (level, apply) in actions)
        {
            try
            {
                Plugin.Log.LogInfo($"LevelLoadQueue> '{level}' is ready, applying");
                apply();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"LevelLoadQueue> {e}");
            }
        }
    }

    public static IEnumerator ReadyAfterLoad()
    {
        yield return null;
        yield return null;
        yield return new WaitForEndOfFrame();
        LevelReady();
    }
}
