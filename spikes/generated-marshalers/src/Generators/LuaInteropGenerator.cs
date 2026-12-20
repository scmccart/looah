using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Spikes.Generators;

/// <summary>
/// Generates Lua marshalers (design D3–D5, D7): table shapes, table views, and
/// Lua-facing objects and views. Incremental: each attributed type becomes an
/// equatable model; assembly-wide context (views, assembly marshalers) is
/// collected separately and combined at output.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LuaInteropGenerator : IIncrementalGenerator
{
    private const string Ns = "Looah.Spikes.Interop.";

    public static class Steps
    {
        public const string Shapes = nameof(Shapes);
        public const string TableViews = nameof(TableViews);
        public const string Objects = nameof(Objects);
        public const string Views = nameof(Views);
        public const string Resolution = nameof(Resolution);
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        static bool IsType(SyntaxNode n, CancellationToken _) => n is TypeDeclarationSyntax;

        var shapes = context.SyntaxProvider
            .ForAttributeWithMetadataName(Ns + "LuaTableAttribute", IsType, Analysis.Shape)
            .WithTrackingName(Steps.Shapes);
        var tableViews = context.SyntaxProvider
            .ForAttributeWithMetadataName(Ns + "LuaTableViewAttribute", IsType, Analysis.TableView)
            .WithTrackingName(Steps.TableViews);
        var objects = context.SyntaxProvider
            .ForAttributeWithMetadataName(Ns + "LuaObjectAttribute", IsType, Analysis.Object)
            .WithTrackingName(Steps.Objects);
        var views = context.SyntaxProvider
            .ForAttributeWithMetadataName(Ns + "LuaViewAttribute", IsType, Analysis.Object)
            .WithTrackingName(Steps.Views);

        var viewMap = views.Select((v, _) => new TypeMapping(v.TargetFqn, v.Fqn)).Collect();
        var resolution = context.CompilationProvider
            .Combine(viewMap)
            .Select((pair, _) => Analysis.ReadResolution(pair.Left, pair.Right))
            .WithTrackingName(Steps.Resolution);

        context.RegisterSourceOutput(shapes.Combine(resolution), (spc, pair) =>
        {
            var (m, r) = pair;
            var unresolved = new List<string>();
            var members = m.Members.Select(x => x with { Conv = Analysis.Resolve(x.Conv, r, unresolved) }).ToEquatable();
            if (!Report(spc, m.Diags, unresolved, m.Name)) return;
            spc.AddSource(Hint(m.Fqn), Emitter.Shape(m with { Members = members }));
        });

        context.RegisterSourceOutput(tableViews.Combine(resolution), (spc, pair) =>
        {
            var (m, r) = pair;
            var unresolved = new List<string>();
            var members = m.Members.Select(x => x with { Conv = Analysis.Resolve(x.Conv, r, unresolved) }).ToEquatable();
            if (!Report(spc, m.Diags, unresolved, m.Name)) return;
            spc.AddSource(Hint(m.Fqn), Emitter.TableView(m with { Members = members }));
        });

        RegisterEnums(context);

        context.RegisterSourceOutput(objects.Collect().Combine(views.Collect()).Combine(resolution), (spc, input) =>
        {
            var ((owned, viewModels), r) = input;
            foreach (var m in owned.Concat(viewModels))
            {
                var unresolved = new List<string>();
                Conv Res(Conv c) => Analysis.Resolve(c, r, unresolved);
                EquatableArray<MethodGroup> ResGroups(EquatableArray<MethodGroup> gs) => gs.Select(g => g with
                {
                    Overloads = g.Overloads.Select(o => o with
                    {
                        Params = o.Params.Select(p => p.Mode == ParamMode.TypeToken ? p : p with { Conv = Res(p.Conv) }).ToEquatable(),
                        Return = o.Return is null ? null : Res(o.Return),
                    }).ToEquatable(),
                }).ToEquatable();
                var resolved = m with
                {
                    Props = m.Props.Select(p => p with { Conv = Res(p.Conv) }).ToEquatable(),
                    StaticProps = m.StaticProps.Select(p => p with { Conv = Res(p.Conv) }).ToEquatable(),
                    Methods = ResGroups(m.Methods),
                    Statics = ResGroups(m.Statics),
                    Metamethods = m.Metamethods.Select(x => x with
                    {
                        Params = x.Params.Select(Res).ToEquatable(),
                        Return = x.Return is null ? null : Res(x.Return),
                    }).ToEquatable(),
                };
                if (!Report(spc, m.Diags, unresolved, m.Name)) continue;
                spc.AddSource(Hint(m.Fqn), Emitter.Object(resolved));
            }
        });
    }

    private static void RegisterEnums(IncrementalGeneratorInitializationContext context)
    {
        var enums = context.SyntaxProvider
            .ForAttributeWithMetadataName(Ns + "LuaEnumAttribute", static (n, _) => n is EnumDeclarationSyntax, Analysis.Enum)
            .WithTrackingName("Enums");
        context.RegisterSourceOutput(enums, static (spc, m) => spc.AddSource(Hint(m.Fqn), Emitter.EnumTable(m)));
    }

    private static string Hint(string fqn) => fqn.Replace("global::", "").Replace('<', '_').Replace('>', '_') + ".Lua.g.cs";

    /// <summary>Reports diagnostics; returns false if any error means the type shouldn't be emitted.</summary>
    private static bool Report(SourceProductionContext spc, EquatableArray<Diag> diags, List<string> unresolved, string typeName)
    {
        var ok = true;
        foreach (var d in diags)
        {
            spc.ReportDiagnostic(Diagnostic.Create(Descriptor(d.Id), d.Location?.ToLocation(), d.Message));
            ok = false;
        }

        foreach (var u in unresolved.Distinct())
        {
            spc.ReportDiagnostic(Diagnostic.Create(Descriptor("LUA001"), null,
                $"'{typeName}' uses '{u}', which has no Lua conversion: add [LuaMarshal], an assembly [LuaMarshaler], a [LuaView], or mark the type [LuaTable]/[LuaObject]"));
            ok = false;
        }

        return ok;
    }

    private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = new()
    {
        ["LUA001"] = new("LUA001", "Unsupported member type", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA002"] = new("LUA002", "Type must be partial and top-level", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA003"] = new("LUA003", "Ambiguous overloads", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA004"] = new("LUA004", "Invalid [LuaExtra] use", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA005"] = new("LUA005", "No usable constructor", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA006"] = new("LUA006", "Metamethod must be static", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA007"] = new("LUA007", "Invalid [LuaProperty] signature", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA102"] = new("LUA102", "Generic method needs registered instantiations", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
        ["LUA103"] = new("LUA103", "Unsupported parameter shape", "{0}", "LuaInterop", DiagnosticSeverity.Error, true),
    };

    private static DiagnosticDescriptor Descriptor(string id) => Descriptors[id];
}
