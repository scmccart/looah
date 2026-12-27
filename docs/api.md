# Public API

Every public type of the packages `Looah` and `Looah.IlTier`, in one place, for reviewing the API before the first release.
The declarations are generated from the built assemblies, and a test fails when they differ from the code. So a change to
the public API shows in this file's diff. Options show their defaults. Of the attributes, only those are shown that a caller or
the compiler goes by.

- **Start with [Points to decide](#points-to-decide).** They are what I would settle before 0.1.0, with a recommendation for each.
- **Then skim the parts by audience.** Parts 1 to 8 are for people who embed looah. [Part 9](#9-for-generated-code) is public only
  because generated code calls it.
- **What a member does** is in its XML documentation, which is in the package.

To update the declarations after a change, run
`LOOAH_UPDATE_API=1 dotnet test --project tests/Looah.Generators.Tests -- --filter-class '*ApiDocumentTests'`. A new type first
needs a mark here, `<!-- api TypeName -->`, with an empty `csharp` block under it.

## At a glance

| Part | Types | Main entry points |
| --- | --- | --- |
| [1. Engine and scripts](#1-engine-and-scripts) | engine, options, loading, scripts built into a program | `LuaEngine`, `LuaEngineOptions`, `LuaLoadResult`, `LuaScripts` |
| [2. Values](#2-values) | the Lua types | `LuaValue`, `LuaTable`, `LuaString`, `LuaFunction` |
| [3. .NET functions and errors](#3-net-functions-and-errors) | writing functions by hand, errors | `LuaHostFunction`, `LuaCallContext`, `LuaException` |
| [4. Binding .NET types](#4-binding-net-types) | attributes the generators read | `[LuaObject]`, `[LuaMember]`, `[LuaModule]`, `[LuaTable]`, `[LuaContract]` |
| [5. Coroutines and jobs](#5-coroutines-and-jobs) | resuming, waiting, tasks | `LuaThread`, `LuaScheduler` |
| [6. Standard library](#6-standard-library) | libraries, and what each needs from the host | `LuaLibraries`, `ILuaFileSystem`, `ILuaModuleSource` |
| [7. Debugging and memory](#7-debugging-and-memory) | hooks, call levels, memory that .NET objects hold | `LuaHook`, `LuaCallLevel`, `ILuaMemoryHolder` |
| [8. Runtime compiler](#8-runtime-compiler) | the package `Looah.IlTier` | `LuaIlCompiler` |
| [9. For generated code](#9-for-generated-code) | marshalers, binding base classes, compiled code | none for people |

## Points to decide

Nothing has shipped, so all of these are still free to change. The first three affect every user's first hour.

### 1. Running a script takes too much ceremony

The shortest way to run a script today needs a cast to a nested type:

```csharp
var chunk = (LuaLoadResult.Loaded)engine.Load("return 6 * 7", "=sample");
var answer = engine.Call(chunk.Function).AsNumber();
```

`Load` returns a closed result, so a host that shows syntax errors to users can't forget to. Everyone else casts, and gets an
`InvalidCastException` with no message about the script when it has a syntax error.

**Recommendation:** add `LuaValue Run(string source, string chunkName = …)`, and a `LoadOrThrow` that returns the `LuaFunction` and
throws a `LuaException` with the syntax error. Keep `Load` as it is.

### 2. Setting a global or passing an object is wordy

```csharp
engine.Globals[engine.CreateString("player")] = engine.Binding<Player.LuaBinding>().ToLua(player);
```

`LuaTable` has indexers for `LuaValue` and `int` but not for `string`, because a string belongs to an engine and a table doesn't know
its engine. And `LuaBinding` is a generated name that has to be known.

**Recommendation:** add `engine.SetGlobal<T>(string name, T value)` and `engine.GetGlobal<T>(string name)`, which convert as `Invoke` does.
That alone still needs `engine.RegisterBinding<Player, Player.LuaBinding>()` first, since `Invoke` throws for a type that isn't
registered. So also let a `[LuaObject]` class tell the engine its binding, through an interface that the generator adds to it.

### 3. Chunk names use Lua's prefixes

The second argument of `Load` is `"@file.lua"` for a file and `"=name"` for any other name, as in Lua's C API. Without a prefix it is
taken as source text, and errors read `[string "file.lua"]:1:`. `Load`'s documentation says so, but .NET developers won't expect it.

**Recommendation:** keep the raw form in `Load`, and let `Run` from point 1 take a plain file name.

### 4. `LuaCallContext` serves two audiences

It has about 70 members. Among them are ones only generated code needs: `GivenCount`, `TryArgument`, `Rest`, `TryRest`, `RestSpan`,
`TryRestSpan`, `SpanArgument`, `TrySpanArgument`, `IsTypeArgument`, `TypeArgument`, `NoOverload`, `Subscribe` and `Unsubscribe`.
All show up in code completion for a person who writes a function by hand.

**Recommendation:** mark those `[EditorBrowsable(Never)]`, as `Looah.CompilerServices` is. Moving them to a separate type
would be cleaner, but costs a wrapper in each generated call.

### 5. The marshalers and binding base classes are in the main namespace

`using Looah;` brings 27 types that hardly anyone but generated code names: all of part 9 that isn't already in
`Looah.CompilerServices`.

**Recommendation:** move them to a namespace `Looah.Interop`. `ILuaMarshaler<T>` and `LuaReading`, which hosts use to write a conversion,
stay where they are.

### 6. Two ways to add a conversion, with similar names

- `LuaConverter<T>` is registered with an engine by `RegisterConversion`, and is a class with virtual methods.
- `ILuaMarshaler<T>` has static methods, and is named in `[LuaMarshal]` or `[LuaMarshaler]`, or registered with `RegisterMarshaler`.

`LuaConvert<T>`, `LuaConverter<T>`, `LuaMarshal`, `LuaMarshalAttribute`, `LuaMarshalerAttribute` and `ILuaMarshaler<T>` all exist and are
easy to mix up.

**Recommendation:** drop `LuaConverter<T>` and `RegisterConversion` from the public API. `RegisterMarshaler` covers them, with the type that
the attributes also accept. What is lost is a conversion that keeps state in an object of its own. Rename the assembly-wide `[LuaMarshaler]` to `[LuaDefaultMarshaler]`.

### 7. `LuaEngine` has members only the standard library needs

`CreateProtectedCall`, `CreateCoroutineFunction`, `StartsWithLineDirective`, `FormatNumber`, `TryParseNumber` and `MaxNumberLength`. They are public because the standard library may only use what any other library can.

**Recommendation:** keep that rule, and hide them from code completion.

### 8. Three names lack the `Lua` prefix

`StreamOutput`, `SystemEnvironment` and `SystemProcess` do; `LuaFolder` and `LuaMemoryFileSystem` beside them don't.

**Recommendation:** rename them to `LuaStreamOutput`, `LuaSystemEnvironment` and `LuaSystemProcess`.

### 9. Two ways to raise an error in a function

`LuaCallContext.Error`, `ArgumentError`, `TypeError` and `ConversionError` throw. `Raise` returns a value the function has to
return, and is much cheaper when Lua catches the error. The names don't say which is which.

**Recommendation:** rename the first group `Throw…` (`ThrowError`, `ThrowArgumentError`, …), and `LuaAssignment.TypeError` with them.

### 10. `ReadOnly` does nothing on an event or a method

`[LuaMember(ReadOnly = true)]` and `[LuaInclude(…, ReadOnly = true)]` are accepted there and ignored.

**Recommendation:** make it a build error, like the other marks that can't apply.

### 11. Documentation refers to internal decisions

Summaries that users see in their editor cite `D-026`, `engine R4` or a change's design.

**Recommendation:** move those references from the public XML documentation to ordinary comments.

### 12. Nothing stops an endless loop by default

An engine limits memory (256 MB) and call depth (200,000 on each thread), but not running time. `while true do end` never returns
unless the host writes a count hook that raises an error. For hosts that run untrusted scripts that is easy to miss.

**Recommendation:** add `LuaEngineOptions.MaxInstructions`, unlimited by default, with a way to renew it before each call.

### 13. A disposed engine still runs scripts

After `Dispose`, `Load` and `Call` still work, while `Own`, a scheduler and the files of `io` refuse.

**Recommendation:** throw `ObjectDisposedException` from every entry point: loading, calling and resuming.

### 14. Smaller questions

- **`LuaCallLevel` and `LuaFunction`** both give `What`, `Source`, `ShortSource`, `ChunkName` and the line numbers. The level needs its own,
  as some levels have no function: a tail call, for one. Is the repetition fine?
- **`Invoke`** has 36 overloads: up to 8 arguments, and 0 to 3 results. Up to 4 arguments would leave 20.
- **`LuaIoResult`** has POSIX error numbers as `int` constants. An `enum LuaIoError` would show what a port usually returns, but it would
  have to allow others, since the operating system's own numbers pass through.

## 1. Engine and scripts

One `LuaEngine` is one Lua state, for one .NET thread at a time. Options are fixed when it is made.

<!-- api LuaEngine -->
```csharp
public sealed class LuaEngine : IDisposable
{
    public const int MaxNumberLength = 24;
    public LuaEngine(LuaEngineOptions? options = null);
    public LuaRandom Random { get; }
    public LuaEngineOptions Options { get; }
    public LuaTable Globals { get; }
    public LuaThread MainThread { get; }
    public void RegisterContract<T, TContract>() where T : class where TContract : LuaContract, ILuaContract<TContract>, T;
    public void ChargeMemory(long bytes);
    public void AddMemoryHolder(ILuaMemoryHolder holder);
    public long MeasureMemory();
    public void Own(IDisposable resource);
    public void Dispose();
    public LuaThread CreateThread(LuaFunction function);
    public LuaFunction CreateCoroutineFunction(LuaFunction function);
    public void Open(params ReadOnlySpan<LuaLibrary> libraries);
    public LuaLoadResult Load(string source, string chunkName, LuaTable? environment = null);
    public LuaLoadResult Load(ReadOnlyMemory<byte> source, string chunkName, LuaTable? environment = null);
    public LuaLoadResult Load(LuaScript script, LuaTable? environment = null);
    public LuaLoadResult Load(LuaSourceReader reader, string chunkName, LuaTable? environment = null);
    public static bool StartsWithLineDirective(ReadOnlyMemory<byte> source);
    public LuaFunction CreateFunction(string name, LuaHostFunction body);
    public LuaTable CreateTable(int arrayCount = 0, int recordCount = 0);
    public LuaString CreateString(string text);
    public LuaString CreateNameString(string name);
    public LuaString CreateString(ReadOnlySpan<byte> bytes);
    public LuaTable? GetTypeMetatable(LuaType type);
    public void SetTypeMetatable(LuaType type, LuaTable? metatable);
    public LuaValue Call(LuaValue function, params ReadOnlySpan<LuaValue> arguments);
    public int Call(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results);
    public LuaCallResult TryCall(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results, LuaValue handler = default(LuaValue));
    public LuaFunction CreateProtectedCall(bool withHandler);
    public LuaTable? GetMetatable(LuaValue value);
    public static int FormatNumber(double value, Span<byte> destination);
    public static bool TryParseNumber(ReadOnlySpan<byte> text, out double value);
    public LuaString ToText(LuaValue value);
    public string Traceback(LuaThread thread, string? message = null, int level = 0);
    public LuaTable? GetEnvironment(LuaFunction function);
    public bool TrySetEnvironment(LuaFunction function, LuaTable environment);
    public void Collect();
    public void RunFinalizers();
    public void KeepForFinalizer(LuaUserdata userdata);
    public LuaUserdata CreateUserdata(object value, LuaTable? metatable = null);
    public void RegisterBinding<T, TBinding>() where T : class where TBinding : LuaObjectBinding<T>, ILuaBinding<TBinding>;
    public ReadOnlySpan<LuaString> TableKeys<TKeys>() where TKeys : ILuaTableKeys;
    public TBinding Binding<TBinding>() where TBinding : LuaObjectBinding, ILuaBinding<TBinding>;
    public void RegisterConversion<T>(LuaConverter<T> converter);
    public void RegisterMarshaler<T, TMarshaler>() where TMarshaler : ILuaMarshaler<T>;
    public void Invoke(LuaValue function);
    public TResult Invoke<TResult>(LuaValue function);
    public (TResult1, TResult2) Invoke<TResult1, TResult2>(LuaValue function);
    public (TResult1, TResult2, TResult3) Invoke<TResult1, TResult2, TResult3>(LuaValue function);
    public void Invoke<T1>(LuaValue function, T1 arg1);
    public TResult Invoke<T1, TResult>(LuaValue function, T1 arg1);
    public (TResult1, TResult2) Invoke<T1, TResult1, TResult2>(LuaValue function, T1 arg1);
    public (TResult1, TResult2, TResult3) Invoke<T1, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1);
    public void Invoke<T1, T2>(LuaValue function, T1 arg1, T2 arg2);
    public TResult Invoke<T1, T2, TResult>(LuaValue function, T1 arg1, T2 arg2);
    public (TResult1, TResult2) Invoke<T1, T2, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2);
    public void Invoke<T1, T2, T3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3);
    public TResult Invoke<T1, T2, T3, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3);
    public (TResult1, TResult2) Invoke<T1, T2, T3, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3);
    public void Invoke<T1, T2, T3, T4>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4);
    public TResult Invoke<T1, T2, T3, T4, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4);
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4);
    public void Invoke<T1, T2, T3, T4, T5>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5);
    public TResult Invoke<T1, T2, T3, T4, T5, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5);
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5);
    public void Invoke<T1, T2, T3, T4, T5, T6>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6);
    public TResult Invoke<T1, T2, T3, T4, T5, T6, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6);
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, T6, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, T6, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6);
    public void Invoke<T1, T2, T3, T4, T5, T6, T7>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7);
    public TResult Invoke<T1, T2, T3, T4, T5, T6, T7, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7);
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, T6, T7, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, T6, T7, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7);
    public void Invoke<T1, T2, T3, T4, T5, T6, T7, T8>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8);
    public TResult Invoke<T1, T2, T3, T4, T5, T6, T7, T8, TResult>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8);
    public (TResult1, TResult2) Invoke<T1, T2, T3, T4, T5, T6, T7, T8, TResult1, TResult2>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8);
    public (TResult1, TResult2, TResult3) Invoke<T1, T2, T3, T4, T5, T6, T7, T8, TResult1, TResult2, TResult3>(LuaValue function, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8);
}
```

The limits have defaults, and none can be turned off.

<!-- api LuaEngineOptions -->
```csharp
public sealed record LuaEngineOptions : IEquatable<LuaEngineOptions>
{
    public LuaEngineOptions();
    public int MaxCallDepth { get; init; } = 200000;
    public int MaxStackSlots { get; init; } = 16777216;
    public int MaxNesting { get; init; } = 200;
    public int MaxStringLength { get; init; } = 268435456;
    public long MaxMemory { get; init; } = 268435456;
    public bool CheckedMode { get; init; } = false;
    public ILuaOutput? Output { get; init; }
    public bool AllowCollect { get; init; } = true;
    public long MaxPatternSteps { get; init; } = 100000000;
    public long MaxConvertedEntries { get; init; } = 10000000;
    public double RandomSeed { get; init; } = 0;
    public Action<LuaException>? HandlerError { get; init; }
    public LuaRuntimeCompiler? Compiler { get; init; }
}
```

Loading gives one of two results:

<!-- api LuaLoadResult -->
```csharp
public abstract class LuaLoadResult
{
    // No public or protected constructor.
}
```

<!-- api LuaLoadResult.Loaded -->
```csharp
public sealed class Loaded : LuaLoadResult
{
    // No public or protected constructor.
    public LuaFunction Function { get; }
}
```

<!-- api LuaLoadResult.Rejected -->
```csharp
public sealed class Rejected : LuaLoadResult
{
    // No public or protected constructor.
    public string Message { get; }
    public string ChunkName { get; }
    public int Line { get; }
}
```

<!-- api LuaSourceReader -->
```csharp
public delegate ReadOnlySpan<byte> LuaSourceReader();
```

A protected call, `LuaEngine.TryCall`, gives:

<!-- api LuaCallResult -->
```csharp
public readonly struct LuaCallResult
{
    public bool Succeeded { get; }
    public int Count { get; }
    public LuaValue Error { get; }
    public LuaException? Exception { get; }
}
```

**Scripts compiled with the program.** `[LuaScripts("folder")]` on a static partial class gives it a property `All`.

<!-- api LuaScriptsAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaScriptsAttribute : Attribute
{
    public LuaScriptsAttribute(string folder);
    public string Folder { get; }
}
```

<!-- api LuaScriptSet -->
```csharp
public sealed class LuaScriptSet : IReadOnlyCollection<LuaScript>, IEnumerable<LuaScript>, IEnumerable
{
    public LuaScriptSet(IEnumerable<LuaScript> scripts);
    public int Count { get; }
    public LuaScript this[string name] { get; }
    public bool TryGet(string name, [NotNullWhen(true)] out LuaScript? script);
    public IEnumerator<LuaScript> GetEnumerator();
}
```

<!-- api LuaScript -->
```csharp
public sealed class LuaScript
{
    [EditorBrowsable(EditorBrowsableState.Never)] public LuaScript(string name, string chunkName, CompiledScript code);
    public string Name { get; }
    public string ChunkName { get; }
    public ReadOnlySpan<byte> Source { get; }
    [EditorBrowsable(EditorBrowsableState.Never)] public CompiledScript Code { get; }
    public override string ToString();
}
```

## 2. Values

`LuaValue` is a 16-byte struct. The reference types derive from `LuaObject`, which only looah can derive from.

<!-- api LuaValue -->
```csharp
public readonly struct LuaValue : IEquatable<LuaValue>
{
    public LuaValue(double number);
    public LuaValue(bool boolean);
    public LuaValue(LuaString? value);
    public LuaValue(LuaTable? value);
    public LuaValue(LuaFunction? value);
    public LuaValue(LuaThread? value);
    public LuaValue(LuaUserdata? value);
    public LuaValue(LuaObject? value);
    public static LuaValue Nil { get; }
    public static LuaValue True { get; }
    public static LuaValue False { get; }
    public LuaType Type { get; }
    public string TypeName { get; }
    public bool IsNil { get; }
    public bool IsBoolean { get; }
    public bool IsNumber { get; }
    public bool IsString { get; }
    public bool IsTable { get; }
    public bool IsFunction { get; }
    public bool IsThread { get; }
    public bool IsUserdata { get; }
    public bool IsTruthy { get; }
    public bool IsFalsy { get; }
    public double AsNumber();
    public bool AsBoolean();
    public LuaString AsString();
    public LuaTable AsTable();
    public LuaFunction AsFunction();
    public LuaThread AsThread();
    public LuaUserdata AsUserdata();
    public LuaObject? AsObject();
    public bool TryGetNumber(out double number);
    public bool TryGetBoolean(out bool boolean);
    public bool TryGetString([NotNullWhen(true)] out LuaString? value);
    public bool TryGetTable([NotNullWhen(true)] out LuaTable? value);
    public bool TryGetFunction([NotNullWhen(true)] out LuaFunction? value);
    public bool TryGetThread([NotNullWhen(true)] out LuaThread? value);
    public bool TryGetUserdata([NotNullWhen(true)] out LuaUserdata? value);
    public static bool RawEquals(LuaValue a, LuaValue b);
    public bool Equals(LuaValue other);
    public override bool Equals(object? obj);
    public override int GetHashCode();
    public override string ToString();
    public static bool operator ==(LuaValue a, LuaValue b);
    public static bool operator !=(LuaValue a, LuaValue b);
    public static implicit operator LuaValue(double number);
    public static implicit operator LuaValue(bool boolean);
    public static implicit operator LuaValue(LuaString? value);
    public static implicit operator LuaValue(LuaTable? value);
    public static implicit operator LuaValue(LuaFunction? value);
    public static implicit operator LuaValue(LuaThread? value);
    public static implicit operator LuaValue(LuaUserdata? value);
}
```

<!-- api LuaType -->
```csharp
public enum LuaType : byte
{
    Nil = 0,
    Boolean = 1,
    Number = 2,
    String = 3,
    Table = 4,
    Function = 5,
    Thread = 6,
    Userdata = 7,
}
```

<!-- api LuaTypeNames -->
```csharp
public static class LuaTypeNames
{
    public static string Name(this LuaType type);
}
```

<!-- api LuaObject -->
```csharp
public abstract class LuaObject
{
    // No public or protected constructor.
    public abstract LuaType Type { get; }
}
```

Every member of `LuaTable` is raw: none calls a metamethod.

<!-- api LuaTable -->
```csharp
public sealed class LuaTable : LuaObject, IEnumerable<KeyValuePair<LuaValue, LuaValue>>, IEnumerable
{
    // No public or protected constructor.
    public override LuaType Type { get; }
    public LuaTable? Metatable { get; set; }
    public bool IsWeak { get; }
    public LuaValue this[LuaValue key] { get; set; }
    public LuaValue this[int key] { get; set; }
    public int Length { get; }
    public LuaValue RawGet(LuaValue key);
    public LuaValue RawGet(int key);
    public LuaValue RawGet(LuaString key);
    public void RawSet(LuaValue key, LuaValue value);
    public bool Next(ref LuaValue key, out LuaValue value);
    public void Presize(int arrayCount, int recordCount);
    public void Clear();
    public LuaTable.Enumerator GetEnumerator();
    public override string ToString();
}
```

<!-- api LuaTable.Enumerator -->
```csharp
public struct Enumerator : IEnumerator<KeyValuePair<LuaValue, LuaValue>>, IEnumerator, IDisposable
{
    public readonly KeyValuePair<LuaValue, LuaValue> Current { get; }
    public bool MoveNext();
    public void Reset();
    public readonly void Dispose();
}
```

A Lua string is bytes, not characters.

<!-- api LuaString -->
```csharp
public sealed class LuaString : LuaObject, IEquatable<LuaString>, IComparable<LuaString>
{
    // No public or protected constructor.
    public const int ShortLength = 40;
    public static LuaString Empty { get; }
    public int Length { get; }
    public byte this[int index] { get; }
    public override LuaType Type { get; }
    public static LuaString Create(ReadOnlySpan<byte> bytes);
    public static LuaString FromString(string text);
    public ReadOnlySpan<byte> AsSpan();
    public byte[] ToArray();
    public override string ToString();
    public bool TryParseNumber(out double value);
    public bool Equals(LuaString? other);
    public override bool Equals(object? obj);
    public override int GetHashCode();
    public int CompareTo(LuaString? other);
    public static bool operator ==(LuaString? a, LuaString? b);
    public static bool operator !=(LuaString? a, LuaString? b);
}
```

<!-- api LuaFunction -->
```csharp
public abstract class LuaFunction : LuaObject
{
    // No public or protected constructor.
    public override sealed LuaType Type { get; }
    public string What { get; }
    public string ChunkName { get; }
    public string Source { get; }
    public string ShortSource { get; }
    public int LineDefined { get; }
    public int LastLineDefined { get; }
    public ReadOnlySpan<int> InstructionLines { get; }
    public int UpvalueCount { get; }
    public int ParameterCount { get; }
    public bool IsVararg { get; }
    public override string ToString();
    public string? GetUpvalue(int index, out LuaValue value);
    public string? SetUpvalue(int index, LuaValue value);
    public string? GetParameterName(int index);
    public object? GetUpvalueIdentity(int index);
    public void JoinUpvalue(int index, LuaFunction other, int otherIndex);
}
```

<!-- api LuaUserdata -->
```csharp
public sealed class LuaUserdata : LuaObject
{
    // No public or protected constructor.
    public object Value { get; }
    public LuaTable? Metatable { get; set; }
    public override LuaType Type { get; }
    public override string ToString();
}
```

**Conversion** between .NET types and values, by an engine's registered conversions:

<!-- api LuaConvert<T> -->
```csharp
public static class LuaConvert<T>
{
    public static bool IsSupported(LuaEngine engine);
    public static LuaValue ToLua(LuaEngine engine, T value);
    public static bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result);
}
```

<!-- api LuaConverter<T> -->
```csharp
public abstract class LuaConverter<T>
{
    protected LuaConverter();
    public virtual string Expected { get; }
    public abstract LuaValue ToLua(LuaEngine engine, T value);
    public abstract bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result);
}
```

**Numbers:** the engine's random generator, and what bit operations do to a number.

<!-- api LuaRandom -->
```csharp
public sealed class LuaRandom
{
    public const int StateSize = 32;
    public LuaRandom(double seed = 0);
    public void Seed(double seed);
    public double NextDouble();
    public void SaveState(Span<byte> destination);
    public void RestoreState(ReadOnlySpan<byte> source);
}
```

<!-- api LuaBits -->
```csharp
public static class LuaBits
{
    public static int ToInt32(double value);
}
```

## 3. .NET functions and errors

A function reads its arguments from the context, and returns how many results it pushed.

<!-- api LuaHostFunction -->
```csharp
public delegate int LuaHostFunction(ref LuaCallContext context);
```

<!-- api LuaCallContext -->
```csharp
public ref struct LuaCallContext
{
    public const int Continue = -2147483648;
    public readonly LuaEngine Engine { get; }
    public readonly LuaThread Thread { get; }
    public readonly LuaTable ThreadEnvironment { get; set; }
    public readonly int ArgumentCount { get; }
    public readonly string FunctionName { get; }
    public readonly ReadOnlySpan<LuaValue> Arguments { get; }
    public readonly LuaValue this[int index] { get; }
    public readonly bool IsYieldable { get; }
    public readonly int PushedCount { get; }
    public readonly int GivenCount { get; }
    public readonly int Await<T, TMarshaler>(Task<T> task) where TMarshaler : ILuaMarshaler<T>;
    public readonly int Await<T>(Task<T> task);
    public readonly int Await(Task task);
    public readonly int Await<T, TMarshaler>(ValueTask<T> task) where TMarshaler : ILuaMarshaler<T>;
    public readonly int Await<T>(ValueTask<T> task);
    public readonly int Await(ValueTask task);
    public readonly void Push(LuaValue value);
    public readonly int Return(LuaValue value);
    public readonly int Return(LuaValue first, LuaValue second);
    public readonly int Return(ReadOnlySpan<LuaValue> values);
    public readonly Span<LuaValue> ReturnSlots(int count);
    public readonly double CheckNumber(int index);
    public readonly double OptionalNumber(int index, double @default);
    public readonly long CheckInteger(int index);
    public readonly int CheckInt(int index);
    public readonly int OptionalInt(int index, int @default);
    public readonly LuaString CheckString(int index);
    public readonly LuaTable CheckTable(int index);
    public readonly LuaFunction CheckFunction(int index);
    public readonly T Argument<T>(int index);
    public readonly T Argument<T, TMarshaler>(int index) where TMarshaler : ILuaMarshaler<T>;
    [DoesNotReturn] public readonly void ConversionError(int index, string expected);
    public readonly LuaValue CheckAny(int index);
    [DoesNotReturn] public readonly void TypeError(int index, string expected);
    [DoesNotReturn] public readonly void ArgumentError(int index, string message);
    [DoesNotReturn] public readonly void Error(string message);
    [DoesNotReturn] public readonly void Error(LuaString message, int level = 1);
    public readonly int Call(LuaValue function, ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results);
    public readonly LuaValue CaughtValue(LuaException error);
    public readonly int CallThen(LuaValue function, ReadOnlySpan<LuaValue> arguments, LuaContinuation then);
    public readonly int CallProtectedThen(LuaValue function, ReadOnlySpan<LuaValue> arguments, LuaContinuation then, LuaValue handler = default(LuaValue));
    public readonly int CollectThen(LuaContinuation then, bool raiseErrors = false);
    public readonly int Raise(LuaValue error);
    public readonly int Raise(LuaString message, int level);
    public readonly int Yield(ReadOnlySpan<LuaValue> values, LuaContinuation then);
    public readonly LuaResumeResult Resume(LuaThread coroutine, ReadOnlySpan<LuaValue> arguments);
    public readonly LuaValue Index(LuaValue value, LuaValue key);
    public readonly bool LessThan(LuaValue a, LuaValue b);
    public readonly LuaThread CheckThread(int index);
    public readonly void Pop(int count);
    public readonly LuaCallLevel GetLevel(int level);
    public readonly void SetHook(LuaValue function, LuaHookMask mask, int count = 0, bool inherited = true);
    public readonly LuaHook GetHook();
    public readonly string Traceback(string? message = null, int level = 0);
    public readonly ReadOnlySpan<LuaValue> Pushed(int count);
    public readonly TDelegate Subscribe<TDelegate, THandler>(int index, object? source, Action<object?, Delegate> remove) where TDelegate : Delegate where THandler : LuaHandler<TDelegate>, new();
    public readonly TDelegate? Unsubscribe<TDelegate, THandler>(int index) where TDelegate : Delegate where THandler : LuaHandler<TDelegate>, new();
    public readonly bool TryArgument<T>(int index, [MaybeNullWhen(false)] out T result);
    public readonly bool TryArgument<T, TMarshaler>(int index, [MaybeNullWhen(false)] out T result) where TMarshaler : ILuaMarshaler<T>;
    public readonly T[] Rest<T, TMarshaler>(int index) where TMarshaler : ILuaMarshaler<T>;
    public readonly bool TryRest<T, TMarshaler>(int index, [NotNullWhen(true)] out T[]? result) where TMarshaler : ILuaMarshaler<T>;
    public readonly LuaSpanArgument<T, TMarshaler> RestSpan<T, TMarshaler>(int index) where TMarshaler : ILuaMarshaler<T>;
    public readonly bool TryRestSpan<T, TMarshaler>(int index, out LuaSpanArgument<T, TMarshaler> result) where TMarshaler : ILuaMarshaler<T>;
    public readonly LuaSpanArgument<T, TMarshaler> SpanArgument<T, TMarshaler>(int index, bool stored) where TMarshaler : ILuaMarshaler<T>;
    public readonly bool TrySpanArgument<T, TMarshaler>(int index, bool stored, out LuaSpanArgument<T, TMarshaler> result) where TMarshaler : ILuaMarshaler<T>;
    public readonly bool IsTypeArgument(int index, ReadOnlySpan<byte> name);
    public readonly void TypeArgument(int index, ReadOnlySpan<byte> name);
    public readonly int NoOverload(string name, int first, string expected);
}
```

<!-- api LuaContinuation -->
```csharp
public delegate int LuaContinuation(ref LuaCallContext context, bool succeeded, int count);
```

Every Lua error is a `LuaException`. `LuaExitException` is `os.exit`, which no script can catch.

<!-- api LuaException -->
```csharp
public class LuaException : Exception
{
    public LuaException(LuaValue value);
    public LuaException(string message);
    public LuaException(LuaValue value, Exception? inner);
    public LuaValue Value { get; }
    public string? LuaTraceback { get; }
    public override string Message { get; }
}
```

<!-- api LuaExitException -->
```csharp
public sealed class LuaExitException : Exception
{
    public LuaExitException(int code, bool close = false);
    public int Code { get; }
    public bool Close { get; }
}
```

## 4. Binding .NET types

The generators read these attributes. The first group chooses what kind of thing a type is to scripts.

<!-- api LuaObjectAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaObjectAttribute : Attribute
{
    public LuaObjectAttribute(string? name = null);
    public string? Name { get; }
    public bool Identity { get; set; }
}
```

<!-- api LuaBindingAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaBindingAttribute : Attribute
{
    public LuaBindingAttribute(Type type, string? name = null);
    public Type Type { get; }
    public string? Name { get; }
    public Type? Extends { get; set; }
    public bool Identity { get; set; }
}
```

<!-- api LuaModuleAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaModuleAttribute : Attribute
{
    public LuaModuleAttribute(string? name = null);
    public string? Name { get; }
    public bool Global { get; set; }
    public Type? Type { get; set; }
}
```

<!-- api LuaTableAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class LuaTableAttribute : Attribute
{
    public LuaTableAttribute();
    public LuaUnknownKeys UnknownKeys { get; set; }
}
```

<!-- api LuaUnknownKeys -->
```csharp
public enum LuaUnknownKeys
{
    Ignore = 0,
    Refuse = 1,
}
```

<!-- api LuaTableViewAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class LuaTableViewAttribute : Attribute
{
    public LuaTableViewAttribute();
}
```

<!-- api LuaContractAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class LuaContractAttribute : Attribute
{
    public LuaContractAttribute();
    public bool PassSelf { get; set; }
}
```

<!-- api LuaEnumAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Enum)]
public sealed class LuaEnumAttribute : Attribute
{
    public LuaEnumAttribute();
}
```

The second group chooses members, and how they look.

<!-- api LuaMemberAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Event, Inherited = false)]
public sealed class LuaMemberAttribute : Attribute
{
    public LuaMemberAttribute(string? name = null);
    public string? Name { get; }
    public bool ReadOnly { get; set; }
    public bool Static { get; set; }
}
```

<!-- api LuaIncludeAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class LuaIncludeAttribute : Attribute
{
    public LuaIncludeAttribute(string member, string? name = null);
    public string Member { get; }
    public string? Name { get; }
    public bool ReadOnly { get; set; }
    public Type[]? Parameters { get; set; }
    public Type[]? TypeArguments { get; set; }
}
```

<!-- api LuaPropertyAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class LuaPropertyAttribute : Attribute
{
    public LuaPropertyAttribute(string name);
    public string Name { get; }
}
```

<!-- api LuaMetamethodAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class LuaMetamethodAttribute : Attribute
{
    public LuaMetamethodAttribute(LuaMetamethod metamethod);
    public LuaMetamethod Metamethod { get; }
}
```

<!-- api LuaMetamethod -->
```csharp
public enum LuaMetamethod
{
    ToString = 0,
    Eq = 1,
    Lt = 2,
    Le = 3,
    Add = 4,
    Sub = 5,
    Mul = 6,
    Div = 7,
    Mod = 8,
    Pow = 9,
    Unm = 10,
    Concat = 11,
    Len = 12,
    Call = 13,
}
```

<!-- api LuaGenericAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class LuaGenericAttribute : Attribute
{
    public LuaGenericAttribute(params Type[] types);
    public Type[] Types { get; }
}
```

<!-- api LuaIgnoreAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Event, Inherited = false)]
public sealed class LuaIgnoreAttribute : Attribute
{
    public LuaIgnoreAttribute();
}
```

<!-- api LuaExtraAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class LuaExtraAttribute : Attribute
{
    public LuaExtraAttribute();
}
```

<!-- api LuaCollectionViewAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public sealed class LuaCollectionViewAttribute : Attribute
{
    public LuaCollectionViewAttribute();
    public bool ReadOnly { get; set; }
}
```

<!-- api LuaNamingAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class LuaNamingAttribute : Attribute
{
    public LuaNamingAttribute(LuaNaming naming);
    public LuaNaming Naming { get; }
}
```

<!-- api LuaNaming -->
```csharp
public enum LuaNaming
{
    SnakeCase = 0,
    CamelCase = 1,
    AsDeclared = 2,
}
```

The third group is for a conversion of your own.

<!-- api LuaMarshalAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public sealed class LuaMarshalAttribute : Attribute
{
    public LuaMarshalAttribute(Type marshaler);
    public Type Marshaler { get; }
}
```

<!-- api LuaMarshalerAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LuaMarshalerAttribute : Attribute
{
    public LuaMarshalerAttribute(Type marshaler);
    public Type Marshaler { get; }
}
```

<!-- api ILuaMarshaler<T> -->
```csharp
public interface ILuaMarshaler<T>
{
    static abstract string Expected { get; }
    static abstract LuaValue ToLua(LuaEngine engine, T value);
    static abstract bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result);
}
```

<!-- api LuaReading -->
```csharp
public ref struct LuaReading
{
    public LuaReading(LuaEngine engine);
    public readonly LuaEngine Engine { get; }
    public bool TryEnter(LuaValue value, [NotNullWhen(true)] out LuaTable? table);
    public void Leave();
    public bool TryTake(long count);
    public bool Read<T, TMarshaler>(LuaTable table, LuaString key, [MaybeNullWhen(false)] out T result) where TMarshaler : ILuaMarshaler<T>;
    public bool Try<T, TMarshaler>(LuaValue value, [MaybeNullWhen(false)] out T result) where TMarshaler : ILuaMarshaler<T>;
    public bool RefuseOthers(LuaTable table, ReadOnlySpan<LuaString> keys);
    public bool TakeOthers(LuaTable table, ReadOnlySpan<LuaString> keys, out LuaTable? others);
    public bool Fail(string expected, LuaValue value);
    public bool Refuse(string reason);
}
```

## 5. Coroutines and jobs

<!-- api LuaThread -->
```csharp
public sealed class LuaThread : LuaObject
{
    // No public or protected constructor.
    public override LuaType Type { get; }
    public LuaThreadStatus Status { get; }
    public bool IsMain { get; }
    public LuaTable Environment { get; set; }
    public LuaResumeResult Resume(ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results);
    public LuaCallLevel GetLevel(int level);
    public void SetHook(LuaValue function, LuaHookMask mask, int count = 0, bool inherited = true);
    public LuaHook GetHook();
    public override string ToString();
}
```

<!-- api LuaThreadStatus -->
```csharp
public enum LuaThreadStatus : byte
{
    Suspended = 0,
    Running = 1,
    Normal = 2,
    Dead = 3,
}
```

<!-- api LuaResumeResult -->
```csharp
public readonly struct LuaResumeResult
{
    public LuaResumeKind Kind { get; }
    public bool Succeeded { get; }
    public int Count { get; }
    public LuaValue Error { get; }
    public LuaException? Exception { get; }
}
```

<!-- api LuaResumeKind -->
```csharp
public enum LuaResumeKind : byte
{
    None = 0,
    Yielded = 1,
    Completed = 2,
    Failed = 3,
}
```

The scheduler is itself a library: opening it gives scripts `wait`.

<!-- api LuaScheduler -->
```csharp
public sealed class LuaScheduler : LuaLibrary, ILuaMemoryHolder, IDisposable
{
    public LuaScheduler(LuaEngine engine);
    public override string Name { get; }
    public double Time { get; }
    public int Count { get; }
    public override void Install(LuaEngine engine);
    public LuaJob Start(LuaFunction function, params ReadOnlySpan<LuaValue> arguments);
    public Task<T> RunAsync<T>(LuaFunction function, ReadOnlySpan<LuaValue> arguments = default(ReadOnlySpan<LuaValue>), CancellationToken cancel = default(CancellationToken));
    public Task RunAsync(LuaFunction function, ReadOnlySpan<LuaValue> arguments = default(ReadOnlySpan<LuaValue>), CancellationToken cancel = default(CancellationToken));
    public void Tick(double seconds);
    public void RunPending();
    public void Dispose();
}
```

<!-- api LuaJob -->
```csharp
public class LuaJob
{
    // No public or protected constructor.
    public bool IsDone { get; }
    public void Stop();
}
```

## 6. Standard library

A new engine has no library. `Safe` is the set that reaches nothing outside the engine.

<!-- api LuaLibraries -->
```csharp
public static class LuaLibraries
{
    public static LuaLibrary Base { get; }
    public static LuaLibrary Environments { get; }
    public static LuaLibrary Coroutine { get; }
    public static LuaLibrary String { get; }
    public static LuaLibrary Table { get; }
    public static LuaLibrary Math { get; }
    public static LuaLibrary Debug { get; }
    public static LuaLibrary[] Safe { get; }
    public static LuaLibrary Bit { get; }
    public static LuaLibrary Io(ILuaFileSystem files, LuaIoOptions? options = null);
    public static LuaLibrary OsTime(TimeProvider clock);
    public static LuaLibrary OsFiles(ILuaFileSystem files);
    public static LuaLibrary OsEnvironment(ILuaEnvironment environment);
    public static LuaLibrary OsProcess(ILuaProcess process);
    public static LuaLibrary Package(ILuaModuleSource? source = null, LuaPackageOptions? options = null);
    public static LuaLibrary FileLoading(ILuaFileSystem files, LuaIoOptions? io = null);
}
```

<!-- api LuaLibrary -->
```csharp
public abstract class LuaLibrary
{
    protected LuaLibrary();
    public abstract string Name { get; }
    public abstract void Install(LuaEngine engine);
}
```

**Text output**, for `print` and `io`:

<!-- api ILuaOutput -->
```csharp
public interface ILuaOutput
{
    void Write(ReadOnlySpan<byte> text);
}
```

<!-- api StreamOutput -->
```csharp
public sealed class StreamOutput : ILuaOutput
{
    public StreamOutput(Stream stream);
    public void Write(ReadOnlySpan<byte> text);
}
```

**Files:** the port, its implementations, and the path rules they share.

<!-- api ILuaFileSystem -->
```csharp
public interface ILuaFileSystem
{
    LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream);
    LuaIoResult Remove(string path);
    LuaIoResult Rename(string from, string to);
    LuaIoResult CreateTemporary(out string path);
}
```

<!-- api LuaFileMode -->
```csharp
public enum LuaFileMode
{
    Read = 0,
    Write = 1,
    Append = 2,
    ReadUpdate = 3,
    WriteUpdate = 4,
    AppendUpdate = 5,
}
```

<!-- api LuaFileModes -->
```csharp
public static class LuaFileModes
{
    extension(LuaFileMode mode)
    {
        public bool CanRead { get; }
        public bool CanWrite { get; }
        public bool Appends { get; }
        public bool Creates { get; }
        public bool Truncates { get; }
    }
}
```

<!-- api LuaFolder -->
```csharp
public sealed class LuaFolder : ILuaFileSystem
{
    public LuaFolder(string root);
    public string Root { get; }
    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream);
    public LuaIoResult Remove(string path);
    public LuaIoResult Rename(string from, string to);
    public LuaIoResult CreateTemporary(out string path);
}
```

<!-- api LuaMemoryFileSystem -->
```csharp
public sealed class LuaMemoryFileSystem : ILuaFileSystem
{
    public const int EntryOverhead = 256;
    public LuaMemoryFileSystem(long capacity = 67108864);
    public long Used { get; }
    public static long EntrySize(string path);
    public void AddFile(string path, ReadOnlySpan<byte> contents);
    public void AddDirectory(string path);
    public byte[]? GetFile(string path);
    public LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream);
    public LuaIoResult Remove(string path);
    public LuaIoResult Rename(string from, string to);
    public LuaIoResult CreateTemporary(out string path);
}
```

<!-- api LuaFileSystems -->
```csharp
public static class LuaFileSystems
{
    public static ILuaFileSystem ReadOnly(ILuaFileSystem inner);
}
```

<!-- api LuaPath -->
```csharp
public static class LuaPath
{
    public const string NotAllowed = "path not allowed";
    public const int MaxLength = 32767;
    public static LuaIoResult Refused { get; }
    public static bool TryNormalize(string path, [NotNullWhen(true)] out string? normalized);
    public static bool TryNormalize(ReadOnlySpan<byte> path, [NotNullWhen(true)] out string? normalized);
    public static bool IsWithin(string root, string path, StringComparison comparison = Ordinal);
}
```

<!-- api LuaIoOptions -->
```csharp
public sealed class LuaIoOptions
{
    public LuaIoOptions();
    public Stream? Input { get; init; }
    public ILuaOutput? ErrorOutput { get; init; }
    public int MaxOpenFiles { get; init; } = 64;
    public long? MaxBytesWritten { get; init; }
}
```

<!-- api LuaIoResult -->
```csharp
public readonly struct LuaIoResult
{
    public const int NotFound = 2;
    public const int IoError = 5;
    public const int BadFile = 9;
    public const int AccessDenied = 13;
    public const int Exists = 17;
    public const int NotADirectory = 20;
    public const int IsADirectory = 21;
    public const int InvalidArgument = 22;
    public const int TooManyOpenFiles = 24;
    public const int FileTooLarge = 27;
    public const int NoSpace = 28;
    public const int IllegalSeek = 29;
    public const int ReadOnly = 30;
    public const int NotEmpty = 39;
    public const int NameTooLong = 36;
    public const int TooManyLinks = 40;
    public static LuaIoResult Success { get; }
    public bool Succeeded { get; }
    public int Code { get; }
    public string? Message { get; }
    public static LuaIoResult Failure(int code);
    public static LuaIoResult Failure(int code, string message);
    public static LuaIoResult FromException(Exception exception);
    public static string Describe(int code);
}
```

**Modules**, for `require`:

<!-- api ILuaModuleSource -->
```csharp
public interface ILuaModuleSource
{
    bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source);
}
```

<!-- api LuaModuleSources -->
```csharp
public static class LuaModuleSources
{
    public static ILuaModuleSource FromFileSystem(ILuaFileSystem files);
    public static ILuaModuleSource FromDictionary(IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>>> modules);
    public static ILuaModuleSource FromDictionary(IEnumerable<KeyValuePair<string, string>> modules);
}
```

<!-- api LuaPackageOptions -->
```csharp
public sealed class LuaPackageOptions
{
    public LuaPackageOptions();
    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>>? Overrides { get; init; }
    public LuaScriptSet? Scripts { get; init; }
}
```

**The process**, for `os`:

<!-- api ILuaEnvironment -->
```csharp
public interface ILuaEnvironment
{
    string? Get(string name);
}
```

<!-- api SystemEnvironment -->
```csharp
public sealed class SystemEnvironment : ILuaEnvironment
{
    public SystemEnvironment();
    public string? Get(string name);
}
```

<!-- api ILuaProcess -->
```csharp
public interface ILuaProcess
{
    int Execute(string? command);
    void Exit(int code);
}
```

<!-- api SystemProcess -->
```csharp
public sealed class SystemProcess : ILuaProcess
{
    public SystemProcess();
    public int Execute(string? command);
    public void Exit(int code);
}
```

## 7. Debugging and memory

A hook with a count is also how a host limits a script's running time.

<!-- api LuaHook -->
```csharp
public readonly record struct LuaHook : IEquatable<LuaHook>
{
    public LuaHook(LuaValue Function, LuaHookMask Mask, int Count);
    public LuaValue Function { get; init; }
    public LuaHookMask Mask { get; init; }
    public int Count { get; init; }
    public void Deconstruct(out LuaValue Function, out LuaHookMask Mask, out int Count);
}
```

<!-- api LuaHookMask -->
```csharp
[Flags]
public enum LuaHookMask : byte
{
    None = 0,
    Call = 1,
    Return = 2,
    Line = 4,
    Count = 8,
}
```

<!-- api LuaCallLevel -->
```csharp
public readonly struct LuaCallLevel
{
    public bool Exists { get; }
    public LuaFunction? Function { get; }
    public bool IsTailCall { get; }
    public string What { get; }
    public string Source { get; }
    public string ChunkName { get; }
    public string ShortSource { get; }
    public int CurrentLine { get; }
    public int LineDefined { get; }
    public int LastLineDefined { get; }
    public int UpvalueCount { get; }
    public string NameWhat { get; }
    public string? Name { get; }
    public int ParameterCount { get; }
    public bool IsVararg { get; }
    public string? GetName(out string nameWhat);
    public string? GetLocal(int index, out LuaValue value);
    public string? SetLocal(int index, LuaValue value);
}
```

A .NET object that holds Lua values out of the engine's sight reports them, so that they count against `MaxMemory`.

<!-- api ILuaMemoryHolder -->
```csharp
public interface ILuaMemoryHolder
{
    void MeasureMemory(LuaMemoryMeter meter);
}
```

<!-- api LuaMemoryMeter -->
```csharp
public readonly ref struct LuaMemoryMeter
{
    public void Add(LuaValue value);
    public void AddBytes(long bytes);
    public void AddWeaklyHeld(LuaValue value, long bytes);
}
```

## 8. Runtime compiler

`LuaIlCompiler` is all of the package `Looah.IlTier`. Its base class is in `Looah`, so that the options can name it.

<!-- api LuaIlCompiler -->
```csharp
public sealed class LuaIlCompiler : LuaRuntimeCompiler
{
    [RequiresDynamicCode("Compiles Lua functions with DynamicMethod. Create one only if RuntimeFeature.IsDynamicCodeSupported.")] public LuaIlCompiler(LuaIlCompilerOptions? options = null);
    public static bool IsEnabled { get; }
    public int CompiledFunctions { get; }
}
```

<!-- api LuaIlCompilerOptions -->
```csharp
public sealed record LuaIlCompilerOptions : IEquatable<LuaIlCompilerOptions>
{
    public LuaIlCompilerOptions();
    public int CallThreshold { get; init; } = 1000;
    public int LoopThreshold { get; init; } = 10000;
    public bool Background { get; init; } = true;
    public long MaxCodeSize { get; init; } = 33554432;
}
```

<!-- api LuaRuntimeCompiler -->
```csharp
public abstract class LuaRuntimeCompiler
{
    // No public or protected constructor.
}
```

## 9. For generated code

Generated code is part of the user's assembly, so what it calls has to be public. A binding can also be written by hand on
`LuaObjectBinding<T>`.

### Bindings

<!-- api ILuaObject -->
```csharp
public interface ILuaObject
{
    LuaObjectBinding GetLuaBinding(LuaEngine engine);
}
```

<!-- api ILuaBinding<TSelf> -->
```csharp
public interface ILuaBinding<TSelf> where TSelf : LuaObjectBinding, ILuaBinding<TSelf>
{
    static abstract TSelf Create(LuaEngine engine);
}
```

<!-- api LuaObjectBinding -->
```csharp
public abstract class LuaObjectBinding
{
    // No public or protected constructor.
    public LuaEngine Engine { get; }
    public string TypeName { get; }
    public LuaObjectBinding? Extends { get; }
    public LuaValue ClassObject { get; }
    protected void DefineMethod(string name, LuaHostFunction body);
    protected void DefineProperty(string name, int id, bool canRead = true, bool canWrite = false);
    protected void DefineStaticMethod(string name, LuaHostFunction body);
    protected void DefineStaticProperty(string name, int id, bool canRead = true, bool canWrite = false);
    protected virtual LuaValue GetStaticProperty(int id);
    protected virtual void SetStaticProperty(int id, LuaAssignment value);
    public bool IsTypeArgument(ref LuaCallContext c, int index);
    public void TypeArgument(ref LuaCallContext c, int index);
    protected void DefineMetamethod(string name, LuaHostFunction body);
}
```

<!-- api LuaObjectBinding<T> -->
```csharp
public abstract class LuaObjectBinding<T> : LuaObjectBinding where T : class
{
    protected LuaObjectBinding(LuaEngine engine, string typeName, bool identity = true, LuaObjectBinding? extends = null);
    public LuaValue ToLua(T? value);
    public bool TryFromLua(LuaValue value, [NotNullWhen(true)] out T? result);
    protected T Self(ref LuaCallContext c);
    public T Argument(ref LuaCallContext c, int index);
    public bool TryArgument(ref LuaCallContext c, int index, [NotNullWhen(true)] out T? result);
    public T Assigned(LuaAssignment value);
    protected virtual LuaValue GetProperty(T self, int id);
    protected virtual void SetProperty(T self, int id, LuaAssignment value);
    protected virtual LuaValue GetItem(T self, LuaValue key);
    protected virtual void SetItem(T self, LuaValue key, LuaAssignment value);
}
```

<!-- api LuaAssignment -->
```csharp
public readonly ref struct LuaAssignment
{
    public LuaValue Value { get; }
    public TValue Convert<TValue>();
    public TValue Convert<TValue, TMarshaler>() where TMarshaler : ILuaMarshaler<TValue>;
    [DoesNotReturn] public void TypeError(string expected);
}
```

<!-- api LuaSpanArgument<T, TMarshaler> -->
```csharp
public ref struct LuaSpanArgument<T, TMarshaler> where TMarshaler : ILuaMarshaler<T>
{
    public readonly Span<T> Span { get; }
    public readonly void Store();
    public void Dispose();
}
```

### Tables, contracts and delegates

<!-- api ILuaTableKeys -->
```csharp
public interface ILuaTableKeys
{
    static abstract ReadOnlySpan<string> Keys { get; }
}
```

<!-- api LuaTableAccess -->
```csharp
public readonly record struct LuaTableAccess : IEquatable<LuaTableAccess>
{
    public LuaTableAccess(LuaEngine engine, LuaTable table);
    public static bool TryFromLua<TView>(ref LuaReading reading, LuaValue value, out LuaTableAccess result);
    public LuaValue ToLua(LuaEngine engine);
    public T Get<TKeys, T, TMarshaler>(int key, string view) where TKeys : ILuaTableKeys where TMarshaler : ILuaMarshaler<T>;
    public void Set<TKeys, T, TMarshaler>(int key, T? value) where TKeys : ILuaTableKeys where TMarshaler : ILuaMarshaler<T>;
}
```

<!-- api ILuaContract<TSelf> -->
```csharp
public interface ILuaContract<TSelf> : ILuaTableKeys where TSelf : LuaContract, ILuaContract<TSelf>
{
    static abstract TSelf Create(LuaEngine engine, LuaTable table);
}
```

<!-- api LuaContract -->
```csharp
public abstract class LuaContract
{
    protected LuaContract(LuaEngine engine, LuaTable table);
    protected LuaContract(LuaContract contract);
    public LuaEngine Engine { get; }
    public LuaTable Table { get; }
    public override sealed bool Equals(object? obj);
    public override sealed int GetHashCode();
    protected LuaValue Find<TKeys>(int key) where TKeys : ILuaTableKeys;
    protected void Call<TKeys>(int key, string contract, LuaValue function, params ReadOnlySpan<LuaValue> arguments) where TKeys : ILuaTableKeys;
    protected T Call<TKeys, T, TMarshaler>(int key, string contract, LuaValue function, params ReadOnlySpan<LuaValue> arguments) where TKeys : ILuaTableKeys where TMarshaler : ILuaMarshaler<T>;
    protected T Read<TKeys, T, TMarshaler>(int key, string contract, LuaValue value) where TKeys : ILuaTableKeys where TMarshaler : ILuaMarshaler<T>;
    protected void Write<TKeys, T, TMarshaler>(int key, T? value) where TKeys : ILuaTableKeys where TMarshaler : ILuaMarshaler<T>;
    protected void EnterDefault();
    protected void LeaveDefault();
}
```

<!-- api LuaHandler -->
```csharp
public abstract class LuaHandler
{
    // No public or protected constructor.
    protected LuaEngine? Engine { get; }
    protected bool Reports { get; }
    protected void Run(params ReadOnlySpan<LuaValue> arguments);
    protected void Report(LuaEngine engine, LuaException error);
    protected T Run<T, TMarshaler>(params ReadOnlySpan<LuaValue> arguments) where TMarshaler : ILuaMarshaler<T>;
}
```

<!-- api LuaHandler<TDelegate> -->
```csharp
public abstract class LuaHandler<TDelegate> : LuaHandler where TDelegate : Delegate
{
    protected LuaHandler();
    public abstract TDelegate CreateDelegate();
}
```

### Marshalers

<!-- api LuaMarshal -->
```csharp
public static class LuaMarshal
{
    public static LuaValue ToLua<T, TMarshaler>(LuaEngine engine, T? value) where TMarshaler : ILuaMarshaler<T>;
    public static LuaTable CreateTable(LuaEngine engine, int arrayCount = 0, int recordCount = 0);
    public static void AddOthers(LuaTable table, LuaTable? others);
    public static IEqualityComparer<TKey> KeyComparer<TKey>();
}
```

<!-- api LuaValueMarshaler<T> -->
```csharp
public readonly struct LuaValueMarshaler<T> : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, T value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result);
}
```

<!-- api LuaStringMarshaler -->
```csharp
public readonly struct LuaStringMarshaler : ILuaMarshaler<string>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, string value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out string result);
}
```

<!-- api LuaBindingMarshaler<T, TBinding> -->
```csharp
public readonly struct LuaBindingMarshaler<T, TBinding> : ILuaMarshaler<T> where T : class where TBinding : LuaObjectBinding<T>, ILuaBinding<TBinding>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, T value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result);
}
```

<!-- api LuaNullableMarshaler<T, TMarshaler> -->
```csharp
public readonly struct LuaNullableMarshaler<T, TMarshaler> : ILuaMarshaler<T?> where T : struct where TMarshaler : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, T? value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out T? result);
}
```

<!-- api LuaOptionalMarshaler<T, TMarshaler> -->
```csharp
public readonly struct LuaOptionalMarshaler<T, TMarshaler> : ILuaMarshaler<T?> where T : class where TMarshaler : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, T? value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out T? result);
}
```

<!-- api LuaArrayMarshaler<T, TMarshaler> -->
```csharp
public readonly struct LuaArrayMarshaler<T, TMarshaler> : ILuaMarshaler<T[]>, ILuaMarshaler<IReadOnlyList<T>> where TMarshaler : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, T[] value);
    public static LuaValue ToLua(LuaEngine engine, IReadOnlyList<T> value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T[] result);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out IReadOnlyList<T> result);
}
```

<!-- api LuaListMarshaler<T, TMarshaler> -->
```csharp
public readonly struct LuaListMarshaler<T, TMarshaler> : ILuaMarshaler<List<T>> where TMarshaler : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, List<T> value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out List<T> result);
}
```

<!-- api LuaDictionaryMarshaler<TKey, TValue, TKeyMarshaler, TValueMarshaler> -->
```csharp
public readonly struct LuaDictionaryMarshaler<TKey, TValue, TKeyMarshaler, TValueMarshaler> : ILuaMarshaler<Dictionary<TKey, TValue>>, ILuaMarshaler<IReadOnlyDictionary<TKey, TValue>> where TKey : notnull where TKeyMarshaler : ILuaMarshaler<TKey> where TValueMarshaler : ILuaMarshaler<TValue>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, Dictionary<TKey, TValue> value);
    public static LuaValue ToLua(LuaEngine engine, IReadOnlyDictionary<TKey, TValue> value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out Dictionary<TKey, TValue> result);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out IReadOnlyDictionary<TKey, TValue> result);
}
```

<!-- api LuaListViewMarshaler<TList, T, TMarshaler> -->
```csharp
public readonly struct LuaListViewMarshaler<TList, T, TMarshaler> : ILuaMarshaler<TList> where TList : class, IList<T> where TMarshaler : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, TList value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TList result);
}
```

<!-- api LuaReadOnlyListViewMarshaler<TList, T, TMarshaler> -->
```csharp
public readonly struct LuaReadOnlyListViewMarshaler<TList, T, TMarshaler> : ILuaMarshaler<TList> where TList : class, IReadOnlyList<T> where TMarshaler : ILuaMarshaler<T>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, TList value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TList result);
}
```

<!-- api LuaDictionaryViewMarshaler<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> -->
```csharp
public readonly struct LuaDictionaryViewMarshaler<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> : ILuaMarshaler<TDictionary> where TDictionary : class, IDictionary<TKey, TValue> where TKey : notnull where TKeyMarshaler : ILuaMarshaler<TKey> where TValueMarshaler : ILuaMarshaler<TValue>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, TDictionary value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDictionary result);
}
```

<!-- api LuaReadOnlyDictionaryViewMarshaler<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> -->
```csharp
public readonly struct LuaReadOnlyDictionaryViewMarshaler<TDictionary, TKey, TValue, TKeyMarshaler, TValueMarshaler> : ILuaMarshaler<TDictionary> where TDictionary : class, IReadOnlyDictionary<TKey, TValue> where TKey : notnull where TKeyMarshaler : ILuaMarshaler<TKey> where TValueMarshaler : ILuaMarshaler<TValue>
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, TDictionary value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDictionary result);
}
```

<!-- api LuaHandlerMarshaler<TDelegate, THandler> -->
```csharp
public readonly struct LuaHandlerMarshaler<TDelegate, THandler> : ILuaMarshaler<TDelegate> where TDelegate : Delegate where THandler : LuaHandler<TDelegate>, new()
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, TDelegate value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out TDelegate result);
}
```

<!-- api LuaContractMarshaler<T, TContract> -->
```csharp
public readonly struct LuaContractMarshaler<T, TContract> : ILuaMarshaler<T> where T : class where TContract : LuaContract, ILuaContract<TContract>, T
{
    public static string Expected { get; }
    public static LuaValue ToLua(LuaEngine engine, T value);
    public static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result);
}
```

### Compiled scripts

These are in `Looah.CompilerServices`, and hidden from code completion. Calling them with other arguments than looah's compilers do can
corrupt memory.

<!-- api CompiledScript -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CompiledScript
{
    protected CompiledScript();
    public abstract ReadOnlySpan<byte> Source { get; }
    public virtual ulong Fingerprint { get; }
    public virtual void Bind(CompiledFunctions functions);
}
```

<!-- api CompiledFunctions -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledFunctions
{
    // No public or protected constructor.
    public void Add(int index, CompiledFunction code, ReadOnlySpan<byte> entries);
}
```

<!-- api CompiledFunction -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate CompiledResult CompiledFunction(LuaThread thread);
```

<!-- api CompiledData -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public class CompiledData
{
    protected CompiledData(CompiledFunctions functions, int index, int sites);
}
```

<!-- api CompiledResult -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public enum CompiledResult
{
    Returned = 0,
    TailCall = 1,
    Switched = 2,
    Stopped = 3,
    Due = 4,
}
```

<!-- api FieldSite -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public struct FieldSite
{
}
```

<!-- api CompiledOps -->
```csharp
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CompiledOps
{
    public static int Base(LuaThread th);
    public static int Pc(LuaThread th);
    public static LuaFunction Closure(LuaThread th);
    public static ref LuaValue Registers(LuaThread th, int @base);
    public static ref LuaValue Constant(CompiledData data, int index);
    public static ref FieldSite Site(CompiledData data, int index);
    public static CompiledResult BadEntry(LuaThread th);
    public static void Move(ref LuaValue to, ref LuaValue from);
    public static void LoadBool(ref LuaValue to, bool value);
    public static void LoadNumber(ref LuaValue to, double value);
    public static void LoadNil(ref LuaValue from, int count);
    public static void GetUpvalue(ref LuaValue to, LuaFunction closure, int index);
    public static void SetUpvalue(ref LuaValue from, LuaFunction closure, int index);
    public static bool GetGlobal(ref LuaValue to, LuaFunction closure, ref LuaValue name, ref FieldSite site);
    public static CompiledResult GetGlobalSlow(LuaThread th, uint i, int pc, CompiledData data, int index);
    public static bool SetGlobal(LuaThread th, ref LuaValue from, LuaFunction closure, ref LuaValue name, ref FieldSite site);
    public static CompiledResult SetGlobalSlow(LuaThread th, uint i, int pc, CompiledData data, int index);
    public static bool GetTable(ref LuaValue to, ref LuaValue t, ref LuaValue key);
    public static bool GetField(ref LuaValue to, ref LuaValue t, ref FieldSite site);
    public static CompiledResult GetFieldSlow(LuaThread th, uint i, int pc, CompiledData data, int index);
    public static CompiledResult IndexSlow(LuaThread th, uint i, int pc);
    public static bool SetTable(ref LuaValue t, ref LuaValue key, ref LuaValue value);
    public static CompiledResult SetTableSlow(LuaThread th, uint i, int pc);
    public static bool SetField(LuaThread th, ref LuaValue t, ref FieldSite site, ref LuaValue value);
    public static CompiledResult SetFieldSlow(LuaThread th, uint i, int pc, CompiledData data, int index);
    public static void SetList(LuaThread th, int a, int b, int batch);
    public static bool IsNumber(ref LuaValue value);
    public static double Number(ref LuaValue value);
    public static double Mod(double x, double y);
    public static double Pow(double x, double y);
    public static CompiledResult ArithSlow(LuaThread th, uint i, int pc);
    public static double BAnd(double x, double y);
    public static double BOr(double x, double y);
    public static double BXor(double x, double y);
    public static double Shl(double x, double y);
    public static double Shr(double x, double y);
    public static double Sar(double x, double y);
    public static double BNot(double x);
    public static CompiledResult BitsSlow(LuaThread th, uint i, int pc);
    public static void Not(ref LuaValue to, ref LuaValue value);
    public static bool Length(ref LuaValue to, ref LuaValue value);
    public static CompiledResult LengthSlow(LuaThread th, uint i, int pc);
    public static CompiledResult Concat(LuaThread th, uint i, int pc);
    public static bool IsTruthy(ref LuaValue value);
    public static bool IsNil(ref LuaValue value);
    public static bool EqualConstant(ref LuaValue value, ref LuaValue constant);
    public static int CompareSlow(LuaThread th, uint i, int pc);
    public static void ForPrep(LuaThread th, int a, int pc);
    public static bool ForLoop(ref LuaValue index);
    public static int ForIn(LuaThread th, uint i, int pc, int body);
    public static CompiledResult Call(LuaThread th, int a, int b, int c, int pc);
    public static CompiledResult TailCall(LuaThread th, int a, int b, int pc);
    public static CompiledResult Return(LuaThread th, int a, int b);
    public static void Close(LuaThread th, int level);
    public static void NewTable(LuaThread th, ref LuaValue to, uint i);
    public static void NewClosure(LuaThread th, LuaFunction closure, int @base, ref LuaValue to, int index);
    public static void VarArg(LuaThread th, int a, int b, int pc);
}
```
