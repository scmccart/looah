# Design

## Context

Builds on D-009 (16-byte NaN-boxed layout) and D-010 (byte strings, interned up to about 40 bytes). `spikes/value-representation` has the layout, its disassembly and string benchmarks. Its intern table was a static dictionary holding every string for the life of the process; its comments say a real one "would be weak and per-state", which was never built or measured.

Layer: Runtime only. Constrained by engine R4, R5, R9, R11 and R12, and types-and-errors R9.

## Goals / Non-Goals

**Goals:**
- One public value type hosts can use without learning its layout.
- String sharing that keeps D-010's benefits with a fixed memory cost.

**Non-Goals:**
- Caching concatenation results (D-039 rejected it).

## Decisions

### D1. `LuaValue`: `{ LuaObject? Ref; ulong Bits }`
The layout is D-009's: scalars NaN-boxed and XOR-keyed so all-zero is nil. `Ref` is typed as `LuaObject`, an abstract class with a `private protected` constructor whose descendants are `LuaString`, `LuaTable`, `LuaFunction`, `LuaThread` and `LuaUserdata`. A .NET object crosses into Lua only inside a `LuaUserdata`.
- **Kind in the bits:** for references, `Bits` also holds the kind. `Type` and kind checks then read only the value, and a cast after a check is `Unsafe.As`, resting on the invariant that only `LuaValue`'s constructors pair a kind with an object.
- **Alternative:** `is LuaTable` type tests on sealed classes, with no kind. Both are measured in the same benchmark. If the tag shows no gain, use type tests, since they need no unsafe cast.
- The public name is `LuaValue`; the architecture docs' `Value` is the same type.

### D2. Strings: shared when cheap, compared by content when not
`LuaString` holds its bytes and a hash. A string of up to 40 bytes is looked up in its engine's string cache before a new object is made. The cache has two parts:
- **pinned:** constants of loaded functions and names the host registers, held as long as the function or registration is;
- **recent:** a fixed-size table (4,096 entries to start) where a new string replaces the old one in its slot.

Equality checks the reference first, then length and hash, then bytes. So a missed cache costs time, never correctness.
- **Departs from D-010**, which relies on every short string being interned so that equality is reference equality. That needs weak references: one handle per string to create, and a sweep. It also ties every string to one engine.
- **Evidence required:** the benchmark compares this with a weak intern table on field access, concatenation, and creating and dropping strings. If the weak table is more than 10% faster on the scripts without being slower to create strings, use it instead. No spec depends on which wins. D-010 is updated either way.
- **Pinned lifetime:** the pinned part holds constants through a weak reference to the loaded function's constant array, swept when the part grows, so unloading a mod frees its strings. As built, the owner is one object per loaded chunk (one weak handle per load), and `StringCache.Sweep()` also sweeps and shrinks the part. The engine calls it after a full collection, so dropped constants don't wait for the next load.
- **Lookup order (as built):** the recent part is probed first, and a pinned string found on a miss is copied into the recent slot, so a hot constant costs one probe. Measured in D-010: the weak table was 15–20% faster on field lookups and 4–5× slower to create strings, so the cache stays at 4,096 entries.
- **Measured (D-009):** the kind tag is 26% faster on field-access checks and 20% slower on a switch over the full type, so the tag stays.
- **Equality API (D-050):** `==` on `LuaValue` is Lua's raw equality; `Equals` also treats NaN as equal to NaN.

### D3. Hashing: fixed seed, all bytes
The hash covers every byte, uses no per-process seed, and is computed at creation for short strings and on first use for long ones.
- **Why no random seed:** games rely on replays and lockstep, where `pairs` order must repeat.
- **Cost:** a script can construct colliding keys. It then slows itself down, which it can do anyway with a loop. Hosts that parse outside data in Lua share that exposure with PUC-Rio.

### D4. Number text
`%.14g` formatting starts from `TryFormat` with `E13`, which gives 14 correctly rounded significant digits, then lays them out as `%g` does. Integers below 1e14 take a fast path. Parsing calls the front end's `LuaNumber` plus white space, sign, `inf` and `nan`.
- **Alternative:** `double.ToString("G14")`: differs from C in exponent form and thresholds.
- **As built (D-049):** parsing is `LuaString.TryParseNumber`, over the front end's `LuaNumber.TryParseText`. It follows glibc's `strtod`, as PUC-Rio does on Linux: hex fractions, `infinity` and `nan(chars)` are accepted too.

### D5. Failures
- Creating a string past the limit raises `LuaException` ("string length overflow"), through a throw helper introduced here (types-and-errors R5).
- Reading a value as the wrong type (`value.AsNumber()` on a table) is host misuse: `InvalidOperationException`. `TryGet…` variants exist for hosts that need to ask.
- There are no diagnostics.

## Risks / Trade-offs

- [Two strings with equal bytes may be different objects] → Nothing may use reference equality for strings except as a first check. `LuaStringTests` runs with the cache disabled as well.
- [The 4,096-entry size is a guess] → Benchmark 1,024 to 16,384 and record the choice.
- [Kind and object could disagree after a torn write] → Values aren't thread-safe, and engines are single-threaded (engine R8). Documented on the type.
- [Hot-path cost] → No allocation for scalars; one object plus its bytes for a new string. AOT-safe: no reflection.
