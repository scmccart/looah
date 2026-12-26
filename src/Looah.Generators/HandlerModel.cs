namespace Looah.Generators;

/// <summary>How a delegate calls a Lua function (D-093).</summary>
/// <param name="Parameters">The delegate's parameters.</param>
/// <param name="Result">How the function's result crosses, or null for void.</param>
internal sealed record HandlerModel(EquatableArray<HandlerParameter> Parameters, Conversion? Result);

/// <param name="Type">Its type, as declared.</param>
/// <param name="Conversion">How it crosses, or null if <paramref name="Role"/> says that it doesn't by its type.</param>
/// <param name="Role">What the function gets for it.</param>
internal sealed record HandlerParameter(string Type, Conversion? Conversion, HandlerRole Role = HandlerRole.Value);

internal enum HandlerRole
{
    /// <summary>The value, converted.</summary>
    Value,

    /// <summary>The <c>object sender</c> of a .NET event: the object if the binding has it, or nil.</summary>
    Sender,

    /// <summary>Nil: the sender in a module, for which scripts have no object.</summary>
    Nil,

    /// <summary>A plain <c>EventArgs</c>, which says nothing: the function doesn't get it.</summary>
    LeftOut,
}

/// <summary>What a method does to an event.</summary>
internal enum EventForm
{
    /// <summary>Nothing: it is a method of the host's.</summary>
    None,

    /// <summary>It adds the function it takes.</summary>
    Add,

    /// <summary>It removes the function it takes.</summary>
    Remove,
}
