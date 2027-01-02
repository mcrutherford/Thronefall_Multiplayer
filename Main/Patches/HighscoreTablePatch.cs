using HarmonyLib;
using ThronefallMP.Network;
using TMPro;
using UnityEngine;

namespace ThronefallMP.Patches;

// The game's leaderboard, showing the groups' scores while online. The game fills it in as usual and looks for the player's
// own name to find the own row; a group's row has several names.
[HarmonyPatch]
internal static class HighscoreTablePatch
{
    // A name's box is higher than its row. Two lines have to fit into the row.
    private static readonly Vector4 RowMargin = new(0, 21, 0, 0);
    private static bool _fitted;

    private const string Coop = "<size=20><style=Subheader>Co-op</style></size>";

    [HarmonyPatch(typeof(HighscoreTable), nameof(HighscoreTable.UpdateLevelTitle))]
    [HarmonyPostfix]
    private static void Title(HighscoreTable __instance)
    {
        if (!Plugin.Instance.Network.Online || HighscoreTable.ETERNAL_TRIALS)
        {
            return;
        }

        // Without a level the title stays as it was.
        var title = __instance.levelTitle;
        if (!title.text.EndsWith(Coop))
        {
            title.text += (title.text.Contains("<style=Subheader>") ? " - " : "\n") + Coop;
        }
    }

    [HarmonyPatch(typeof(HighscoreTable), "RefreshUI")]
    [HarmonyPostfix]
    private static void Rows(HighscoreTable __instance)
    {
        var group = CoopScores.Showing;
        if (!group && !_fitted)
        {
            return;
        }

        _fitted = group;
        foreach (var row in __instance.scoreTagParent.GetComponentsInChildren<ScoreTag>(true))
        {
            row.username.margin = group ? RowMargin : Vector4.zero;
            row.username.overflowMode = group ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
            if (group)
            {
                row.highlight.SetActive(CoopScores.IsOwn(row.username.text));
            }
        }

        if (group)
        {
            __instance.noScore.SetActive(CoopScores.OwnRank() == 0);
            // A group with a friend in it is on the list already.
            __instance.noFriends.SetActive(false);
        }
    }

    [HarmonyPatch(typeof(HighscorePreviewUI), nameof(HighscorePreviewUI.RefreshUI))]
    [HarmonyPostfix]
    private static void Rank(HighscorePreviewUI __instance)
    {
        var rank = CoopScores.Showing ? CoopScores.OwnRank() : 0;
        if (rank > 0)
        {
            __instance.friendsRank.text = TextTranslator.Translate("Menu/Friends Rank") + ": <style=Body Light>#" + rank;
        }
    }
}
