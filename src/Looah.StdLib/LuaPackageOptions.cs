namespace Looah;

/// <summary>What the <c>package</c> library is given besides its module source (add-debug-and-package-libraries D2).</summary>
public sealed class LuaPackageOptions
{
    /// <summary>
    /// Modules the host replaces, by module name (<c>ai</c>, <c>ui.button</c>), with their source text: what a mod
    /// manager uses to override a game's own module (host-ports R10). The Lua loader tries them first, before
    /// build-time compiled modules and the module source; <c>package.preload</c> still comes before the Lua loader, as
    /// in 5.1. An override is compiled with the chunk name <c>=</c> plus the module name.
    /// </summary>
    /// <remarks>Copied when the library is created, so later changes to the dictionary don't reach scripts.</remarks>
    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>>? Overrides { get; init; }
}
