using System;
using System.Collections.Generic;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Sync;
using ThronefallMP.Patches;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network.Sync;

public class HpSync : BaseTargetSync
{
    protected override bool HandleDisabledTargets => true;
    protected override float ForceUpdateTimer => 3f;
    // Looking at every building, unit and enemy each frame costs more than a twentieth of a second is worth.
    protected override float UpdateInterval => 0.05f;

    private static readonly IdentifierType[] Types =
        { IdentifierType.Player, IdentifierType.Building, IdentifierType.Ally, IdentifierType.Enemy };

    protected override IEnumerable<(IdentifierData id, GameObject target)> Targets()
    {
        foreach (var type in Types)
        {
            foreach (var (id, target) in Identifier.GetIdentifiers(type))
            {
                yield return (new IdentifierData { Type = type, Id = id }, target);
            }
        }

        foreach (var id in Identifier.GetDestroyed(IdentifierType.Enemy))
        {
            yield return (new IdentifierData { Type = IdentifierType.Enemy, Id = id }, null);
        }
    }

    protected override BasePacket CreateSyncPacket(IdentifierData id, GameObject target)
    {
        var hp = target != null ? target.GetComponent<Hp>() : null;
        if (hp == null)
        {
            // Gone.
            return new SyncHpPacket { Target = id, Hp = int.MinValue, MaxHp = 10, KnockedOut = true };
        }

        return new SyncHpPacket
        {
            Target = id,
            Hp = hp.HpValue,
            MaxHp = hp.maxHp,
            KnockedOut = hp.KnockedOut,
            Invulnerable = hp.invulnerable
        };
    }

    protected override bool Compare(IdentifierData id, GameObject target, BasePacket current, BasePacket last)
    {
        var a = (SyncHpPacket)current;
        var b = (SyncHpPacket)last;
        return Math.Abs(a.Hp - b.Hp) < Helpers.Epsilon
            && Math.Abs(a.MaxHp - b.MaxHp) < Helpers.Epsilon
            && a.KnockedOut == b.KnockedOut
            && a.Invulnerable == b.Invulnerable;
    }

    public override bool CanHandle(BasePacket packet)
    {
        return packet.TypeID is SyncHpPacket.PacketID;
    }

    public override void Handle(CSteamID peer, BasePacket packet)
    {
        var sync = (SyncHpPacket)packet;
        var target = sync.Target.Get();
        if (target == null)
        {
            return;
        }

        var hp = target.GetComponent<Hp>();
        // hp can be null (the Identifier resolved a GameObject with no Hp, e.g. certain buildings) or
        // Unity-fake-null (destroyed) — dereferencing hp.TaggedObj then NRE-floods every frame, and
        // each escape leaks the native Steam message handle (see Network.HandleChannel), eventually
        // hard-crashing the client.
        if (hp == null || hp.TaggedObj == null)
        {
            return;
        }

        var wasDown = hp.KnockedOut;
        hp.maxHp = sync.MaxHp;
        HpPatch.WithHealthChangesAllowed(() => Apply(hp, sync));
        if (wasDown && !hp.KnockedOut && hp.TryGetComponent<AutoRevive>(out var revival))
        {
            // Not while health may change: its blast is only for show here.
            HostWasFirst(revival);
        }
    }

    // This machine counts the time until a hero gets up as well. What it does then is still missing.
    private static void HostWasFirst(AutoRevive revival)
    {
        var state = Traverse.Create(revival);
        if (DayNightCycle.Instance != null && DayNightCycle.Instance.CurrentTimestate == DayNightCycle.Timestate.Night)
        {
            // The Ring of Resurrection's quick revival is used up.
            state.Field<bool>("quickReviveAvailable").Value = false;
            if (state.Field<bool>("explosiveRevivalActive").Value)
            {
                state.Field<Weapon>("explosiveRevivalWeapon").Value.Attack(revival.transform.position, null, Vector3.zero, null);
            }
        }

        // The sound.
        revival.onReviveTrigger.Invoke();
    }

    private static void Apply(Hp hp, SyncHpPacket sync)
    {
        var difference = sync.Hp - hp.HpValue;
        // Client-local invulnerability windows (boss phase coroutines, dash i-frames, shields)
        // make Hp.TakeDamage drop authoritative corrections, including the int.MinValue destroy
        // for enemies already dead on the host. Clear the flag while applying the correction,
        // then adopt the host's value below.
        hp.invulnerable = false;
        if (difference > 0f)
        {
            // If we are not active then don't revive/heal.
            if (!hp.gameObject.activeInHierarchy) {}
            else if (hp.KnockedOut && !sync.KnockedOut)
            {
                hp.Revive(true, sync.Hp / hp.maxHp);
                if (sync.Target.Type == IdentifierType.Ally)
                {
                    var component = hp.GetComponent<PathfindMovementPlayerunit>();
                    if (component != null)
                    {
                        component.SnapToNavmesh();
                    }
                }
            }
            else if (!sync.KnockedOut)
            {
                // Healing Spirits has already been counted by the host.
                hp.Heal(difference / Mathf.Max(0.01f, Traverse.Create(hp).Field<float>("healingMultiplyer").Value));
            }
        }
        else if (difference < 0f)
        {
            // _damageComingFrom does not matter as it calls a pathfinding function that is only handled on the server.
            // causedByPlayer and invokeFeedbackEvents handled by DamageFeedbackPacket
            // The host has already taken off what armour and shields hold back.
            var armoured = hp as HpPlayerUnitExt;
            if (armoured != null && armoured.DamageReductionRate <= 0f)
            {
                armoured = null;
            }

            if (armoured != null)
            {
                armoured.DamageReductionRate = 0f;
            }

            try
            {
                hp.TakeDamage(-difference, invokeFeedbackEvents: false);
            }
            finally
            {
                if (armoured != null)
                {
                    // From what still applies: dying takes it all away.
                    Traverse.Create(armoured).Method("RecalculateDamageReduction").GetValue();
                }
            }

            if (sync.Target.Type == IdentifierType.Enemy)
            {
                BossPhasePatch.HealthLost(hp);
            }
        }

        hp.invulnerable = sync.Invulnerable;
    }
}
