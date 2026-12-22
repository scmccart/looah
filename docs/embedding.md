# Embedding looah

A short guide for hosts: creating an engine, running scripts, exposing .NET functions and handling errors. Every
C# sample here is compiled and run by `EmbeddingSampleTests` in `tests/Looah.Runtime.Tests`, so they stay current.

A new engine is empty: it has no standard library yet, and nothing that reaches outside it (`io`, `os`, `debug` and
loading of precompiled code stay off unless the host opts in, once those libraries exist). The base library arrives in
the next change.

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

## Expose a .NET function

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

## Handle errors

A Lua error reaches the host as a `LuaException`. Its `Value` is the error object (any Lua value, not only a string),
and `LuaTraceback` says where it happened, in PUC-Rio's format.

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

## Limits

Scripts are untrusted. Runaway recursion, deep .NET↔Lua nesting and huge argument lists raise catchable Lua errors
("stack overflow", "C stack overflow") rather than crashing the process, and the engine stays usable afterwards. The
limits belong to the host:

```csharp
var engine = new LuaEngine(new LuaEngineOptions
{
    MaxCallDepth = 10_000,   // frames per thread (default 200,000)
    MaxNesting = 100,        // .NET-to-Lua re-entries (default 200)
    CheckedMode = true,      // throw if two .NET threads use the engine at once
});
var chunk = (LuaLoadResult.Loaded)engine.Load("local function f() return 1 + f() end f()", "=sample");
LuaCallResult r = engine.TryCall(chunk.Function, [], []);
Console.WriteLine(r.Error.AsString()); // sample:1: stack overflow
```

An engine is not thread-safe: use it from one thread at a time. `CheckedMode` detects violations in testing.
