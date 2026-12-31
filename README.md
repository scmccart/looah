# looah

Lua for .NET games and applications: fast, sandboxed, and written entirely in C#.

looah runs Lua 5.1 with LuaJIT's extensions inside your program. It is made for game engines, modding and plugin hosts,
where scripts must be quick, must not make the garbage collector busy, and may come from people you don't know.

- **Fast.** On our 22 benchmark scripts, its interpreter alone beats MoonSharp on every one, by 3.3 times or more, and Lua-CSharp on
  all but one, where they are level. With hot functions compiled it also beats native Lua, called through NLua, on 8 scripts and
  matches it on 2. Native Lua is faster on the other 12, by up to 2.1 times.
  [All figures](https://github.com/scmccart/looah/blob/main/docs/benchmarks/m4.md).
- **Accurate.** Interpreted or compiled, it runs the official Lua 5.1 test suite. The few parts left out, such as tests of the C API, are
  [listed with reasons](https://github.com/scmccart/looah/blob/main/tests/Looah.Conformance.Tests/official-skips.txt).
- **Safe by default.** A new engine gives scripts no files, no process and no clock. Memory, call depth and string sizes have limits,
  and you can set a time limit.
- **No reflection.** Source generators write the code that connects your classes to Lua, when you build.
- **Runs where a JIT can't.** It works under NativeAOT and trimming, and can compile your Lua scripts to C# with your project.

## Install

You need .NET 10.

```sh
dotnet add package Looah
```

| Package | What it is |
| --- | --- |
| `Looah` | The engine, the standard library and the source generators |
| `Looah.IlTier` | Optional: [compiles hot Lua functions](https://github.com/scmccart/looah/blob/main/docs/guide/performance.md#compile-hot-functions) to .NET code while they run |

looah brings no other packages. Until 1.0, a minor version may change the API. The
[release notes](https://github.com/scmccart/looah/releases) say what changed.

## Give a script your objects

Everything is in the namespace `Looah`. Mark what scripts may reach, in a class with a file of its own:

```csharp
[LuaObject]
public partial class Tower
{
    [LuaMember]
    public int Range { get; set; } = 5;

    [LuaMember]
    public string Upgrade(int levels)
    {
        Range += levels * 2;
        return $"range is now {Range}";
    }
}
```

Then hand one to a script, and call the script's functions:

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe); // string, table, math and the like: nothing that reaches outside the engine
engine.SetGlobal("tower", new Tower());

engine.Run(
    """
    function on_wave(number)
      if number % 5 == 0 then return tower:upgrade(1) end
      return "wave " .. number
    end
    """,
    "mod.lua");

LuaFunction onWave = engine.GetGlobal<LuaFunction>("on_wave");
Console.WriteLine(engine.Invoke<int, string>(onWave, 4)); // wave 4
Console.WriteLine(engine.Invoke<int, string>(onWave, 5)); // range is now 7
```

## Run scripts you don't trust

Mods can come from anyone, so give each call a time limit, and scripts a limit on memory. This mod loops for ever and
tries to catch whatever stops it, but is stopped all the same:

```csharp
var engine = new LuaEngine(new LuaEngineOptions
{
    TimeLimit = TimeSpan.FromMilliseconds(50), // for each call from your code
    MaxStringLength = 1 << 20,                 // these two bound a single library call, which can't be interrupted
    MaxPatternSteps = 100_000,
    MaxMemory = 64 << 20,                      // what the mod may keep
    AllowCollect = false,
});
engine.Open(LuaLibraries.Safe);
LuaFunction mod = engine.LoadOrThrow("while true do pcall(function() while true do end end) end", "@mod.lua");
try
{
    LuaCallResult result = engine.TryCall(mod, [], []);
    Console.WriteLine(result.Succeeded ? "fine" : result.Error);
}
catch (LuaTimeLimitException)
{
    Console.WriteLine("stopped"); // the engine can still be used
}
```

Read [the checklist](https://github.com/scmccart/looah/blob/main/docs/guide/untrusted-scripts.md) before you run other people's scripts.

## What else it does

- **Scripts that wait:** [jobs](https://github.com/scmccart/looah/blob/main/docs/guide/coroutines.md) sleep for seconds of game time or until a .NET task is done.
- **Lua tables as .NET types:** use a script's table through [a C# interface or class](https://github.com/scmccart/looah/blob/main/docs/guide/tables.md).
- **Events, overloads, enums and constructors** of [your classes](https://github.com/scmccart/looah/blob/main/docs/guide/objects.md), and
  [modules](https://github.com/scmccart/looah/blob/main/docs/guide/modules.md) for `require`.
- **Scripts compiled with your program:** [Lua becomes C#](https://github.com/scmccart/looah/blob/main/docs/guide/performance.md#compile-your-scripts-with-your-program) in your
  build, for NativeAOT, iOS and consoles.

## What it doesn't do

- Lua 5.2 to 5.4: no integer type, `_ENV` or `<close>`.
- LuaJIT's FFI and `jit` library, native C modules, and precompiled bytecode.
- Unity's current runtime, or any .NET before 10.

## Documentation

- [Getting started](https://github.com/scmccart/looah/blob/main/docs/guide/getting-started.md): from an empty project to a script that uses your classes.
- [The dialect](https://github.com/scmccart/looah/blob/main/docs/guide/dialect.md): what differs from plain Lua 5.1.
- [All topics](https://github.com/scmccart/looah/blob/main/docs/README.md), and [the public API](https://github.com/scmccart/looah/blob/main/docs/api.md).
- [A plugin for coding agents](https://github.com/scmccart/looah/blob/main/docs/guide/agent-plugin.md): teaches Claude Code and Antigravity to use looah.

## Feedback

Report bugs and ask for features in the [issues](https://github.com/scmccart/looah/issues). Report a way out of the sandbox
[privately](https://github.com/scmccart/looah/blob/main/SECURITY.md). To change something, or build looah yourself, see [Contributing](https://github.com/scmccart/looah/blob/main/CONTRIBUTING.md).

looah is under the [MIT license](https://github.com/scmccart/looah/blob/main/LICENSE).
