using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace ThronefallMP.Patches;

// The descriptions of the perks that several kings share (PerkSharePatch) are about one king. With more, they show what each
// king brings. The numbers are right in every language; what the mod adds is in English, like all of its texts.
[HarmonyPatch(typeof(TextTranslator), nameof(TextTranslator.Translate))]
internal static class PerkTextPatch
{
    internal const string PowerTower = "Equippable/Power Tower Description";
    internal const string LeadByExample = "Equippable/Lead by Example Description";
    // The game spells it like this.
    internal const string Ring = "Equippable/Ring of Resurection Description";

    private const string RingRevivesUnits = " and all of your dead units are revived with you.";

    private static void Postfix(string locaKey, ref string __result)
    {
        if (locaKey is not (PowerTower or LeadByExample or Ring))
        {
            return;
        }

        // The players, not their kings: this is also read on the map, before a level.
        var kings = Plugin.Instance.PlayerManager.GetAllPlayers().Count();
        __result = Describe(locaKey, __result, kings, NumberIn(locaKey));
    }

    // What the game has put into the text, like "266%" or "+30%".
    private static string NumberIn(string locaKey)
    {
        var name = locaKey switch
        {
            PowerTower => "PerkManager.PerkManager.powerTower_attackSpeedBonus",
            LeadByExample => "PerkLeadbyExampleData.damageMultiplier",
            _ => null
        };
        var numbers = Traverse.Create(TextTranslator.instance).Field<BalancingParameters>("balancingParameters").Value;
        return name != null && numbers != null && numbers.parameters.TryGetValue(name, out var number) ? number : null;
    }

    public static string Describe(string locaKey, string text, int kings, string number)
    {
        if (kings < 2 || string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (!string.IsNullOrEmpty(number))
        {
            text = text.Replace(number, Share(number, kings));
        }

        return locaKey switch
        {
            PowerTower => text + " If several kings are closest to the same tower, their bonuses add up.",
            LeadByExample => text + " The bonuses of several kings add up.",
            Ring when text.EndsWith(RingRevivesUnits, StringComparison.Ordinal) => text.Substring(0, text.Length - RingRevivesUnits.Length) +
                ". The first king revived this way each night also revives all of your dead units.",
            Ring => text + " With several kings, only the first one revived this way each night brings the units back.",
            _ => text
        };
    }

    private static string Share(string number, int kings)
    {
        return Regex.Replace(number, @"\d+", match =>
        {
            var share = float.Parse(match.Value, CultureInfo.InvariantCulture) / kings;
            return share.ToString(share < 20f ? "0.#" : "0", CultureInfo.InvariantCulture);
        });
    }
}
