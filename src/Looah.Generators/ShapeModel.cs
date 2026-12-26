using System.Collections.Generic;
using System.Linq;

namespace Looah.Generators;

/// <summary>A <c>[LuaTable]</c> type to generate a conversion for.</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in.</param>
/// <param name="Declaration">Its own declaration.</param>
/// <param name="Type">Its full name.</param>
/// <param name="Name">Its name in messages.</param>
/// <param name="HidesBase">Whether a base class has a conversion too.</param>
/// <param name="Members">What its table has, in order.</param>
/// <param name="Arguments">What the constructor is given.</param>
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
    EquatableArray<ShapeArgument> Arguments,
    bool RefusesOthers,
    string? Extra,
    bool IsRefused) : TypeModel(Namespace, Containers, Declaration, Type)
{
    /// <summary>What the object initializer sets, and to what.</summary>
    public IEnumerable<(string Member, ShapeArgument Value)> Initialized => Members
        .Select((member, i) => (member.Member, Value: member.Role switch
        {
            ShapeRole.Initializer => new ShapeArgument(i, null),
            ShapeRole.RequiredArgument => Arguments.First(a => a.Member == i),
            _ => null,
        }))
        .Where(m => m.Value is not null)
        .Select(m => (m.Member, m.Value!));
}

/// <summary>A value the object is made with.</summary>
/// <param name="Member">The index of the member whose value it is, or null for none.</param>
/// <param name="Fallback">What it is if there is no member, or the table lacks it. Null if it is then null, or an error.</param>
internal sealed record ShapeArgument(int? Member, string? Fallback);

/// <param name="Name">Its key in the table.</param>
/// <param name="Display">What the host calls it, for messages.</param>
/// <param name="Member">Its name in C#.</param>
/// <param name="Conversion">How its value crosses.</param>
/// <param name="Role">How it gets its value.</param>
/// <param name="IsRequired">Whether the table must have it.</param>
/// <param name="Init">What sets it once the object is made, if it is <c>init</c>.</param>
/// <param name="Place">Where it is declared.</param>
internal sealed record ShapeMember(
    string Name, string Display, string Member, Conversion Conversion, ShapeRole Role, bool IsRequired, InitSetter? Init, SourcePlace Place)
{
    /// <summary>How it is read: a missing key is null unless it is required.</summary>
    public Conversion Read => IsRequired ? Conversion : Conversion.Optional;
}

/// <summary>
/// The setter of an <c>init</c> property, which C# lets nothing but an initializer call, where it can't be skipped if the
/// table lacks the key.
/// </summary>
/// <param name="Owner">The type that declares it.</param>
/// <param name="Method">Its name in metadata.</param>
/// <param name="IsStruct">Whether the type is a struct, which goes by reference.</param>
internal sealed record InitSetter(string Owner, string Method, bool IsStruct);

internal enum ShapeRole
{
    /// <summary>From an argument of the constructor.</summary>
    Argument,

    /// <summary>The same, and in the object initializer too, which C# wants for a <c>required</c> member.</summary>
    RequiredArgument,

    /// <summary>In the object initializer.</summary>
    Initializer,

    /// <summary>By assigning to it, if the table has it.</summary>
    Assigned,

    /// <summary>Not at all: it is only written to the table.</summary>
    None,
}
