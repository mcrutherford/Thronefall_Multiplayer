using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using Steamworks;
using Thronefall.SaveServices;
using UnityEngine;

namespace ThronefallMP.Network;

// Makes the host's match save authoritative. Every peer used to load and write its own local "mp_{map}.json",
// so a player who missed a dawn (or played the map with someone else) loaded a different run. The host now
// sends its save when a level is requested and after every dawn save; clients load only what the host sent
// and never write match saves themselves.
public class SaveSync : MonoBehaviour
{
    private const int Channel = 93;
    private const string Magic = "TFMPSAVE2";
    private const int MaxSize = 500 * 1024;

    // map -> host's save json, or null when the host has no save for that map.
    private static readonly Dictionary<string, string> HostSaves = new();
    // map -> a save that arrived before this machine had switched to its group.
    private static readonly Dictionary<string, (string group, string json)> Early = new();
    // path -> what we last wrote there for the host.
    private static readonly Dictionary<string, string> Written = new();
    private readonly IntPtr[] _messages = new IntPtr[8];

    private static bool IsClient => Plugin.Instance.Network.Online && !Plugin.Instance.Network.Server;
    private static string WeaponKey(CSteamID player) => $"mpWeapon_{player.m_SteamID}";
    private static bool IsHost => Plugin.Instance.Network.Online && Plugin.Instance.Network.Server;

    private static string FullPath(string map) =>
        SaveServicesLocator.Instance.GetFullSavePath(Patches.MatchSavePathPatch.FilePrefix + map + ".json");

    // fresh: the level is being started over, so clients must not load the existing save.
    public static void SendSave(string map, bool fresh = false)
    {
        if (!IsHost || string.IsNullOrEmpty(map))
        {
            return;
        }

        string json = null;
        try
        {
            var path = FullPath(map);
            if (!fresh && SaveServicesLocator.Instance.Exists(path))
            {
                json = SaveServicesLocator.Instance.ReadAllText(path);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"SaveSync> could not read save for {map}: {e.Message}");
            return;
        }

        var data = Encoding.UTF8.GetBytes($"{Magic}\n{map}\n{(json == null ? 0 : 1)}\n{PartnerProgress.Group}\n{json}");
        if (data.Length > MaxSize)
        {
            Plugin.Log.LogWarning($"SaveSync> save for {map} too large ({data.Length} bytes), not sent");
            return;
        }

        var lobby = Plugin.Instance.Network.Lobby;
        var self = SteamUser.GetSteamID();
        for (int i = 0, count = SteamMatchmaking.GetNumLobbyMembers(lobby); i < count; ++i)
        {
            var member = SteamMatchmaking.GetLobbyMemberByIndex(lobby, i);
            if (member != self)
            {
                Send(member, data);
            }
        }
        Plugin.Log.LogInfo($"SaveSync> sent {map} ({(json == null ? "no save" : $"{json.Length} chars")})");
    }

    public static void ForgetHostSave(string map)
    {
        HostSaves[map] = null;
        Plugin.Log.LogInfo($"SaveSync> fresh start of {map}, ignoring any match save");
    }

    // The host's run counts. A run on this machine that got further, because this player went on alone, is kept beside it.
    private static void WriteHostSave(string map, string json)
    {
        var path = FullPath(map);
        if (SaveServicesLocator.Instance.Exists(path))
        {
            var ours = SaveServicesLocator.Instance.ReadAllText(path);
            // Not the host's own older run, which it has started over.
            var own = !Written.TryGetValue(path, out var written) || written != ours;
            if (own && !ours.Contains("\"runComplete\":true") && WaveOf(ours) > WaveOf(json))
            {
                Plugin.Log.LogWarning($"SaveSync> our {map} is at night {WaveOf(ours) + 1}, the host's at {WaveOf(json) + 1}; ours is kept as {path}.night{WaveOf(ours) + 1}");
                SaveServicesLocator.Instance.WriteAllText($"{path}.night{WaveOf(ours) + 1}", ours);
            }
        }

        SaveServicesLocator.Instance.WriteAllText(path, json);
        Written[path] = json;
    }

    internal static int WaveOf(string json)
    {
        var match = System.Text.RegularExpressions.Regex.Match(json, "_wavenumber\",\"value\":(-?\\d+)");
        return match.Success ? int.Parse(match.Groups[1].Value) : -1;
    }

    // The session is over: a save from it must not be written over a newer one later.
    public static void ForgetHostSaves()
    {
        HostSaves.Clear();
        Early.Clear();
    }

    public static void GroupChanged()
    {
        HostSaves.Clear();
        foreach (var save in Early)
        {
            if (save.Value.group != PartnerProgress.Group)
            {
                continue;
            }

            HostSaves[save.Key] = save.Value.json;
            if (save.Value.json == null)
            {
                continue;
            }

            try
            {
                WriteHostSave(save.Key, save.Value.json);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"SaveSync> could not keep {save.Key}: {e.Message}");
            }
        }

        Early.Clear();
    }

    // Called when this client becomes the host: the last match saves received from the old host become ours.
    public static void AdoptHostSaves()
    {
        foreach (var save in HostSaves)
        {
            if (save.Value == null)
            {
                continue;
            }

            try
            {
                SaveServicesLocator.Instance.WriteAllText(FullPath(save.Key), save.Value);
                Plugin.Log.LogInfo($"SaveSync> adopted host save for {save.Key}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"SaveSync> could not adopt save for {save.Key}: {e.Message}");
            }
        }

        HostSaves.Clear();
    }

    private void Update()
    {
        if (!SteamManager.Initialized || !IsClient)
        {
            return;
        }

        var received = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, _messages, _messages.Length);
        for (var i = 0; i < received; ++i)
        {
            try
            {
                var message = Marshal.PtrToStructure<SteamNetworkingMessage_t>(_messages[i]);
                if (message.m_identityPeer.GetSteamID() != Plugin.Instance.Network.Owner)
                {
                    continue;
                }

                var data = new byte[message.m_cbSize];
                Marshal.Copy(message.m_pData, data, 0, data.Length);
                var parts = Encoding.UTF8.GetString(data).Split(new[] { '\n' }, 5);
                if (parts.Length == 5 && parts[0] == Magic && parts[3] != PartnerProgress.Group &&
                    PartnerProgress.Group != "" && parts[3] != "")
                {
                    // Somebody joined and this machine has not switched to the new group's files yet.
                    Plugin.Log.LogInfo($"SaveSync> {parts[1]} is another group's, keeping it until we have switched");
                    Early[parts[1]] = (parts[3], parts[2] == "1" ? parts[4] : null);
                    PartnerProgress.SwitchTo(parts[3]);
                }
                else if (parts.Length == 5 && parts[0] == Magic)
                {
                    var json = parts[2] == "1" ? parts[4] : null;
                    var changed = !HostSaves.TryGetValue(parts[1], out var known) || known != json;
                    HostSaves[parts[1]] = json;
                    if (json == null)
                    {
                        LevelLoadQueue.Forget(parts[1]);
                    }
                    else
                    {
                        LevelLoadQueue.SaveArrived(parts[1]);
                    }

                    Plugin.Log.LogInfo($"SaveSync> received {parts[1]} ({(json != null ? "save" : "no save")})");
                    // Right away: whoever hosts next continues from the file on their own machine. Before the host has
                    // let us in, the group's progress and with it the file's name are not known yet.
                    if (json != null && !PacketHandler.AwaitingConnectionApproval && PartnerProgress.ActiveKey != null)
                    {
                        WriteHostSave(parts[1], json);
                    }

                    if (changed)
                    {
                        UI.LoadoutFrames.HostSaveArrived(parts[1], json != null && !JsonUtility.FromJson<MatchSave>(json).runComplete);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"SaveSync> {e}");
            }
            finally
            {
                SteamNetworkingMessage_t.Release(_messages[i]);
            }
        }
    }

    private static void Send(CSteamID target, byte[] data)
    {
        var identity = new SteamNetworkingIdentity();
        identity.SetSteamID(target);
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            SteamNetworkingMessages.SendMessageToUser(
                ref identity, handle.AddrOfPinnedObject(), (uint)data.Length,
                Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, Channel);
        }
        finally
        {
            handle.Free();
        }
    }

    [HarmonyPatch(typeof(MatchSaveLoadHandler), nameof(MatchSaveLoadHandler.TryLoadRun))]
    public static class TryLoadRunPatch
    {
        private static bool Prefix(string mapName)
        {
            if (!IsClient || !HostSaves.TryGetValue(mapName, out var json))
            {
                if (IsClient)
                {
                    Plugin.Log.LogWarning($"SaveSync> no host save received for {mapName}, using local file");
                }
                return true;
            }

            if (json == null)
            {
                Traverse.Create(typeof(MatchSaveLoadHandler)).Field<string>("currentMap").Value = mapName;
                Traverse.Create(typeof(MatchSaveLoadHandler)).Field<MatchSave>("currentSave").Value = null;
                MatchSaveLoadHandler.OverwriteCurrentSave = false;
                Plugin.Log.LogInfo($"SaveSync> host has no save for {mapName}, starting fresh");
                return false;
            }

            WriteHostSave(mapName, json);
            Plugin.Log.LogInfo($"SaveSync> loading host save for {mapName}");
            return true;
        }
    }

    // The save holds the host's loadout, so opening a level with a saved run handed the host's weapon to every client, and
    // to whoever hosts the run next.
    [HarmonyPatch(typeof(MatchSave), nameof(MatchSave.ApplyLoadout))]
    public static class ApplyLoadoutPatch
    {
        private static void Prefix(MatchSave __instance, out Equipment __state)
        {
            __state = Equipment.Invalid;
            var weapon = "";
            if (IsClient)
            {
                __state = Equip.LocalWeapon;
            }
            else if (IsHost && __instance.TryLoadValue(WeaponKey(SteamUser.GetSteamID()), ref weapon))
            {
                __state = Equip.Convert(weapon);
            }
        }

        private static void Postfix(Equipment __state)
        {
            Equip.LocalWeapon = __state;
        }
    }

    // Vanilla loads CurrentSave only when the level popup opens (LevelSelectUIFrameHelper), and the host sends its save
    // only once the level is requested, after that. A client could thus enter with its own stale save, or none, while
    // the host resumed its run. Reload from the host's copy right before the scene applies the save.
    [HarmonyPatch(typeof(LocalMatchSaveLoad), "TryLoad")]
    public static class LocalTryLoadPatch
    {
        private static void Prefix(LocalMatchSaveLoad __instance)
        {
            if (!IsClient || LocalGamestate.SelectedGameMode == LocalGamestate.GameMode.EternalTrial)
            {
                return;
            }

            if (MatchSaveLoadHandler.OverwriteCurrentSave)
            {
                // Fresh start / Start Over: vanilla ignores CurrentSave anyway.
                return;
            }

            var map = __instance.gameObject.scene.name;
            if (HostSaves.ContainsKey(map))
            {
                // Deserializing applies the save's loadout to PerkManager; the loadout already came from the host's
                // level sync, so keep it.
                var equipped = new List<Equippable>(PerkManager.instance.CurrentlyEquipped);
                MatchSaveLoadHandler.TryLoadRun(map);
                LevelLoadQueue.SaveLoaded(map);
                PerkManager.ClearAllEquipped();
                foreach (var item in equipped)
                {
                    PerkManager.SetEquipped(item, true);
                }
            }
            else
            {
                Plugin.Log.LogWarning($"SaveSync> host save for {map} not here yet, keeping the loaded one");
            }
        }
    }

    // Retry Last Day re-applies CurrentSave's loadout, but a client's in-memory save is the one it entered the level
    // with (a fresh run's is empty: clients never write saves), so a client's retry stripped the run's perks and the
    // host adopted that. Use the host's latest dawn save instead.
    [HarmonyPatch(typeof(EndscreenRetryHelper), nameof(EndscreenRetryHelper.RestartLastDay))]
    public static class RestartLastDayPatch
    {
        private static void Prefix()
        {
            var map = Traverse.Create(typeof(MatchSaveLoadHandler)).Field<string>("currentMap").Value;
            if (IsClient && !string.IsNullOrEmpty(map) && HostSaves.TryGetValue(map, out var json) && json != null)
            {
                MatchSaveLoadHandler.TryLoadRun(map);
            }
        }
    }

    [HarmonyPatch(typeof(MatchSaveLoadHandler), nameof(MatchSaveLoadHandler.SaveRun))]
    public static class SaveRunPatch
    {
        private static bool Prefix()
        {
            // After leaving the session inside a level its run would go into the singleplayer file.
            if (IsClient || Patches.SceneTransitionManagerPatch.LeftOnlineLevel)
            {
                return false;
            }

            if (IsHost && MatchSaveLoadHandler.CurrentSave != null)
            {
                foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
                {
                    var weapon = Equip.Convert(player.Weapon);
                    if (weapon != null)
                    {
                        MatchSaveLoadHandler.CurrentSave.AddValue(WeaponKey(player.SteamID), weapon.name);
                    }
                }
            }

            return true;
        }

        private static void Postfix()
        {
            // From a fresh start until its first dawn the game still holds the abandoned run, and saves that again at a
            // defeat. Sent to the clients, their Retry brought it back.
            if (IsHost && !MatchSaveLoadHandler.OverwriteCurrentSave)
            {
                SendSave(Traverse.Create(typeof(MatchSaveLoadHandler)).Field<string>("currentMap").Value);
            }
        }
    }
}
