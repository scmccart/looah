# Design

## Context

Tables are the M1 hybrid with shapes (D-021, D-038, D-051, D-052), with public raw access (`RawGet`, `RawSet`, the border) and comparison through `__lt` available to host functions. `LuaCallContext.Call` calls Lua from a host function as a nested call (D-069), and the string library of `add-string-library` brings a per-engine scratch buffer and `%.14g` agreement. Nothing in the engine produces random numbers yet.

Layers: StdLib for both libraries; Runtime for the generator (D5), because it is engine state that a host and its own libraries need too. Rules: host-ports R1, R2, R8 and R9; engine R3, R4, R5 and R9; testing R1, R5 and R7. Builds on D-019 (references), D-021 (borders), D-023 (metamethod cache), D-049 (number text) and D-069 (yields across .NET).

Tiers: none touched. Interop: `LuaRandom` is a plain public class; M3's generated bindings can take it as a parameter like any host object.

## Goals / Non-Goals

**Goals:**
- Byte-identical output to PUC-Rio 5.1.5 for every recorded script that doesn't print random numbers, including sort orders with ties.
- A random sequence that depends only on the seed, the same on every platform and in every tier.
- No allocation on a warm engine for `insert`, `remove`, `#`/`getn`, `sort` without a comparator on numbers or strings, and every `math` function.

**Non-Goals:**
- Making `math.random` cryptographically strong. Scripts that need that get it from the host.

## Decisions

### D1. Raw access everywhere, as 5.1.5 does
`insert`, `remove`, `concat`, `sort`, `foreachi` and `maxn` read and write with raw access and take the border with the length operator's raw rule. Neither `__index`, `__newindex` nor `__len` is consulted (checked: `table.concat` over a table whose `__index` answers fails at index 1; `getn` of a table with `__len` is 0). `sort` compares with `__lt` when there is no comparator, as `lua_lessthan` does.
- `insert(t, pos, v)` with `pos` past the border writes `t[pos]` and moves nothing, as 5.1.5 does (checked: `#t` stays 3 after `table.insert({5,3,1}, 10, 9)`). Wrong argument counts raise "wrong number of arguments to 'insert'".
- `remove` with a position outside `1..#t` returns nothing; on an empty table it returns nothing.

### D2. `sort` is PUC-Rio 5.1's quicksort, rewritten
The same algorithm: median of three on the first, middle and last elements, partition around the pivot, recurse on the smaller part and loop on the larger, insertion of the pair at the end, and "invalid order function for sorting" when a partition index runs off the range. It is written from the algorithm, not translated from `ltablib.c`. LuaJIT 2.1 uses the same algorithm, so both references agree.
- **Why:** sorting is unstable, so which of two equal records ends first depends on the algorithm. Scripts that sort by a field with ties (scoreboards, AI priorities) print differently under another algorithm, and a replay recorded on PUC-Rio or LuaJIT would diverge. The comparator call order is also observable.
- **Alternative:** `Span.Sort` with a comparer (faster for large arrays, but a different tie order, and it throws on an inconsistent comparer instead of raising Lua's message).
- **Safety:** every index is checked against `1..n` before use, so a comparator that changes the table, or answers inconsistently, gives a wrong order or the Lua error, never an out-of-range access. Recursion is on the smaller part only, so .NET depth is at most log2(n).
- **Fast path:** without a comparator, when every element is a number or every element is a string, comparisons skip the metamethod path. A metatable found on any element sends the whole sort to the general path, so results never differ.
  - *As built (D-072):* the check is made per comparison instead of by a pre-scan. Two numbers or two strings are compared inline, and any other pair goes through `LuaCallContext.LessThan`, which compares numbers and strings the same way before it looks at a metatable. Each comparison gets the same answer as on the general path, and nothing scans the array first.

### D3. A comparator that errors or yields
- **Errors** propagate unchanged, with the comparator's position. The table then holds the same elements in some order, because each step of the algorithm is a swap.
- **Yields** are refused: the comparator is called through `LuaCallContext.Call`, and a yield inside it fails with "attempt to yield across a .NET call boundary" (D-069), which `pcall` around the sort catches. PUC-Rio 5.1 and LuaJIT 2.1 refuse it as well (their sort is C), so no reference script yields there. `foreach` and `foreachi` call their function the same way.
- **Alternative:** a resumable sort that keeps its partition stack in frame slots and calls with `CallThen`, so comparators may yield. It costs a continuation per comparison and a hand-written state machine; nothing needs it. If a host asks, it can be added without changing results, since the algorithm stays the same.

### D4. `concat` builds once
`concat` measures first: it checks every element is a string or a number and sums the lengths in `long` (raising, as Ubuntu's `lua5.1` 5.1.5 words it, `invalid value (table) at index 2 in table for 'concat'`), then raises "string length overflow" past `MaxStringLength`, then writes into one buffer. Numbers are formatted as `%.14g` once each, into the string library's scratch buffer if present or a stack buffer.
- *As built (D-072):* numbers are formatted with the engine's `tostring` text, once for measuring and once for writing. The table library keeps its own scratch buffer per engine, since the string library's buffer is private to its own installation.

### D5. The engine owns the generator, `LuaEngine.Random`
A `LuaRandom` per engine, created from `LuaEngineOptions.RandomSeed` (a `double`, default 0). `math.random` and `math.randomseed` use it; so can a host's own functions, so that everything in a replay draws from one stream. `LuaRandom` has `Seed(double)`, `NextDouble()` in [0, 1), and `SaveState`/`RestoreState` over a fixed-size span of bytes for save games.
- **Algorithm:** the combined Tausworthe generator with period 2^223 that LuaJIT 2.1 documents for `math.random`, implemented from L'Ecuyer's published description, with LuaJIT's mapping from a seed and from a state to a double. Then a script seeded with `randomseed(n)` draws the same numbers as under LuaJIT 2.1 on any platform, and conformance scripts that print random numbers can be recorded from LuaJIT (testing R1).
- **Why not PUC-Rio's:** 5.1.5 uses the C library's `rand()`, which differs between C libraries and gives 15 bits on MSVC. The manual promises nothing about the sequence, so the LuaJIT extension, which does promise one, is the reference.
- **Alternatives:** xoshiro256** (Lua 5.4's; equally good, but matches neither reference); `System.Random` with a seed (its algorithm is unspecified across .NET versions); a host-supplied random port (host-ports R3: the host supplies only what it alone can provide, and a seed is enough).
- **Ranges:** `random()` is `NextDouble()`; `random(m)` and `random(m, n)` take integers as `luaL_checkint` does and return `floor(r * (n - m + 1)) + m`, with "interval is empty" for an empty range and "wrong number of arguments" for more than two.
- **`randomseed()` without an argument** raises "number expected, got no value", as 5.1 does. LuaJIT seeds from system entropy there; looah doesn't, because entropy breaks replays and would need a port. Recorded as a divergence from LuaJIT.

### D6. Math functions are `System.Math`
`abs`, `acos`, `asin`, `atan`, `atan2`, `ceil`, `cos`, `cosh`, `deg`, `exp`, `floor`, `fmod` (C's `fmod` is C#'s `%` on doubles), `frexp`, `ldexp` (`Math.ScaleB`), `log`, `log10`, `max`, `min`, `modf`, `pow`, `rad`, `sin`, `sinh`, `sqrt`, `tan`, `tanh`, and `mod` as `fmod`. `frexp` and `modf` are written with bit operations so that signed zeros, infinities and NaN come out as glibc's do. Arguments go through `CheckNumber`, so numeric strings convert as `luaL_checknumber` does.
- **Determinism:** .NET calls the platform's C runtime for the transcendental functions, which can differ in the last bit between glibc, MSVC and Apple's libm. Results print identically at `%.14g` in every recorded case; bit-identical results across platforms are open question 3.

### D7. Failures
- Lua errors with PUC-Rio's text: argument errors (`bad argument #1 to 'insert' (table expected, got nil)`), "wrong number of arguments to 'insert'", "'setn' is obsolete", "invalid value (…) at index n in table for 'concat'", "invalid order function for sorting", "interval is empty", comparison errors from `sort` ("attempt to compare string with number").
- Containment: "string length overflow" from `concat`. `sort` and `concat` over a huge table are bounded by the table, which `add-official-test-suite`'s memory budget bounds.
- Host misuse: a non-finite `RandomSeed` throws `ArgumentOutOfRangeException` from option validation; `RestoreState` with the wrong length throws `ArgumentException`.
  - *As built (D-072):* `RestoreState` also throws `ArgumentException`, and leaves the generator unchanged, for a state no generator can be in, such as 32 zero bytes.

### D8. NativeAOT, trimming and allocation
Static lambdas and plain classes; no reflection. `sort`'s comparator call uses rented stack slots (D-027). The warm paths named in the goals allocate nothing, by test; `concat` allocates its one result.

## Risks / Trade-offs

- [LuaJIT's seed mapping is hard to reproduce without following its code closely] → Reading LuaJIT for compatibility is allowed; the code is written from L'Ecuyer's paper and LuaJIT's documented behaviour, and the sequences are checked against recordings. If they still can't match, fall back to xoshiro256** and record the divergence (open question 1).
- [The quicksort is slower than an introsort on adversarial input] → It is PUC-Rio's, with the same O(n²) worst case, which a script can reach only with its own comparator or by sorting a crafted array; the cost is the script's own CPU, bounded per call by the table size. Measured on 100,000 elements against the competitors.
- [The fast path in `sort` differs from the general one] → A differential test sorts the same arrays through both paths and compares orders and comparator call counts.

## Open Questions

1. **Can looah reproduce LuaJIT 2.1's `randomseed` mapping exactly?** Record the first 1,000 values after `randomseed(0)`, `(1)`, `(42)`, `(-1.5)` and `(2^53)`, and without any seed, from LuaJIT 2.1; match them, or record why not and use xoshiro256**.
2. **The default sequence.** Does LuaJIT start in the state of `randomseed(0)`? If not, should looah's default (`RandomSeed = 0`) match LuaJIT's unseeded sequence instead? Decide from the recordings.
3. **Cross-platform transcendental functions.** A lockstep game on mixed platforms needs bit-identical `sin` and `exp`. A managed implementation (correctly rounded, like CORE-MATH) would give that at some cost. Benchmark `nbody` and `spectral` with both before M2 closes, and decide whether to offer it as an option.
