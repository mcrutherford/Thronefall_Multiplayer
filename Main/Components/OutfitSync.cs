using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Network.Packets.Game;
using UnityEngine;

namespace ThronefallMP.Components;

// Shows every player in the outfit they chose. A pawn dresses itself from this machine's save, so all of them wore the
// local player's clothes. Compares instead of reacting to events: pawns are created again on every level change.
public class OutfitSync : MonoBehaviour
{
    private const float Interval = 0.5f;
    // For players who were still loading when it was sent.
    private const float ResendInterval = 10f;

    private static readonly AccessTools.FieldRef<WardrobePlayer, PlayerWardrobeManager> Manager =
        AccessTools.FieldRefAccess<WardrobePlayer, PlayerWardrobeManager>("playerWardrobeManager");
    private static readonly AccessTools.FieldRef<WardrobePlayer, WardrobeMaterial>[] Materials =
    {
        AccessTools.FieldRefAccess<WardrobePlayer, WardrobeMaterial>("curCrownMat"),
        AccessTools.FieldRefAccess<WardrobePlayer, WardrobeMaterial>("curArmourMat"),
        AccessTools.FieldRefAccess<WardrobePlayer, WardrobeMaterial>("curCapeMat"),
        AccessTools.FieldRefAccess<WardrobePlayer, WardrobeMaterial>("curMountMat")
    };

    private readonly OutfitPacket _local = new();
    private int _players;
    private float _nextCheck;
    private float _nextSend;

    private void Update()
    {
        if (!Plugin.Instance.Network.Online || Time.unscaledTime < _nextCheck)
        {
            return;
        }

        _nextCheck = Time.unscaledTime + Interval;
        var manager = Plugin.Instance.PlayerManager;
        foreach (var player in manager.GetAllPlayers())
        {
            var wardrobe = player.Object != null ? player.Object.GetComponentInChildren<WardrobePlayer>(true) : null;
            // Its Start dresses the pawn; before that there is nothing to read or to change.
            if (wardrobe == null || wardrobe.CurCrownItem == null)
            {
                continue;
            }

            if (player.Id == manager.LocalId)
            {
                SendLocal(player.Id, wardrobe, manager.GetAllPlayers().Count());
            }
            else if (player.Outfit != null && player.Outfit.Craaghelm == wardrobe is WardrobePlayerCraaghelm &&
                     !Worn(wardrobe).SequenceEqual(player.Outfit.Parts))
            {
                Dress(wardrobe, player.Outfit.Parts);
            }
        }
    }

    private void SendLocal(ushort id, WardrobePlayer wardrobe, int players)
    {
        var worn = Worn(wardrobe);
        var craaghelm = wardrobe is WardrobePlayerCraaghelm;
        if (id == _local.PlayerId && craaghelm == _local.Craaghelm && players == _players &&
            worn.SequenceEqual(_local.Parts) && Time.unscaledTime < _nextSend)
        {
            return;
        }

        _local.PlayerId = id;
        _local.Craaghelm = craaghelm;
        worn.CopyTo(_local.Parts, 0);
        _players = players;
        _nextSend = Time.unscaledTime + ResendInterval;
        Plugin.Instance.Network.Send(_local);
    }

    private static int[] Worn(WardrobePlayer wardrobe)
    {
        return new WardrobeScriptableObject[]
        {
            wardrobe.CurCrownItem, wardrobe.CurArmourItem, wardrobe.CurCapeItem, wardrobe.CurMountItem,
            wardrobe.CurCrownMat, wardrobe.CurArmourMat, wardrobe.CurCapeMat, wardrobe.CurMountMat
        }.Select(part => part != null ? part.index : -1).ToArray();
    }

    private static void Dress(WardrobePlayer wardrobe, int[] parts)
    {
        // With it the setters would save this outfit as the local player's own.
        Manager(wardrobe) = null;
        // A material that stays the same is skipped, but a new item needs it applied again.
        foreach (var material in Materials)
        {
            material(wardrobe) = null;
        }

        // Items first: a material looks at the item it is for. True: without the sparkle of trying something on.
        if (Find(wardrobe.CrownWardrobeItems, parts[0], out var crown)) wardrobe.SetCrown(crown, true);
        if (Find(wardrobe.ArmourWardrobeItems, parts[1], out var armour)) wardrobe.SetArmour(armour, true);
        if (Find(wardrobe.CapeWardrobeItems, parts[2], out var cape)) wardrobe.SetCape(cape, true);
        if (Find(wardrobe.MountWardrobeItems, parts[3], out var mount)) wardrobe.SetMount(mount, true);
        if (Find(wardrobe.CrownMaterials, parts[4], out var crownMaterial)) wardrobe.SetCrownMaterial(crownMaterial, true);
        if (Find(wardrobe.ArmourMaterials, parts[5], out var armourMaterial)) wardrobe.SetArmourMaterial(armourMaterial, true);
        if (Find(wardrobe.CapeColorCombos, parts[6], out var capeMaterial)) wardrobe.SetCapeMaterial(capeMaterial, true);
        if (Find(wardrobe.MountMaterials, parts[7], out var mountMaterial)) wardrobe.SetMountMaterial(mountMaterial, true);
    }

    private static bool Find<T>(List<T> choices, int index, out T found) where T : WardrobeScriptableObject
    {
        found = choices.Find(choice => choice != null && choice.index == index);
        return found != null;
    }
}
