using System;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;

namespace ThronefallMP.Patches;

public static class HpPatch
{
    public static void Apply()
    {
        On.Hp.TakeDamage += TakeDamage;
        On.Hp.ScaleHp += ScaleHp;
        On.Hp.Heal += Heal;
        On.Hp.SetHpToMaxHp += SetHpToMaxHp;
    }

    public static bool AllowHealthChangeOnClient;

    // Restores the flag even when the action throws: left on, a client would apply damage by itself from then on.
    public static void WithHealthChangesAllowed(Action action)
    {
        var before = AllowHealthChangeOnClient;
        AllowHealthChangeOnClient = true;
        try
        {
            action();
        }
        finally
        {
            AllowHealthChangeOnClient = before;
        }
    }
    
    private static bool TakeDamage(
        On.Hp.orig_TakeDamage original,
        Hp self,
        float amount,
        TaggedObject damageComingFrom,
        bool causedByPlayer,
        bool invokeFeedbackEvents)
    {
        // Only block damage to targets we can actually identify.
        var identifier = self.GetComponent<Identifier>();
        if (identifier == null || identifier.Type == IdentifierType.Invalid)
        {
            return original(self, amount, damageComingFrom, causedByPlayer, invokeFeedbackEvents);
        }
        
        if (Plugin.Instance.Network.Server)
        {
            // Healing weapons deal negative damage; that is not a hit, and neither is one that a shield blocks, nor health
            // that drains away (some bosses, and the last enemy of a night that does not end).
            if (invokeFeedbackEvents && amount > 0f && !self.invulnerable && self.HpValue > 0f)
            {
                Plugin.Instance.Network.Send(new DamageFeedbackPacket
                {
                    Target = new IdentifierData(identifier),
                    CausedByPlayer = causedByPlayer,
                });
            }
        }
        else if (!AllowHealthChangeOnClient)
        {
            // The game tells of a hit before it looks whether it does anything. Shields show it.
            self.OnHit?.Invoke(damageComingFrom);
            return false;
        }
        else
        {
            // Only this one. What it sets off, like the blast of an enemy that explodes when it dies, the host has already
            // taken off everybody's health: applied here again, players and walls died on this machine alone.
            AllowHealthChangeOnClient = false;
            try
            {
                return original(self, amount, damageComingFrom, causedByPlayer, invokeFeedbackEvents);
            }
            finally
            {
                AllowHealthChangeOnClient = true;
            }
        }

        return original(self, amount, damageComingFrom, causedByPlayer, invokeFeedbackEvents);
    }

    private static void ScaleHp(On.Hp.orig_ScaleHp original, Hp self, float multiply)
    {
        var identifier = self.GetComponent<Identifier>();
        if (identifier == null || identifier.Type == IdentifierType.Invalid)
        {
            original(self, multiply);
            return;
        }
        
        if (Plugin.Instance.Network.Server || AllowHealthChangeOnClient)
        {
            original(self, multiply);
        }
    }

    private static void Heal(On.Hp.orig_Heal original, Hp self, float amount)
    {
        var identifier = self.GetComponent<Identifier>();
        if (identifier == null || identifier.Type == IdentifierType.Invalid)
        {
            original(self, amount);
            return;
        }

        if (Plugin.Instance.Network.Server || AllowHealthChangeOnClient)
        {
            original(self, amount);
        }
    }

    private static void SetHpToMaxHp(On.Hp.orig_SetHpToMaxHp original, Hp self)
    {
        var identifier = self.GetComponent<Identifier>();
        if (identifier == null || identifier.Type == IdentifierType.Invalid)
        {
            original(self);
            return;
        }

        if (Plugin.Instance.Network.Server || AllowHealthChangeOnClient)
        {
            original(self);
        }
    }
}