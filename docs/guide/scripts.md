# Running scripts

## Run a script

`Load` compiles; it never throws for bad source. Calling the loaded function runs the chunk.

```csharp
var engine = new LuaEngine();
switch (engine.Load("return 6 * 7", "@answer.lua"))
{
    case LuaLoadResult.Loaded loaded:
        LuaValue result = engine.Call(loaded.Function);
        Console.WriteLine(result.AsNumber()); // 42
        break;
    case LuaLoadResult.Rejected rejected:
        Console.WriteLine(rejected.Message);  // e.g. answer.lua:1: unexpected symbol near '*'
        break;
}
```

The chunk name follows Lua's convention: `@file.lua` for a file (messages say `file.lua:3:`), `=name` for a name used
as written, or anything else for source text. A chunk runs in `engine.Globals` unless `Load` is given another table as
its environment.

`Load` also takes a `LuaSourceReader`, a delegate that gives the source a piece at a time. The chunk is compiled as it is
read, and nothing is read after the first syntax error. Scripts' `load` works this way with a reader function.

## Call Lua from .NET

`Call` with spans allocates nothing in steady state. It returns how many results there were, which may be more than
the buffer holds; the buffer gets the first ones.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("function add(a, b) return a + b, a - b end", "=sample");
engine.Call(chunk.Function);

LuaValue add = engine.Globals[engine.CreateString("add")];
LuaValue[] results = new LuaValue[2]; // allocate once, reuse for every call
int count = engine.Call(add, [10, 4], results);
Console.WriteLine($"{count}: {results[0].AsNumber()}, {results[1].AsNumber()}"); // 2: 14, 6
```

Keep strings you pass often (`engine.CreateString`) and the functions you call (`LuaValue`) in fields, rather than
looking them up per call.

`Invoke` is the typed form: arguments convert from .NET types, and results convert back, one as a value, or two or
three as a tuple. It allocates nothing for numbers, booleans, enums and looah's own types.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("function add(a, b) return a + b, a - b end", "=sample");
engine.Call(chunk.Function);

LuaValue add = engine.Globals[engine.CreateString("add")];
double sum = engine.Invoke<double, double, double>(add, 10, 4);
(int s, int d) = engine.Invoke<int, int, int, int>(add, 10, 4);
Console.WriteLine($"{sum} {s} {d}"); // 14 14 6
```

Conversions are strict: a number converts to `int` only if it is whole and in range, nil only to a nullable type
(or `LuaValue`), and nothing converts between Lua types. A result that doesn't convert raises a `LuaException` such
as `result #1 of 'add' is a table where a number was expected`. A type of your own must be
registered with the engine: `RegisterBinding` for one with a [binding](objects.md), or else
`engine.RegisterMarshaler<T, TMarshaler>()` with a struct that implements `ILuaMarshaler<T>`, whose static methods convert it.
A call that uses a type without one throws before any Lua runs.

## Handle errors

A Lua error reaches the host as a `LuaException`. Its `Value` is the error object (any Lua value, not only a string),
and `LuaTraceback` says where it happened, in PUC-Rio's format. A function name over 256 bytes is cut there.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("local t = nil\nreturn t.x", "@mod.lua");
try
{
    engine.Call(chunk.Function);
}
catch (LuaException e)
{
    Console.WriteLine(e.Message);       // mod.lua:2: attempt to index local 't' (a nil value)
    Console.WriteLine(e.LuaTraceback);  // stack traceback: ...
}
```

`TryCall` is the protected form: it returns the error instead of throwing, and can run a handler while the failed
frames are still in place, as `xpcall` does.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("local t = nil return t.x", "=sample");
Span<LuaValue> results = new LuaValue[1];
LuaCallResult r = engine.TryCall(chunk.Function, [], results);
Console.WriteLine(r.Succeeded);           // False
Console.WriteLine(r.Error.AsString());    // sample:1: attempt to index local 't' (a nil value)
```

An exception thrown by a host function becomes a Lua error whose value is the exception as userdata; when it reaches
the host, the original is the `InnerException`. Out-of-memory, and faults inside looah itself, are not Lua errors:
`pcall` doesn't catch them, and they reach the host unchanged.

**Messages and tracebacks are text that the script controls.** It can raise any message, and a line directive
(`# 1 "host/core.lua"`) makes its errors name another file. `ChunkName` of `LuaFunction` and `LuaCallLevel` isn't changed by that: it is the name the
chunk was loaded with. But a script chooses that name for code that it loads itself, with `load`. To be sure which mod a
function is from, give each mod an engine. Escape control characters before you log a message.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("# 1 \"host/core.lua\"\nreturn function() end", "@mod.lua");
LuaFunction f = engine.Call(chunk.Function).AsFunction();
Console.WriteLine($"{f.ShortSource} {f.ChunkName}"); // host/core.lua @mod.lua
```

## Threads

An engine is not thread-safe: use it from one thread at a time. `CheckedMode` detects violations in testing.
