using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

// Attaches every patch of the mod to the game's code, in Mono like the game and in the same order as the plugin.
//  - A patch whose target has changed its parameters compiles, but throws when the game starts and takes the whole mod
//    with it.
//  - A patch on a tiny method never runs if a method that calls it was patched before (see PatchList).
//  - And every method of the mod compiles there.
// Arguments: the mod's DLL, then the folders to look for other DLLs in.
internal static class Program
{
    // Its Apply asks Unity for animation ids.
    private static readonly string[] NeedsUnity = { "PlayerMovementPatch" };

    // What Mono builds into the caller: methods shorter than this many bytes.
    private const int InlinedBelow = 20;

    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public |
                                     BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly List<MethodBase> Patched = new List<MethodBase>();
    private static int _failed;

    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, missing) => args.Skip(1)
            .Select(folder => Path.Combine(folder, new AssemblyName(missing.Name).Name + ".dll"))
            .Where(File.Exists).Select(Assembly.LoadFrom).FirstOrDefault();
        try
        {
            return Run(Assembly.LoadFrom(args[0]), Assembly.Load("0Harmony"));
        }
        catch (Exception e)
        {
            // A whole class of the mod cannot be loaded.
            var types = e as ReflectionTypeLoadException;
            Fail("Loading the mod", types != null ? types.LoaderExceptions[0].Message : e.Message);
            return 1;
        }
    }

    private static int Run(Assembly mod, Assembly harmony)
    {
        var hooks = AttachHooks(mod, "BeforeHarmony");
        var classes = AttachClasses(mod, harmony);
        hooks += AttachHooks(mod, "AfterHarmony");
        CheckOrder();
        CheckLists(mod);
        CompileEverything(mod);
        Console.WriteLine("Harmony: " + classes + " classes, On.*: " + hooks + " classes, " + Patched.Count +
                          " methods, failed: " + _failed);
        return _failed == 0 ? 0 : 1;
    }

    // An Apply that is in neither list is never called, and nothing says so.
    private static void CheckLists(Assembly mod)
    {
        var listed = new[] { "BeforeHarmony", "AfterHarmony" }
            .SelectMany(list => (Action[])mod.GetType("ThronefallMP.Patches.PatchList", true).GetField(list, Any).GetValue(null))
            .Select(apply => apply.Method).ToList();
        foreach (var type in mod.GetTypes().Where(t => t.Namespace == "ThronefallMP.Patches"))
        {
            var apply = type.GetMethod("Apply", Any, null, Type.EmptyTypes, null);
            if (apply != null && !listed.Contains(apply))
            {
                Fail(type.Name + ".Apply", "not in PatchList");
            }
        }
    }

    // Mono compiles a method when it is first called. One that needs something the game does not have fails only then, in the
    // middle of a match.
    private static void CompileEverything(Assembly mod)
    {
        foreach (var type in mod.GetTypes().Where(t => !t.ContainsGenericParameters))
        {
            foreach (var method in type.GetMethods(Any).Cast<MethodBase>().Concat(type.GetConstructors(Any))
                         .Where(m => !m.IsAbstract && !m.ContainsGenericParameters && m.GetMethodBody() != null))
            {
                Try(type.FullName + "." + method.Name, () => RuntimeHelpers.PrepareMethod(method.MethodHandle));
            }
        }
    }

    private static int AttachClasses(Assembly mod, Assembly harmony)
    {
        var harmonyType = harmony.GetType("HarmonyLib.Harmony");
        var patchAttribute = harmony.GetType("HarmonyLib.HarmonyPatch");
        var instance = Activator.CreateInstance(harmonyType, "thronefall_mp.tests");
        var createProcessor = harmonyType.GetMethod("CreateClassProcessor", new[] { typeof(Type) });
        var patchedMethods = harmonyType.GetMethod("GetPatchedMethods");
        var classes = mod.GetTypes().Where(t => t.GetCustomAttributes(patchAttribute, true).Length > 0).ToList();
        foreach (var type in classes)
        {
            Try(type.FullName, () =>
            {
                var processor = createProcessor.Invoke(instance, new object[] { type });
                var patched = (ICollection)processor.GetType().GetMethod("Patch").Invoke(processor, null);
                if (patched == null || patched.Count == 0)
                {
                    throw new InvalidOperationException("patches nothing");
                }
            });
            Patched.AddRange(((IEnumerable)patchedMethods.Invoke(instance, null)).Cast<MethodBase>().Except(Patched).ToList());
        }

        return classes.Count;
    }

    private static int AttachHooks(Assembly mod, string list)
    {
        var hooks = (Action[])mod.GetType("ThronefallMP.Patches.PatchList", true).GetField(list, Any).GetValue(null);
        foreach (var hook in hooks)
        {
            var type = hook.Method.DeclaringType;
            if (!NeedsUnity.Contains(type.Name))
            {
                Try(type.Name + ".Apply", hook);
            }

            // On.Type.add_Method
            var game = Assembly.Load("Assembly-CSharp");
            foreach (var added in Calls(hook.Method).Where(m => m.Name.StartsWith("add_") && m.DeclaringType.FullName.StartsWith("On.")))
            {
                var target = game.GetType(added.DeclaringType.FullName.Substring("On.".Length), true);
                Patched.AddRange(target.GetMethods(Any).Where(m => m.Name == added.Name.Substring("add_".Length)));
            }
        }

        return hooks.Length;
    }

    private static void CheckOrder()
    {
        for (var i = 1; i < Patched.Count; ++i)
        {
            var body = Patched[i].GetMethodBody();
            if (body == null || body.GetILAsByteArray().Length >= InlinedBelow)
            {
                continue;
            }

            foreach (var caller in Patched.Take(i).Where(earlier => Calls(earlier).Contains(Patched[i])))
            {
                Fail(Name(Patched[i]), "is so small that it becomes part of " + Name(caller) + ", which is patched before it");
            }
        }
    }

    // Reads the code byte by byte instead of decoding it. What is not a call does not resolve to a method, or not to one
    // that anybody asks about.
    private static IEnumerable<MethodBase> Calls(MethodBase method)
    {
        const byte call = 0x28;
        const byte callvirt = 0x6F;
        var body = method.GetMethodBody();
        var code = body == null ? new byte[0] : body.GetILAsByteArray();
        for (var i = 0; i + 4 < code.Length; ++i)
        {
            if (code[i] != call && code[i] != callvirt)
            {
                continue;
            }

            MethodBase called = null;
            try
            {
                called = method.Module.ResolveMethod(BitConverter.ToInt32(code, i + 1));
            }
            catch (Exception)
            {
                // Not a call.
            }

            if (called != null)
            {
                yield return called;
            }
        }
    }

    private static string Name(MethodBase method)
    {
        return method.DeclaringType.Name + "." + method.Name;
    }

    private static void Fail(string name, string reason)
    {
        ++_failed;
        Console.WriteLine("FAILED " + name + ": " + reason);
    }

    private static void Try(string name, Action attach)
    {
        try
        {
            attach();
        }
        catch (Exception e)
        {
            while (e.InnerException != null)
            {
                e = e.InnerException;
            }

            Fail(name, e.GetType().Name + ", " + e.Message.Split('\n')[0]);
        }
    }
}
