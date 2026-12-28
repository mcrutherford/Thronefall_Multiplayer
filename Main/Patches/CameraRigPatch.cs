using HarmonyLib;
using ThronefallMP.UI;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class CameraRigPatch
{
    public static void Apply()
    {
        On.CameraRig.Update += Update;
    }

    private static void Update(On.CameraRig.orig_Update original, CameraRig self)
    {
        var cameraTarget = Traverse.Create(self).Field<Transform>("cameraTarget");
        var localData = Plugin.Instance.PlayerManager.LocalPlayer?.Data;
        if (localData != null)
        {
            cameraTarget.Value = localData.transform;
            original(self);
        }
    }
}

// The zoom key is a letter.
[HarmonyPatch(typeof(CameraRig), "UpdateZoom")]
internal static class CameraZoomPatch
{
    private static bool Prefix() => !MenuNavigator.ChatKeepsKeyboard;
}
