---
name: looah-embedding
description: 'Invoke when embedding Lua in a .NET 10 or C# application or game with looah (the Looah and Looah.IlTier NuGet packages): creating a LuaEngine, opening libraries, loading and calling scripts, exposing .NET objects, functions, events, enums and collections with [LuaObject], [LuaMember], [LuaModule], [LuaTable], [LuaTableView] or [LuaContract], running coroutines and jobs with LuaScheduler, compiling scripts with LuaIlCompiler or [LuaScripts], or handling LuaException. Also for build errors LUA001 to LUA017, for adding scripting to a game or application, and for moving from MoonSharp, NLua or Lua-CSharp. For mods and other scripts you don''t trust, use looah-sandboxing as well. Skip for writing the Lua itself (looah-scripting).'
---

# Embedding looah in a .NET host

looah is a Lua 5.1 engine with LuaJIT's extensions, written in C#. It uses source generators and no reflection, so it works under NativeAOT and
trimming. It needs **.NET 10**.

It has no release yet. This skill describes the previews of 0.1.0, whose API may still change. If a name here doesn't compile, look it up in
the installed version's own documentation, `Looah.Runtime.xml` and `Looah.StdLib.xml` in `~/.nuget/packages/looah/<version>/lib/net10.0/`.

## Install

| Package | Contents |
| --- | --- |
| `Looah` | Engine, standard library and source generators |
| `Looah.IlTier` | Optional: compiles hot functions while they run. The same version as `Looah` |

The previews are on GitHub Packages, which needs a sign-in even for public packages: a personal access token (classic) with the scope
`read:packages`. Ask the user for one in an environment variable, and don't write it into a file of the project.

```sh
dotnet nuget add source https://nuget.pkg.github.com/scmccart/index.json --name looah --username GITHUB_NAME --password "$GITHUB_PACKAGES_TOKEN"
dotnet add package Looah --prerelease
```

On Linux and macOS the first command also needs `--store-password-in-clear-text`. Everything public is in one namespace: `using Looah;`.

## A script with an object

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

- **A new engine has no libraries,** not even `print`. `LuaLibraries.Safe` has those that reach nothing outside.
- **`print` writes nowhere** until you set `LuaEngineOptions.Output`, for example to `new LuaStreamOutput(Console.OpenStandardOutput())`.
- **`Run` runs a script and returns its first result.** It throws a `LuaException` for a syntax error and for an error the script raises.
- **`LoadOrThrow` only compiles,** and returns the `LuaFunction`. Use it to run a script more than once, and for `TryCall`, `CreateThread` and a
  scheduler. `Load` returns a syntax error instead of throwing it; see below.
- **`Run` takes a plain file name,** `"mod.lua"`. `LoadOrThrow` and `Load` take a chunk name: `"@mod.lua"` for a file, `"=name"` for anything else.
  Without a prefix a chunk name is taken as source text.
- **A `[LuaObject]` class needs no registration** for `SetGlobal`, `GetGlobal`, `Invoke` and `c.Argument<T>`.
- **Scripts see `snake_case` names** and only marked members.
- **`Invoke<T1, …, TResult>`** takes the parameters' types first and the result's last. For several results it returns a tuple.

## Values and tables

| To | Write |
| --- | --- |
| Make a value | Numbers, `bool` and looah's objects convert to `LuaValue` by themselves. For text, `engine.CreateString("…")` |
| Read a value | `IsNil`, `Type`, `AsNumber()`, `AsString()`, `AsTable()`, `AsFunction()` |
| Set and get a global | `engine.SetGlobal("lives", 3)`, `engine.GetGlobal<int>("lives")`, which throws a `LuaException` if it is no `int` |
| Get an optional function of a script | `LuaValue f = engine.GetGlobal<LuaValue>("on_tick"); if (!f.IsNil) …` |
| Use it where a `LuaFunction` is asked for, as by `CreateThread` and a scheduler | `f.AsFunction()` |
| Make a table, and set and get entries | `engine.CreateTable()`, `table[1]`, `table[engine.CreateString("name")]`, `Length`, `foreach`. No metamethods run |
| Load a script with globals of its own | `engine.LoadOrThrow(source, "@mod.lua", environmentTable)` |

`Invoke` takes up to eight arguments and three results. `string`, numbers, `bool`, enums, looah's types and `[LuaObject]` classes need no registration; other types do, see
`references/interop.md`.

## Open more libraries

| Scripts get | Call |
| --- | --- |
| `require` | `engine.Open(LuaLibraries.Package(LuaModuleSources.FromFileSystem(new LuaFolder(root))))`, after all others. `FromDictionary` takes the sources from memory |
| `io` | `engine.Open(LuaLibraries.Io(new LuaFolder(root), new LuaIoOptions { … }))` |
| `os.time`, `os.clock`, `os.date` | `engine.Open(LuaLibraries.OsTime(TimeProvider.System))` |
| `os.remove`, `os.rename`; `dofile`, `loadfile` | `LuaLibraries.OsFiles(files)`; `LuaLibraries.FileLoading(files)` |
| `os.getenv`; `os.execute`, `os.exit` | `LuaLibraries.OsEnvironment(new LuaSystemEnvironment())`; `LuaLibraries.OsProcess(new LuaSystemProcess())` |
| `getfenv`, `setfenv`; `debug` | `LuaLibraries.Environments`; `LuaLibraries.Debug`. Not for scripts you don't trust |

## Handle both kinds of error

A script from outside can fail to compile and can fail while it runs. `Run` throws a `LuaException` for both. To handle them separately, use `Load`:

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
foreach (var source in new[] { "return 1 +", "return missing.field" })
{
    switch (engine.Load(source, "@mod.lua"))
    {
        case LuaLoadResult.Loaded { Function: var main }:
            LuaCallResult result = engine.TryCall(main, [], []);
            Console.WriteLine(result.Succeeded ? "fine" : result.Error);
            break;
        case LuaLoadResult.Rejected rejected:
            Console.WriteLine(rejected.Message);
            break;
    }
}

// mod.lua:1: unexpected symbol near '<eof>'
// mod.lua:1: attempt to index global 'missing' (a nil value)
```

- **Log `result.Exception?.Message` rather than `Error`,** which is the raw Lua value, and not always text.
- **For an error that scripts should read,** throw `new LuaException("not enough gold")` or use `c.Raise`. Of any other .NET exception, a script gets
  only a userdata.

`Run`, `Call` and `Invoke` throw a `LuaException` instead: `Message`, `Value` (the error object, any Lua value) and `LuaTraceback`. An exception thrown by
a host function becomes a Lua error, and is the `InnerException` if it reaches the host.

## Choose how to expose things

| To give scripts | Use |
| --- | --- |
| An object with state | `[LuaObject]` on a partial class, `[LuaMember]` on members |
| A set of functions, such as `game.spawn(…)` | `[LuaModule("game")]`, opened with `engine.Open(new GameApi(…))` |
| A class that isn't yours | A partial class with `[LuaBinding(typeof(X))]` and `[LuaInclude("Member")]`, then `engine.RegisterBinding<X, XBinding>()` |
| Data, copied to and from a table | `[LuaTable]`, then `engine.RegisterMarshaler<X, X.LuaShape>()` |
| A list or dictionary that scripts change | A member of type `IList<T>` or `IDictionary<K, V>`, or `[LuaCollectionView]` |
| One small function | `engine.CreateFunction` |

| To use what scripts have | Use |
| --- | --- |
| A function | Keep the `LuaFunction`, and `Invoke` it |
| An object with methods, such as an enemy's behaviour | An interface marked `[LuaContract]` |
| A large table, read or changed in place | A partial struct marked `[LuaTableView]` |

**Open `references/interop.md`** for a compiled sample of each, and their rules.

## Rules to keep

1. **One thread at a time for each engine.** Set `CheckedMode = true` in tests to find violations. After an `await`, code may be on another
   thread: don't touch the engine from there.
2. **Look things up once.** Keep the functions you call, and strings from `engine.CreateString`, in fields.
3. **Don't keep Lua values in statics,** or in objects that several engines share.
4. **`using` or `Dispose` each engine.** That closes scripts' files and takes their handlers off .NET events. After it, loading or calling anything
   throws an `ObjectDisposedException`.
5. **Set `HandlerError`** if scripts can subscribe to events, or run as jobs. Otherwise their errors are thrown into the code that raises the event or
   ticks the scheduler.
6. **For scripts that aren't yours, read the `looah-sandboxing` skill.** By default nothing stops an endless loop: `LuaEngineOptions.TimeLimit` does.

## Scripts that take time

For scripts that say `wait(2)`, or that call .NET methods returning a `Task`, run them as jobs of a `LuaScheduler` and call its `Tick(seconds)`
once a frame. See `references/jobs.md`.

## Speed

An engine interprets by default. There are two ways to compile, which can be combined:

```csharp
var options = new LuaEngineOptions();
if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsEnabled)
{
    options = options with { Compiler = new LuaIlCompiler() };
}

var engine = new LuaEngine(options);
LuaValue sum = engine.Run("local s = 0 for i = 1, 1e6 do s = s + i end return s");
Console.WriteLine(sum.AsNumber()); // 500000500000
```

- **`LuaIlCompiler`,** above, needs the package `Looah.IlTier` and `using System.Runtime.CompilerServices;`. It compiles hot functions of any script while the program runs. Keep the `if`: without dynamic code, as under
  NativeAOT, scripts stay interpreted.
- **`[LuaScripts]`** compiles the project's own `.lua` files into the program at build time, also for NativeAOT. List them as
  `<AdditionalFiles Include="scripts/**/*.lua" />`, and mark a class:

```csharp
[LuaScripts("scripts")]
internal static partial class GameScripts;
```

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Package(options: new LuaPackageOptions { Scripts = GameScripts.All }));
Console.WriteLine(engine.Run(GameScripts.All["main"]).AsString()); // [start]
```

Debug builds interpret these scripts, and so does an engine with a time limit or budget, unless it has the `LuaIlCompiler` too.

Measure in Release. Scripts that mostly call the standard library gain little.

## Coming from another engine

| Habit | In looah |
| --- | --- |
| MoonSharp's `UserData.RegisterType<T>()`, or NLua giving scripts any object | Nothing is found by reflection. Mark the class `[LuaObject]`, or bind it with `[LuaBinding]` |
| `script.Globals["x"] = value` | `engine.SetGlobal("x", value)` |
| `DoString` | `engine.Run(source, "name.lua")` |
| A new state that has the standard library | `engine.Open(LuaLibraries.Safe)` |
| `x.MethodName()` in scripts | `x:method_name()`. For the declared names, put `[assembly: LuaNaming(LuaNaming.AsDeclared)]` in the project |
| Native C modules, `luanet`, `import` | Not supported |

## When the build fails

`LUA001` to `LUA017` come from looah's generators. `references/build-errors.md` lists them. If the compiler says that `LuaBinding`, `LuaShape` or
`LuaView` doesn't exist, look for one of those errors first, then check that the class is `partial` and marked.

## More depth

- The guide: https://github.com/scmccart/looah/blob/main/docs/README.md
- Every public type: https://github.com/scmccart/looah/blob/main/docs/api.md
