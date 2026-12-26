using System.Runtime.CompilerServices;

namespace Looah.Tests;

/// <summary>
/// Runs a whole test project on the runtime compiler (engine R1): with the environment variable <c>LOOAH_TIER</c> set to
/// <c>compiled</c> or <c>warming</c>, the helpers that make engines for tests give them one. CI runs the runtime's and the
/// library's tests that way as well as in the interpreter. The other test projects that use this file link it.
/// </summary>
internal static class TestTier
{
    private static readonly LuaRuntimeCompiler? Chosen = Environment.GetEnvironmentVariable("LOOAH_TIER") switch
    {
        null or "" or "interpreter" => null,
        var name => Create(name) ?? throw new InvalidOperationException($"LOOAH_TIER: no tier '{name}' here."),
    };

    /// <summary>
    /// The compiler of the tier <paramref name="name"/>, or null without dynamic code. "compiled" compiles every function
    /// when it first runs, and "warming" soon after, so that functions change tiers while they run. Both compile on the
    /// engine's thread, so that a run repeats, and throw what the compiler would otherwise hide.
    /// </summary>
    public static LuaRuntimeCompiler? Create(string name)
    {
        if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsEnabled)
        {
            return name switch
            {
                "compiled" => new LuaIlCompiler(Options(calls: 0, iterations: 0)),
                "warming" => new LuaIlCompiler(Options(calls: 3, iterations: 30)),
                _ => null,
            };
        }

        return null;
    }

    private static LuaIlCompilerOptions Options(int calls, int iterations) =>
        new() { CallThreshold = calls, LoopThreshold = iterations, Background = false, ThrowOnFailure = true };

    /// <summary><paramref name="options"/>, or the defaults, on the chosen tier unless they have a compiler.</summary>
    public static LuaEngineOptions With(LuaEngineOptions? options)
    {
        options ??= new LuaEngineOptions();
        return Chosen is null || options.Compiler is not null ? options : options with { Compiler = Chosen };
    }
}
