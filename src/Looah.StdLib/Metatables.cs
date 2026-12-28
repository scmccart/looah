namespace Looah;

/// <summary>
/// The metatable rules the libraries that change metatables share: <c>setmetatable</c>, <c>debug.setmetatable</c> and
/// <c>package.seeall</c>.
/// </summary>
internal static class Metatables
{
    /// <summary>
    /// A metatable argument: a table, or nil given explicitly (lbaselib's and ldblib's "nil or table expected"), as null.
    /// </summary>
    public static LuaTable? CheckArgument(ref LuaCallContext c, int index)
    {
        var mt = c[index];
        if (!(mt.IsTable || (mt.IsNil && c.ArgumentCount > index)))
        {
            c.ThrowArgumentError(index, "nil or table expected");
        }

        return mt.IsNil ? null : mt.AsTable();
    }

    /// <summary>The field <paramref name="key"/> of a value's metatable, read raw (<c>luaL_getmetafield</c>); nil without a metatable.</summary>
    public static LuaValue Field(LuaEngine engine, LuaValue value, LuaString key) =>
        engine.GetMetatable(value)?.RawGet(key) ?? default;

    /// <summary>
    /// Raises "cannot change a protected metatable" when <paramref name="mt"/> has a <c>__metatable</c> field: a script
    /// may not replace or rewrite a metatable its owner protected. <c>debug.setmetatable</c> is the one way past it.
    /// </summary>
    public static void ThrowIfProtected(ref LuaCallContext c, LuaTable? mt)
    {
        if (mt is not null && !mt.RawGet(c.Engine.CreateString("__metatable")).IsNil)
        {
            c.ThrowError("cannot change a protected metatable");
        }
    }
}
