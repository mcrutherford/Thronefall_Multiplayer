using ThronefallMP.UI;
using UnityEngine;

namespace ThronefallMP.Patches;

public class UIFramePatch
{
    private const float ShortestPause = 0.4f;
    private const float LongestPause = 3f;

    public static int DisableGameUIInputCount = 0;

    private static float _pausedAt = float.MinValue;
    private static bool _paused;

    private static bool TakesInput => DisableGameUIInputCount == 0 && !MenuNavigator.BlocksGameMenus && !Paused;

    // For a frame that another player has opened: what is pressed or held at that moment was meant for the map.
    public static void PauseUntilReleased()
    {
        _pausedAt = Time.unscaledTime;
        _paused = true;
    }

    public static bool Paused
    {
        get
        {
            var elapsed = Time.unscaledTime - _pausedAt;
            _paused = _paused && elapsed < LongestPause && (elapsed < ShortestPause || MenuNavigator.AnyMenuInputHeld());
            return _paused;
        }
    }

    public static void Apply()
    {
        On.UIFrame.HandleButtonNavigation += HandleButtonNavigation;
        On.UIFrame.HandleMouseNavigation += HandleMouseNavigation;
    }

    private static void HandleButtonNavigation(On.UIFrame.orig_HandleButtonNavigation original, UIFrame self)
    {
        if (TakesInput)
        {
            original(self);
        }
    }

    private static void HandleMouseNavigation(On.UIFrame.orig_HandleMouseNavigation original, UIFrame self)
    {
        if (TakesInput)
        {
            original(self);
        }
    }
}
