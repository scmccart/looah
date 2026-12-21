# Design

## Context

The repo has no product code yet. See proposal.md (Why) for motivation. The spike has to give answers that still hold once the real value layout, VM and tiers exist. So it isolates what it measures (generated vs hand-written vs reflection) from what it only stands in for (values, tables, calls). Every comparison runs against the same stand-in.

## Goals / Non-Goals

**Goals:**
- Prove or disprove that generated marshalers match hand-written code on time and allocations, for each of the three shapes.
- Arrive at a declaration surface (attributes and interfaces) worth carrying into M1.
- List what the winning approach needs from the core: value contents, table API, metatable representation, key lookup and calling convention.

**Non-Goals:**
- Production-quality diagnostics or full type coverage. It needs enough cases to answer the question, not a finished feature.
- Tuning the stand-in value or table. Any finding that depends on the stand-in is marked as such.

## Decisions

### D1. Layout: an isolated solution under `spikes/generated-marshalers/`

`spikes/generated-marshalers/` gets its own `Spike.slnx`. It inherits the root `Directory.Build.props`.

| Project | TFM | Role |
| --- | --- | --- |
| `Looah.Spike.Runtime` | net10.0 | Stand-in values, tables, userdata, call convention; the attributes and marshaler interfaces |
| `Looah.Spike.Generators` | netstandard2.0 | The incremental generator (Roslyn requires netstandard2.0) |
| `Looah.Spike.Samples` | net10.0 | Annotated types for every case; references the generator as an analyzer |
| `Looah.Spike.Tests` | net10.0 | xUnit v3: round-trip and error tests on Samples, and generator tests through `CSharpGeneratorDriver` |
| `Looah.Spike.Benchmarks` | net10.0 | BenchmarkDotNet: generated vs hand-written vs reflection |
| `Looah.Spike.AotSmoke` | net10.0 | Console app, `PublishAot` and trimmed, warnings as errors; runs every sample |

*Alternative:* put the projects in a root solution now. Rejected because spike code is throwaway, and it must not become the product's skeleton by default.

### D2. A minimal stand-in substrate, explicitly not the real value layout

- **Values:** `readonly struct LuaValue` with a tag, a `double` and an `object?` payload. It covers nil, boolean, number, string, table, userdata and function.
- **Tables:** `LuaTable` with an array part (`LuaValue[]`, 1-based semantics), a hash part (`Dictionary<LuaValue, LuaValue>`) and a `Metatable` field.
- **Userdata:** `LuaUserData` pairs a target object with its metatable.
- **Functions:** `delegate int LuaFunction(ReadOnlySpan<LuaValue> args, Span<LuaValue> results)`, which returns how many results it wrote.

The span-based call convention models what all tiers would share. Interpreter frames, IL-compiled code and build-time generated C# can all call a stub that takes a slice of the stack, so this design touches every tier the same way. Generated stubs are plain C# with no tier-specific code.

*Alternative:* wait for the values spike. Rejected because the comparisons here are relative. The hand-written baseline and reflection run on the same stand-in, so the ratios still mean something. Absolute numbers will move once the real layout lands.

### D3. Table shapes: copy marshalers vs table views

**Declaration and generated code:**
- `[LuaTable]` on a `partial` class, struct or record generates a static marshaler that implements `ILuaShape<T>`. It has static abstract `LuaValue ToLua(T)` and `bool TryFromLua(in LuaValue, out T, ref MarshalError)`.
- Positional records use their primary constructor. `required` and `init` members are honoured.
- `[LuaTableView]` on a `partial struct` that wraps a `LuaTable` generates typed properties. They read and write the table directly, with no copy.

**Comparing copy against view:**
- Benchmarks: full read, a single field read, and repeated reads.
- The case for views: script-owned state that .NET only peeks at.
- The case for copies: config-like data that is read once.

**Keys and the unknown-keys policy:**
- Key names: `[LuaName("…")]` per member, plus an assembly-level naming policy (as declared, `camelCase`, `snake_case`).
- Key strings are cached in `static readonly` fields, so the generated code never builds a key per call.
- Unknown keys policy:
  - `Ignore` (the default): extra keys are dropped.
  - `Error`: extra keys fail the conversion.
  - `Capture`: extra keys go into a `LuaTable` member marked `[LuaExtra]`.

**Errors:**
- `MarshalError` is a struct.
- The key path (`items[3].name`) is put together only on failure, so the success path never allocates for errors.

**Collections and nesting:**
- `T[]` and `List<T>` map to the array part.
- `Dictionary<string, T>` maps to the hash part.
- Nested shapes call each other's static marshalers. The call is resolved at generation time, so there's no lookup at runtime.

### D4. Precise value marshalers: static abstract interface members

**Declaration:**
- Users write `struct M : ILuaMarshaler<T>`, with static abstract `ToLua` and `TryFromLua`.
- They attach it per member with `[LuaMarshal(typeof(M))]`, or for every use of a type with `[assembly: LuaMarshaler(typeof(M))]`.
- The generator emits a constrained generic call, which the JIT and NativeAOT both devirtualize and inline. There is no instance and no interface dispatch.

*Alternative, benchmarked against it:* an instance `ILuaMarshaler<T>` held in a static field, which means virtual dispatch on every call.

**Default numeric rules (the spike validates or revises these):**
- **number → integer type:** must be integral and in range; otherwise it fails. There is no silent truncation.
- **`long`/`ulong` → number:** fails above 2^53 in magnitude, unless a marshaler opts in, for example to strings.
- **`float`:** precision loss is allowed.
- **`decimal`, `Guid`, `DateTime`:** need an explicit marshaler. The samples include one each.
- **Enums:** a number by default; by name with `[LuaEnumAsName]`.
- **Vector `{x, y, z}`:** written as a precise marshaler. That checks marshalers compose with table shapes.

### D5. Lua-facing objects: owned types and view classes, plus member dispatch

**Declarations:**
- **Types you own:** `[LuaObject]` on a `partial class`. Only members marked `[LuaMember]` are exposed. Exposure is opt-in, matching the safe-by-default rule. `[LuaMember(Name = "…")]` renames a member.
- **Types you don't own:** `[LuaView(typeof(Target))] partial class`. Its static members take `Target self` (like extension methods) and define the Lua surface: computed properties, methods and renames. Members of the target that the view doesn't mention stay hidden.
- **Metamethods:** `[LuaMetamethod(LuaMetamethods.Add)]` and the like on static methods, covering `__tostring`, `__eq`, `__len`, `__call`, arithmetic and `__newindex` for settable properties.

**Generated code:**
- One metatable per type, built once and lazily.
- `__index` and `__newindex` stubs that dispatch on the member name.
- One method stub per method: unmarshal the arguments with the D3/D4 marshalers, call the method, marshal the results. Overloads are chosen by arity and argument tag, decided at generation time.

**`__index` dispatch candidates (benchmarked):**
- a C# `switch` on the string;
- a `FrozenDictionary<string, int>` slot lookup;
- a slot looked up by key identity, which assumes the core interns strings.

The result says whether the core should intern strings or cache their hashes for member lookup. That's a requirement for M1.

### D6. Benchmarks and what counts as success

- **Baseline:** hand-written code against the stand-in, written first, the way an expert would write it.
- **Reflection:** cached `PropertyInfo`/`MethodInfo` and `Invoke`, with no runtime code generation (that would violate the AOT rule anyway).
- **Measurements:** `MemoryDiagnoser` on every benchmark, run in Release on .NET 10 with the JIT. If BenchmarkDotNet supports a NativeAOT job for .NET 10, add one; if not, the AOT smoke app records the behaviour.
- **Success:** generated code within ~10% of the hand-written time and with the same allocations, for each shape. Every gap is explained in `RESULTS.md`. Reflection is expected to lose badly; measuring it records by how much.

### D7. Generator quality is in scope

The generator's own design decides how it feels in the IDE, so it's measured too:
- It uses `ForAttributeWithMetadataName`.
- Pipeline models are equatable records, with no `ISymbol` or `Compilation` kept in them.
- Tests check that pipeline steps report `Cached` or `Unchanged` after an edit unrelated to annotated types.
- Unsupported members produce `LUA`-prefixed diagnostics instead of silently being skipped.

### D8. AOT and trimming check

- The generated code uses no reflection, `Activator`, `MakeGenericType` or `dynamic`. All types are known at generation time.
- `Looah.Spike.AotSmoke` publishes with `PublishAot=true` and `IsAotCompatible=true`, with warnings as errors.
- It runs every sample and prints a checksum that the JIT build must match.
- The reflection benchmark implementation lives only in the benchmarks project, which the smoke app never references.

**Allocations on hot paths:**
- Copy marshalers allocate only what their result is made of: the table they produce, or the .NET object they build.
- Views and member dispatch allocate nothing per call.
- Method stubs allocate nothing beyond what the target method allocates.

## Risks / Trade-offs

- **[The stand-in biases the results]** → Every implementation runs on the same stand-in, and results are reported as ratios. `RESULTS.md` flags any conclusion that depends on the stand-in's layout, so the values spike can re-check it.
- **[A weak hand-written baseline flatters the generator]** → The baseline is written first and reviewed before the generator exists.
- **[Scope creep into a real interop library]** → Out of scope as listed in the proposal. Type coverage stops once each question has an answer.
- **[Benchmark noise on a dev machine]** → BenchmarkDotNet defaults, ratios against the baseline, and machine and runtime details recorded with the results.
- **[Generator complexity hides in samples that happen to work]** → Generator tests cover the generated source for representative inputs, plus the diagnostics.

## Migration Plan

None; the spike ships nothing. The code stays under `spikes/` as a reference until M1's architecture is written, then a `chore` PR removes it. `RESULTS.md`'s conclusions move into `docs/architecture` and the M1 specs at that point.

## Open Questions

- **Default key-naming policy** (as declared, `camelCase` or `snake_case`). It's configurable either way; the spike's samples will show which reads best for modding APIs.
- **Default for table shapes:** copy marshalers or views. The benchmarks may show each wins in different cases, in which case both stay.
