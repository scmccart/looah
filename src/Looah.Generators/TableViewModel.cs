namespace Looah.Generators;

/// <summary>A <c>[LuaTableView]</c> type to implement.</summary>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in.</param>
/// <param name="Declaration">Its own declaration.</param>
/// <param name="Type">Its full name.</param>
/// <param name="Name">Its name in C# without its containers, and in messages.</param>
/// <param name="Properties">The properties to implement, in order.</param>
internal sealed record TableViewModel(
    string Namespace,
    EquatableArray<string> Containers,
    string Declaration,
    string Type,
    string Name,
    EquatableArray<ViewProperty> Properties) : TypeModel(Namespace, Containers, Declaration, Type);

/// <param name="Name">Its key in the table.</param>
/// <param name="Display">What the host calls it, for messages.</param>
/// <param name="Declaration">Its declaration without accessors, whose modifiers and type have to be those the host wrote.</param>
/// <param name="Get">Its getter's modifiers and keyword, or null.</param>
/// <param name="Set">The same of its setter.</param>
/// <param name="Conversion">
/// How its value crosses. Null if it is refused: then its body only stands in, so that the compiler doesn't miss it too.
/// </param>
/// <param name="Place">Where it is declared.</param>
internal sealed record ViewProperty(
    string Name, string Display, string Declaration, string? Get, string? Set, Conversion? Conversion, SourcePlace Place);
