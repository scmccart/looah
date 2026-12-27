namespace Looah;

/// <summary>
/// Compiles hot Lua functions while they run (<see cref="LuaEngineOptions.Compiler"/>). looah's own is
/// <c>LuaIlCompiler</c>, in the package <c>Looah.IlTier</c>; nothing else can derive from this class. Several engines can
/// share one.
/// </summary>
public abstract class LuaRuntimeCompiler
{
    internal LuaRuntimeCompiler()
    {
    }

    /// <summary>The most compiled code, in estimated bytes, that one engine holds.</summary>
    internal abstract long CodeLimit { get; }

    /// <summary>What one call takes from a function's <see cref="LuaProto.Heat"/>; a loop's iteration takes 1.</summary>
    internal abstract int CallHeat { get; }

    /// <summary>
    /// What a function of <paramref name="length"/> instructions starts with in <see cref="LuaProto.Heat"/>: it is
    /// compiled when that is used up.
    /// </summary>
    internal abstract int HeatOf(int length);

    /// <summary>
    /// Asks for <paramref name="proto"/>, whose heat is used up, to be compiled. The result goes to
    /// <see cref="LuaProto.Compiled"/>, or to <see cref="LuaProto.CompiledCounting"/> if <paramref name="counting"/>,
    /// before this returns or later, from another thread. Sets the heat again: if there is no result by the time it is
    /// used up, this is called again.
    /// </summary>
    internal abstract void Request(LuaEngine engine, LuaProto proto, bool counting);
}
