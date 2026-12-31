# Looah.IlTier

Makes Lua scripts in [looah](https://www.nuget.org/packages/Looah) faster: it compiles the functions that run often to .NET code, while the
scripts run.

looah works without this package, and then interprets scripts. In [our benchmarks](https://github.com/scmccart/looah/blob/main/docs/benchmarks/m4.md), scripts that compute
take 40 to 75% of the interpreter's time with it, and a game's frame scripts 70 to 88%. Scripts that mostly call the standard library gain
little.

## Install

You need .NET 10. This package brings the version of `Looah` that it belongs to, and needs exactly that one:

```sh
dotnet add package Looah.IlTier
```

## Use it

Give the engine a compiler. The sample needs `using Looah;` and `using System.Runtime.CompilerServices;`:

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

Keep the `if` as it is. Where .NET can't make code at run time, as on iOS or under NativeAOT, it is false and scripts are interpreted.
For those, looah can [compile your scripts with your program](https://github.com/scmccart/looah/blob/main/docs/guide/performance.md#compile-your-scripts-with-your-program) instead,
which doesn't need this package.

- **Scripts behave the same.** Results, error messages and limits don't change, except that a traceback of "not enough memory" can show another
  line.
- **Time limits and instruction budgets still work.**
- **`MaxMemory` doesn't count compiled code.** `LuaIlCompilerOptions.MaxCodeSize` limits it for each engine, to 32 MB by default.

## Learn more

- [Performance](https://github.com/scmccart/looah/blob/main/docs/guide/performance.md): what gets faster, and when a function is compiled.
- [looah's documentation](https://github.com/scmccart/looah/blob/main/docs/README.md)
- [Issues](https://github.com/scmccart/looah/issues), for bugs and questions

looah is under the [MIT license](https://github.com/scmccart/looah/blob/main/LICENSE).
