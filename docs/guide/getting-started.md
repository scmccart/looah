# Getting started

## Install

You need the .NET 10 SDK.

There is no release yet, so the packages are previews on GitHub Packages. GitHub asks for a sign-in even to read public
packages: make a [personal access token (classic)](https://github.com/settings/tokens) with the scope `read:packages`, and add
the source once:

```sh
dotnet nuget add source https://nuget.pkg.github.com/scmccart/index.json --name looah --username YOUR_GITHUB_NAME --password "$GITHUB_PACKAGES_TOKEN"
```

Here the token is in an environment variable, which keeps it out of your shell's history. On Linux and macOS add
`--store-password-in-clear-text`, as NuGet can't encrypt it there. Then, in your project:

```sh
dotnet add package Looah --prerelease
```

`Looah` has the engine, the standard library and the source generators. `Looah.IlTier` is an optional second package that
makes [hot functions faster](performance.md#compile-hot-functions). Both must have the same version.

Everything you need is in one namespace, so start each file with `using Looah;`. The samples leave that line out.

## Run a script

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
var hello = (LuaLoadResult.Loaded)engine.Load("return ('hello '):rep(2) .. 'world'", "=hello");
Console.WriteLine(engine.Call(hello.Function).AsString()); // hello hello world
```

- **`LuaEngine`** is one Lua state, with its own globals. Use it from one thread at a time, and dispose it at the end.
- **`Open`** adds libraries. A new engine has none, not even `print`. `LuaLibraries.Safe` has those that reach nothing outside.
- **`print` writes nowhere** until you say where, since a game rarely has a console. For one, make the engine with
  `new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(Console.OpenStandardOutput()) })`.
- **`Load`** compiles. It returns `Loaded` with a function, or `Rejected` with the syntax error. The cast here is for scripts
  that you know are right; the next sample handles both.
- **`"=hello"`** is the name used in messages. For a file, write `"@hello.lua"`.

## Handle a script's mistakes

A script can have a syntax error, and it can fail while it runs. A host that runs other people's scripts handles both:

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

`TryCall` returns the error, and `Call` throws it as a `LuaException`. See [Handle errors](scripts.md#handle-errors).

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

When you build, a source generator writes the nested class `LuaBinding`. It turns a `Hero` into a Lua value:

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
var hero = new Hero();
engine.Globals[engine.CreateString("hero")] = engine.Binding<Hero.LuaBinding>().ToLua(hero);
var quest = (LuaLoadResult.Loaded)engine.Load("hero:earn(20) return hero.name .. ' has ' .. hero.gold", "=quest");
Console.WriteLine(engine.Call(quest.Function).AsString()); // Ada has 20
Console.WriteLine(hero.Gold); // 20
```

Scripts see `snake_case` names, call methods with a colon, and can't reach anything you didn't mark.

## Call a script's function

```csharp
using var engine = new LuaEngine();
var script = (LuaLoadResult.Loaded)engine.Load("function damage(base, armor) return base * 10 / (10 + armor) end", "=rules");
engine.Call(script.Function); // runs the script, which defines the function
LuaValue damage = engine.Globals[engine.CreateString("damage")];
Console.WriteLine(engine.Invoke<double, double, double>(damage, 30, 5)); // 20
```

The type arguments of `Invoke` are the parameters' types, then the result's. Look the function up once and keep the
`LuaValue`, rather than looking it up for each call.

## Where to go next

- [Untrusted scripts](untrusted-scripts.md), before you run anything from a player.
- [Coroutines and jobs](coroutines.md), for scripts that say `wait(2)`.
- [Compile your scripts with your program](performance.md#compile-your-scripts-with-your-program), if you ship the scripts yourself.
- [All topics](../README.md).
