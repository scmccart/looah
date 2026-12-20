using System.Collections;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Looah.Spikes.Generators;

/// <summary>An immutable array with value equality, so pipeline models compare by content and cache.</summary>
internal readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
    where T : IEquatable<T>
{
    private readonly ImmutableArray<T> _items = items;

    public static readonly EquatableArray<T> Empty = new(ImmutableArray<T>.Empty);

    public ImmutableArray<T> Items => _items.IsDefault ? ImmutableArray<T>.Empty : _items;

    public int Length => Items.Length;

    public T this[int i] => Items[i];

    public bool Equals(EquatableArray<T> other) => Items.AsSpan().SequenceEqual(other.Items.AsSpan());

    public override bool Equals(object? obj) => obj is EquatableArray<T> o && Equals(o);

    public override int GetHashCode()
    {
        var h = 17;
        foreach (var item in Items) h = (h * 31) + (item?.GetHashCode() ?? 0);
        return h;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class EquatableArray
{
    public static EquatableArray<T> ToEquatable<T>(this IEnumerable<T> items)
        where T : IEquatable<T> => new(items.ToImmutableArray());
}

/// <summary>Where a diagnostic goes, without holding a <see cref="Location"/> (which isn't equatable across compilations).</summary>
internal sealed record DiagLocation(string Path, TextSpan Span, LinePositionSpan Lines)
{
    public static DiagLocation? From(Location? location) =>
        location?.SourceTree is null ? null : new(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span);

    public Location ToLocation() => Location.Create(Path, Span, Lines);
}

internal sealed record Diag(string Id, string Message, DiagLocation? Location);

internal enum ConvKind
{
    Double,
    Single,
    Int32,
    Int64,
    Int16,
    Byte,
    Boolean,
    String,
    Enum,
    Shape,
    TableView,
    Object,
    View,
    Marshaler,
    Array,
    List,
    Dictionary,
    LuaTable,
    LuaValue,
    Unresolved,
}

/// <summary>How one .NET type converts to and from Lua. Recursive for collections.</summary>
internal sealed record Conv(
    ConvKind Kind,
    string Type,
    string Display,
    bool NullableRef = false,
    bool NullableValue = false,
    Conv? Element = null,
    string? Target = null,
    EquatableArray<EnumMember> EnumMembers = default,
    bool EnumAsName = false,
    string? EnumUnderlying = null)
{
    /// <summary>The non-nullable form, used once a nil check has been made.</summary>
    public Conv NonNull => NullableRef || NullableValue ? this with { NullableRef = false, NullableValue = false, Type = StripNullable(Type) } : this;

    private static string StripNullable(string t) => t.EndsWith("?") ? t.Substring(0, t.Length - 1) : t;
}

internal sealed record EnumMember(string Name, string Value);

internal enum Unknown
{
    Ignore,
    Error,
    Capture,
}

internal sealed record ShapeMember(
    string Name,
    string Key,
    Conv Conv,
    bool Required,
    int CtorIndex,
    bool Settable,
    bool IsExtra);

internal sealed record ShapeModel(
    string Namespace,
    string Name,
    string Keyword,
    string Fqn,
    bool IsValueType,
    EquatableArray<ShapeMember> Members,
    int CtorParamCount,
    Unknown UnknownKeys,
    EquatableArray<Diag> Diags);

internal sealed record ViewMember(string Name, string Key, Conv Conv, bool HasSetter);

internal sealed record TableViewModel(
    string Namespace,
    string Name,
    string Fqn,
    EquatableArray<ViewMember> Members,
    EquatableArray<Diag> Diags);

/// <summary>A Lua-visible property. <c>Get</c>/<c>Set</c> are C# snippets; <c>{0}</c> in Set is the value.</summary>
internal sealed record LuaProp(string LuaName, Conv Conv, string? Get, string? Set);

internal sealed record Overload(string Call, EquatableArray<Conv> Params, Conv? Return);

internal sealed record MethodGroup(string LuaName, EquatableArray<Overload> Overloads);

internal sealed record Metamethod(string Event, string Method, EquatableArray<Conv> Params, Conv? Return);

internal sealed record ObjectModel(
    string Namespace,
    string Name,
    string Keyword,
    string Fqn,
    string TargetFqn,
    string TargetDisplay,
    bool IsView,
    int Dispatch,
    EquatableArray<LuaProp> Props,
    EquatableArray<MethodGroup> Methods,
    EquatableArray<Metamethod> Metamethods,
    EquatableArray<Diag> Diags);

internal sealed record TypeMapping(string From, string To) : IComparable<TypeMapping>
{
    public int CompareTo(TypeMapping other) => string.CompareOrdinal(From, other.From);
}

/// <summary>Assembly-wide context used to resolve <see cref="ConvKind.Unresolved"/> member types.</summary>
internal sealed record Resolution(EquatableArray<TypeMapping> Views, EquatableArray<TypeMapping> Marshalers);
