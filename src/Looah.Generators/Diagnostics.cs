using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Looah.Generators;

/// <summary>A place in the source, without the syntax tree a <see cref="Location"/> would hold.</summary>
internal sealed record SourcePlace(string Path, TextSpan Span, LinePositionSpan Lines)
{
    public static SourcePlace Of(ISymbol symbol, SourcePlace fallback)
    {
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return location is null ? fallback : Of(location);
    }

    public static SourcePlace Of(Location location) =>
        new(location.SourceTree?.FilePath ?? "", location.SourceSpan, location.GetLineSpan().Span);

    public Location ToLocation() => Location.Create(Path, Span, Lines);
}

/// <summary>A diagnostic as a value (types-and-errors R4). A descriptor holds no symbols, and equals one with the same text.</summary>
internal sealed record Problem(DiagnosticDescriptor Rule, SourcePlace Place, string Message)
{
    public Diagnostic ToDiagnostic() => Diagnostic.Create(Rule, Place.ToLocation(), Message);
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

    private static DiagnosticDescriptor Rule(string id, string title) =>
        new(id, title, "{0}", "Looah.Interop", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
