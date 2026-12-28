using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using HarmonyLib;
using Steamworks;
using Thronefall.SaveServices;
using ThronefallMP.Patches;
using UnityEngine;

namespace ThronefallMP.Network;

// Each player keeps their own copy of a group's progress (PartnerProgress), and the copies drifted apart: a win
// saved on one machine only, XP computed separately. On join the copy with the most progress wins; afterwards the
// host pushes its copy after every save. Copies are only swapped in level select.
public class ProgressSync : MonoBehaviour
{
    private const string Magic = "TFMPPROG2";

    private static readonly SteamChannel Channel = new(94, "ProgressSync");
    private static (string group, string baseSave, string craaghelmSave, CSteamID from)? _pending;

    private static bool IsHost => Plugin.Instance.Network.Online && Plugin.Instance.Network.Server;
    private static bool IsClient => Plugin.Instance.Network.Online && !Plugin.Instance.Network.Server;

    public static void Push()
    {
        if (!IsHost || PartnerProgress.ActiveKey == null)
        {
            return;
        }

        var data = Pack();
        if (data == null)
        {
            return;
        }

        foreach (var partner in Plugin.Instance.Network.Partners)
        {
            Channel.Send(partner, data);
        }

        Plugin.Log.LogInfo("ProgressSync> sent group progress");
    }

    private void Update()
    {
        PartnerProgress.Update();
        if (!SteamManager.Initialized || !Plugin.Instance.Network.Online)
        {
            _pending = null;
            return;
        }

        Channel.Receive(OnMessage);

        // Until this machine has switched to the same group its progress must not mix with theirs.
        if (_pending.HasValue && SceneTransitionManagerPatch.InLevelSelect && PartnerProgress.ActiveKey != null &&
            _pending.Value.group == PartnerProgress.Group)
        {
            var pending = _pending.Value;
            _pending = null;
            Apply(pending.baseSave, pending.craaghelmSave, pending.from);
        }
    }

    private void OnMessage(CSteamID sender, byte[] data)
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        if (reader.ReadString() != Magic)
        {
            return;
        }

        _pending = (reader.ReadString(), reader.ReadString(), reader.ReadString(), sender);
        if (IsClient && sender == Plugin.Instance.Network.Owner)
        {
            // Also when it is the current group: the last message counts.
            PartnerProgress.SwitchTo(_pending.Value.group);
        }
    }

    private static void Apply(string baseSave, string craaghelmSave, CSteamID from)
    {
        var theirs = Score(baseSave, craaghelmSave);
        var manager = SaveLoadManager.instance;
        var ours = Score(Read(manager.BaseGameSaveName), Read(manager.CraaghelmSaveName));
        if (IsClient && from == Plugin.Instance.Network.Owner)
        {
            if (theirs.CompareTo(ours) >= 0)
            {
                Adopt(baseSave, craaghelmSave);
            }
            else
            {
                Plugin.Log.LogInfo($"ProgressSync> our progress {ours} is ahead of the host's {theirs}, sending it");
                var data = Pack();
                if (data != null)
                {
                    Channel.Send(from, data);
                }
            }
        }
        else if (IsHost && theirs.CompareTo(ours) > 0)
        {
            Adopt(baseSave, craaghelmSave);
            Push();
        }
    }

    private static void Adopt(string baseSave, string craaghelmSave)
    {
        var manager = SaveLoadManager.instance;
        Write(manager.BaseGameSaveName, WithOwnOutfit(baseSave, Read(manager.BaseGameSaveName)));
        Write(manager.CraaghelmSaveName, WithOwnOutfit(craaghelmSave, Read(manager.CraaghelmSaveName)));
        // The file has the outfit from the last time the wardrobe was closed; the player may be choosing right now.
        var worn = WornOutfit();
        PartnerProgress.Reload();
        foreach (var (type, craaghelm, item, material, metal) in worn)
        {
            PlayerWardrobeManager.instance.SetItemIndex(item, type, craaghelm);
            PlayerWardrobeManager.instance.SetMatIndex(material, type, craaghelm);
            if (metal.HasValue)
            {
                PlayerWardrobeManager.instance.SetMatIndex(metal.Value, type, craaghelm, false);
            }
        }

        Plugin.Log.LogInfo("ProgressSync> adopted group progress");
    }

    private static List<(WardrobeScriptableObject.ItemType, bool, int, int, int?)> WornOutfit()
    {
        var worn = new List<(WardrobeScriptableObject.ItemType, bool, int, int, int?)>();
        var wardrobe = PlayerWardrobeManager.instance;
        if (wardrobe == null)
        {
            return worn;
        }

        foreach (WardrobeScriptableObject.ItemType type in Enum.GetValues(typeof(WardrobeScriptableObject.ItemType)))
        {
            foreach (var craaghelm in new[] { false, true })
            {
                // The game keeps a second material for Craaghelm's metal capes only.
                int? metal = craaghelm && type == WardrobeScriptableObject.ItemType.Cape
                    ? wardrobe.GetMatIndex(type, true, false)
                    : null;
                worn.Add((type, craaghelm, wardrobe.GetItemIndex(type, craaghelm), wardrobe.GetMatIndex(type, craaghelm), metal));
            }
        }

        return worn;
    }

    private static readonly HashSet<string> OutfitKeys = new()
    {
        "WardrobeItemCrown", "WardrobeItemArmour", "WardrobeItemCape", "WardrobeItemMount",
        "WardrobeMatCrown", "WardrobeMatArmour", "WardrobeMatCape", "WardrobeMatCapeMetal", "WardrobeMatMount",
        "WardrobeElementStates"
    };

    // The game keeps the outfit in the progress file. It is each player's own, so taking over the other machine's
    // progress keeps ours. Without any here the lines are left out, which leaves the outfit that is worn now.
    internal static string WithOwnOutfit(string progress, string own)
    {
        if (string.IsNullOrEmpty(progress))
        {
            return progress;
        }

        var lines = new List<string>();
        SplitOutfit(progress, lines, new List<string>());
        SplitOutfit(own, new List<string>(), lines);
        return string.Join("\r\n", lines);
    }

    // Every entry is a key, its value or values, and an empty line.
    private static void SplitOutfit(string save, List<string> others, List<string> outfit)
    {
        var lines = (save ?? "").Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; ++i)
        {
            if (!OutfitKeys.Contains(lines[i]))
            {
                others.Add(lines[i]);
                continue;
            }

            for (; i < lines.Length && lines[i] != ""; ++i)
            {
                outfit.Add(lines[i]);
            }

            outfit.Add("");
        }
    }

    // (total perk level, total XP) over both realms.
    internal static (int level, int xp) Score(string baseSave, string craaghelmSave)
    {
        var a = Parse(baseSave);
        var b = Parse(craaghelmSave);
        return (a.level + b.level, a.xp + b.xp);
    }

    private static (int level, int xp) Parse(string save)
    {
        int level = 0, xp = 0;
        if (string.IsNullOrEmpty(save))
        {
            return (level, xp);
        }

        var lines = save.Replace("\r", "").Split('\n');
        for (var i = 0; i + 1 < lines.Length; ++i)
        {
            if (lines[i] == "Perk Level")
            {
                int.TryParse(lines[i + 1], out level);
            }
            else if (lines[i] == "Perk XP")
            {
                int.TryParse(lines[i + 1], out xp);
            }
        }
        return (level, xp);
    }

    private static byte[] Pack()
    {
        var manager = SaveLoadManager.instance;
        if (manager == null)
        {
            return null;
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(PartnerProgress.Group);
        writer.Write(Read(manager.BaseGameSaveName));
        writer.Write(Read(manager.CraaghelmSaveName));
        writer.Flush();
        return stream.ToArray();
    }

    private static string Read(string name)
    {
        try
        {
            var path = SaveServicesLocator.Instance.GetFullSavePath(name);
            return SaveServicesLocator.Instance.Exists(path) ? SaveServicesLocator.Instance.ReadAllText(path) : "";
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"ProgressSync> could not read {name}: {e.Message}");
            return "";
        }
    }

    private static void Write(string name, string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return;
        }

        SaveServicesLocator.Instance.WriteAllText(SaveServicesLocator.Instance.GetFullSavePath(name), content);
    }

    [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.SaveGame))]
    private static class SaveGamePatch
    {
        private static void Postfix()
        {
            Push();
        }
    }
}
