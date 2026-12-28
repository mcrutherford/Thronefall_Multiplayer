using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ThronefallMP.CheckReferences;

// Compares the built mod with the installed game. The mod is compiled against an older Unity than the game has, and reaches
// private members by name, so a clean build does not mean that everything it uses is there.
// Arguments: the mod's DLL, the list of copied methods, then the folders with the game's DLLs.
internal static class Program
{
    private static int _problems;

    private static int Main(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        foreach (var folder in args.Skip(2))
        {
            resolver.AddSearchDirectory(folder);
        }

        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        var mod = ModuleDefinition.ReadModule(args[0], parameters);
        var game = resolver.Resolve(AssemblyNameReference.Parse("Assembly-CSharp")).MainModule;

        Console.WriteLine($"References: {CheckReferences(mod)}");
        Console.WriteLine($"On.* hooks: {CheckHooks(mod, game)}");
        Console.WriteLine($"Names of private members: {CheckNames(mod, resolver)}");
        Console.WriteLine($"Copied methods: {CheckCopies(mod, game, args[1])}");
        Console.WriteLine($"Problems: {_problems}");
        return _problems == 0 ? 0 : 1;
    }

    private static void Problem(string text)
    {
        ++_problems;
        Console.WriteLine($"  MISSING {text}");
    }

    private static int CheckReferences(ModuleDefinition mod)
    {
        var count = 0;
        foreach (var type in mod.GetTypeReferences())
        {
            ++count;
            if (!Exists(type.Resolve))
            {
                Problem(type.FullName);
            }
        }

        foreach (var member in mod.GetMemberReferences().Where(m => m.DeclaringType is not ArrayType))
        {
            ++count;
            if (!Exists(() => member is MethodReference method ? method.Resolve() : ((FieldReference)member).Resolve()))
            {
                Problem(member.FullName);
            }
        }

        return count;
    }

    private static bool Exists(Func<object> resolve)
    {
        try
        {
            return resolve() != null;
        }
        catch (AssemblyResolutionException)
        {
            return false;
        }
    }

    // MMHOOK can be older than the game: the hook is there, but its method has other parameters by now.
    private static int CheckHooks(ModuleDefinition mod, ModuleDefinition game)
    {
        var hooks = mod.GetMemberReferences().OfType<MethodReference>()
            .Where(m => m.Name.StartsWith("add_") && m.DeclaringType.FullName.StartsWith("On.")).ToList();
        foreach (var hook in hooks)
        {
            var typeName = hook.DeclaringType.FullName.Substring("On.".Length);
            var methodName = hook.Name.Substring("add_".Length);
            var original = hook.DeclaringType.Resolve().NestedTypes.First(t => t.Name == $"orig_{methodName}")
                .Methods.First(m => m.Name == "Invoke");
            var expected = original.Parameters.Select(p => p.ParameterType.FullName).ToList();
            var candidates = AllTypes(game).Where(t => t.FullName == typeName).SelectMany(t => t.Methods)
                .Where(m => methodName == m.Name.TrimStart('.') || methodName.StartsWith(m.Name.TrimStart('.') + "_"));
            if (!candidates.Any(m => m.ReturnType.FullName == original.ReturnType.FullName &&
                                     Parameters(m, typeName).SequenceEqual(expected)))
            {
                Problem($"{typeName}.{methodName}({string.Join(", ", expected)})");
            }
        }

        return hooks.Count;
    }

    private static IEnumerable<string> Parameters(MethodDefinition method, string self) =>
        (method.IsStatic ? Array.Empty<string>() : new[] { self }).Concat(method.Parameters.Select(p => p.ParameterType.FullName));

    // Most bugs of this mod came from its own versions of game methods, which stayed as they were when the game's changed. So
    // every hook that never calls the original is in a list, with a fingerprint of the game's method, and so are the methods
    // the mod follows in another way. A new fingerprint means: compare, bring ours up to date, then put it into the list.
    private static int CheckCopies(ModuleDefinition mod, ModuleDefinition game, string list)
    {
        var known = File.ReadLines(list).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split(' '))
            .ToDictionary(parts => parts[0], parts => parts[1]);
        var methods = AllTypes(mod).SelectMany(t => t.Methods).Where(m => m.HasBody).ToList();
        var called = methods.SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>()
            .Where(m => m.Name == "Invoke").Select(m => m.DeclaringType.FullName).ToHashSet();
        var replaced = methods.Where(m => m.HasParameters).Select(m => m.Parameters[0].ParameterType)
            .Where(t => t.FullName.StartsWith("On.") && t.Name.StartsWith("orig_") && !called.Contains(t.FullName))
            .Select(t => $"{t.DeclaringType.FullName.Substring("On.".Length)}.{t.Name.Substring("orig_".Length)}");
        foreach (var name in replaced.Distinct().Where(name => !known.ContainsKey(name)))
        {
            Problem($"{name} in {Path.GetFileName(list)}: a hook replaces it. Its fingerprint is {Fingerprint(game, name)}");
        }

        foreach (var (name, fingerprint) in known)
        {
            var now = Fingerprint(game, name);
            if (now != fingerprint)
            {
                Problem($"{name} as it was: the game has changed it, compare ours. Its fingerprint is now {now}");
            }
        }

        return known.Count;
    }

    private static string Fingerprint(ModuleDefinition game, string name)
    {
        var dot = name.LastIndexOf('.');
        var method = name.Substring(dot + 1);
        // What a coroutine does is in a class of its own.
        var bodies = AllTypes(game).Where(t => t.FullName == name.Substring(0, dot))
            .SelectMany(t => t.Methods.Where(m => m.Name == method)
                .Concat(t.NestedTypes.Where(n => n.Name.StartsWith($"<{method}>")).SelectMany(n => n.Methods)))
            .Where(m => m.HasBody)
            .Select(m => string.Join("\n", m.Body.Instructions.Select(i => $"{i.OpCode} {i.Operand}"))).ToList();
        return bodies.Count == 0
            ? "(gone)"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n\n", bodies)))).Substring(0, 12);
    }

    // Traverse and AccessTools take a name and return nothing when it is wrong. The type is not known here, so this only
    // finds names that exist nowhere any more.
    private static int CheckNames(ModuleDefinition mod, IAssemblyResolver resolver)
    {
        var known = mod.AssemblyReferences.Select(resolver.Resolve).Select(a => a.MainModule).Append(mod)
            .SelectMany(AllTypes).SelectMany(MemberNames).ToHashSet();
        var count = 0;
        foreach (var method in AllTypes(mod).SelectMany(t => t.Methods).Where(m => m.HasBody))
        {
            string text = null;
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.OpCode == OpCodes.Ldstr)
                {
                    text = (string)instruction.Operand;
                }
                else if (text != null && instruction.Operand is MethodReference called && TakesMemberName(called))
                {
                    ++count;
                    if (!known.Contains(text))
                    {
                        Problem($"\"{text}\", used in {method.DeclaringType.Name}.{method.Name}");
                    }

                    text = null;
                }
            }
        }

        return count;
    }

    private static bool TakesMemberName(MethodReference method) =>
        method.DeclaringType.FullName is "HarmonyLib.Traverse" or "HarmonyLib.AccessTools" &&
        method.Name is "Field" or "Property" or "Method" or "DeclaredMethod" or "DeclaredField" or "DeclaredProperty"
            or "FieldRefAccess";

    private static IEnumerable<string> MemberNames(TypeDefinition type) =>
        type.Fields.Select(f => f.Name).Concat(type.Properties.Select(p => p.Name)).Concat(type.Methods.Select(m => m.Name));

    private static IEnumerable<TypeDefinition> AllTypes(ModuleDefinition module) => module.Types.SelectMany(WithNested);

    private static IEnumerable<TypeDefinition> WithNested(TypeDefinition type) =>
        type.NestedTypes.SelectMany(WithNested).Prepend(type);
}
