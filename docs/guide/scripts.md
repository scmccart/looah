# Running scripts

## Run a script

`Run` runs a script and returns its first result, or nil:

```csharp
var engine = new LuaEngine();
LuaValue answer = engine.Run("return 6 * 7", "answer.lua");
Console.WriteLine(answer.AsNumber()); // 42
```

It throws a [`LuaException`](#handle-errors) if the script has a syntax error or fails while it runs. The second argument is the
file's name for messages, `script` if you leave it out.

To run a script more than once, or to give its function to `TryCall`, `CreateThread` or a [scheduler](coroutines.md), load
it with `LoadOrThrow`. This only compiles, and throws for a syntax error:

```csharp
var engine = new LuaEngine();
LuaFunction count = engine.LoadOrThrow("calls = (calls or 0) + 1 return calls", "@count.lua");
engine.Call(count);
Console.WriteLine(engine.Call(count).AsNumber()); // 2
```

To handle a syntax error separately from an error that the script raises, use `Load`. It never throws for bad source, and
returns the error instead:

```csharp
var engine = new LuaEngine();
switch (engine.Load("return 6 * 7", "@answer.lua"))
{
    case LuaLoadResult.Loaded { Function: var main }:
        Console.WriteLine(engine.Call(main).AsNumber()); // 42
        break;
    case LuaLoadResult.Rejected rejected:
        Console.WriteLine(rejected.Message);  // e.g. answer.lua:1: unexpected symbol near '*'
        break;
}
```

**`Run` takes a file name, and the other two a chunk name.** A chunk name follows Lua's convention: `@file.lua` for a file
(messages say `file.lua:3:`), `=name` for a name used as written, or anything else for source text. So `Run(source, "mod.lua")`
and `LoadOrThrow(source, "@mod.lua")` give the same messages.

A chunk runs in `engine.Globals` unless `LoadOrThrow` or `Load` is given another table as its environment.

`Load` also takes a `LuaSourceReader`, a delegate that gives the source a piece at a time. The chunk is compiled as it is
read, and nothing is read after the first syntax error. Scripts' `load` works this way with a reader function.

## Share globals

`engine.SetGlobal("name", value)` gives scripts a value, and `engine.GetGlobal<T>("name")` reads one that they set. Both
convert it as [typed calls](#call-lua-from-net) do: numbers, strings, functions, tables, and objects of a class marked
[`[LuaObject]`](objects.md).

`GetGlobal` throws a `LuaException` if the value isn't a `T`, such as `global 'on_tick' is nil where a function was expected`.
For a global that a script may leave out, ask for a `LuaValue` and look at its `IsNil`, or for a nullable type such as `int?`.
Neither runs metamethods of the globals. `engine.Globals` is the table itself.

## Call Lua from .NET

`Call` with spans allocates nothing in steady state. It returns how many results there were, which may be more than
the buffer holds; the buffer gets the first ones.

```csharp
var engine = new LuaEngine();
engine.Run("function add(a, b) return a + b, a - b end");

LuaFunction add = engine.GetGlobal<LuaFunction>("add");
LuaValue[] results = new LuaValue[2]; // allocate once, reuse for every call
int count = engine.Call(add, [10, 4], results);
Console.WriteLine($"{count}: {results[0].AsNumber()}, {results[1].AsNumber()}"); // 2: 14, 6
```

Keep strings you pass often (`engine.CreateString`) and the functions you call in fields, rather than looking them up per
call.

`Invoke` is the typed form: arguments convert from .NET types, and results convert back, one as a value, or two or
three as a tuple. It allocates nothing for numbers, booleans, enums and looah's own types.

```csharp
var engine = new LuaEngine();
engine.Run("function add(a, b) return a + b, a - b end");

LuaFunction add = engine.GetGlobal<LuaFunction>("add");
double sum = engine.Invoke<double, double, double>(add, 10, 4);
(int s, int d) = engine.Invoke<int, int, int, int>(add, 10, 4);
Console.WriteLine($"{sum} {s} {d}"); // 14 14 6
```

Conversions are strict: a number converts to `int` only if it is whole and in range, nil only to a nullable type
(or `LuaValue`), and nothing converts between Lua types. A result that doesn't convert raises a `LuaException` such
as `result #1 of 'add' is a table where a number was expected`.

A class marked [`[LuaObject]`](objects.md) converts by itself, and so does an enum. Any other type of your own must be registered with
the engine:

- **A class with a [separate binding](objects.md#bind-a-class-you-cant-change):** `engine.RegisterBinding<T, TBinding>()`.
- **A `[LuaTable]`, a view or a contract:** see [Tables and collections](tables.md).
- **Anything else:** `engine.RegisterMarshaler<T, TMarshaler>()` with a struct that implements `ILuaMarshaler<T>`, whose static
  methods convert it.

A call that uses a type without one throws an `InvalidOperationException` before any Lua runs.

## Handle errors

A Lua error reaches the host as a `LuaException`. Its `Value` is the error object (any Lua value, not only a string),
and `LuaTraceback` says where it happened, in PUC-Rio's format. A function name over 256 bytes is cut there.

```csharp
var engine = new LuaEngine();
try
{
    engine.Run("local t = nil\nreturn t.x", "mod.lua");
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
LuaFunction main = engine.LoadOrThrow("local t = nil return t.x", "@mod.lua");
Span<LuaValue> results = new LuaValue[1];
LuaCallResult r = engine.TryCall(main, [], results);
Console.WriteLine(r.Succeeded);           // False
Console.WriteLine(r.Error.AsString());    // mod.lua:1: attempt to index local 't' (a nil value)
```

An exception thrown by a host function becomes a Lua error whose value is the exception as userdata; when it reaches
the host, the original is the `InnerException`. An `OutOfMemoryException`, a script stopped by a
[time limit](untrusted-scripts.md#a-time-limit), and faults inside looah itself are not Lua errors: neither `pcall` nor `TryCall`
catches them, and they reach the host unchanged.

**Messages and tracebacks are text that the script controls.** It can raise any message, and a line directive
(`# 1 "host/core.lua"`) makes its errors name another file. `ChunkName` of `LuaFunction` and `LuaCallLevel` isn't changed by that: it is the name the
chunk was loaded with. But a script chooses that name for code that it loads itself, with `load`. To be sure which mod a
function is from, give each mod an engine. Escape control characters before you log a message.

```csharp
var engine = new LuaEngine();
LuaFunction f = engine.Run("# 1 \"host/core.lua\"\nreturn function() end", "mod.lua").AsFunction();
Console.WriteLine($"{f.ShortSource} {f.ChunkName}"); // host/core.lua @mod.lua
```

## Threads

An engine is not thread-safe: use it from one thread at a time. `CheckedMode` detects violations in testing.

## Dispose the engine

`Dispose` closes the files that scripts left open, takes their handlers off your objects' events, and disposes what you gave to
`engine.Own`. After that, loading or calling anything, resuming a coroutine, `SetGlobal` and `GetGlobal` throw an
`ObjectDisposedException`. Values and tables that you still have can be read. A delegate made from a script's function does
nothing, so your objects needn't know that the engine is gone. A script that is running when one of your functions disposes its
engine goes on to its end.
