using System;
using System.Runtime.InteropServices;
using Steamworks;
using ThronefallMP.Utils;

namespace ThronefallMP.Network;

// One numbered channel of Steam's peer to peer messages.
internal sealed class SteamChannel
{
    private readonly int _number;
    private readonly string _name;
    private readonly IntPtr[] _messages;

    public SteamChannel(int number, string name, int maxMessages = 8)
    {
        _number = number;
        _name = name;
        _messages = new IntPtr[maxMessages];
    }

    public void Send(CSteamID target, byte[] data)
    {
        Send(target, data, data.Length, Constants.k_nSteamNetworkingSend_Reliable);
    }

    public void Send(CSteamID target, byte[] data, int length, int flags)
    {
        var identity = new SteamNetworkingIdentity();
        identity.SetSteamID(target);
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var result = SteamNetworkingMessages.SendMessageToUser(ref identity, handle.AddrOfPinnedObject(), (uint)length,
                flags | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, _number);
            if (result != EResult.k_EResultOK)
            {
                Plugin.Log.LogWarningFiltered(_name, $"Sending to {target.m_SteamID} returned {result}");
            }
        }
        finally
        {
            handle.Free();
        }
    }

    // Handles what has arrived. False when nothing has.
    public bool Receive(Action<CSteamID, byte[]> handle)
    {
        var received = SteamNetworkingMessages.ReceiveMessagesOnChannel(_number, _messages, _messages.Length);
        for (var i = 0; i < received; ++i)
        {
            try
            {
                var message = Marshal.PtrToStructure<SteamNetworkingMessage_t>(_messages[i]);
                var data = new byte[message.m_cbSize];
                Marshal.Copy(message.m_pData, data, 0, data.Length);
                handle(message.m_identityPeer.GetSteamID(), data);
            }
            catch (Exception e)
            {
                // The other messages have nothing to do with this one.
                Plugin.Log.LogError($"{_name}> {e}");
            }
            finally
            {
                // Messages that are never released fill up the memory until the game crashes.
                SteamNetworkingMessage_t.Release(_messages[i]);
            }
        }

        return received > 0;
    }
}
