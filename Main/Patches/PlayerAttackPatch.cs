using HarmonyLib;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;

namespace ThronefallMP.Patches;

public static class PlayerAttackPatch
{
    // Last broadcast preferred targets of the local pawn (only the local pawn is tracked). Unity's == treats a
    // destroyed TaggedObject as equal to null, so a dead target never triggers a redundant unlock packet or NREs.
    private static TaggedObject _lastPreferredTarget;
    private static TaggedObject _lastAutomaticTarget;

    public static void Apply()
    {
        On.PlayerAttack.Update += Update;
    }

    private static void Update(On.PlayerAttack.orig_Update orig, PlayerAttack self)
    {
        var attack = Traverse.Create(self).Field<ManualAttack>("attack");
        if (attack.Value != null)
        {
            attack.Value.Tick();
            attack.Value.DisableMarkersIfDead();
            var data = self.GetComponent<PlayerNetworkData>();
            if (data != null && data.IsLocal)
            {
                self.ui.SetCurrentCooldownPercentage(attack.Value.CooldownPercentage);
                BroadcastTargetLock(attack.Value, data, false, ref _lastPreferredTarget);
            }
        }

        var pawn = self.GetComponent<PlayerNetworkData>();
        var automatic = pawn != null && pawn.IsLocal ? self.GetComponent<PlayerInteraction>().AutoAttack : null;
        if (automatic != null)
        {
            // Most of a weapon's damage. Without this the host kept hitting the closest enemy for a client.
            BroadcastTargetLock(automatic, pawn, true, ref _lastAutomaticTarget);
        }

        if (pawn != null && pawn.IsLocal)
        {
            LockedTargetTags.Refresh();
        }
    }

    private static void BroadcastTargetLock(ManualAttack attack, PlayerNetworkData data, bool automatic, ref TaggedObject last)
    {
        var target = Traverse.Create(attack).Field<TaggedObject>("preferredTarget").Value;
        if (target == last)
        {
            return;
        }

        last = target;
        if (!Plugin.Instance.Network.Online)
        {
            return;
        }

        var identifier = target == null ? null : target.GetComponent<Identifier>();
        Plugin.Instance.Network.Send(new LockTargetPacket
        {
            PlayerId = data.id,
            Automatic = automatic,
            Target = identifier == null ? IdentifierData.Invalid : new IdentifierData(identifier)
        });
    }
}
