# Design

## Context

`Looah.Frontend` is an empty project that builds for `netstandard2.0` and `net10.0`; `Looah.Generators` compiles its sources in (D-037). The mini-vm spike has a working lexer, parser and register compiler to learn from, but it takes `ReadOnlyMemory<char>`, supports only fixed result counts, and keeps variable names out of the IR. Rules that constrain this change: pure-core R1–R4 and R7, types-and-errors R1–R4 and R7, engine R12 and R13.

This touches only the Frontend layer and needs no new reference or exception to a rule.

## Goals / Non-Goals

**Goals:**
- An IR that needs no format change when the interpreter, IL tier and build-time compiler arrive.
- Identical output from both target frameworks.

**Non-Goals:**
- An optimising compiler. Constant folding goes no further than PUC-Rio's.
- A syntax tree for tools (formatting, IDE features). The tree is internal and drops trivia.

## Decisions

### D1. The lexer reads bytes
The entry point is `LuaCompiler.Compile(ReadOnlyMemory<byte> source, string chunkName)`. Generators encode their `SourceText` to UTF-8 first.
- **Why:** `loadstring` receives a Lua byte string, and literals must keep arbitrary bytes. Decoding to `char` would lose invalid UTF-8.
- **Relation to D-037:** it keeps that entry's decision (spans through System.Memory, token offsets, a keyword-seeded name table) and changes the element type from the spike's `char` to `byte`. The entry is updated with a measurement of the byte lexer.
- **Alternative:** Latin-1 decoding into `char`: preserves bytes but copies the source and doubles its size.

### D2. A syntax tree, compiled without recursing on long chains
Parse to an immutable tree of closed record types, then compile in a second pass, as the spike does. Depth limits bound true nesting to 200 levels. Left-associative operators and call or index suffixes nest to the *left* without nesting in the source, so the tree stores each chain as a list (`BinaryExpr` with its `BinaryTerm`s, `SuffixedExpr` with its suffixes), and the compiler loops over it. Nesting is counted as PUC-Rio counts C calls, which accepts 198 levels (D-046).
- **Why:** PUC-Rio's one-pass compiler loops over these chains. A naive tree would recurse 100,000 levels deep and overflow the stack.
- **Alternative:** one-pass compilation straight to IR: fastest, but harder to test and to give the build-time compiler good positions.

### D3. IR: Lua 5.1's instruction set in packed words
`Proto` holds packed 32-bit instructions (D-017): Lua 5.1's own 38 opcodes, in its order and encoding, including `TestSet`, `SetList`, `VarArg`, ranged `Concat`, and open argument and result counts (`B = 0` or `C = 0`) in `Call`, `TailCall`, `Return` and `VarArg`. Upvalue descriptors stay a separate array on the child prototype rather than pseudo-instructions after `Closure`. The code generator mirrors PUC-Rio's, so the IR equals `luac -l -l` output, which serves as the oracle (D-044).
- Every instruction's operand meaning and invariants are documented on the opcode, because unchecked register access in the runtime rests on them (engine R12). A verifier used by tests checks them on every compiled function: registers below `MaxStack`, constant and prototype indices in range, jumps inside the code, open results consumed by the next instruction that takes them.
- **Alternative:** a new instruction set with superinstructions: no measurement supports one yet, and additions stay possible because the IR is internal.

### D4. Prototypes are immutable and carry debug information
`Proto` exposes `ReadOnlySpan` views over private arrays: code, constants, child prototypes, upvalue descriptors, a line per instruction, local-variable ranges and upvalue names. Constants are a closed type: nil, boolean, number, or bytes. The runtime turns them into its own values when it loads a prototype (pure-core R2, R3).
- **Why spans:** `ImmutableArray` needs a package that `netstandard2.0` doesn't have here.
- **Why names:** runtime messages such as "attempt to index local 'a'" need them (D-019).

### D5. One number parser, written here
`LuaNumber.TryParse(ReadOnlySpan<byte>, out double)` handles Lua's number syntax for both the lexer and, later, `tonumber` and string coercion. It takes a fast path for up to 15 digits with small exponents, and exact big-integer arithmetic otherwise.
- **Why:** generators can run on .NET Framework, whose `double.Parse` isn't correctly rounded, so the same script could get different constants at build time and run time.
- **As built:** syntax is always decided by looah's own code. Past the allocation-free fast path, the `net10.0` build hands the checked text to .NET's parser, which is correctly rounded too, so the result is identical (pure-core R4 allows a faster API with identical results); the `netstandard2.0` build uses the exact big-integer path. The tests run both builds against .NET 10's parser and against each other bit for bit, so the hand-written path stays checked (D-048).
- **Alternative:** `double.Parse` on every target: not correctly rounded on .NET Framework.

### D6. Results and diagnostics
`CompileResult` is a closed type: `Compiled(Proto)` or `Rejected(LuaDiagnostic)`. `LuaDiagnostic` has a `LuaDiagnosticKind`, chunk name, line, column, token bytes, and the open construct where one is involved. One renderer turns it into PUC-Rio's text. Inside, the parser unwinds with a private exception caught at the entry point (types-and-errors R3).

All failures here are diagnostics. Misuse, such as a null chunk name, throws `ArgumentException`.

### D7. Types stay internal
`InternalsVisibleTo` covers `Looah.Runtime` and the test project. The public way to compile is through the engine, so the IR can change freely.

## Risks / Trade-offs

- [Error wording has many corner cases, such as how a token is quoted] → Record messages for a corpus of broken scripts from PUC-Rio and compare text exactly.
- [The hand-written number parser is subtle] → Compare with .NET 10's parser on random bit patterns, halfway cases and long inputs.
- [`netstandard2.0` tests can't run on .NET Framework in Linux CI] → The test project loads the `netstandard2.0` build on .NET 10 and compares results. No `#if` changes behaviour, and floating-point parsing uses no framework API, so the remaining difference is small; stated, not tested.
- [AOT and allocation] → Nothing here uses reflection. Compilation isn't a hot path, but parse bytes are measured, because mods load at run time.
