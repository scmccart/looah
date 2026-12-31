# Getting started

## Install

You need the .NET 10 SDK.

In your project:

```sh
dotnet add package Looah
```

`Looah` has the engine, the standard library and the source generators. `Looah.IlTier` is an optional second package that
makes [hot functions faster](performance.md#compile-hot-functions). Both must have the same version.

Everything you need is in one namespace, so start each file with `using Looah;`. The samples leave that line out.

## Run a script

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
LuaValue greeting = engine.Run("return ('hello '):rep(2) .. 'world'", "hello.lua");
Console.WriteLine(greeting.AsString()); // hello hello world
```

- **`LuaEngine`** is one Lua state, with its own globals. Use it from one thread at a time, and dispose it at the end. After that
  it runs nothing more.
- **`Open`** adds libraries. A new engine has none, not even `print`. `LuaLibraries.Safe` has those that reach nothing outside.
- **`print` writes nowhere** until you say where, since a game rarely has a console. For one, make the engine with
  `new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(Console.OpenStandardOutput()) })`.
- **`Run`** runs a script and returns its first result. `"hello.lua"` is the name used in messages. Any mistake of the script
  is a `LuaException`.

## Handle a script's mistakes

A script can have a syntax error, and it can fail while it runs. `Run` throws for both. To tell them apart, use `Load`, which
only compiles: it returns `Loaded` with a function, or `Rejected` with the syntax error.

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

`TryCall` returns the error, and `Call` throws it as a `LuaException`. `Load` takes the name as Lua does, with an `@` before
a file's. See [Run a script](scripts.md#run-a-script) and [Handle errors](scripts.md#handle-errors).

## Give scripts an object

Mark a partial class, and the members scripts may use:

```csharp
[LuaObject]
public partial class Hero
{
    [LuaMember]
    public string Name { get; set; } = "Ada";

    [LuaMember]
    public int Gold { get; private set; }

    [LuaMember]
    public void Earn(int amount) => Gold += amount;
}
```

When you build, a source generator writes the code that connects the class to Lua. Then a `Hero` can be a global:

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
var hero = new Hero();
engine.SetGlobal("hero", hero);
LuaValue report = engine.Run("hero:earn(20) return hero.name .. ' has ' .. hero.gold", "quest.lua");
Console.WriteLine(report.AsString()); // Ada has 20
Console.WriteLine(hero.Gold); // 20
```

Scripts see `snake_case` names, call methods with a colon, and can't reach anything you didn't mark.

## Call a script's function

```csharp
using var engine = new LuaEngine();
engine.Run("function damage(base, armor) return base * 10 / (10 + armor) end", "rules.lua"); // defines the function
LuaFunction damage = engine.GetGlobal<LuaFunction>("damage");
Console.WriteLine(engine.Invoke<double, double, double>(damage, 30, 5)); // 20
```

The type arguments of `Invoke` are the parameters' types, then the result's. Look the function up once and keep it,
rather than looking it up for each call. `GetGlobal` throws a `LuaException` if the script didn't define a function of that
name.

## Try a preview

Each change also makes a preview of the next version, on [GitHub Packages](https://github.com/scmccart/looah/packages). To try one, add
that source. GitHub asks for a sign-in even to read public packages: a [personal access token (classic)](https://github.com/settings/tokens)
with the scope `read:packages`.

```sh
dotnet nuget add source https://nuget.pkg.github.com/scmccart/index.json --name looah --username YOUR_GITHUB_NAME --password "$GITHUB_PACKAGES_TOKEN"
dotnet add package Looah --prerelease
```

Here the token is in an environment variable, which keeps it out of your shell's history. On Linux and macOS add
`--store-password-in-clear-text` to the first command, as NuGet can't encrypt it there.

## Where to go next

- [Untrusted scripts](untrusted-scripts.md), before you run anything from a player.
- [Coroutines and jobs](coroutines.md), for scripts that say `wait(2)`.
- [Compile your scripts with your program](performance.md#compile-your-scripts-with-your-program), if you ship the scripts yourself.
- [All topics](../README.md).
