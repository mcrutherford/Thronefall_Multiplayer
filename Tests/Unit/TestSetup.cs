using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ThronefallMP.Network;

namespace ThronefallMP.Tests;

// The game does not run here. What the tests use of the mod is plain C#; anything that needs the Unity engine itself
// (Time, Instantiate, Quaternion maths ...) throws.
internal static class TestSetup
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var folders = (Environment.GetEnvironmentVariable("THRONEFALL_DLLS") ?? "").Split(':');
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (var folder in folders)
            {
                var file = Path.Combine(folder, name.Name + ".dll");
                if (File.Exists(file))
                {
                    return context.LoadFromAssemblyPath(file);
                }
            }

            return null;
        };
        CreatePlugin();
    }

    // A plugin without its Awake: enough for code that logs or asks who the local player is.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreatePlugin()
    {
        var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
        Set(typeof(Plugin), null, nameof(Plugin.Instance), plugin);
        Set(typeof(Plugin), null, nameof(Plugin.Log), new ManualLogSource("Tests"));
        Set(typeof(Plugin), plugin, nameof(Plugin.PlayerManager), new Network.PlayerManager());
        var settings = Path.Combine(Path.GetTempPath(), $"thronefall-tests-{Guid.NewGuid()}.cfg");
        typeof(BaseUnityPlugin).GetField($"<{nameof(BaseUnityPlugin.Config)}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(plugin, new ConfigFile(settings, false) { SaveOnConfigSet = false });
    }

    public static void Set(Type type, object target, string property, object value)
    {
        type.GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)!
            .SetMethod!.Invoke(target, new[] { value });
    }
}
