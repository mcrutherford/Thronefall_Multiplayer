using HarmonyLib;
using Rewired;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Packets.PlayerCommand;
using ThronefallMP.UI;
using UnityEngine;

namespace ThronefallMP.Patches;

public static class PlayerInteractionPatch
{
    // ManualAttack.TryToAttack keeps a press this long, for an ability that is nearly ready.
    private const float PressIsRemembered = 0.2f;

    public static void Apply()
    {
        On.PlayerInteraction.Awake += Awake;
        On.PlayerInteraction.FetchCoins += FetchCoins;
        On.PlayerInteraction.FetchInteractors += FetchInteractors;
        On.PlayerInteraction.RunInteraction += RunInteraction;
        On.PlayerInteraction.AddCoin += AddCoin;
        On.PlayerInteraction.SpendCoins += SpendCoins;
    }

    private static void Awake(On.PlayerInteraction.orig_Awake original, PlayerInteraction self)
    {
        // Vanilla Awake just claims the PlayerInteraction.instance singleton. With multiple networked pawns the
        // last-instantiated (often remote, balance always 0) would win it, and ScoreManager.VictoryGoldBonus reads
        // instance.TrueBalance — so only the LOCAL pawn (whose balance mirrors the shared gold) may claim it.
        // IsLocal is valid here: PlayerManager.InstantiatePlayer assigns id/Player before SetActive(true).
        // Never the level's own player: it wakes up after the pawns made from it and is gone a moment later, which left
        // tooltips, interest, the gold bonus and the listener for all sounds with a place without a player.
        var data = self.GetComponent<PlayerNetworkData>();
        if (data != null && data.IsLocal)
        {
            original(self);
        }
    }

    private static void FetchCoins(On.PlayerInteraction.orig_FetchCoins original, PlayerInteraction self)
    {
        Collider[] array = Physics.OverlapSphere(self.transform.position, self.coinMagnetRadius, self.coinLayer);
        foreach (var collider in array)
        {
            var component = collider.GetComponent<Coin>();
            if (component != null && component.IsFree)
            {
                var target = Traverse.Create(component).Field<PlayerInteraction>("target");
                if (target.Value == null || target.Value == self)
                {
                    component.SetTarget(self);
                }
                else
                {
                    var coinPosition = component.transform.position;
                    var targetDistance = (target.Value.transform.position - coinPosition).sqrMagnitude;
                    var selfDistance = (self.transform.position - coinPosition).sqrMagnitude;
                    component.SetTarget(selfDistance < targetDistance ? self : target.Value);
                }
            }
        }
    }

    private static void FetchInteractors(On.PlayerInteraction.orig_FetchInteractors original, PlayerInteraction self)
    {
        var data = self.GetComponent<PlayerNetworkData>();
        if (data == null || !data.IsLocal)
        {
            // Without data it is the level's own player, which would leave a price shown when it goes.
            return;
        }
        
        original(self);
        TreasuryUIPatch.OverrideFocus = self.FocussedInteractor is BuildingInteractor;
    }

    private static bool _pressIsForGame = true;

    private static void RunInteraction(On.PlayerInteraction.orig_RunInteraction original, PlayerInteraction self)
    {
        var data = self.GetComponent<PlayerNetworkData>();
        if (data == null || !data.IsLocal)
        {
            return;
        }

        var input = Traverse.Create(self).Field<Player>("input");
        if (input.Value.GetButtonDown("Interact"))
        {
            // A press on one of the mod's screens is not one on the building behind it, however long it is held.
            _pressIsForGame = !MenuNavigator.BlocksWorldButtons;
        }

        if (LocalGamestate.Instance.PlayerFrozen)
        {
            return;
        }

        var focussedInteractor = Traverse.Create(self).Field<InteractorBase>("focussedInteractor");
        if (input.Value.GetButtonDown("Interact") && _pressIsForGame)
        {
            if (focussedInteractor.Value != null)
            {
                focussedInteractor.Value.InteractionBegin(self);
            }
            else if (self.ManualAttack != null && !WeaponSavvyBlocksAttack(self))
            {
                // One frame is taken off before it counts.
                var ready = self.ManualAttack.Cooldown <= PressIsRemembered + Time.deltaTime;
                // An earlier press is still waiting for the last moments of the cooldown. One is enough.
                var pending = self.ManualAttack.Cooldown > 0f &&
                              Traverse.Create(self.ManualAttack).Field<float>("inputBuffer").Value >= 0f;
                if (ready && !pending)
                {
                    self.ManualAttack.Cooldown = Mathf.Min(self.ManualAttack.Cooldown, PressIsRemembered);
                    var packet = new ManualAttackPacket { Player = data.id, Cooldown = self.ManualAttack.Cooldown };
                    Plugin.Instance.Network.Send(packet, true);
                }
                else if (!ready)
                {
                    // Only plays the sound that says so.
                    self.ManualAttack.TryToAttack();
                }
            }
        }

        if (focussedInteractor.Value != null && _pressIsForGame)
        {
            if (input.Value.GetButton("Interact"))
            {
                focussedInteractor.Value.InteractionHold(self);
            }
            
            if (input.Value.GetButtonUp("Interact"))
            {
                focussedInteractor.Value.InteractionEnd(self);
            }
        }
        
        BuildingInteractor.displayAllBuildPreviews = input.Value.GetButton("Preview Build Options");
    }

    // Craaghelm's Weapon Savvy upgrade replaces the interact-button attack with an automatic one.
    private static bool WeaponSavvyBlocksAttack(PlayerInteraction self)
    {
        return DlcConfiguration.IsDlcMap(IDlcProvider.DlcId.CRAAGHELM, self.gameObject.scene.name)
            && DlcConfiguration.IsDlcAvailable(IDlcProvider.DlcId.CRAAGHELM)
            && UpgradeWeaponSavvy.IsActive;
    }

    private static void AddCoin(On.PlayerInteraction.orig_AddCoin original, PlayerInteraction self, int amount)
    {
        if (!Plugin.Instance.Network.Server)
        {
            // This function is used by Coin and EnemySpawner, both times we only need to handle them on the server.
            return;
        }
        
        GlobalData.Internal.NetWorth += amount;
        GlobalData.Balance += amount;
    }

    private static void SpendCoins(On.PlayerInteraction.orig_SpendCoins orig, PlayerInteraction self, int amount)
    {
        if (ThiefPatch.Stealing && !Plugin.Instance.Network.Server)
        {
            return;
        }

        GlobalData.Balance -= amount;
        if (self.coinSpendFX != null && self.coinSpendFXOrigin != null)
        {
            Object.Instantiate(self.coinSpendFX, self.coinSpendFXOrigin.position, self.coinSpendFXOrigin.rotation, self.transform);
        }
    }
}