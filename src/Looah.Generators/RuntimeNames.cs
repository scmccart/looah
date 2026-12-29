namespace Looah.Generators;

/// <summary>
/// Every name of the runtime that the generator reads or writes (pure-core R8). It has no reference to the runtime, so
/// tests that compile and run the output check them.
/// </summary>
internal static class RuntimeNames
{
    // Attributes and types, by metadata name.
    public const string Namespace = "Looah";
    public const string ObjectAttribute = "Looah.LuaObjectAttribute";
    public const string BindingAttribute = "Looah.LuaBindingAttribute";
    public const string ModuleAttribute = "Looah.LuaModuleAttribute";
    public const string MemberAttribute = "Looah.LuaMemberAttribute";
    public const string IncludeAttribute = "Looah.LuaIncludeAttribute";
    public const string PropertyAttribute = "Looah.LuaPropertyAttribute";
    public const string MetamethodAttribute = "Looah.LuaMetamethodAttribute";
    public const string MarshalAttribute = "Looah.LuaMarshalAttribute";
    public const string DefaultMarshalerAttribute = "Looah.LuaDefaultMarshalerAttribute";
    public const string ViewAttribute = "Looah.LuaCollectionViewAttribute";
    public const string NamingAttribute = "Looah.LuaNamingAttribute";
    public const string TableAttribute = "Looah.LuaTableAttribute";
    public const string TableViewAttribute = "Looah.LuaTableViewAttribute";
    public const string EnumAttribute = "Looah.LuaEnumAttribute";
    public const string ContractAttribute = "Looah.LuaContractAttribute";
    public const string GenericAttribute = "Looah.LuaGenericAttribute";
    public const string IgnoreAttribute = "Looah.LuaIgnoreAttribute";
    public const string ExtraAttribute = "Looah.LuaExtraAttribute";
    public const string ScriptsAttribute = "Looah.LuaScriptsAttribute";
    public const string MarshalerInterface = "ILuaMarshaler";
    public const string CallContextType = "LuaCallContext";
    public const string TableType = "LuaTable";
    public const string EngineType = "LuaEngine";
    public const string LibraryType = "LuaLibrary";

    /// <summary>The attributes that something is generated for a type with. Its members can be marked too.</summary>
    public static readonly string[] TypeMarks =
        { ObjectAttribute, BindingAttribute, ModuleAttribute, TableAttribute, TableViewAttribute, EnumAttribute, ContractAttribute };

    // Named arguments of the attributes.
    public const string Identity = "Identity";
    public const string Extends = "Extends";
    public const string ReadOnly = "ReadOnly";
    public const string UnknownKeys = "UnknownKeys";
    public const string Parameters = "Parameters";
    public const string TypeArguments = "TypeArguments";
    public const string Static = "Static";
    public const string Global = "Global";
    public const string Type = "Type";
    public const string PassSelf = "PassSelf";

    /// <summary>What scripts call a constructor, and what <c>[LuaInclude]</c> does.</summary>
    public const string Constructor = "new";

    /// <summary>What the name of the class generated beside an enum or an interface ends in.</summary>
    public const string BesideSuffix = "Lua";

    /// <summary>The partial method of a module that the host can write.</summary>
    public const string InstallHook = "OnInstall";

    /// <summary>The nested class generated for a class the host owns.</summary>
    public const string NestedBinding = "LuaBinding";

    /// <summary>The nested struct generated for a type that converts to a table.</summary>
    public const string NestedShape = "LuaShape";

    /// <summary>The nested struct generated for a view of a table, which converts between the two.</summary>
    public const string NestedView = "LuaView";

    /// <summary>The field generated for a view of a table.</summary>
    public const string ViewField = "_luaTable";

    /// <summary>The property generated for a class marked with <see cref="ScriptsAttribute"/>.</summary>
    public const string AllScripts = "All";

    // Types in the output.
    public const string Engine = "global::Looah.LuaEngine";
    public const string Value = "global::Looah.LuaValue";
    public const string String = "global::Looah.LuaString";
    public const string CallSupport = "global::Looah.Interop.LuaCallSupport";
    public const string SpanArgument = "global::Looah.Interop.LuaSpanArgument";
    public const string Convert = "global::Looah.LuaConvert";
    public const string CallContext = "global::Looah.LuaCallContext";
    public const string Assignment = "global::Looah.Interop.LuaAssignment";
    public const string Library = "global::Looah.LuaLibrary";
    public const string ObjectBinding = "global::Looah.Interop.LuaObjectBinding";
    public const string BindingInterface = "global::Looah.Interop.ILuaBinding";
    public const string ObjectInterface = "global::Looah.Interop.ILuaObject";
    public const string Marshal = "global::Looah.Interop.LuaMarshal";
    public const string Reading = "global::Looah.LuaReading";
    public const string Table = "global::Looah.LuaTable";
    public const string Marshaler = "global::Looah.ILuaMarshaler";
    public const string TableAccess = "global::Looah.Interop.LuaTableAccess";
    public const string TableKeys = "global::Looah.Interop.ILuaTableKeys";
    public const string ValueMarshaler = "global::Looah.Interop.LuaValueMarshaler";
    public const string StringMarshaler = "global::Looah.Interop.LuaStringMarshaler";
    public const string BindingMarshaler = "global::Looah.Interop.LuaBindingMarshaler";
    public const string NullableMarshaler = "global::Looah.Interop.LuaNullableMarshaler";
    public const string OptionalMarshaler = "global::Looah.Interop.LuaOptionalMarshaler";
    public const string HandlerMarshaler = "global::Looah.Interop.LuaHandlerMarshaler";
    public const string Handler = "global::Looah.Interop.LuaHandler";
    public const string Exception = "global::Looah.LuaException";
    public const string Contract = "global::Looah.Interop.LuaContract";
    public const string ContractInterface = "global::Looah.Interop.ILuaContract";
    public const string ContractMarshaler = "global::Looah.Interop.LuaContractMarshaler";
    public const string Tasks = "global::System.Threading.Tasks";
    public const string Thread = "global::Looah.LuaThread";
    public const string Function = "global::Looah.LuaFunction";
    public const string Script = "global::Looah.LuaScript";
    public const string ScriptSet = "global::Looah.LuaScriptSet";
    public const string CompiledScript = "global::Looah.CompilerServices.CompiledScript";
    public const string CompiledFunctions = "global::Looah.CompilerServices.CompiledFunctions";
    public const string CompiledData = "global::Looah.CompilerServices.CompiledData";
    public const string CompiledResult = "global::Looah.CompilerServices.CompiledResult";
    public const string CompiledOps = "global::Looah.CompilerServices.CompiledOps";

    /// <summary>The marshaler of an array, written <c>T[]</c>, or of a type of <c>System.Collections.Generic</c>, or null.</summary>
    public static string? CollectionMarshaler(string metadataName) => metadataName switch
    {
        "T[]" or "IReadOnlyList`1" => "global::Looah.Interop.LuaArrayMarshaler",
        "List`1" => "global::Looah.Interop.LuaListMarshaler",
        "Dictionary`2" or "IReadOnlyDictionary`2" => "global::Looah.Interop.LuaDictionaryMarshaler",
        _ => null,
    };

    /// <summary>The marshaler of a live view through an interface of <c>System.Collections.Generic</c>, or null.</summary>
    public static string? ViewMarshaler(string metadataName) => metadataName switch
    {
        "IList`1" => "global::Looah.Interop.LuaListViewMarshaler",
        "IDictionary`2" => "global::Looah.Interop.LuaDictionaryViewMarshaler",
        "IReadOnlyList`1" => "global::Looah.Interop.LuaReadOnlyListViewMarshaler",
        "IReadOnlyDictionary`2" => "global::Looah.Interop.LuaReadOnlyDictionaryViewMarshaler",
        _ => null,
    };

    /// <summary>The runtime's own types that <c>LuaConvert</c> converts.</summary>
    public static bool IsConvertible(string typeName) => typeName is
        "LuaValue" or "LuaString" or "LuaTable" or "LuaFunction" or "LuaThread" or "LuaUserdata" or "LuaObject";

    /// <summary>What a <c>LuaMetamethod</c> defines, by its value: the event, and how many parameters its method takes.</summary>
    public static Metamethod? MetamethodOf(int value) => value switch
    {
        0 => new("__tostring", 1, "string"),
        1 => new("__eq", 2, "bool"),
        2 => new("__lt", 2, "bool"),
        3 => new("__le", 2, "bool"),
        4 => new("__add", 2),
        5 => new("__sub", 2),
        6 => new("__mul", 2),
        7 => new("__div", 2),
        8 => new("__mod", 2),
        9 => new("__pow", 2),
        10 => new("__unm", 1),
        11 => new("__concat", 2),
        12 => new("__len", 1),
        13 => new("__call", null),
        _ => null,
    };

    /// <param name="Event">The metatable's key.</param>
    /// <param name="Parameters">How many parameters the method takes, or null for one or more.</param>
    /// <param name="Result">The type it must return, or null for any.</param>
    public sealed record Metamethod(string Event, int? Parameters, string? Result = null);
}
