using System.Collections.Generic;
using HarmonyLib;

namespace ThronefallMP.Patches;

public class CostDisplayPatch
{
    public static void Apply()
    {
        On.CostDisplay.Deny += Deny;
        On.CostDisplay.CancelFill += CancelFill;
    }

    // Craaghelm charges some buildings and boosts in energy cores; their slots then hold cores instead of coins.
    private static bool PaysWithEnergyCores(CostDisplay self)
    {
        return self.coinPrefab is EnergyCore;
    }

    private static int GetBalance(CostDisplay self)
    {
        return PaysWithEnergyCores(self) ? GlobalData.EnergyCores : GlobalData.Balance;
    }

    private static void Refund(CostDisplay self, int amount)
    {
        if (PaysWithEnergyCores(self))
        {
            GlobalData.EnergyCores += amount;
        }
        else
        {
            GlobalData.Balance += amount;
        }
    }

    // Another player spent the shared money while we were filling the slots: give back what is no longer there.
    private static void Deny(On.CostDisplay.orig_Deny original, CostDisplay self)
    {
        var slots = Traverse.Create(self).Field<List<Coinslot>>("currentlyActiveCoinslots").Value;
        var filled = Traverse.Create(self).Field<int>("currentlyFilledCoins");
        if (GetBalance(self) < 0 && filled.Value < slots.Count)
        {
            slots[filled.Value].SetEmpty();
        }

        while (GetBalance(self) < 0 && filled.Value > 0 && filled.Value <= slots.Count)
        {
            // Maybe spawn coins here for flavour?
            filled.Value -= 1;
            slots[filled.Value].SetEmpty();
            Refund(self, 1);
        }

        if (filled.Value < slots.Count)
        {
            original(self);
        }
    }

    private static void CancelFill(On.CostDisplay.orig_CancelFill original, CostDisplay self, PlayerInteraction player)
    {
        var count = 0;
        foreach (var slot in Traverse.Create(self).Field<List<Coinslot>>("currentlyActiveCoinslots").Value)
        {
            if (slot.isFull)
            {
                ++count;
            }
        }

        // The coins that fly back only count on the server, so clients take the refund straight away.
        original(self, player);
        if (!Plugin.Instance.Network.Server)
        {
            Refund(self, count);
        }
    }
}
