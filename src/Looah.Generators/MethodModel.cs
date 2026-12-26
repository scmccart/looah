using System.Linq;

namespace Looah.Generators;

/// <summary>What Lua values a type takes. Those of two families differ, but for the first two and the last.</summary>
internal enum LuaFamily
{
    /// <summary>Those that name one type. Tried before all else, as nothing says which strings and objects do.</summary>
    Type = -1,

    /// <summary>Unknown: a host's marshaler decides.</summary>
    Host,
    Boolean,
    Number,
    String,
    Table,
    Function,
    Thread,
    Object,

    /// <summary>All, or all but numbers, booleans and nil.</summary>
    Any,
}

/// <summary>The values a type takes, to tell overloads apart (D-091).</summary>
/// <param name="Family">Their kind.</param>
/// <param name="Level">Of two types of a family, the one with the lower level takes fewer.</param>
internal readonly record struct LuaForm(LuaFamily Family, int Level)
{
    /// <summary>The level of <c>LuaUserdata</c>, above every class.</summary>
    public const int AnyObject = 1;

    /// <summary>A copy of a table with known entries: of a <c>[LuaTable]</c> type. Lists and dictionaries come after it.</summary>
    public static readonly LuaForm Shape = new(LuaFamily.Table, 0);

    /// <summary>Any table, whatever is in it: a <c>LuaTable</c> or a view of one.</summary>
    public static readonly LuaForm AnyTable = new(LuaFamily.Table, 3);
}

/// <summary>How a parameter gets its value, and gives one back.</summary>
internal enum Passing
{
    Value,
    In,
    Ref,
    Out,

    /// <summary>A <c>params</c> array: the remaining arguments.</summary>
    Rest,

    /// <summary>The same, as a read-only span.</summary>
    RestSpan,

    /// <summary>A span of a list's items, which are stored back.</summary>
    Span,
    ReadOnlySpan,

    /// <summary>A read-only span of <c>char</c>, of a <c>string</c>.</summary>
    Characters,

    /// <summary>A read-only span of <c>byte</c>, of a <c>LuaString</c>.</summary>
    Bytes,

    /// <summary>Not at all: the argument names a type argument of a generic method.</summary>
    TypeArgument,
}

/// <param name="Conversion">How its value crosses, or that of an item of a span or a <c>params</c> parameter.</param>
/// <param name="Passing">How it is passed.</param>
/// <param name="Default">The expression for nil and for a missing argument, or null if it isn't optional.</param>
internal sealed record ParameterModel(Conversion Conversion, Passing Passing, string? Default = null)
{
    public bool IsArgument => Passing != Passing.Out;

    public bool IsResult => Passing is Passing.Ref or Passing.Out;

    public bool IsRest => Passing is Passing.Rest or Passing.RestSpan;

    /// <summary>Whether it takes a list.</summary>
    public bool IsList => Passing is Passing.Span or Passing.ReadOnlySpan;

    /// <summary>Whether a call can leave it out.</summary>
    public bool IsOptional => Default is not null || IsRest || (!IsList && !IsType && (Conversion.TakesNil || Conversion.TakesAll));

    /// <summary>Whether its argument names a type.</summary>
    public bool IsType => Passing == Passing.TypeArgument;

    public LuaForm Takes => IsList ? new(LuaFamily.Table, 1) : IsType ? new(LuaFamily.Type, 0) : Conversion.Takes;

    /// <summary>The expression for nil, or null if nil is converted as other values are.</summary>
    public string? Nil =>
        Default ?? (!IsRest && !IsList && Conversion is { Kind: ConversionKind.BuiltIn or ConversionKind.Binding, Null: not NullForm.None } ? "null" : null);

    /// <summary>
    /// What converting its argument costs, to try the cheap ones first (D-091): nothing to allocate, a string, or a table.
    /// </summary>
    public int Cost =>
        IsType ? 0
        : IsRest || IsList || Conversion.Kind is not (ConversionKind.BuiltIn or ConversionKind.Binding) ? 2
        : Conversion.Type == "string" ? 1
        : 0;
}

/// <summary>The methods of one name, or for one event. If there are several, they are overloads.</summary>
/// <param name="Name">What scripts call them, or the event.</param>
/// <param name="IsCounted">
/// Whether the number of arguments rules some out. Not for an operator, which always gets its operands, whatever they are.
/// </param>
/// <param name="Overloads">The methods. The resolver puts them in the order to try them.</param>
internal sealed record MethodGroup(string Name, bool IsCounted, EquatableArray<MethodModel> Overloads);

/// <param name="Name">What scripts call it, or a metamethod's event.</param>
/// <param name="Display">What the host calls it, for messages.</param>
/// <param name="Target">What to call: <c>self.Heal</c>, a static method's full name, <c>new Player</c>, or an operator.</param>
/// <param name="Self">How it gets the object.</param>
/// <param name="Parameters">Its parameters, without the object's.</param>
/// <param name="Result">How the result crosses, or null for void.</param>
/// <param name="Place">Where it is declared.</param>
internal sealed record MethodModel(
    string Name, string Display, string Target, SelfForm Self, EquatableArray<ParameterModel> Parameters, Conversion? Result, SourcePlace Place)
{
    /// <summary>The object as a static method's first argument, cast to its type if that is another.</summary>
    public string SelfArgument { get; init; } = "self";

    /// <summary>What it does if <see cref="Target"/> is an event. It then takes the function as its only parameter.</summary>
    public EventForm Event { get; init; }

    /// <summary>Whether it returns a task, which the script waits for. <see cref="Result"/> is then the task's, if it has one.</summary>
    public bool IsAwaited { get; init; }

    /// <summary>Whether no other overload takes as many arguments, so that its errors can name the wrong one. Set by the resolver.</summary>
    public bool IsAlone { get; init; }

    /// <summary>Lua's argument that the first parameter gets.</summary>
    public int First => Self is SelfForm.Instance or SelfForm.FirstArgument ? 1 : 0;

    /// <summary>The parameters that take an argument.</summary>
    public ParameterModel[] Arguments => Parameters.Where(p => p.IsArgument).ToArray();

    /// <summary>The fewest arguments of a call, without the object.</summary>
    public int Min => Arguments.Select((p, i) => p.IsOptional ? 0 : i + 1).DefaultIfEmpty().Max();

    /// <summary>The most, which <c>params</c> has no limit for.</summary>
    public int Max => Arguments is var arguments && arguments.Any(p => p.IsRest) ? int.MaxValue : arguments.Length;
}

internal enum SelfForm
{
    /// <summary>The object is what the method is called on.</summary>
    Instance,

    /// <summary>The object is a static method's first argument.</summary>
    FirstArgument,

    /// <summary>There is none: a constructor or static method, which scripts call on the class object.</summary>
    Static,

    /// <summary>The object is the module, which scripts don't pass.</summary>
    Module,

    /// <summary>All of Lua's arguments are parameters, as in a metamethod, either operand of which can be the object.</summary>
    None,

    /// <summary>As <see cref="None"/>, but the target is a C# operator, which can't be called by name.</summary>
    Operator,

    /// <summary>The method takes the call context and reads the arguments itself.</summary>
    Context,
}
