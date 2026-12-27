using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Looah.Generators;

/// <summary>A place in the source, without the syntax tree a <see cref="Location"/> would hold.</summary>
internal sealed record SourcePlace(string Path, TextSpan Span, LinePositionSpan Lines)
{
    /// <summary>For models that are only printed, so that a move in the source prints nothing again.</summary>
    public static readonly SourcePlace None = new("", default, default);

    public static SourcePlace Of(ISymbol symbol, SourcePlace fallback)
    {
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return location is null ? fallback : Of(location);
    }

    public static SourcePlace Of(Location location) =>
        new(location.SourceTree?.FilePath ?? "", location.SourceSpan, location.GetLineSpan().Span);

    public Location ToLocation() => Location.Create(Path, Span, Lines);

    /// <summary>The place in the host's code itself, where a <c>#pragma warning disable</c> applies.</summary>
    /// <param name="trees">The compilation's syntax trees by their paths.</param>
    public Location ToLocation(ILookup<string, SyntaxTree> trees) =>
        trees[Path].FirstOrDefault(t => Span.End <= t.Length) is { } tree ? Location.Create(tree, Span) : ToLocation();
}

/// <summary>A diagnostic as a value (types-and-errors R4). A descriptor holds no symbols, and equals one with the same text.</summary>
internal sealed record Problem(DiagnosticDescriptor Rule, SourcePlace Place, string Message)
{
    /// <summary>Whether a host can suppress it at its place, so that it has to be located in the code itself.</summary>
    public bool IsWarning => Rule.DefaultSeverity == DiagnosticSeverity.Warning;

    /// <summary>Reports a problem, if there is one: what a generator registers for its problems.</summary>
    public static void Report(SourceProductionContext context, Problem? problem)
    {
        if (problem is not null)
        {
            context.ReportDiagnostic(problem.ToDiagnostic());
        }
    }

    public Diagnostic ToDiagnostic() =>Diagnostic.Create(Rule, Place.ToLocation(), Message);

    public Diagnostic ToDiagnostic(ILookup<string, SyntaxTree> trees) => Diagnostic.Create(Rule, Place.ToLocation(trees), Message);
}

/// <summary>What the generator refuses. Listed in AnalyzerReleases.Unshipped.md too.</summary>
internal static class Diagnostics
{
    public static readonly DiagnosticDescriptor NoConversion = Rule("LUA001", "Type has no Lua conversion");
    public static readonly DiagnosticDescriptor Class = Rule("LUA002", "Class can't be bound to Lua");
    public static readonly DiagnosticDescriptor NameClash = Rule("LUA003", "Two members have one Lua name");
    public static readonly DiagnosticDescriptor Member = Rule("LUA004", "Member can't be bound to Lua");
    public static readonly DiagnosticDescriptor Metamethod = Rule("LUA005", "Method doesn't fit its metamethod");
    public static readonly DiagnosticDescriptor Include = Rule("LUA006", "Included member not found");
    public static readonly DiagnosticDescriptor Marshaler = Rule("LUA007", "Marshaler doesn't fit");
    public static readonly DiagnosticDescriptor Table = Rule("LUA008", "Type can't be converted to a Lua table");

    public static readonly DiagnosticDescriptor Copy = Rule("LUA009", "Property copies a collection each time it is read", DiagnosticSeverity.Warning);

    public static readonly DiagnosticDescriptor TableView = Rule("LUA010", "Type can't be a view of a Lua table");

    public static readonly DiagnosticDescriptor Enum = Rule("LUA011", "Enum can't be given to Lua");
    public static readonly DiagnosticDescriptor Module = Rule("LUA012", "Class can't be a Lua module");
    public static readonly DiagnosticDescriptor Contract = Rule("LUA013", "Interface can't be a Lua contract");

    public static readonly DiagnosticDescriptor Scripts = Rule("LUA014", "Class can't be a set of Lua scripts");
    public static readonly DiagnosticDescriptor ScriptSyntax = Rule("LUA015", "Lua script has a syntax error");
    public static readonly DiagnosticDescriptor ScriptText = Rule("LUA016", "Lua script isn't UTF-8 text");
    public static readonly DiagnosticDescriptor LongFunction = Rule("LUA017", "Lua function is too long to compile", DiagnosticSeverity.Info);

    private static DiagnosticDescriptor Rule(string id, string title, DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        new(id, title, "{0}", "Looah.Interop", severity, isEnabledByDefault: true);
}
