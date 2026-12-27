using System.Reflection;
using System.Xml.Linq;

namespace Looah.Architecture.Tests;

/// <summary>
/// The dependency rule in docs/architecture/README.md, as an exact list per project. It checks what each project file declares,
/// because the compiler drops unused references from an assembly. A new project or reference fails until it is listed here,
/// which is the moment to update the architecture docs.
/// </summary>
public class LayerTests
{
    private sealed record Layer(string[] Projects, string[] Packages);

    private static readonly Dictionary<string, Layer> Layers = new()
    {
        ["Looah.Frontend"] = new([], ["System.Memory"]),
        ["Looah.Runtime"] = new(["Looah.Frontend"], []),
        ["Looah.StdLib"] = new(["Looah.Runtime"], []),
        ["Looah.IlTier"] = new(["Looah.Runtime"], []),
        ["Looah.Generators"] = new([], ["Microsoft.CodeAnalysis.Analyzers", "Microsoft.CodeAnalysis.CSharp", "System.Memory"]),
    };

    private static readonly string Src = Path.Combine(
        typeof(LayerTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!, "src");

    public static TheoryData<string> Names => [.. Layers.Keys];

    [Fact]
    public void Every_project_in_src_is_a_known_layer()
    {
        var found = Directory.GetFiles(Src, "*.csproj", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension);
        Assert.Equal(Layers.Keys.Order(), found.Order());
    }

    [Theory, MemberData(nameof(Names))]
    public void Project_references_match_the_dependency_rule(string name) =>
        Assert.Equal(Layers[name].Projects, Included(name, "ProjectReference").Select(p => Path.GetFileNameWithoutExtension(p.Replace('\\', '/'))));

    [Theory, MemberData(nameof(Names))]
    public void Package_references_match_the_dependency_rule(string name) =>
        Assert.Equal(Layers[name].Packages, Included(name, "PackageReference").Order(StringComparer.Ordinal));

    [Fact]
    public void Generators_compile_the_front_end_in_from_source() =>
        Assert.Contains("../Looah.Frontend/**/*.cs", Included("Looah.Generators", "Compile"));

    [Fact]
    public void Internals_are_visible_to_these_only()
    {
        // The IL tier runs the interpreter's frames through its helpers, and reads the front end's IR (engine R1, R6).
        Assert.Equal(["Looah.Benchmarks", "Looah.Frontend.Tests", "Looah.IlTier", "Looah.Runtime", "Looah.Runtime.Tests"], Friends("Looah.Frontend"));
        Assert.Equal(["Looah.AotHarness", "Looah.Benchmarks", "Looah.Conformance.Tests", "Looah.IlTier", "Looah.Runtime.Tests"], Friends("Looah.Runtime"));
    }

    [Fact]
    public void Runtime_internals_are_not_visible_to_the_standard_library()
    {
        // host-ports R9: anything the library needs, a host's own library needs too.
        Assert.DoesNotContain("Looah.StdLib", Included("Looah.Runtime", "InternalsVisibleTo"));
        var sources = Directory.GetFiles(Path.Combine(Src, "Looah.Runtime"), "*.cs", SearchOption.AllDirectories);
        Assert.DoesNotContain(sources, f => File.ReadAllText(f).Contains("InternalsVisibleTo(\"Looah.StdLib"));
    }

    [Fact]
    public void Standard_library_internals_are_visible_only_to_its_tests()
    {
        // host-ports R9 (D-072): test hooks for the library's own tests, and nothing else.
        Assert.All(Included("Looah.StdLib", "InternalsVisibleTo"), name => Assert.Equal("Looah.StdLib.Tests", name));
        // Hand-written sources only: obj/ holds the attribute the project file generates.
        var root = Path.Combine(Src, "Looah.StdLib");
        var sources = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar)[0] is not ("obj" or "bin"));
        Assert.DoesNotContain(sources, f => File.ReadAllText(f).Contains("InternalsVisibleTo(", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Friends(string project) => Included(project, "InternalsVisibleTo").Order(StringComparer.Ordinal);

    private static IEnumerable<string> Included(string project, string item) =>
        XDocument.Load(Path.Combine(Src, project, project + ".csproj")).Descendants(item).Select(e => (string)e.Attribute("Include")!);
}
