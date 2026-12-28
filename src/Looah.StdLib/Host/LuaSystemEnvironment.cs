namespace Looah;

/// <summary>
/// The process's own environment variables, for <c>os.getenv</c>. It decides
/// nothing: every variable is visible. A host that wants an allow-list wraps it in an <see cref="ILuaEnvironment"/> of
/// its own.
/// </summary>
// host-ports R5.
public sealed class LuaSystemEnvironment : ILuaEnvironment
{
    /// <inheritdoc/>
    public string? Get(string name) => Environment.GetEnvironmentVariable(name);
}
