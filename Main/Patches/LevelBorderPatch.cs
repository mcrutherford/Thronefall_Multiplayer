using HarmonyLib;
using UnityEngine;

namespace ThronefallMP.Patches;

public class LevelBorderPatch
{
    public static void Apply()
    {
        On.LevelBorder.Start += Start;
        On.LevelBorder.Update += Update;
    }

    private static void Start(On.LevelBorder.orig_Start original, LevelBorder self)
    {
        var defaultColor = Traverse.Create(self).Field<Color>("defaultColor");
        var fadeOutColor = Traverse.Create(self).Field<Color>("fadeOutColor");
        defaultColor.Value = self.line.Color;
        fadeOutColor.Value = defaultColor.Value with { a = 0f };
        if (!self.arrayMode)
        {
            self.line.Color = fadeOutColor.Value;
            return;
        }

        foreach (var line in self.lineArray)
        {
            line.Color = fadeOutColor.Value;
        }
    }

    // Vanilla measures the distance to the first player it finds; the border should react to our own.
    private static void Update(On.LevelBorder.orig_Update original, LevelBorder self)
    {
        var data = Plugin.Instance.PlayerManager.LocalPlayer?.Data;
        if (data == null)
        {
            return;
        }

        Traverse.Create(self).Field<Transform>("target").Value = data.transform;
        original(self);
    }
}
