using System.Reflection;
using System.Text.RegularExpressions;

namespace Looah.Architecture.Tests;

/// <summary>
/// The adapters that reach the real system are the host's to choose (host-ports R1, R5, add-host-libraries D3): no
/// product source outside <c>src/Looah.StdLib/Host/</c> names them, so no library can pick one for itself. Tests and
/// the samples in <c>docs/guide/</c> may.
/// </summary>
public sealed partial class HostAdapterTests
{
    private static readonly string Src = Path.Combine(
        typeof(HostAdapterTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!, "src");

    [Fact]
    public void Only_host_code_names_the_system_adapters()
    {
        var host = Path.Combine(Src, "Looah.StdLib", "Host") + Path.DirectorySeparatorChar;
        var offenders = Directory.GetFiles(Src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(host, StringComparison.Ordinal))
            .Where(f => !Path.GetRelativePath(Src, f).Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .Where(f => Adapter().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(Src, f));
        Assert.Empty(offenders);
    }

    [Fact]
    public void The_adapters_are_where_the_check_looks()
    {
        foreach (var name in new[] { "LuaFolder", "LuaSystemEnvironment", "LuaSystemProcess" })
        {
            Assert.True(File.Exists(Path.Combine(Src, "Looah.StdLib", "Host", name + ".cs")), name);
        }
    }

    [GeneratedRegex(@"\b(LuaFolder|LuaSystemEnvironment|LuaSystemProcess)\b")]
    private static partial Regex Adapter();
}
