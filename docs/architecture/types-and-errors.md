# Types and errors

How looah models exclusive cases and reports failure. Governs `Looah.Frontend` and `Looah.Generators` fully, and the public API and non-hot-path types of `Looah.Runtime` and `Looah.StdLib`. Code review enforces the **Rules** section; reviewers cite rules by number (`types-and-errors R1`).

## Why

There are two kinds of failure here, and mixing them hurts. A script that doesn't compile, or a binding that can't be generated, is an ordinary result that someone has to read and fix. An error raised while Lua runs has to unwind through frames, `pcall` and host callbacks at no cost to code that doesn't fail. The first is a value and the second is an exception.

## The idea

| Failure | Shape | Who handles it |
| --- | --- | --- |
| Syntax error in Lua source | a diagnostic value from the front end | `load` turns it into `nil, message`; the build-time generator reports it at the `.lua` line |
| Unbindable .NET type or ambiguous overload | a Roslyn diagnostic with an ID (`LUA…`) | the developer, at build time |
| Lua error at run time | `LuaException` carrying a Lua value, or a host function's request to its loop (R5) | `pcall`, or the host |
| Exception thrown by a .NET callback | caught at the crossing, becomes a Lua error, original kept as `InnerException` | `pcall`, or the host |
| Misuse of the host API | `ArgumentException`, `InvalidOperationException` | nobody: it is a bug in the host |
| A bug in looah | any other exception | nobody: `pcall` must not make it look like a script error |

.NET 10 ships C# 14, which has no `closed` types, so a closed hierarchy uses a `private protected` constructor and nested sealed cases:

```csharp
public abstract record CompileResult
{
    private protected CompileResult() { }

    public sealed record Compiled(Proto Main) : CompileResult;
    public sealed record Rejected(LuaDiagnostic Error) : CompileResult;   // Lua stops at the first syntax error
}

static string Describe(CompileResult result) => result switch
{
    CompileResult.Compiled => "ok",
    CompileResult.Rejected r => r.Error.Message,
    _ => throw new UnreachableException(),   // not a default: a new case must fail loudly
};
```

## Rules

- **R1. Exclusive cases MUST be one closed type**, not flags or fields that are only sometimes valid. Use an enum when cases carry no data.
- **R2. A `switch` over a closed type MUST handle every case, and its `_` arm MUST throw.** A `_` arm that returns something hides the next case someone adds.
- **R3. The front end MUST return its failures.** Its public entry points don't throw for bad source. The parser may unwind internally with a private exception that never leaves the assembly.
- **R4. A diagnostic MUST carry data:** an ID or kind, the position, and the token or type involved. Text is rendered from it, once. Messages Lua code can see match PUC-Rio's wording (D-019).
- **R5. Lua errors MUST be `LuaException` and nothing else**, raised through the runtime's throw helpers. Status codes don't travel through the interpreter (D-028). The one exception to throwing: a host function that returns `context.Raise(value)` asks its own interpreter loop to unwind to a protected frame in that loop, and the loop throws a `LuaException` if there is none (D-084).
- **R6. `pcall` MUST catch only Lua errors, resource limits and exceptions from host callbacks.** An exception from looah's own code escapes to the host.
- **R7. Values that aren't interchangeable SHOULD have different types:** a register, a constant index and a program counter are all small integers. Use a `readonly record struct` where a mix-up would compile and the JIT keeps it free. Not required inside the interpreter loop.
- **R8. Every wrapper MUST add a meaning or an invariant**, and one with an invariant can't be constructed invalid. Remember that `default` of a struct skips its constructor.
- **R9. The run-time Lua value is exempt from R1.** `Value` is a packed struct on purpose: a class hierarchy of values would allocate on every number (D-009). Its reference part is a closed class hierarchy (`LuaTable`, `LuaString`, `LuaFunction`, `Userdata`, …), if that measures no slower than `object`.

## Anti-patterns

- **`bool TryCompile(source, out Proto? proto, out string? error)`.** Instead: `CompileResult`.
- **`catch (Exception)` around a Lua call.** Instead: catch `LuaException`; convert callback exceptions at the crossing.
- **A generic `Result<T, E>` library with `Bind` and `Map`.** Instead: a named result type, until several call sites need the same composition.

## PR checklist

- [ ] No flag combinations that can't happen; no swallowing `_` arm (R1, R2).
- [ ] Bad source or bad bindings produce diagnostics with positions, not exceptions (R3, R4).
- [ ] Run-time failures use the throw helpers, and `pcall` doesn't hide looah's bugs (R5, R6).

## References

The architecture plugin's `illegal-states-unrepresentable` and `railway-oriented-programming` skills; D-009, D-019, D-028 in the [decision log](../spikes/decision-log.md).
