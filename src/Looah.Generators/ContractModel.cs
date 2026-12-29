namespace Looah.Generators;

/// <summary>An interface marked <c>[LuaContract]</c>, to generate a class for that implements it with a Lua table.</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in.</param>
/// <param name="Declaration">The declaration of the class generated beside it.</param>
/// <param name="Type">The interface's full name.</param>
/// <param name="Name">The class's name in C#.</param>
/// <param name="Display">The interface's name in messages.</param>
/// <param name="PassSelf">Whether functions get the table first.</param>
/// <param name="Members">The members to implement: its own first, then those of the interfaces it extends.</param>
/// <param name="IsRefused">
/// Whether a member can't be implemented. Then all of them only stand in, so that the compiler doesn't miss them too.
/// </param>
internal sealed record ContractModel(
    string Namespace,
    EquatableArray<string> Containers,
    string Declaration,
    string Type,
    string Name,
    string Display,
    bool PassSelf,
    EquatableArray<ContractMember> Members,
    bool IsRefused) : TypeModel(Namespace, Containers, Declaration, Type);

/// <param name="Name">What scripts call it.</param>
/// <param name="Display">What the host calls it, for messages.</param>
/// <param name="Form">What it is.</param>
/// <param name="Declaration">
/// Its declaration as an explicit implementation, without accessors. Parameters are named a0, a1 and so on.
/// </param>
/// <param name="Owner">The interface that declares it.</param>
/// <param name="Member">Its name in C#.</param>
/// <param name="Accessors">The accessors to implement.</param>
/// <param name="Parameters">How a method's arguments cross.</param>
/// <param name="Arguments">The arguments of a C# call that passes a method's parameters on.</param>
/// <param name="Result">How the method's result or the property's value crosses. Null for void, and if it is refused.</param>
/// <param name="IsOptional">Whether the interface has a body, for a table without the member.</param>
/// <param name="IsLeftOutIfOdd">
/// Whether it is left to its body if it has a type without a conversion: it is another assembly's, where the host can't mark
/// it.
/// </param>
/// <param name="Place">Where it is declared.</param>
internal sealed record ContractMember(
    string Name,
    string Display,
    ContractForm Form,
    string Declaration,
    string Owner,
    string Member,
    EquatableArray<string> Accessors,
    EquatableArray<Conversion> Parameters,
    string Arguments,
    Conversion? Result,
    bool IsOptional,
    bool IsLeftOutIfOdd,
    SourcePlace Place)
{
    /// <summary>
    /// <c>Task</c> or <c>ValueTask</c> if it is a method that returns one, whose function runs as a job, or null.
    /// <see cref="Result"/> is then the task's, if it has one.
    /// </summary>
    public string? Task { get; init; }
}

/// <summary>What a member of a contract is.</summary>
internal enum ContractForm
{
    /// <summary>A method, which calls a function.</summary>
    Method,

    /// <summary>A property, which reads and writes an entry.</summary>
    Property,

    /// <summary>Another member, which is refused.</summary>
    Other,
}
