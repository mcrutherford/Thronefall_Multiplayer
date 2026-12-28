using ThronefallMP.Network.Packets.Game;
using ThronefallMP.UI;
using ThronefallMP.UI.Dialogs;
using UnityEngine;

namespace ThronefallMP.Network;

// The dialog that asks a player for a weapon, when a level starts without the window where everybody chooses one.
public static class WeaponQuestion
{
    // A repeated question can cross the answer to the first one; asking again would leave a dialog open in the level.
    private const float RepeatAnswerTime = 10f;

    private static WeaponDialog _dialog;
    private static Equipment _answer;
    private static float _answeredAt = float.MinValue;

    public static void Ask()
    {
        if (_dialog != null)
        {
            return;
        }

        if (Time.unscaledTime - _answeredAt < RepeatAnswerTime)
        {
            Answer(_answer);
            return;
        }
        
        _dialog = UIManager.CreateWeaponDialog();
    }

    // Called by the dialog's Confirm button.
    public static void Answer(Equipment weapon)
    {
        _dialog = null;
        _answer = weapon;
        _answeredAt = Time.unscaledTime;
        var response = new WeaponResponsePacket { Weapon = weapon };
        if (Plugin.Instance.Network.Server)
        {
            PacketHandler.Handle(Plugin.Instance.PlayerManager.LocalPlayer.SteamID, response);
        }
        else
        {
            Plugin.Instance.Network.Send(response);
        }
    }

    public static void Close()
    {
        _answeredAt = float.MinValue;
        if (_dialog != null)
        {
            Object.Destroy(_dialog.gameObject);
        }

        _dialog = null;
    }
}
