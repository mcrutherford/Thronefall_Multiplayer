using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ThronefallMP.CheckReferences;

// Compares the built mod with the installed game. The mod is compiled against an older Unity than the game has, and reaches
// private members by name, so a clean build does not mean that everything it uses is there.
// Arguments: the mod's DLL, then the folders with the game's DLLs.
internal static class Program
{
    private static int _problems;

    private static int Main(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        foreach (var folder in args.Skip(1))
        {
            resolver.AddSearchDirectory(folder);
        }

        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        var mod = ModuleDefinition.ReadModule(args[0], parameters);
        var game = resolver.Resolve(AssemblyNameReference.Parse("Assembly-CSharp")).MainModule;

        Console.WriteLine($"References: {CheckReferences(mod)}");
        Console.WriteLine($"On.* hooks: {CheckHooks(mod, game)}");
        Console.WriteLine($"Names of private members: {CheckNames(mod, resolver)}");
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
        method.Name is "Field" or "Property" or "Method" or "DeclaredMethod" or "DeclaredField" or "DeclaredProperty";

    private static IEnumerable<string> MemberNames(TypeDefinition type) =>
        type.Fields.Select(f => f.Name).Concat(type.Properties.Select(p => p.Name)).Concat(type.Methods.Select(m => m.Name));

    private static IEnumerable<TypeDefinition> AllTypes(ModuleDefinition module) => module.Types.SelectMany(WithNested);

    private static IEnumerable<TypeDefinition> WithNested(TypeDefinition type) =>
        type.NestedTypes.SelectMany(WithNested).Prepend(type);
}
