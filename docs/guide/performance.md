# Performance

Scripts run in an interpreter unless you ask for more. There are two ways to compile them, and you can use both:

| | [Runtime compiler](#compile-hot-functions) | [Build-time code](#compile-your-scripts-with-your-program) |
| --- | --- | --- |
| For | any script, mods included | scripts that you ship |
| Works under NativeAOT, on iOS and on consoles | no, scripts are interpreted there | yes |
| Under a time limit or an instruction budget | compiled | interpreted, unless the runtime compiler is there too |
| Costs | compiling while the game runs, on the thread pool | a larger program and a longer build |

In [our benchmarks](../benchmarks/m4.md) the two are about equally fast. Scripts that compute take 40 to 75% of the interpreter's time,
and a game's frame scripts 70 to 88%. Scripts that mostly call the standard library gain little.

## Habits that help

- **Keep what you use each frame in fields:** the `LuaFunction` you call, and strings from `engine.CreateString`.
- **Reuse the buffers** for arguments and results. `Call` with spans allocates nothing itself, nor does `Invoke` with numbers, booleans,
  enums and looah's own types. A .NET `string` is made anew each time.
- **Share a collection as a [view](tables.md#let-scripts-change-a-collection),** and not as a copy, if scripts read it often.
- **Use `c.Raise`, not an exception,** for [errors that scripts are expected to catch](functions.md#write-a-function).
- **Measure in Release,** without a debugger, after the first few seconds.
- **Collect on a loading screen,** with `engine.Collect()`, rather than let scripts call `collectgarbage`. `AllowCollect = false` stops them.

## Compile hot functions

Engines interpret Lua unless they are given a compiler. `LuaIlCompiler`, in the package `Looah.IlTier`, turns functions
that run often into .NET code while the script runs. `RuntimeFeature` is in the namespace `System.Runtime.CompilerServices`:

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

Keep the `if` as it is. Where .NET can't make code at run time or only interprets it, as on iOS or under NativeAOT, it is
false and scripts run in the interpreter. NativeAOT then leaves the compiler out of the program. A trimmed app can do the same by setting the
feature switch `Looah.IlTier` to false.

- **Scripts behave the same.** Results, error messages, tracebacks and [limits](untrusted-scripts.md) don't change. One line can: a
  traceback of "not enough memory" shows the last line where that function called something, or none, and compiled code
  can have a later one.
- **What gets faster** is Lua's own work: loops, arithmetic and calls. Time spent in the library or in your functions
  stays as it was.
- **A function is compiled after 1,000 calls or 10,000 iterations** of its loops, and later if it is long. That happens on
  the thread pool while the interpreter goes on. A loop that is already running continues in the compiled code.
  `LuaIlCompilerOptions` has these numbers.
- **A time limit and an instruction budget work with it.** Both are count hooks. Under one, functions run in a compiled form that counts, and the hook
  is called at the same instructions as without a compiler. Give a hook of your own a count of thousands: with a few instructions
  between calls, scripts are mostly interpreted. Under a hook with line, call or return events all code is interpreted.
- **Very long functions are interpreted,** from about 400 to 2,000 Lua instructions, depending on what they do, or from
  about 250 under a count hook. .NET wouldn't optimize code that large. Move a hot loop out of a long function.
- **`MaxMemory` doesn't count compiled code.** `LuaIlCompilerOptions.MaxCodeSize` limits it for each engine, to 32 MB by
  default. Past that, further functions are interpreted.

Engines can share one compiler.

## Compile your scripts with your program

Scripts that you ship can become C# in your build. They then run compiled everywhere, also under NativeAOT and on
platforms that forbid making code at run time. List the files in the project:

```xml
<ItemGroup>
  <AdditionalFiles Include="scripts/**/*.lua" />
</ItemGroup>
```

Mark a class, which gets a property `All` with the scripts of a folder:

```csharp
[LuaScripts("scripts")]
internal static partial class GameScripts;
```

Then run a script by its module name, and let `require` find the others:

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Package(options: new LuaPackageOptions { Scripts = GameScripts.All }));
Console.WriteLine(engine.Run(GameScripts.All["main"]).AsString()); // [start]
```

Here `scripts/main.lua` is `return require("ui.button").label("start")`, and `scripts/ui/button.lua` returns a table with
that function. `scripts/ui/init.lua` would be the module `ui`. `require` finds a script by that name only, while a module
source also takes `ui/button` for the same file.

- **Scripts behave as if loaded from source.** Results, error messages, tracebacks, memory limits, yields and hooks are the
  same.
- **Mods can still replace a script.** `LuaPackageOptions.Overrides` comes first, and overrides are interpreted.
- **The build finds syntax errors.** They are reported at the script's file and line, with the message that `load` would
  give.
- **Debug builds interpret the scripts,** since .NET wouldn't optimize the generated code there. Measure in Release.
- **The script's text is in your program.** The engine compiles it to Lua instructions when it loads the script, and then
  uses the C# made from the same instructions. A library that was built with another version of looah may not have the
  same: its scripts are then interpreted until it is built again.
- **It makes the program larger and the build longer.** Generated C# is many times the size of the Lua text. Compile the
  scripts that take time each frame, and leave data and one-time setup to a module source.
- **Very long functions are interpreted,** from about 500 to 3,000 Lua instructions, depending on what they do. The build
  says so with LUA017, which is a message and not a warning.
- **With a time limit or an instruction budget, scripts are interpreted.** To run them compiled then too, add the compiler
  [described above](#compile-hot-functions), where the platform allows it.
- **Files must be UTF-8.** Write other bytes in strings as escapes, such as `"\255"`.
