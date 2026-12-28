using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ThronefallMP.Network;

// Keeps dated copies of a group's progress and runs, and of the singleplayer progress, from before each session. To go
// back, copy the files of a folder into the game's save folder while the game is closed.
internal static class ProgressBackup
{
    private const int Kept = 10;
    private static readonly Regex Dated = new(@"^\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}( |$)");

    private static string Folder => Path.Combine(BepInEx.Paths.ConfigPath, "ThronefallMP backups");

    public static void Make(string with, IEnumerable<string> files)
    {
        try
        {
            var existing = files.Where(File.Exists).ToList();
            if (existing.Count == 0)
            {
                return;
            }

            var older = Directory.CreateDirectory(Folder).GetDirectories()
                .Where(d => Dated.IsMatch(d.Name)).OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
            if (older.Count > 0 && HasAll(older[older.Count - 1].FullName, existing))
            {
                return;
            }

            var safe = string.Concat(with.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
            var target = Path.Combine(Folder, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} {safe}".Trim());
            Directory.CreateDirectory(target);
            foreach (var file in existing)
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            }

            Plugin.Log.LogInfo($"Backup> {existing.Count} files in '{target}'");
            foreach (var old in older.Take(older.Count + 1 - Kept))
            {
                old.Delete(true);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Backup> failed: {e.Message}");
        }
    }

    private static bool HasAll(string backup, List<string> files)
    {
        return Directory.GetFiles(backup).Length == files.Count && files.All(file =>
        {
            var copy = Path.Combine(backup, Path.GetFileName(file));
            return File.Exists(copy) && File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(file));
        });
    }
}
