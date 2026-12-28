using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Steamworks;
using Thronefall.SaveServices;
using ThronefallMP.UI;

namespace ThronefallMP.Network;

// Online, meta progress (perk level, XP, beaten levels) comes from a save file shared only with the current
// group of players, so a group starts from zero and keeps what it unlocked together. The singleplayer save is
// never written while a group profile is active and is reloaded when going back offline.
public static class PartnerProgress
{
    private static ConfigEntry<bool> _enabled;
    private static string _soloBase;
    private static string _soloCraaghelm;

    public static string ActiveKey { get; private set; }

    private static List<ulong> _others = new();
    private static List<CSteamID> _nextGroup;

    // Everybody the active progress belongs to, this player included.
    public static IEnumerable<CSteamID> Members => ActiveKey == null
        ? Enumerable.Empty<CSteamID>()
        : _others.Select(id => new CSteamID(id)).Append(SteamUser.GetSteamID());

    // The same text on each of their machines, unlike ActiveKey, which leaves out the own player.
    public static string Group => string.Join("_", Members.Select(m => m.m_SteamID).OrderBy(id => id));

    public static void Bind(ConfigFile config)
    {
        _enabled = config.Bind("Progress", "SeparateProgressPerPartner", true,
            "Online, use progress (perks, beaten levels) shared only with the players you are playing with. " +
            "Each group starts from zero. Your singleplayer save is not touched.");
    }

    // For the host. When somebody leaves, or the host changes, the rest goes on with the progress and the runs they had
    // together, instead of switching to those of the smaller group.
    public static bool UseForSession(IEnumerable<CSteamID> others)
    {
        var present = others.Where(o => o.m_SteamID != 0).ToList();
        return (ActiveKey == null || !present.All(o => _others.Contains(o.m_SteamID))) && Use(present);
    }

    // For a client that was here before somebody joined. Its end screen may still be saving for the old group.
    public static void SwitchWhenPossible(IEnumerable<CSteamID> others)
    {
        _nextGroup = others.ToList();
    }

    // The host's messages say whose progress it uses.
    public static void SwitchTo(string group)
    {
        var ids = group.Split('_').Select(id => ulong.TryParse(id, out var number) ? number : 0).ToList();
        if (ids.Remove(SteamUser.GetSteamID().m_SteamID))
        {
            SwitchWhenPossible(ids.Select(id => new CSteamID(id)));
        }
    }

    // On the way to another scene, which then loads with the right progress.
    public static void SwitchNow()
    {
        if (_nextGroup == null || !Plugin.Instance.Network.Online)
        {
            return;
        }

        // The loadout for the level has been set already.
        var equipped = new List<Equippable>(PerkManager.instance.CurrentlyEquipped);
        if (Use(_nextGroup))
        {
            PerkManager.instance.CurrentlyEquipped.Clear();
            PerkManager.instance.CurrentlyEquipped.AddRange(equipped);
        }
    }

    public static void Update()
    {
        if (_nextGroup == null || !Plugin.Instance.Network.Online || !Scenes.InLevelSelect ||
            SceneTransitionManager.instance == null || SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            return;
        }

        if (Use(_nextGroup))
        {
            // The overworld reads beaten levels when it loads.
            Patches.SceneTransitionManagerPatch.Transition(
                Scenes.Current, Scenes.Current);
        }
    }

    // Returns true when the active profile changed.
    public static bool Use(IEnumerable<CSteamID> others)
    {
        var ids = others.Select(o => o.m_SteamID).Where(id => id != 0).Distinct().OrderBy(id => id).ToList();
        _nextGroup = null;
        if (_enabled == null || !_enabled.Value || ids.Count == 0)
        {
            return false;
        }

        var key = string.Join("_", ids);
        var manager = SaveLoadManager.instance;
        if (key == ActiveKey || manager == null)
        {
            return false;
        }

        var traverse = Traverse.Create(manager);
        if (ActiveKey == null)
        {
            _soloBase = traverse.Field<string>("saveFileName").Value;
            _soloCraaghelm = traverse.Field<string>("saveFileNameCraaghelm").Value;
            KeepOriginal(_soloBase);
            KeepOriginal(_soloCraaghelm);
        }

        var profileBase = $"mp_{key}_{_soloBase}";
        var isNew = !File.Exists(SaveServicesLocator.Instance.GetFullSavePath(profileBase));
        traverse.Field("saveFileName").SetValue(profileBase);
        traverse.Field("saveFileNameCraaghelm").SetValue($"mp_{key}_{_soloCraaghelm}");
        ActiveKey = key;
        _others = ids;
        BackUpBeforeSession(key, profileBase, $"mp_{key}_{_soloCraaghelm}", _soloBase, _soloCraaghelm);
        SaveSync.GroupChanged();
        Reload(manager);

        var names = string.Join(", ", ids.Select(id => SteamFriends.GetFriendPersonaName(new CSteamID(id))));
        Plugin.Log.LogInfo($"Progress> using {(isNew ? "new" : "saved")} progress with {names} ({profileBase})");
        if (isNew)
        {
            UIManager.CreateMessageDialog("Shared progress",
                $"First game with {names}.\nYou start from zero and keep what you unlock together.\n" +
                "Your singleplayer progress is untouched.");
        }

        return true;
    }

    public static void Restore()
    {
        _nextGroup = null;
        var manager = SaveLoadManager.instance;
        if (ActiveKey == null || manager == null)
        {
            return;
        }

        var traverse = Traverse.Create(manager);
        traverse.Field("saveFileName").SetValue(_soloBase);
        traverse.Field("saveFileNameCraaghelm").SetValue(_soloCraaghelm);
        Plugin.Log.LogInfo($"Progress> back to singleplayer progress (was {ActiveKey})");
        ActiveKey = null;
        _others = new List<ulong>();
        Reload(manager);
        // Forgets the group's run. The game starts the tutorial without loading another one.
        MatchSaveLoadHandler.SetToTutorialMap();
    }

    // Mirrors SaveLoadManager.LoadGame without GameProgressResetter.AfterPlaytestReset, which deletes
    // Craaghelm match saves whenever the (here: profile) Craaghelm save file does not exist yet.
    public static void Reload()
    {
        if (SaveLoadManager.instance != null)
        {
            Reload(SaveLoadManager.instance);
        }
    }

    private static void Reload(SaveLoadManager manager)
    {
        PerkManager.ResetAllProgress();
        LevelProgressManager.instance.SceneNameToLevelData.Clear();

        var traverse = Traverse.Create(manager);
        traverse.Field("levelProgressManager").SetValue(LevelProgressManager.instance);
        traverse.Field("perkManager").SetValue(PerkManager.instance);
        traverse.Field("playerWardrobeManager").SetValue(PlayerWardrobeManager.instance);

        string[] lines = null;
        try
        {
            var path = SaveServicesLocator.Instance.GetFullSavePath(manager.BaseGameSaveName);
            if (File.Exists(path))
            {
                lines = SaveServicesLocator.Instance.ReadAllLinesSafe(path);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Progress> could not read {manager.BaseGameSaveName}: {e.Message}");
        }

        if (lines != null)
        {
            traverse.Field("loadData").SetValue(lines);
            // Loads the Craaghelm save afterwards through OnContentLoadedForRealm.
            traverse.Method("LoadDataFromFile", IDlcProvider.DlcId.UNKNOWN).GetValue();
        }
        else
        {
            traverse.Field<UnityEngine.Events.UnityEvent<IDlcProvider.DlcId>>("OnContentLoadedForRealm").Value
                .Invoke(IDlcProvider.DlcId.UNKNOWN);
        }

        foreach (var item in PerkManager.instance.CurrentlyEquipped.ToList())
        {
            if (item != null && !item.IsUnlocked)
            {
                PerkManager.SetEquipped(item, false);
            }
        }
    }

    private static void BackUpBeforeSession(string key, params string[] names)
    {
        try
        {
            var files = names.Select(name => SaveServicesLocator.Instance.GetFullSavePath(name)).ToList();
            var folder = Path.GetDirectoryName(files[0]);
            if (Directory.Exists(folder))
            {
                files.AddRange(Directory.GetFiles(folder, $"mp_{key}_*.json"));
            }

            ProgressBackup.Make(
                string.Join(" ", _others.Select(id => SteamFriends.GetFriendPersonaName(new CSteamID(id)))), files);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Backup> failed: {e.Message}");
        }
    }

    // Once, before the mod touches it for the first time.
    private static void KeepOriginal(string name)
    {
        try
        {
            var path = SaveServicesLocator.Instance.GetFullSavePath(name);
            var backup = path + ".mp-backup";
            if (File.Exists(path) && !File.Exists(backup))
            {
                File.Copy(path, backup);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Progress> backup of {name} failed: {e.Message}");
        }
    }
}
