using HarmonyLib;
using ThronefallMP.UI;

namespace ThronefallMP.Patches;

// Q and E turn the pages of the title screen, also while a password with those letters was typed on a screen of the mod.
[HarmonyPatch(typeof(CarouselManager), "HandleInput")]
internal static class TitleScreenPatch
{
    private static bool Prefix() => !MenuNavigator.BlocksGameMenus;
}
