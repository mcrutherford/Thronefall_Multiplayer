using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThronefallMP.Patches;

// The players' kings, one for every player on every machine. The game asks for "the player" in many places and gets this
// machine's own; units and enemies are the host's, so there only the host's player counted.
internal static class Pawns
{
    public static IEnumerable<PlayerInteraction> All()
    {
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            var pawn = player.Object != null ? player.Object.GetComponent<PlayerInteraction>() : null;
            if (pawn != null)
            {
                yield return pawn;
            }
        }
    }

    // Alone it is one, also before the first king is there.
    public static int Count => Mathf.Max(1, All().Count());

    public static PlayerInteraction Closest(Vector3 position, bool living = false)
    {
        PlayerInteraction closest = null;
        var best = float.MaxValue;
        foreach (var pawn in All())
        {
            if (living && pawn.TryGetComponent<Hp>(out var hp) && hp.KnockedOut)
            {
                continue;
            }

            var distance = (pawn.transform.position - position).sqrMagnitude;
            if (distance < best)
            {
                best = distance;
                closest = pawn;
            }
        }

        return closest;
    }

    // One after the other, for things that are aimed at "the player" and keep their number that way.
    public static PlayerInteraction NextLiving(ref int turn)
    {
        var pawns = All().ToList();
        var living = pawns.Where(p => p.TryGetComponent<Hp>(out var hp) && !hp.KnockedOut).ToList();
        if (living.Count > 0)
        {
            pawns = living;
        }

        return pawns.Count > 0 ? pawns[turn++ % pawns.Count] : null;
    }

    // "The player" is this one until the game's method is done. Returns who it was, to be put back in a Finalizer.
    public static PlayerMovement Pretend(PlayerMovement pawn)
    {
        var before = PlayerMovement.instance;
        if (pawn != null)
        {
            PlayerMovement.instance = pawn;
        }

        return before;
    }

    // The one something belongs to.
    public static PlayerMovement Of(Component part)
    {
        return part != null ? part.GetComponentInParent<PlayerMovement>() : null;
    }
}
