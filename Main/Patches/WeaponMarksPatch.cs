using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ThronefallMP.Components;
using UnityEngine;

namespace ThronefallMP.Patches;

// The Shadow Codex and Craaghelm's Stormcoil mark the enemies they hit, and their ability hits everyone marked. The game
// keeps one mark for "the player": a weapon went for enemies that no king had marked yet, and one king's ability took the
// mark off for all of them. The tag on an enemy now stands for the marks of the king who is looking for a target.
internal static class WeaponMarks
{
    // Whom each weapon has marked. These are the weapons' own lists, which the game keeps up to date.
    private static readonly Dictionary<ManualAttack, List<TaggedObject>> Marked = new();
    private static readonly List<TaggedObject> None = new();
    private static readonly List<TaggedObject> Shown = new();

    public static void Remember(ManualAttack weapon, List<TaggedObject> marked)
    {
        if (Marked.ContainsKey(weapon))
        {
            return;
        }

        // Those of the last level.
        foreach (var gone in Marked.Keys.Where(k => k == null).ToList())
        {
            Marked.Remove(gone);
        }

        Marked[weapon] = marked;
    }

    public static void ShowOwn(ManualAttack attack)
    {
        if (Marked.Count == 0)
        {
            return;
        }

        ManualAttack weapon;
        if (attack.TryGetComponent<CurseBlastMA>(out var codex))
        {
            weapon = codex;
        }
        else if (attack.TryGetComponent<ElectricBlastMA>(out var stormcoil))
        {
            weapon = stormcoil;
        }
        else
        {
            return;
        }

        Show(Marked.Values, Marked.TryGetValue(weapon, out var own) ? own : None, SearchTag.Set);
    }

    internal static void Show(
        IEnumerable<List<TaggedObject>> all, List<TaggedObject> own, Action<TaggedObject, bool> setTag)
    {
        // An ability that has just been used has emptied its list, and the game may have taken the tag off before.
        foreach (var enemy in Shown)
        {
            setTag(enemy, false);
        }

        foreach (var marked in all)
        {
            foreach (var enemy in marked)
            {
                setTag(enemy, false);
            }
        }

        foreach (var enemy in own)
        {
            setTag(enemy, true);
        }

        Shown.Clear();
        Shown.AddRange(own);
    }

    // Only the bits that the search looks at. The game's own list of an enemy's tags stays as it is.
    private static class SearchTag
    {
        private const long Mark = 1L << (int)TagManager.ETag.VodooCursed;

        private static readonly AccessTools.FieldRef<TaggedObject, long> Tags =
            AccessTools.FieldRefAccess<TaggedObject, long>("tagBitfield");

        public static readonly Action<TaggedObject, bool> Set = (enemy, marked) =>
        {
            if (marked)
            {
                Tags(enemy) |= Mark;
            }
            else
            {
                Tags(enemy) &= ~Mark;
            }
        };
    }
}

[HarmonyPatch(typeof(ManualAttack), nameof(ManualAttack.FindAttackTarget))]
internal static class MarkedTargetPatch
{
    private static void Prefix(ManualAttack __instance)
    {
        if (Plugin.Instance.Network.Online && __instance.autoAttack)
        {
            WeaponMarks.ShowOwn(__instance);
        }
    }
}

[HarmonyPatch]
internal static class NewMarkPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(CurseBlastMA), nameof(CurseBlastMA.AddCursedHp));
        yield return AccessTools.DeclaredMethod(typeof(ElectricBlastMA), nameof(ElectricBlastMA.AddCursedHp));
    }

    private static void Postfix(
        ManualAttack __instance, List<TaggedObject> ___cursedTags, List<GameObject> ___cursedMarkers)
    {
        WeaponMarks.Remember(__instance, ___cursedTags);

        // The circle tells whom your own ability will hit. Nobody could tell those of two kings apart.
        var pawn = __instance.GetComponentInParent<PlayerNetworkData>(true);
        if (pawn == null || pawn.IsLocal || ___cursedMarkers.Count == 0)
        {
            return;
        }

        // The newest one; those before it were hidden when they were added.
        var marker = ___cursedMarkers[___cursedMarkers.Count - 1];
        if (marker != null)
        {
            marker.SetActive(false);
        }
    }
}
