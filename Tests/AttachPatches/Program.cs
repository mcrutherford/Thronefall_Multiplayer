using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;

// Attaches every patch of the mod to the game's code, in Mono like the game. A patch whose target has changed its
// parameters compiles, but throws when the game starts and takes the whole mod with it.
// Arguments: the mod's DLL, then the folders to look for other DLLs in.
internal static class Program
{
    // Its Apply asks Unity for animation ids.
    private static readonly string[] NeedsUnity = { "PlayerMovementPatch" };

    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, missing) => args.Skip(1)
            .Select(folder => Path.Combine(folder, new AssemblyName(missing.Name).Name + ".dll"))
            .Where(File.Exists).Select(Assembly.LoadFrom).FirstOrDefault();
        return AttachAll(Assembly.LoadFrom(args[0]), Assembly.Load("0Harmony"));
    }

    private static int AttachAll(Assembly mod, Assembly harmony)
    {
        var failed = 0;
        var methods = 0;
        var harmonyType = harmony.GetType("HarmonyLib.Harmony");
        var patchAttribute = harmony.GetType("HarmonyLib.HarmonyPatch");
        var instance = Activator.CreateInstance(harmonyType, "thronefall_mp.tests");
        var createProcessor = harmonyType.GetMethod("CreateClassProcessor", new[] { typeof(Type) });
        var classes = mod.GetTypes().Where(t => t.GetCustomAttributes(patchAttribute, true).Length > 0).ToList();
        foreach (var type in classes)
        {
            failed += Try(type.FullName, () =>
            {
                var processor = createProcessor.Invoke(instance, new object[] { type });
                var patched = (ICollection)processor.GetType().GetMethod("Patch").Invoke(processor, null);
                if (patched == null || patched.Count == 0)
                {
                    throw new InvalidOperationException("patches nothing");
                }

                methods += patched.Count;
            });
        }

        var hooks = mod.GetTypes().Where(t => t.Namespace == "ThronefallMP.Patches")
            .Select(t => t.GetMethod("Apply", AnyStatic, null, Type.EmptyTypes, null))
            .Where(m => m != null && !NeedsUnity.Contains(m.DeclaringType.Name)).ToList();
        foreach (var apply in hooks)
        {
            failed += Try(apply.DeclaringType.Name + ".Apply", () => apply.Invoke(null, null));
        }

        Console.WriteLine("Harmony: " + classes.Count + " classes on " + methods + " methods, On.*: " + hooks.Count +
                          " classes, failed: " + failed);
        return failed == 0 ? 0 : 1;
    }

    private static int Try(string name, Action attach)
    {
        try
        {
            attach();
            return 0;
        }
        catch (Exception e)
        {
            while (e.InnerException != null)
            {
                e = e.InnerException;
            }

            Console.WriteLine("FAILED " + name + ": " + e.GetType().Name + ", " + e.Message.Split('\n')[0]);
            return 1;
        }
    }
}
