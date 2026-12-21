using System.Collections.Concurrent;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>
/// A Lua module compiled to C# at build time (build-time compiler spike). Holds the generated entry point of every
/// function, in preorder (the chunk, then each nested function depth-first), and a builder for the embedded IR, which
/// the interpreter needs to resume a generated frame after a yield (design D3).
/// </summary>
public sealed class CompiledChunk(string module, Func<Proto> proto, CompiledFunction[] functions)
{
    private RtProto? _proto;

    public string Module { get; } = module;

    public int FunctionCount => functions.Length;

    /// <summary>The runtime prototype with every function's compiled entry attached; built once, shared by every state.</summary>
    public RtProto Proto => _proto ??= Build();

    private RtProto Build()
    {
        var p = proto();
        Packed.EncodeAll(p);
        StackLowering.LowerAll(p);
        var rt = new RtProto(p);
        var next = 0;
        Attach(rt);
        if (next != functions.Length) throw new InvalidOperationException($"{Module}: {functions.Length} compiled functions for {next} prototypes");
        return rt;

        void Attach(RtProto r)
        {
            r.Compiled = functions[next++];
            foreach (var c in r.Protos) Attach(c);
        }
    }
}

/// <summary>The process-wide table of build-time compiled modules, filled by generated <c>[ModuleInitializer]</c>s.</summary>
public static class CompiledChunks
{
    private static readonly ConcurrentDictionary<string, CompiledChunk> Chunks = new(StringComparer.Ordinal);

    public static void Register(string module, Func<Proto> proto, CompiledFunction[] functions) =>
        Chunks[module] = new CompiledChunk(module, proto, functions);

    public static bool TryGet(string module, out CompiledChunk chunk) => Chunks.TryGetValue(module, out chunk!);

    public static ICollection<string> Modules => Chunks.Keys;
}

/// <summary>Where <see cref="LuaEngine.LoadModule(string, out ModuleOrigin)"/> found a module.</summary>
public enum ModuleOrigin
{
    /// <summary>Source the host supplied at run time (a mod); wins over everything.</summary>
    Override,
    /// <summary>C# generated at build time.</summary>
    Compiled,
    /// <summary>Source from the host's loader, interpreted.</summary>
    Interpreted,
}

public sealed partial class LuaEngine
{
    private Dictionary<string, Value>? _loaded;

    /// <summary>Module sources that replace anything else of the same name, such as a mod overriding <c>quests</c> (design D3).</summary>
    public Dictionary<string, string> ModuleOverrides { get; } = new(StringComparer.Ordinal);

    /// <summary>Finds the source of a module that is neither overridden nor compiled; null if there is none.</summary>
    public Func<string, string?>? ModuleLoader { get; set; }

    /// <summary>Whether <see cref="LoadModule(string, out ModuleOrigin)"/> may use build-time compiled chunks (differential testing turns it off).</summary>
    public bool UseCompiledModules { get; set; } = true;

    /// <summary>Resolves a module, in order: overrides (mods), build-time compiled chunks, then the loader.</summary>
    public LuaClosure LoadModule(string name, out ModuleOrigin origin)
    {
        if (ModuleOverrides.TryGetValue(name, out var src))
        {
            origin = ModuleOrigin.Override;
            return Load(src);
        }

        if (UseCompiledModules && CompiledChunks.TryGet(name, out var chunk))
        {
            origin = ModuleOrigin.Compiled;
            return new LuaClosure(chunk.Proto, []);
        }

        if (ModuleLoader?.Invoke(name) is { } source)
        {
            origin = ModuleOrigin.Interpreted;
            return Load(source);
        }

        throw new LuaException($"module '{name}' not found");
    }

    public LuaClosure LoadModule(string name) => LoadModule(name, out _);

    /// <summary>Lua 5.1 <c>require</c>, minus <c>package.path</c>: loads a module once and caches its result (true if it returned nothing).</summary>
    public void OpenRequire()
    {
        _loaded ??= new Dictionary<string, Value>(StringComparer.Ordinal);
        Globals["require"] = new NativeFunction("require", (args, r) =>
        {
            if (args.Length == 0 || args[0].Ref is not string name) throw new LuaException("bad argument #1 to 'require' (string expected)");
            if (!_loaded.TryGetValue(name, out var v))
            {
                v = Call(LoadModule(name), Value.FromObject(name));
                if (v.IsNil) v = Value.True;
                _loaded[name] = v;
            }

            r[0] = v;
            return 1;
        });
    }
}
