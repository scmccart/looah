namespace Looah;

/// <summary>
/// A .NET object that holds Lua values, or memory a script made it allocate, where the engine can't see them: a
/// library's state, or what a userdata wraps. The engine asks it when it measures its memory
/// (<see cref="LuaEngineOptions.MaxMemory"/>).
/// </summary>
/// <remarks>
/// Found through a userdata's <see cref="LuaUserdata.Value"/>, through the target of a <see cref="LuaHostFunction"/>
/// delegate, or registered with <see cref="LuaEngine.AddMemoryHolder"/>.
/// </remarks>
public interface ILuaMemoryHolder
{
    /// <summary>Reports what this object holds. Must not call Lua or change anything.</summary>
    void MeasureMemory(LuaMemoryMeter meter);
}

/// <summary>What an <see cref="ILuaMemoryHolder"/> reports to.</summary>
public readonly ref struct LuaMemoryMeter
{
    private readonly MemoryTrace _trace;

    internal LuaMemoryMeter(MemoryTrace trace) => _trace = trace;

    /// <summary>Counts a value the holder keeps, and all it reaches, once however often it is reported.</summary>
    public void Add(LuaValue value) => _trace.Mark(value);

    /// <summary>Counts memory that isn't a Lua value, such as a buffer.</summary>
    public void AddBytes(long bytes) => _trace.AddBytes(bytes);
}
