namespace MiniVm.Interop;

/// <summary>
/// Generates a typed adapter for a Lua object (interface: methods are called as <c>obj:Method(...)</c>) or a Lua
/// function (delegate). The adapter is <c>{Name}Lua.Wrap(engine, value)</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Delegate)]
public sealed class LuaContractAttribute : Attribute
{
    /// <summary>Interfaces only: pass the table as the first argument (<c>obj:m()</c>, the default) or not (<c>obj.m()</c>).</summary>
    public bool PassSelf { get; set; } = true;
}

/// <summary>
/// Exposes a static method of a <c>static partial class</c> to Lua; the generator adds <c>RegisterLua(LuaTable)</c>.
/// A method returning <see cref="Task"/> or <see cref="Task{TResult}"/> yields the calling coroutine until the task
/// completes (design D3/D4), so it must be called from a <see cref="LuaScheduler"/> coroutine.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LuaExportAttribute : Attribute;

/// <summary>The Lua-side name of a contract method or exported function.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LuaNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
