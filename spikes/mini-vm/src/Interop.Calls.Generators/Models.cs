using System.Collections;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace MiniVm.Interop.Generators;

/// <summary>An immutable array with value equality, so models cache in the incremental pipeline.</summary>
public readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
    where T : IEquatable<T>
{
    private readonly ImmutableArray<T> _items = items;

    public ImmutableArray<T> Items => _items.IsDefault ? ImmutableArray<T>.Empty : _items;

    public int Count => Items.Length;

    public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

    public override bool Equals(object? obj) => obj is EquatableArray<T> o && Equals(o);

    public override int GetHashCode()
    {
        var h = 17;
        foreach (var x in Items) h = (h * 31) + (x?.GetHashCode() ?? 0);
        return h;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class EquatableArray
{
    public static EquatableArray<T> ToEquatable<T>(this IEnumerable<T> items)
        where T : IEquatable<T> => new(items.ToImmutableArray());
}

/// <summary>A parameter: its name and fully qualified type.</summary>
public sealed record Param(string Name, string Type);

/// <summary>A contract member or exported method. <see cref="Returns"/> is null for void; <see cref="Async"/> is "", "Task" or "TaskOfT".</summary>
public sealed record Method(string Name, string LuaName, string? Returns, EquatableArray<Param> Params, string Async = "");

/// <summary>A diagnostic, kept as data so the model stays equatable (Location isn't).</summary>
public sealed record Diag(string Id, string Message, string File, int Start, int Length)
{
    public Diagnostic ToDiagnostic(DiagnosticDescriptor d) =>
        Diagnostic.Create(d, Location.Create(File, new Microsoft.CodeAnalysis.Text.TextSpan(Start, Length), default), Message);
}

/// <summary>A <c>[LuaContract]</c> interface or delegate, or a class with <c>[LuaExport]</c> methods.</summary>
public sealed record Target(
    string Kind,
    string Namespace,
    string Name,
    string Fqn,
    string Accessibility,
    bool PassSelf,
    EquatableArray<Method> Methods,
    EquatableArray<Diag> Diags);
