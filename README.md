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

> **Status:** there is no release yet. Previews are on GitHub Packages, and the API may still change.

## Install

looah needs .NET 10.

| Package | What it is |
| --- | --- |
| `Looah` | The engine, the standard library and the source generators |
| `Looah.IlTier` | Optional: compiles hot Lua functions to .NET code while they run |

[Getting started](https://github.com/scmccart/looah/blob/main/docs/guide/getting-started.md#install) says how to add the package source
for the previews.

## Use it

Mark what scripts may reach:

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

Give it to a script, and call the script's functions:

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

## Documentation

- [Getting started](https://github.com/scmccart/looah/blob/main/docs/guide/getting-started.md): from an empty project to a script that
  uses your classes.
- [Untrusted scripts](https://github.com/scmccart/looah/blob/main/docs/guide/untrusted-scripts.md): a checklist for hosts that run mods.
- [Performance](https://github.com/scmccart/looah/blob/main/docs/guide/performance.md): the two ways to compile scripts.
- [The dialect](https://github.com/scmccart/looah/blob/main/docs/guide/dialect.md): what differs from plain Lua 5.1.
- [Everything else](https://github.com/scmccart/looah/blob/main/docs/README.md): all topics, the public API and how looah is built.

## For coding agents

The repository has a plugin that teaches Claude Code and Antigravity to embed looah, to run untrusted scripts and to write Lua for it.
In Claude Code:

```sh
claude plugin marketplace add scmccart/looah
claude plugin install looah@looah-plugins
```

[The agent plugin](https://github.com/scmccart/looah/blob/main/docs/guide/agent-plugin.md) has the steps for Antigravity.

## What it doesn't do

- Lua 5.2 to 5.4: no integer type, `_ENV` or `<close>`.
- LuaJIT's FFI and `jit` library, native C modules, and precompiled bytecode.
- Unity's current runtime, or any .NET before 10.

## Build it

With the .NET 10 SDK:

```sh
dotnet build Looah.slnx -c Release
dotnet test --solution Looah.slnx -c Release
```

[Contributing](https://github.com/scmccart/looah/blob/main/CONTRIBUTING.md) says how to report a bug or change something. Report a way out
of the sandbox [privately](https://github.com/scmccart/looah/blob/main/SECURITY.md).

## License

[MIT](https://github.com/scmccart/looah/blob/main/LICENSE)
