namespace Looah;

/// <summary>
/// Gives the next piece of a chunk's source to <see cref="LuaEngine.Load(LuaSourceReader, string, LuaTable?)"/>, or an
/// empty span at its end, after which it isn't called again.
/// </summary>
/// <remarks>The engine copies each piece before it asks for the next, so a reader may fill the same buffer every time.</remarks>
public delegate ReadOnlySpan<byte> LuaSourceReader();
