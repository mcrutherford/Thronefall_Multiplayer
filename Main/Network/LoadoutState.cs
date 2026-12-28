using System.Collections.Generic;
using UnityEngine;

namespace ThronefallMP.Network;

// Shared state for the synced pre-level loadout popup. Written by the packet handlers and the LoadoutWatcher
// component; read by the Start gate (LevelSelectManagerPatch) and the host's level-start pre-fill (LevelDataSync).
public static class LoadoutState
{
    // What a ready player chose on the frame that offers a saved run. Players who followed somebody else's popup were
    // never asked: None.
    public enum RunChoice : byte
    {
        None,
        New,
        Continue
    }

    // Every player's current weapon pick (including the local player). Equipment.Invalid = no pick.
    public static readonly Dictionary<ushort, Equipment> WeaponPicks = new();

    // Players who pressed Play or Continue. The host starts the level once everybody has: the grid always has some
    // weapon equipped, so a pick alone does not say that its player is done choosing.
    public static readonly Dictionary<ushort, RunChoice> Ready = new();

    // A saved run is only replaced when somebody asked for a new one and nobody for the old one.
    public static bool NewRunChosen => Ready.ContainsValue(RunChoice.New) && !Ready.ContainsValue(RunChoice.Continue);

    // This machine's player opened the popup, rather than following somebody else's.
    public static bool OpenedLocally;

    // Somebody has been choosing in the grid since the popup opened, see LevelSelectLoadoutPatch.
    public static bool GridShown;

    // Host only. Players changing perks at the same moment replace each other's selection, and each would keep the
    // other's. Once nobody has clicked for a moment the host sends the one it kept; equal selections change nothing.
    private static float _confirmSelectionAt = float.MaxValue;

    public static void SelectionChanged()
    {
        _confirmSelectionAt = Time.unscaledTime + 0.5f;
    }

    public static bool TakeSelectionConfirmation()
    {
        if (Time.unscaledTime < _confirmSelectionAt)
        {
            return false;
        }

        _confirmSelectionAt = float.MaxValue;
        return true;
    }

    // Host only: a client opened a level that cannot be shown here. The answer has to go out after that Open was relayed.
    public static bool OpenRefused;

    public static void Forget(ushort player)
    {
        WeaponPicks.Remove(player);
        Ready.Remove(player);
    }

    // Set by HandleLoadoutOpen before it force-opens the popup, so the watcher's open-edge knows the open was
    // remote-initiated and must not rebroadcast a LoadoutOpenPacket (or the opener's selection).
    public static bool RemoteOpenPending;

    // Set by HandleLoadoutClose/HandleLoadoutOpen before closing the frame, so the watcher's close-edge knows
    // not to rebroadcast a LoadoutClosePacket.
    public static bool RemoteClosePending;

    // Set by HandleLoadoutSelection after mutating CurrentlyEquipped, so the watcher re-snapshots once without
    // treating the remote change as a local edit (echo-loop guard).
    public static bool SuppressNextDiff;

    public static void Reset()
    {
        WeaponPicks.Clear();
        Ready.Clear();
        OpenedLocally = false;
        GridShown = false;
        OpenRefused = false;
        _confirmSelectionAt = float.MaxValue;
        RemoteOpenPending = false;
        RemoteClosePending = false;
        SuppressNextDiff = false;
    }
}
