# Build errors

looah's source generators report what they can't bind as compiler errors, at the place in your code. The message names the type
or member and usually says what to do. This page says what each code is about.

| Code | What it means | What to do |
| --- | --- | --- |
| `LUA001` | The type of a member, parameter or result has no Lua conversion. | Mark that type `[LuaObject]` or `[LuaTable]`, or name a marshaler for it with `[LuaMarshal]` or `[assembly: LuaDefaultMarshaler]`. A dictionary's keys must be strings, numbers, enums, `bool` or `char`. |
| `LUA002` | The class can't be bound. It isn't partial, for example, or `[LuaBinding]` names no class. | Do what the message says. |
| `LUA003` | Two members would have one name in Lua. They can also be overloads that a call can't tell apart, such as `Give(float)` and `Give(double)`, or a member and one of its base class's. | Give one another name: `[LuaMember("name")]`. Don't mark an override of a member that is marked already. |
| `LUA004` | One member can't be bound. It is generic, for example, or two overloads look alike to C#, or a method is marked `ReadOnly`. | Leave the mark off, or change the member as the message says. A generic method needs `[LuaGeneric(typeof(...))]`. |
| `LUA005` | A method doesn't fit its metamethod. | Make it static, with the parameters and result that the message lists. |
| `LUA006` | `[LuaInclude]` names a member that doesn't exist or can't be used. | Check the name. For your own members use `[LuaMember]`. |
| `LUA007` | A marshaler isn't an `ILuaMarshaler<T>` for that type, or generated code can't reach it. | Check its type argument, and that it isn't local to a file. |
| `LUA008` | A `[LuaTable]` type can't be made from a table. | Give it a constructor without parameters, or only one constructor, whose parameters match its properties. |
| `LUA009` | Warning: a property copies a collection each time a script reads it, and changes to the copy are lost. | Mark it [`[LuaCollectionView]`](tables.md#let-scripts-change-a-collection), or make it a method. If it is a view already, its elements are what is copied: make them `IList<T>` or `IDictionary<TKey, TValue>`. |
| `LUA010` | The type can't be a `[LuaTableView]`. | Do what the message says. |
| `LUA011` | An enum, or one of its values, can't be given to scripts. Lua's numbers don't hold every 64-bit value. | Leave the value out with `[LuaIgnore]`. |
| `LUA012` | The class can't be a `[LuaModule]`. | Do what the message says. |
| `LUA013` | The interface can't be a `[LuaContract]`. | Do what the message says. |
| `LUA014` | The class can't be a set of `[LuaScripts]`, the folder has no scripts, or two files are one module (`ui.lua` and `ui/init.lua`). | Check that the folder is relative to the project, and that its files are in `AdditionalFiles`. |
| `LUA015` | A Lua script has a syntax error. It is reported at the script's own line. | Fix the script. |
| `LUA016` | A Lua script isn't UTF-8 text or can't be read. | Save it as UTF-8, or leave it out of `AdditionalFiles` and load it at run time. |
| `LUA017` | Message: a Lua function is too long for .NET to optimize, so it stays interpreted. | Nothing, unless it is hot. Then move its loops into functions of their own. |

If the compiler says that `LuaBinding` doesn't exist, look for one of these errors first: a class that is refused gets no
binding. Also check that the class is `partial` and marked.

Related: [.NET objects](objects.md), [.NET functions](functions.md), [Tables and collections](tables.md),
[Compile your scripts with your program](performance.md#compile-your-scripts-with-your-program).
