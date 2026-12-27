---
name: looah-embedding
description: 'Invoke when embedding Lua in a .NET 10 or C# application or game with looah (the Looah and Looah.IlTier NuGet packages): creating a LuaEngine, opening libraries, loading and calling scripts, exposing .NET objects, functions, events, enums and collections with [LuaObject], [LuaMember], [LuaModule], [LuaTable], [LuaTableView] or [LuaContract], running coroutines and jobs with LuaScheduler, compiling scripts with LuaIlCompiler or [LuaScripts], or handling LuaException. Also for build errors LUA001 to LUA017, for adding modding or scripting to a game, and for moving from MoonSharp, NLua or Lua-CSharp. Skip for limiting scripts you don''t trust (looah-sandboxing) and for writing the Lua itself (looah-scripting).'
---

# Embedding looah in a .NET host

looah is a Lua 5.1 engine with LuaJIT's extensions, written in C#. It uses source generators and no reflection, so it works under NativeAOT and
trimming. It needs **.NET 10**.

It has no release yet. This skill describes the previews of 0.1.0, whose API may still change. If a name here doesn't compile, look it up in
https://github.com/scmccart/looah/blob/main/docs/api.md.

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
engine.Globals[engine.CreateString("tower")] = engine.Binding<Tower.LuaBinding>().ToLua(new Tower());

var mod = (LuaLoadResult.Loaded)engine.Load(
    """
    function on_wave(number)
      if number % 5 == 0 then return tower:upgrade(1) end
      return "wave " .. number
    end
    """,
    "@mod.lua");
engine.Call(mod.Function);

LuaValue onWave = engine.Globals[engine.CreateString("on_wave")];
Console.WriteLine(engine.Invoke<int, string>(onWave, 4)); // wave 4
Console.WriteLine(engine.Invoke<int, string>(onWave, 5)); // range is now 7
```

- **A new engine has no libraries,** not even `print`. `LuaLibraries.Safe` has those that reach nothing outside. Open others one by one:
  `Io`, `OsTime`, `OsFiles`, `OsEnvironment`, `OsProcess`, `FileLoading`, `Debug`, `Environments`, and `Package` last.
- **`print` writes nowhere** until you set `LuaEngineOptions.Output`, for example to `new StreamOutput(Console.OpenStandardOutput())`.
- **`Load` compiles and never throws for bad source.** The cast to `Loaded` is for scripts known to be right.
- **Chunk names:** `"@mod.lua"` for a file, `"=name"` for anything else. Without a prefix it is taken as source text.
- **Scripts see `snake_case` names** and only marked members.
- **`Invoke<T1, …, TResult>`** takes the parameters' types first and the result's last. For several results it returns a tuple.

## Handle both kinds of error

A script from outside can fail to compile and can fail while it runs:

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
foreach (var source in new[] { "return 1 +", "return missing.field" })
{
    switch (engine.Load(source, "@mod.lua"))
    {
        case LuaLoadResult.Loaded loaded:
            LuaCallResult result = engine.TryCall(loaded.Function, [], []);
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

`Call` and `Invoke` throw a `LuaException` instead: `Message`, `Value` (the error object, any Lua value) and `LuaTraceback`. An exception thrown by
a host function becomes a Lua error, and is the `InnerException` if it reaches the host.

## Choose how to expose things

| To give scripts | Use |
| --- | --- |
| An object with state | `[LuaObject]` on a partial class, `[LuaMember]` on members |
| A set of functions, such as `game.spawn(…)` | `[LuaModule("game")]`, opened with `engine.Open(new GameApi(…))` |
| A class that isn't yours | A partial class with `[LuaBinding(typeof(X))]` and `[LuaInclude("Member")]` |
| Data, copied to and from a table | `[LuaTable]`, then `engine.RegisterMarshaler<X, X.LuaShape>()` |
| A list or dictionary that scripts change | A member of type `IList<T>` or `IDictionary<K, V>`, or `[LuaCollectionView]` |
| One small function | `engine.CreateFunction` |

| To use what scripts have | Use |
| --- | --- |
| A function | Keep its `LuaValue`, and `Invoke` it |
| An object with methods, such as an enemy's behaviour | An interface marked `[LuaContract]` |
| A large table, read or changed in place | A partial struct marked `[LuaTableView]` |

**Open `references/interop.md`** for a compiled sample of each, and their rules.

## Rules to keep

1. **One thread at a time for each engine.** Set `CheckedMode = true` in tests to find violations. After an `await`, code may be on another
   thread: don't touch the engine from there.
2. **Look things up once.** Keep the `LuaValue` of functions you call, and strings from `engine.CreateString`, in fields.
3. **Don't keep Lua values in statics,** or in objects that several engines share.
4. **`using` or `Dispose` each engine.** That closes scripts' files and takes their handlers off .NET events.
5. **Set `HandlerError`** if scripts can subscribe to events or pass callbacks. Otherwise their errors are thrown into the code that raises the event.
6. **For scripts that aren't yours, read the `looah-sandboxing` skill.** By default nothing stops an endless loop.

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
var sum = (LuaLoadResult.Loaded)engine.Load("local s = 0 for i = 1, 1e6 do s = s + i end return s", "=sum");
Console.WriteLine(engine.Call(sum.Function).AsNumber()); // 500000500000
```

- **`LuaIlCompiler`,** above, compiles hot functions of any script while the program runs. Keep the `if`: without dynamic code, as under
  NativeAOT, scripts stay interpreted.
- **`[LuaScripts("scripts")]`** on a static partial class compiles the project's own `.lua` files with it, also for NativeAOT. List them as
  `<AdditionalFiles Include="scripts/**/*.lua" />`, and load one with `engine.Load(GameScripts.All["main"])`. Debug builds interpret them.

Measure in Release. Scripts that mostly call the standard library gain little.

## Coming from another engine

| Habit | In looah |
| --- | --- |
| MoonSharp's `UserData.RegisterType<T>()`, or NLua giving scripts any object | Nothing is found by reflection. Mark the class `[LuaObject]`, or bind it with `[LuaBinding]` |
| `script.Globals["x"] = value` | `engine.Globals[engine.CreateString("x")] = …`, with a `LuaValue` |
| `DoString` | `Load`, then `Call` |
| A new state that has the standard library | `engine.Open(LuaLibraries.Safe)` |
| `x.MethodName()` in scripts | `x:method_name()`. For the declared names, put `[assembly: LuaNaming(LuaNaming.AsDeclared)]` in the project |
| Native C modules, `luanet`, `import` | Not supported |

## When the build fails

`LUA001` to `LUA017` come from looah's generators. `references/build-errors.md` lists them. If the compiler says that `LuaBinding`, `LuaShape` or
`LuaView` doesn't exist, look for one of those errors first, then check that the class is `partial` and marked.

## More depth

- The guide: https://github.com/scmccart/looah/blob/main/docs/README.md
- Every public type: https://github.com/scmccart/looah/blob/main/docs/api.md
