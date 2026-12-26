namespace Looah.Generators;

/// <summary>A <c>[LuaTable]</c> type to generate a conversion for.</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in.</param>
/// <param name="Declaration">Its own declaration.</param>
/// <param name="Type">Its full name.</param>
/// <param name="Name">Its name in messages.</param>
/// <param name="HidesBase">Whether a base class has a conversion too.</param>
/// <param name="Members">What its table has, in order.</param>
/// <param name="Arguments">The constructor's arguments, given the members' values <c>m0</c>, <c>m1</c> and so on.</param>
/// <param name="RefusesOthers">Whether a key no member has is an error.</param>
/// <param name="Extra">The member that gets the other entries, or null.</param>
/// <param name="IsRefused">Whether a member is refused. Then the conversion only stands in, so that code that names it has no errors.</param>
internal sealed record ShapeModel(
    string Namespace,
    EquatableArray<string> Containers,
    string Declaration,
    string Type,
    string Name,
    bool HidesBase,
    EquatableArray<ShapeMember> Members,
    EquatableArray<string> Arguments,
    bool RefusesOthers,
    string? Extra,
    bool IsRefused) : TypeModel(Namespace, Containers, Declaration, Type);

/// <param name="Name">Its key in the table.</param>
/// <param name="Display">What the host calls it, for messages.</param>
/// <param name="Member">Its name in C#.</param>
/// <param name="Conversion">How its value crosses.</param>
/// <param name="Role">How it gets its value.</param>
/// <param name="IsRequired">Whether the table must have it.</param>
/// <param name="Place">Where it is declared.</param>
internal sealed record ShapeMember(
    string Name, string Display, string Member, Conversion Conversion, ShapeRole Role, bool IsRequired, SourcePlace Place)
{
    /// <summary>How it is read: a missing key is null unless it is required.</summary>
    public Conversion Read => IsRequired ? Conversion : Conversion.Optional;
}

internal enum ShapeRole
{
    /// <summary>From an argument of the constructor.</summary>
    Argument,

    /// <summary>In the object initializer, as <c>required</c> and <c>init</c> need.</summary>
    Initializer,

    /// <summary>By assigning to it, if the table has it.</summary>
    Assigned,

    /// <summary>Not at all: it is only written to the table.</summary>
    None,
}
