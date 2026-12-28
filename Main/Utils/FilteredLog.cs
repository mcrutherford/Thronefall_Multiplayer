using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace ThronefallMP.Utils;

// Messages that can be switched off for each part of the mod, in the [Debug] section of the config file.
public static class FilteredLog
{
    private static readonly Dictionary<(LogLevel level, string section), ConfigEntry<bool>> Switches = new();

    private static void LogFiltered(ManualLogSource source, LogLevel level, string section, object message)
    {
        if (!Switches.TryGetValue((level, section), out var shown))
        {
            shown = Plugin.Instance.Config.Bind("Debug", $"Show{level}{section}", true);
            Switches[(level, section)] = shown;
        }

        if (shown.Value)
        {
            source.Log(level, $"{section}> {message}");
        }
    }

    public static void LogWarningFiltered(this ManualLogSource source, string section, object message) =>
        LogFiltered(source, LogLevel.Warning, section, message);

    public static void LogInfoFiltered(this ManualLogSource source, string section, object message) =>
        LogFiltered(source, LogLevel.Info, section, message);
}
