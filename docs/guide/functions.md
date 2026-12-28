# .NET functions

## Write a function

A host function gets a `LuaCallContext`: its arguments, checks worded as Lua's own, and ways to return results.

```csharp
var engine = new LuaEngine();
engine.Globals[engine.CreateString("spawn")] = engine.CreateFunction("spawn", static (ref LuaCallContext c) =>
{
    double x = c.CheckNumber(0);
    double y = c.OptionalNumber(1, 0);
    return c.Return(x + y); // the number of results
});

var good = (LuaLoadResult.Loaded)engine.Load("return spawn(1, 2)", "=sample");
Console.WriteLine(engine.Call(good.Function).AsNumber()); // 3

var bad = (LuaLoadResult.Loaded)engine.Load("spawn('x')", "=sample");
try
{
    engine.Call(bad.Function);
}
catch (LuaException e)
{
    Console.WriteLine(e.Message); // sample:1: bad argument #1 to 'spawn' (number expected, got string)
}
```

The function is named in messages as the calling code named it, as in PUC-Rio Lua: `spawn('x')` says
`bad argument #1 to 'spawn'`, `local s = spawn; s('x')` says `'s'`, and a call through `pcall` says `'?'`.

A host function can call back into Lua with `c.Call`. Errors pass through in both directions: a Lua error raised
inside the callback unwinds through the host function to the nearest `pcall`.

To raise an error of your own, throw a `LuaException`, call `c.ThrowError`, or return `c.Raise(value)`. Scripts can't
tell them apart. `Raise` is the one to use for errors scripts are expected to catch: a `pcall` in the same Lua code
catches it without a .NET exception, which is many times faster and allocates nothing.

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Globals[engine.CreateString("take")] = engine.CreateFunction("take", static (ref LuaCallContext c) =>
    c.CheckNumber(0) > 10 ? c.Raise(c.Engine.CreateString("not enough gold"), level: 1) : c.Return(true));
var chunk = (LuaLoadResult.Loaded)engine.Load("local ok, message = pcall(function() take(50) end) return message", "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsString()); // sample:1: not enough gold
```

`c.Call` runs the callee in a nested interpreter loop, which counts against `MaxNesting`. A function that calls Lua
and then carries on, as the base library's `print` does with `tostring`, can instead return `c.CallThen(...)`: the
interpreter makes the call on its own frames and then runs the continuation with the results pushed. `CallProtectedThen`
does the same as a protected call. Neither nests, and neither allocates.

```csharp
var engine = new LuaEngine();
engine.Globals[engine.CreateString("twice")] = engine.CreateFunction("twice", static (ref LuaCallContext c) =>
    c.CallThen(c[0], [c[1]], static (ref LuaCallContext c, bool succeeded, int count) =>
        c.Return(count > 0 ? c.Pushed(count)[0].AsNumber() * 2 : 0)));
var chunk = (LuaLoadResult.Loaded)engine.Load("return twice(function(x) return x + 1 end, 20)", "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsNumber()); // 42
```

The `Check` and `Optional` methods convert between numbers and strings as Lua's own functions do. `c.Argument<T>(i)`
reads an argument strictly instead, as typed calls do: `"10"` isn't a number.

## Expose a library of functions

Mark a partial class `[LuaModule]`, and the source generator makes it a library, which `Open` takes as it takes the
standard ones. Its marked methods become functions, static or not, and its constants and readonly fields become values:

```csharp
[LuaModule("game")]
public partial class GameApi(List<string> spawned)
{
    [LuaMember]
    public const int MaxPlayers = 8;

    [LuaMember]
    public int Spawn(string kind, int count = 1)
    {
        spawned.Add($"{count} {kind}");
        return spawned.Count;
    }

    [LuaMember]
    public static double Distance(double x, double y) => Math.Sqrt(x * x + y * y);
}

[LuaModule("float", Type = typeof(MathF))]
[LuaInclude("Cbrt")]
[LuaInclude("Log")]
public partial class FloatFunctions;
```

```csharp
var spawned = new List<string>();
var engine = new LuaEngine();
engine.Open(new GameApi(spawned), new FloatFunctions());
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    for i = 1, game.max_players / 4 do game.spawn("orc", i) end
    return game.distance(3, 4) + float.cbrt(8)
    """,
    "=sample");
Console.WriteLine(engine.Call(chunk.Function)); // 7
Console.WriteLine(string.Join(", ", spawned)); // 1 orc, 2 orc
```

- **What a module can reach is what you give its constructor.** One module object can be opened in several engines. Don't
  keep a `LuaTable` or another Lua value in such a one: scripts of each engine could reach it.
- **Parameters and results are those of [bound objects](objects.md):** overloads, optional parameters, lists,
  callbacks and the rest work the same. A marked event gives `game.add_saved(f)` and `game.remove_saved(f)`.
- **Names are snake_case** unless the attribute gives one, or `[assembly: LuaNaming]` another policy. Without a name in
  `[LuaModule]`, the class's is used: `GameApi` is `game_api`.
- **A property or a field that can change is a build error,** because the table would hold a copy of its first value. Make
  it a method, or give scripts a `[LuaObject]`.
- **`Type` takes static members of a class you don't own,** those that `[LuaInclude]` names.
- **`Global = true` puts the functions in the globals** instead of a table.
- **To add something else,** such as a class object, write `partial void OnInstall(LuaEngine engine, LuaTable table)`. It
  runs once the table is filled.
- **Scripts can change the table,** as they can `string` and `math`. A module replaces a global of the same name.
- **`require` doesn't know modules:** scripts reach them as globals.
