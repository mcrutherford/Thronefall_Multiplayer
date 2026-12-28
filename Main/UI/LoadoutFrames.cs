using System.Collections.Generic;
using HarmonyLib;
using ThronefallMP.Network;
using ThronefallMP.Patches;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThronefallMP.UI;

// Resolves the frames that make up the pre-level loadout popup: the level-select frame (level info +
// continue/new-run buttons) and the overworld loadout grid frame(s) (weapon/perk/mutator picker, owned
// by LoadoutUIHelper). LevelSelectManager.PreLevelMenuIsOpen is dead in the current game build (nothing
// ever writes openedLevel), so popup state is derived from UIFrameManager.ActiveFrame instead.
public static class LoadoutFrames
{
    private static bool _resolved;
    private static UIFrame _levelSelect;
    private static UIFrame _leaderboard;
    private static UIFrame _bonusSelect;
    private static readonly List<LoadoutUIHelper> _loadoutHelpers = new();

    static LoadoutFrames()
    {
        SceneManager.sceneLoaded += (_, _) => Invalidate();
    }

    public static void Invalidate()
    {
        _resolved = false;
        _levelSelect = null;
        _leaderboard = null;
        _bonusSelect = null;
        _loadoutHelpers.Clear();
    }

    private static void Resolve()
    {
        if (_resolved || UIFrameManager.instance == null)
        {
            return;
        }

        _levelSelect = Traverse.Create(UIFrameManager.instance).Field<UIFrame>("levelSelectFrame").Value;
        _bonusSelect = Traverse.Create(UIFrameManager.instance).Field<UIFrame>("bonusLevelSelectFrame").Value;
        foreach (var frame in Object.FindObjectsOfType<UIFrame>(true))
        {
            if (frame.name == "Leaderboard Frame")
            {
                _leaderboard = frame;
            }
        }

        foreach (var helper in Object.FindObjectsOfType<LoadoutUIHelper>(true))
        {
            if (!helper.inMatch && helper.frame != null)
            {
                _loadoutHelpers.Add(helper);
            }
        }

        _resolved = true;
    }

    public static bool IsPopupFrame(UIFrame frame)
    {
        if (frame == null)
        {
            return false;
        }

        Resolve();
        if (frame == _levelSelect || frame == _leaderboard)
        {
            // The leaderboard opens on top of the level-select frame. Looking at it is not closing the popup.
            return true;
        }

        foreach (var helper in _loadoutHelpers)
        {
            if (helper != null && helper.frame == frame)
            {
                return true;
            }
        }

        return false;
    }

    // The frame with the Continue button.
    public static bool IsLevelSelectFrame(UIFrame frame)
    {
        Resolve();
        return frame != null && frame == _levelSelect;
    }

    // Shows a changed loadout in an open grid. OnShow destroys and recreates the buttons, which the vanilla open path
    // follows with RefetchManagedElements and a selection: the mouse only sees registered buttons, and a controller moves
    // from the selected one, so without it a controller could not reach any button until the grid was opened again.
    public static void RebuildGrid(LoadoutUIHelper helper)
    {
        var frame = helper.frame;
        var selected = frame.CurrentSelection is TFUIEquippable button ? button.Data : null;
        helper.OnShow();
        frame.RefetchManagedElements();
        if (selected == null)
        {
            return;
        }

        var fields = Traverse.Create(helper);
        foreach (var name in new[] { "weapons", "perks", "mutators" })
        {
            foreach (var element in fields.Field<List<TFUIEquippable>>(name).Value)
            {
                if (element.Data == selected)
                {
                    frame.Select(element);
                    return;
                }
            }
        }
    }

    // The host's save for the opened level came in after the popup opened: offer Continue or a new run accordingly.
    public static void HostSaveArrived(string map, bool hasSave)
    {
        var info = LevelInteractor.lastActiveLevelInfo;
        if (!PopupOpen || info == null || info.sceneName != map)
        {
            return;
        }

        var ui = UIFrameManager.instance;
        if (IsLevelSelectFrame(ui.ActiveFrame))
        {
            var frame = ui.ActiveFrame;
            frame.GetComponent<LevelSelectUIFrameHelper>().OnShow();
            frame.Select(frame.firstSelected);
        }
        else if (hasSave && !info.ignoreSaves && LoadoutState.OpenedLocally && HelperFor(ui.ActiveFrame) != null)
        {
            // Already past the question whether to continue the run; go back to it. The frame selects the button that was
            // pressed last, which is hidden now.
            ui.CloseActiveFrame();
            if (IsLevelSelectFrame(ui.ActiveFrame))
            {
                ui.ActiveFrame.Select(ui.ActiveFrame.firstSelected);
            }
        }
    }

    // The overworld loadout grid helper whose frame is currently shown, or null.
    public static LoadoutUIHelper HelperFor(UIFrame frame)
    {
        if (frame == null)
        {
            return null;
        }

        Resolve();
        foreach (var helper in _loadoutHelpers)
        {
            if (helper != null && helper.frame == frame)
            {
                return helper;
            }
        }

        return null;
    }

    // The first overworld grid frame — where weapon picks happen and the status strip lives.
    public static UIFrame PrimaryGridFrame
    {
        get
        {
            Resolve();
            foreach (var helper in _loadoutHelpers)
            {
                if (helper != null && helper.frame != null)
                {
                    return helper.frame;
                }
            }

            return _levelSelect;
        }
    }

    // The Classic campaign grid frame, or null if it is not resolved yet.
    public static UIFrame GridFrame
    {
        get
        {
            Resolve();
            foreach (var helper in _loadoutHelpers)
            {
                if (helper != null && helper.frame != null && helper.mode == LocalGamestate.GameMode.Classic)
                {
                    return helper.frame;
                }
            }

            return null;
        }
    }

    public static bool PopupOpen =>
        SceneTransitionManagerPatch.InLevelSelect &&
        UIFrameManager.instance != null &&
        IsPopupFrame(UIFrameManager.instance.ActiveFrame);

    // Diagnostic snapshot used by LoadoutWatcher heartbeat logging.
    public static string DebugState()
    {
        Resolve();
        var active = UIFrameManager.instance != null ? UIFrameManager.instance.ActiveFrame : null;
        var sb = new System.Text.StringBuilder();
        sb.Append($"resolved={_resolved} levelSelect={(_levelSelect != null ? _levelSelect.name : "null")} ");
        sb.Append($"helpers={_loadoutHelpers.Count} activeFrame={(active != null ? active.name : "null")}");
        return sb.ToString();
    }

    // Locks in the loadout of an active grid frame so a following CloseAllFrames (which deactivates it without
    // re-showing the level-select frame, whose OnShow would reload the save's loadout) keeps the selection.
    public static void LockInActiveGrid()
    {
        // Also the one inside a level (Start Over), which HelperFor does not know.
        var frame = UIFrameManager.instance != null ? UIFrameManager.instance.ActiveFrame : null;
        var cancel = frame != null ? frame.GetComponentInChildren<ResetLoadoutOnCancel>(true) : null;
        if (cancel != null)
        {
            cancel.LockInLoadout();
        }
    }

    // Closing can pop the grid back to the level-select frame rather than fully exiting, so close until
    // no popup-family frame is active (bounded — the family is at most a few frames deep).
    public static void CloseAllPopupFrames()
    {
        var ui = UIFrameManager.instance;
        if (ui == null || !IsPopupFrame(ui.ActiveFrame))
        {
            return;
        }

        // On the way out the level-select frame opens once more, which loads the level's saved run and the weapon this
        // machine's player used in it.
        var weapon = Equip.LocalWeapon;
        for (var i = 0; i < 4 && IsPopupFrame(ui.ActiveFrame); ++i)
        {
            var helper = HelperFor(ui.ActiveFrame);
            if (helper != null)
            {
                // Closing the grid frame fires ResetLoadoutOnCancel.OnDeactivate, which reverts
                // CurrentlyEquipped to its on-open snapshot unless the loadout was locked in. A
                // programmatic (remote/level-start) close must keep the synced selection.
                var cancel = helper.GetComponentInChildren<ResetLoadoutOnCancel>(true);
                if (cancel != null)
                {
                    cancel.LockInLoadout();
                }
            }

            ui.CloseActiveFrame();
        }

        Equip.LocalWeapon = weapon;
    }

    // A bonus level opened by somebody else came with its mode picker underneath; it goes away with the popup.
    public static void CloseModePicker()
    {
        var ui = UIFrameManager.instance;
        Resolve();
        if (ui != null && ui.ActiveFrame != null && ui.ActiveFrame == _bonusSelect)
        {
            ui.CloseActiveFrame();
        }
    }
}
