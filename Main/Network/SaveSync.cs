using System;
using System.Collections.Generic;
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
    private static readonly SteamChannel Messages = new(RawChannel.Saves, "SaveSync");
    private const string Magic = "TFMPSAVE2";
    private const int MaxSize = 500 * 1024;

    // map -> host's save json, or null when the host has no save for that map.
    private static readonly Dictionary<string, string> HostSaves = new();
    // map -> a save that arrived before this machine had switched to its group.
    private static readonly Dictionary<string, (string group, string json)> Early = new();
    // path -> what we last wrote there for the host.
    private static readonly Dictionary<string, string> Written = new();

    private static string WeaponKey(CSteamID player) => $"mpWeapon_{player.m_SteamID}";

    private static string FullPath(string map) =>
        SaveServicesLocator.Instance.GetFullSavePath(Patches.MatchSavePathPatch.FilePrefix + map + ".json");

    // fresh: the level is being started over, so clients must not load the existing save.
    public static void SendSave(string map, bool fresh = false)
    {
        if (!Plugin.Instance.Network.IsHost || string.IsNullOrEmpty(map))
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

        foreach (var partner in Plugin.Instance.Network.Partners)
        {
            Messages.Send(partner, data);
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
        if (!SteamManager.Initialized || !Plugin.Instance.Network.IsClient)
        {
            return;
        }

        Messages.Receive(OnMessage);
    }

    private static void OnMessage(CSteamID sender, byte[] data)
    {
        if (sender != Plugin.Instance.Network.Owner)
        {
            return;
        }

        var parts = Encoding.UTF8.GetString(data).Split(new[] { '\n' }, 5);
        if (parts.Length != 5 || parts[0] != Magic)
        {
            return;
        }

        var map = parts[1];
        var json = parts[2] == "1" ? parts[4] : null;
        var group = parts[3];
        if (group != PartnerProgress.Group && PartnerProgress.Group != "" && group != "")
        {
            // Somebody joined and this machine has not switched to the new group's files yet.
            Plugin.Log.LogInfo($"SaveSync> {map} is another group's, keeping it until we have switched");
            Early[map] = (group, json);
            PartnerProgress.SwitchTo(group);
            return;
        }

        var changed = !HostSaves.TryGetValue(map, out var known) || known != json;
        HostSaves[map] = json;
        if (json == null)
        {
            LevelLoadQueue.Forget(map);
        }
        else
        {
            LevelLoadQueue.SaveArrived(map);
        }

        Plugin.Log.LogInfo($"SaveSync> received {map} ({(json != null ? "save" : "no save")})");
        // Right away: whoever hosts next continues from the file on their own machine. Before the host has let us in, the
        // group's progress and with it the file's name are not known yet.
        if (json != null && !Plugin.Instance.Network.AwaitingApproval && PartnerProgress.ActiveKey != null)
        {
            WriteHostSave(map, json);
        }

        if (changed)
        {
            UI.LoadoutFrames.HostSaveArrived(map, json != null && !JsonUtility.FromJson<MatchSave>(json).runComplete);
        }
    }

    [HarmonyPatch(typeof(MatchSaveLoadHandler), nameof(MatchSaveLoadHandler.TryLoadRun))]
    public static class TryLoadRunPatch
    {
        private static bool Prefix(string mapName)
        {
            if (!Plugin.Instance.Network.IsClient || !HostSaves.TryGetValue(mapName, out var json))
            {
                if (Plugin.Instance.Network.IsClient)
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
            if (Plugin.Instance.Network.IsClient)
            {
                __state = Equip.LocalWeapon;
            }
            else if (Plugin.Instance.Network.IsHost && __instance.TryLoadValue(WeaponKey(SteamUser.GetSteamID()), ref weapon))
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
            if (!Plugin.Instance.Network.IsClient || LocalGamestate.SelectedGameMode == LocalGamestate.GameMode.EternalTrial)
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
            if (Plugin.Instance.Network.IsClient && !string.IsNullOrEmpty(map) && HostSaves.TryGetValue(map, out var json) && json != null)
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
            if (Plugin.Instance.Network.IsClient || Patches.SceneTransitionManagerPatch.LeftOnlineLevel)
            {
                return false;
            }

            if (Plugin.Instance.Network.IsHost && MatchSaveLoadHandler.CurrentSave != null)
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
            if (Plugin.Instance.Network.IsHost && !MatchSaveLoadHandler.OverwriteCurrentSave)
            {
                SendSave(Traverse.Create(typeof(MatchSaveLoadHandler)).Field<string>("currentMap").Value);
            }
        }
    }
}
