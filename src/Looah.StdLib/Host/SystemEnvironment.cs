namespace Looah;

/// <summary>
/// The process's own environment variables, for <c>os.getenv</c> (add-host-libraries D3, host-ports R5). It decides
/// nothing: every variable is visible. A host that wants an allow-list wraps it in an <see cref="ILuaEnvironment"/> of
/// its own.
/// </summary>
public sealed class SystemEnvironment : ILuaEnvironment
{
    /// <inheritdoc/>
    public string? Get(string name) => Environment.GetEnvironmentVariable(name);
}
