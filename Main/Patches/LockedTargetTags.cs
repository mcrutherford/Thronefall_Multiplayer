using System.Collections.Generic;

namespace ThronefallMP.Patches;

// Craaghelm's Absolute Order and Tower Order send units and towers to the enemy "the player" has locked, marked with a
// tag. Pressing Lock Target also marked an enemy for every other pawn on this machine, for good, and a client's own lock
// never marked one on the host. The tags now follow the locks of all players.
internal static class LockedTargetTags
{
    private static readonly List<TaggedObject> Marked = new();
    private static readonly HashSet<TaggedObject> Locked = new();

    // The game also marks enemies for pawns that are not ours, and for our own one while it is knocked out.
    public static void Refresh()
    {
        if (!Plugin.Instance.Network.Online || !(UpgradeAbsoluteOrder.IsActive || UpgradeTowerOrder.IsActive))
        {
            return;
        }

        Locked.Clear();
        foreach (PlayerInteraction pawn in PawnCooldowns.All())
        {
            AddLock(pawn.ManualAttack);
            AddLock(pawn.AutoAttack);
        }

        // A copy of the game's own list.
        TagManager.instance.FindAllTaggedObjectsWithTag(Marked, TagManager.ETag.AUTO_Locked);
        foreach (var target in Marked)
        {
            if (target != null && !Locked.Contains(target))
            {
                target.RemoveTag(TagManager.ETag.AUTO_Locked);
            }
        }

        foreach (var target in Locked)
        {
            target.AddTag(TagManager.ETag.AUTO_Locked);
        }
    }

    // The game marks for attacks with a target marker only.
    private static void AddLock(ManualAttack attack)
    {
        if (attack != null && attack.attackMarkerPosition != null && attack.LockedTarget != null)
        {
            Locked.Add(attack.LockedTarget);
        }
    }
}
