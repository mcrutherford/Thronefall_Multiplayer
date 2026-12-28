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
    private class Entry
    {
        public string Level;
        public Action Apply;
        // The host has saved since, so its save has this already.
        public bool Saved;
    }

    private static readonly List<Entry> Waiting = new();
    private static bool _ready = true;

    // False from the moment this machine starts to leave a level until the next one can be played.
    public static bool Ready => _ready && SceneTransitionManagerPatch.PendingLevel == null;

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
        Waiting.Add(new Entry { Level = level, Apply = apply });
        return true;
    }

    public static void SaveArrived(string level)
    {
        foreach (var entry in Waiting)
        {
            entry.Saved |= entry.Level == level;
        }
    }

    // The level starts from the newest save that has arrived.
    public static void SaveLoaded(string level)
    {
        Waiting.RemoveAll(w => w.Saved && w.Level == level);
    }

    // The host starts the level from scratch: nothing from before counts.
    public static void Forget(string level)
    {
        Waiting.RemoveAll(w => w.Level == level);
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
        foreach (var entry in actions)
        {
            try
            {
                Plugin.Log.LogInfo($"LevelLoadQueue> '{entry.Level}' is ready, applying");
                entry.Apply();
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
