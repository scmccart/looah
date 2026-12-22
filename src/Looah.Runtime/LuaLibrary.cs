namespace Looah;

/// <summary>
/// A set of functions and values a host installs into an engine with <see cref="LuaEngine.Open"/> (add-base-library
/// D1). A new engine has none: each library is opened deliberately, so a sandbox can be read from the host's setup code.
/// </summary>
/// <remarks>
/// The standard libraries are in <c>Looah.StdLib</c>; a host writes its own the same way. A library that needs to
/// reach outside the engine takes the port it uses as a constructor argument, so granting access is visible where the
/// library is created (host-ports R1).
/// </remarks>
public abstract class LuaLibrary
{
    /// <summary>The library's name, for messages.</summary>
    public abstract string Name { get; }

    /// <summary>
    /// Installs the library into <paramref name="engine"/>: sets its globals or its table. Installing it again
    /// installs fresh values, replacing what a script changed.
    /// </summary>
    public abstract void Install(LuaEngine engine);
}

/// <summary>Where <c>print</c> and other text output go (add-base-library D4, host-ports R1).</summary>
public interface ILuaOutput
{
    /// <summary>Writes <paramref name="text"/>: bytes, as Lua strings are, with the line ending included.</summary>
    void Write(ReadOnlySpan<byte> text);
}
