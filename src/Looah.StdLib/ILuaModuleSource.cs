namespace Looah;

/// <summary>
/// Where <c>require</c>'s Lua loader finds module text (add-debug-and-package-libraries D1, host-ports R3, R4): one
/// read, by path. The host passes one to <see cref="LuaLibraries.Package"/>; without it only <c>package.preload</c>
/// and the host's overrides find modules.
/// </summary>
/// <remarks>
/// The loader builds each candidate from a <c>package.path</c> template and passes it through
/// <see cref="LuaPath.TryNormalize(ReadOnlySpan{byte}, out string?)"/> before asking, so the path <see cref="TryRead"/> gets is always
/// relative, with <c>/</c> separators and no <c>..</c>. Candidates the policy refuses are never asked for. A miss is
/// <see langword="false"/>, not an exception; an exception that escapes becomes a Lua error (D-061).
/// </remarks>
public interface ILuaModuleSource
{
    /// <summary>Reads the module at <paramref name="path"/>, such as <c>ui/button.lua</c>.</summary>
    /// <param name="path">The policy-approved path.</param>
    /// <param name="maxLength">
    /// The longest source the loader accepts: the engine's <see cref="LuaEngineOptions.MaxStringLength"/>. A source
    /// that reads its module need read no more than one byte past it: the loader refuses any longer result with a
    /// catchable error ("memory allocation error: block too big"), so a huge file costs at most that much.
    /// </param>
    /// <param name="source">The module's source text; empty on a miss.</param>
    /// <returns>Whether the module is there.</returns>
    bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source);
}
