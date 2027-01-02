using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Network;
using TMPro;
using UnityEngine;

namespace ThronefallMP.Patches;

// The game's leaderboard, showing groups and people who played alone in one list while online. The game's own list stays
// empty then: it has one name per row, and looks for the player's own to find the own row.
[HarmonyPatch]
internal static class HighscoreTablePatch
{
    // A name's box is higher than its row. Two lines of names have to fit into the row.
    private static readonly Vector4 GroupMargin = new(0, 21, 0, 0);
    private static bool _fitted;

    private const string Coop = "<size=20><style=Subheader>with co-op</style></size>";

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
        var tags = __instance.scoreTagParent.GetComponentsInChildren<ScoreTag>(true);
        var lines = group ? CoopScores.Lines(tags.Length) : new List<CoopScores.Line>();
        for (var i = 0; i < tags.Length; ++i)
        {
            var several = i < lines.Count && lines[i].Group;
            tags[i].username.margin = several ? GroupMargin : Vector4.zero;
            tags[i].username.overflowMode = several ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
            if (i < lines.Count)
            {
                tags[i].gameObject.SetActive(true);
                tags[i].SetNameAndScore(lines[i].Names, lines[i].Score, lines[i].Place, lines[i].Own);
            }
        }

        if (group)
        {
            __instance.noScore.SetActive(!lines.Any(line => line.Own));
            __instance.noFriends.SetActive(lines.All(line => line.Own && !line.Group));
        }
    }

    [HarmonyPatch(typeof(HighscorePreviewUI), nameof(HighscorePreviewUI.RefreshUI))]
    [HarmonyPostfix]
    private static void Rank(HighscorePreviewUI __instance)
    {
        var rank = CoopScores.Showing ? CoopScores.Place() : 0;
        if (rank > 0)
        {
            __instance.friendsRank.text = TextTranslator.Translate("Menu/Friends Rank") + ": <style=Body Light>#" + rank;
        }
    }
}
