using HarmonyLib;

namespace ThronefallMP.Patches;

// Craaghelm's Challenge of the Thistle takes a part of the damage that kings deal off their own health. It hears of the
// damage from the weapon, and the game has one of each kind for everybody: with the same weapon in two hands, the hit of
// either king hurt both. So remember whose hit it is, and let kings pay for their own only.
internal static class WeaponHit
{
    private static TaggedObject _by;

    // Returns what End has to put back. Hits come nested: one can kill an enemy that explodes. And some name nobody, like
    // those on marked enemies; they belong to the hit or the ability that set them off.
    //
    // No comparison here asks Unity: the arrow of a player who has just left is still not anybody else's.
    public static TaggedObject Begin(TaggedObject attacker)
    {
        var before = _by;
        if (attacker is not null)
        {
            _by = attacker;
        }

        return before;
    }

    public static void End(TaggedObject before) => _by = before;

    public static bool IsByAnother(TaggedObject king) =>
        _by is not null && king is not null && !ReferenceEquals(_by, king);
}

[HarmonyPatch(typeof(Weapon), nameof(Weapon.DealDamage))]
internal static class WeaponHitPatch
{
    private static void Prefix(TaggedObject _attacker, out TaggedObject __state) => __state = WeaponHit.Begin(_attacker);

    private static void Finalizer(TaggedObject __state) => WeaponHit.End(__state);
}

// The Stormcoil's ability does not say who used it.
[HarmonyPatch(typeof(ElectricBlastMA), nameof(ElectricBlastMA.Attack))]
internal static class ElectricBlastHitPatch
{
    private static void Prefix(TaggedObject ___myTaggedObj, out TaggedObject __state) =>
        __state = WeaponHit.Begin(___myTaggedObj);

    private static void Finalizer(TaggedObject __state) => WeaponHit.End(__state);
}

[HarmonyPatch(typeof(MutatorDamageOnAttack), nameof(MutatorDamageOnAttack.DealDamageCallback))]
internal static class ThistlePatch
{
    // Units share a weapon in the game as well, and it lets them set off each other's. That stays.
    private static bool Prefix(MutatorDamageOnAttack __instance) =>
        !Plugin.Instance.Network.Online || !__instance.isPlayer || !WeaponHit.IsByAnother(__instance.hp.TaggedObj);
}
