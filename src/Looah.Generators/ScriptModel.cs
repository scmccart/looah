namespace Looah.Generators;

/// <summary>A class marked <c>[LuaScripts]</c>.</summary>
/// <param name="Type">Its full name.</param>
/// <param name="Namespace">Its namespace, or empty.</param>
/// <param name="Containers">The declarations it is nested in.</param>
/// <param name="Declaration">Its own declaration.</param>
/// <param name="Folder">The folder as the attribute has it.</param>
/// <param name="Place">Where the attribute is.</param>
internal sealed record ScriptSetModel(
    string Type, string Namespace, EquatableArray<string> Containers, string Declaration, string Folder, SourcePlace Place);

/// <summary>What was read of a marked class: the model, or why it can't be a set.</summary>
internal sealed record ScriptSetResult(ScriptSetModel? Model, Problem? Problem);

/// <summary>A <c>.lua</c> file, compiled.</summary>
/// <param name="Path">The file.</param>
/// <param name="Source">The source text as a C# literal of bytes.</param>
/// <param name="Fingerprint">What the functions were made from, or 0 if there are none.</param>
/// <param name="Functions">The functions that have generated code.</param>
/// <param name="IsUsable">Whether it can be in a set.</param>
/// <param name="Problems">What is wrong with it, or worth knowing.</param>
internal sealed record ScriptModel(
    string Path, string Source, ulong Fingerprint, EquatableArray<GeneratedFunction> Functions, bool IsUsable, EquatableArray<Problem> Problems);

/// <summary>A Lua function as C#.</summary>
/// <param name="Index">Its place among the script's functions, in the order in which they start.</param>
/// <param name="Code">The method, named <c>F</c> and the index.</param>
/// <param name="Sites">How many of its instructions have a site.</param>
/// <param name="Entries">Where it can be entered, as the elements of a byte array with a bit for each instruction.</param>
internal sealed record GeneratedFunction(int Index, string Code, int Sites, string Entries);

/// <summary>A script in a set.</summary>
/// <param name="Set">The set.</param>
/// <param name="Class">The name of the class generated for it, which no other script of the set has.</param>
/// <param name="Module">The name <c>require</c> finds it by.</param>
/// <param name="ChunkName">The name in its messages.</param>
/// <param name="Script">The script.</param>
internal sealed record ScriptEntry(ScriptSetModel Set, string Class, string Module, string ChunkName, ScriptModel Script);

/// <summary>A set with its scripts, by module name.</summary>
internal sealed record ScriptSet(ScriptSetModel Model, EquatableArray<ScriptEntry> Scripts, EquatableArray<Problem> Problems);
