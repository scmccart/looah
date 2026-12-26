using System.Linq;
using Microsoft.CodeAnalysis;

namespace Looah.Generators;

/// <summary>How a type crosses between .NET and Lua.</summary>
internal enum ConversionKind
{
    /// <summary>By the runtime's <c>LuaConvert</c>.</summary>
    BuiltIn,

    /// <summary>Through the binding <see cref="Conversion.Target"/>.</summary>
    Binding,

    /// <summary>By the marshaler <see cref="Conversion.Target"/>.</summary>
    Marshaler,

    /// <summary>By the runtime's marshaler <see cref="Conversion.Target"/>, with those of <see cref="Conversion.Parts"/>.</summary>
    Collection,

    /// <summary>Live, by the runtime's marshaler <see cref="Conversion.Target"/> of the type, with those of <see cref="Conversion.Parts"/>.</summary>
    View,

    /// <summary>
    /// A function to a delegate, by the class <see cref="Conversion.Target"/> that is generated for
    /// <see cref="Conversion.Handler"/>. Only for events and parameters: there is no way back.
    /// </summary>
    Handler,

    /// <summary>None known from the type alone. The assembly may have a binding for it.</summary>
    Unknown,
}

/// <summary>Whether a type has a null of its own.</summary>
internal enum TypeForm
{
    Value,

    /// <summary>A <c>T?</c> of a value type.</summary>
    NullableValue,

    /// <summary>A reference type, which can be null whatever its annotation.</summary>
    Reference,
}

/// <summary>How a type's null and Lua's nil correspond.</summary>
internal enum NullForm
{
    /// <summary>nil is refused, or the conversion deals with it.</summary>
    None,

    /// <summary>A reference type marked nullable: nil is null.</summary>
    Reference,

    /// <summary>A nullable value type whose value a marshaler converts.</summary>
    Value,
}

/// <param name="Kind">Who converts.</param>
/// <param name="Type">The type converted, fully qualified, without the nullability in <paramref name="Null"/>.</param>
/// <param name="Display">The type in messages.</param>
/// <param name="Form">Whether <paramref name="Type"/> has a null.</param>
/// <param name="Null">What nil becomes.</param>
/// <param name="Target">The binding or marshaler, fully qualified, or empty.</param>
internal sealed record Conversion(ConversionKind Kind, string Type, string Display, TypeForm Form, NullForm Null, string Target)
{
    /// <summary>How what is in a collection crosses: its elements, or its keys and values.</summary>
    public EquatableArray<Conversion> Parts { get; init; }

    /// <summary>How a delegate calls the function, or null if this isn't one.</summary>
    public HandlerModel? Handler { get; init; }

    /// <summary>
    /// Whether it can be a dictionary's key: not if each conversion makes another object of it, or if it can be null, which
    /// has no key and whose .NET hash a script could make collide.
    /// </summary>
    public bool IsKey { get; init; }

    /// <summary>Whether the host asked for this conversion, so that a binding of the type doesn't replace it.</summary>
    public bool IsChosen { get; init; }

    /// <summary>The values it takes, but for nil.</summary>
    public LuaForm Takes { get; init; }

    /// <summary>
    /// How it is taken if a binding converts it. A class has a lower level than its bases and interfaces.
    /// </summary>
    public LuaForm TakesBound { get; init; }

    /// <summary>Whether it takes any value, nil too.</summary>
    public bool TakesAll => Kind == ConversionKind.BuiltIn && Type == RuntimeNames.Value;

    /// <summary>
    /// Whether nothing can be done with the type's default value: a struct that is a view of a table. A table that lacks one
    /// has to be refused at once, or the host finds out only at its first use, and not as a script's error.
    /// </summary>
    public bool IsUselessByDefault { get; init; }

    /// <summary>
    /// Whether a script that reads the value, or an element of it, gets a copy of a collection: slow, and what it changes is
    /// lost.
    /// </summary>
    public bool Copies => Kind == ConversionKind.Collection || (Kind == ConversionKind.View && Parts.Last().Copies);

    /// <summary>The type a variable for the converted value has.</summary>
    public string DeclaredType => Null == NullForm.None ? Type : Type + "?";

    /// <summary>Whether nil is null, and no error.</summary>
    public bool TakesNil => Null != NullForm.None || Form == TypeForm.NullableValue;

    /// <summary>The same, with nil as null.</summary>
    public Conversion Optional => TakesNil ? this : this with { Null = Form == TypeForm.Reference ? NullForm.Reference : NullForm.Value };

    private string PartArguments => string.Join(", ", Parts.Select(p => p.DeclaredType).Concat(Parts.Select(p => p.Marshaler)));

    /// <summary>The marshaler of <see cref="DeclaredType"/>, for code that takes one as a type argument.</summary>
    public string Marshaler
    {
        get
        {
            var own = Kind switch
            {
                ConversionKind.BuiltIn when Type == "string" => RuntimeNames.StringMarshaler,
                ConversionKind.BuiltIn => $"{RuntimeNames.ValueMarshaler}<{Type}>",
                ConversionKind.Binding => $"{RuntimeNames.BindingMarshaler}<{Type}, {Target}>",
                ConversionKind.Collection => $"{Target}<{PartArguments}>",
                ConversionKind.View => $"{Target}<{Type}, {PartArguments}>",
                ConversionKind.Handler => $"{RuntimeNames.HandlerMarshaler}<{Type}, {Target}>",
                _ => Target,
            };
            return Null switch
            {
                NullForm.Reference => $"{RuntimeNames.OptionalMarshaler}<{Type}, {own}>",
                NullForm.Value => $"{RuntimeNames.NullableMarshaler}<{Type}, {own}>",
                _ => own,
            };
        }
    }
}

/// <param name="Name">What scripts call it.</param>
/// <param name="Display">What the host calls it, for messages.</param>
/// <param name="Conversion">How its value crosses.</param>
/// <param name="Get">The expression that reads it, given <c>self</c>, or null.</param>
/// <param name="Set">What assigns to it, or null.</param>
/// <param name="Place">Where it is declared.</param>
internal sealed record PropertyModel(string Name, string Display, Conversion Conversion, string? Get, Setter? Set, SourcePlace Place);

/// <summary>The text around the value in the statement that assigns it: <c>self.X = </c>, or <c>SetX(self, </c> and <c>)</c>.</summary>
internal sealed record Setter(string Before, string After);

/// <summary>A type to add code to: everything the output depends on, and no symbols (pure-core R5).</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in, such as <c>partial class Outer</c>, from the outside in.</param>
/// <param name="Declaration">Its own declaration, such as <c>partial class Player</c>.</param>
/// <param name="Type">Its full name.</param>
internal abstract record TypeModel(string Namespace, EquatableArray<string> Containers, string Declaration, string Type);

/// <summary>What a marked class is to scripts.</summary>
internal enum BindingForm
{
    /// <summary>A <c>[LuaObject]</c>, which gets a nested binding.</summary>
    Object,

    /// <summary>A <c>[LuaBinding]</c>, which becomes the binding of another class.</summary>
    Binding,

    /// <summary>
    /// A <c>[LuaModule]</c>, which becomes a library. What it has is in <see cref="BindingModel.OfClass"/>: scripts pass it
    /// no object.
    /// </summary>
    Module,
}

/// <summary>A class to generate a binding for.</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in, such as <c>partial class Outer</c>, from the outside in.</param>
/// <param name="Declaration">Its own declaration, such as <c>partial class Player</c>.</param>
/// <param name="Type">Its full name.</param>
/// <param name="Form">What it is marked as.</param>
/// <param name="BoundType">The class bound.</param>
/// <param name="LuaName">The type's name to scripts.</param>
/// <param name="Identity">Whether an object keeps one userdata.</param>
/// <param name="Extends">The binding of a base class, or null.</param>
/// <param name="OfObjects">The members of the objects.</param>
/// <param name="OfClass">Those of the class object, with its constructors.</param>
/// <param name="Metamethods">The objects' metamethods, by event.</param>
internal sealed record BindingModel(
    string Namespace,
    EquatableArray<string> Containers,
    string Declaration,
    string Type,
    BindingForm Form,
    string BoundType,
    string LuaName,
    bool Identity,
    string? Extends,
    MemberSet OfObjects,
    MemberSet OfClass,
    EquatableArray<MethodGroup> Metamethods) : TypeModel(Namespace, Containers, Declaration, Type)
{
    /// <summary>
    /// The delegates that members take functions as, one for each class to generate: <see cref="Conversion.Target"/> is its
    /// name. Set by the resolver.
    /// </summary>
    public EquatableArray<Conversion> Handlers { get; init; }

    /// <summary>Whether what a module has goes in the globals, and not in a table of its own.</summary>
    public bool IsGlobal { get; init; }

    /// <summary>The binding's full name.</summary>
    public string Binding => Form == BindingForm.Object ? Type + "." + RuntimeNames.NestedBinding : Type;
}

/// <summary>What scripts reach by name on one thing.</summary>
internal sealed record MemberSet(EquatableArray<PropertyModel> Properties, EquatableArray<MethodGroup> Methods);

/// <summary>An enum to generate a class for, which makes its table.</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in.</param>
/// <param name="Declaration">The declaration of the class generated beside it.</param>
/// <param name="Type">The enum's full name.</param>
/// <param name="Values">Its values, in order.</param>
internal sealed record EnumModel(
    string Namespace,
    EquatableArray<string> Containers,
    string Declaration,
    string Type,
    EquatableArray<EnumValue> Values) : TypeModel(Namespace, Containers, Declaration, Type);

/// <param name="Name">What scripts call it.</param>
/// <param name="Number">Its number, as C#.</param>
internal sealed record EnumValue(string Name, string Number);

/// <summary>What reading a marked type gives.</summary>
/// <param name="Model">The type, or null if it is refused itself.</param>
/// <param name="Offered">What it converts for the assembly's other bindings, or null.</param>
/// <param name="Inherited">The members of the bindings it extends.</param>
/// <param name="Problems">What is refused.</param>
internal sealed record ReadResult(
    TypeModel? Model, BoundType? Offered, EquatableArray<InheritedMember> Inherited, EquatableArray<Problem> Problems)
{
    public static readonly ReadResult Nothing = new(null, null, default, default);

    public static ReadResult Refused(DiagnosticDescriptor rule, SourcePlace place, string message) =>
        Nothing with { Problems = new[] { new Problem(rule, place, message) }.ToEquatable() };
}

/// <summary>A class, the class of the assembly that binds it, and its name to scripts.</summary>
internal sealed record BoundType(string Type, string Binding, string LuaName);

/// <param name="Name">What scripts call it.</param>
/// <param name="Display">What the host calls it, for messages.</param>
internal sealed record InheritedMember(string Name, string Display);
