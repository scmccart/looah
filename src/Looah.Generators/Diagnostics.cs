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

/// <summary>A diagnostic as a value (types-and-errors R4).</summary>
internal sealed record Problem(string Id, SourcePlace Place, string Message)
{
    public Diagnostic ToDiagnostic() => Diagnostic.Create(Diagnostics.Descriptor(Id), Place.ToLocation(), Message);
}

/// <summary>What the generator refuses. Listed in AnalyzerReleases.Unshipped.md too.</summary>
internal static class Diagnostics
{
    public const string NoConversion = "LUA001";
    public const string Class = "LUA002";
    public const string NameClash = "LUA003";
    public const string Member = "LUA004";
    public const string Metamethod = "LUA005";
    public const string Include = "LUA006";
    public const string Marshaler = "LUA007";

    private static readonly DiagnosticDescriptor NoConversionRule = Rule(NoConversion, "Type has no Lua conversion");
    private static readonly DiagnosticDescriptor ClassRule = Rule(Class, "Class can't be bound to Lua");
    private static readonly DiagnosticDescriptor NameClashRule = Rule(NameClash, "Two members have one Lua name");
    private static readonly DiagnosticDescriptor MemberRule = Rule(Member, "Member can't be bound to Lua");
    private static readonly DiagnosticDescriptor MetamethodRule = Rule(Metamethod, "Method doesn't fit its metamethod");
    private static readonly DiagnosticDescriptor IncludeRule = Rule(Include, "Included member not found");
    private static readonly DiagnosticDescriptor MarshalerRule = Rule(Marshaler, "Marshaler doesn't fit");

    public static DiagnosticDescriptor Descriptor(string id) => id switch
    {
        NoConversion => NoConversionRule,
        Class => ClassRule,
        NameClash => NameClashRule,
        Member => MemberRule,
        Metamethod => MetamethodRule,
        Include => IncludeRule,
        _ => MarshalerRule,
    };

    private static DiagnosticDescriptor Rule(string id, string title) =>
        new(id, title, "{0}", "Looah.Interop", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
