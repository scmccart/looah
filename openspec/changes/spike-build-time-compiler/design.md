# Design

## Context

See proposal.md (Why). The mini VM front end multi-targets `netstandard2.0`, which a generator needs because Roslyn loads generators on .NET Framework in Visual Studio. The runtime's interpreter entry signature, `(ref ExecState, int base) -> int`, is the contract generated code has to match.

## Goals / Non-Goals

**Goals:**
- A real speedup measurement under NativeAOT, where this tier matters most.
- Proof that the front end, IR and translation can be shared with the other tiers.
- An acceptable cost in build time and IDE behaviour.

**Non-Goals:**
- Readable generated C#. It only has to be correct and fast; readability matters only for debugging, which is noted.

## Decisions

### D1. Generator pipeline

- **Pipeline:** `AdditionalTextsProvider` filtered to `*.lua` → parse to an equatable model (the module name, the IR serialised to an immutable array, diagnostics) → emit C#.
- **Caching:** a parse is cached per file content hash, so editing unrelated C# re-runs nothing.
- **Diagnostics:** Lua syntax errors become build diagnostics, `LUA2xx`, with the file and line from the `.lua` file.
- **Packaging:** the front end assembly is packaged inside the generator, and it must not depend on anything a generator can't load. A test runs the generator through `CSharpGeneratorDriver`.

### D2. Lowering IR to C#

- **Shape:** one static method per Lua function, with labels and `goto` for control flow (the IR's jumps map directly). Registers are accessed through `ref Value r = ref stack[base + n]`, the same storage as the interpreter.
- **Fast paths:** number fast paths are inline; everything else calls the runtime helpers the IL tier uses.
- **Why C# rather than IL:** the C# compiler and NativeAOT's ILC optimise the output, so code generated at build time may beat the IL tier even under the JIT. Measure it.

### D3. Integration

- **Registration:** a generated `[ModuleInitializer]` registers chunks in a static table (name → entry plus embedded bytecode). Under NativeAOT, the trimmer keeps it because the module initializer roots it.
- **Resolution:** the module resolver order is host overrides (mods) → compiled chunks → interpreted files.
- **Yields:** the embedded bytecode lets the interpreter resume a generated frame after a yield (the IL tier's strategy). Measure the binary-size cost of embedding it.

### D4. Typed module facade (exploratory)

- **Input:** LuaLS annotations (`---@param`, `---@return`) on exported functions.
- **Output:** a `partial` C# class with typed static methods that call the module's functions through the calls spike's adapters.
- **Fallback:** functions without annotations are left out, with an informational diagnostic.
- **Scope limit:** this is exploratory. The spike reports whether it's worth carrying forward.

### D5. Build and IDE costs

- **Build:** clean and incremental build times for a sample with 50 `.lua` files of realistic size (generated from the benchmark scripts plus padding).
- **Caching:** generator steps report `Cached` on unrelated edits, which a test asserts.
- **IDE:** the time to re-run the generator after editing one `.lua` file, measured through the driver.

### D6. AOT, allocations and tiers

- **AOT:** generated code is plain C#, AOT- and trim-safe by construction. The sample host publishes with NativeAOT with warnings as errors.
- **Allocations:** steady-state generated `fib` and loops allocate nothing.
- **Tiers:** this is the third back end. It shares the front end, the IR, the runtime helpers and the frame contract, and the differential run checks it against the interpreter.

## Risks / Trade-offs

- **[`netstandard2.0` limits slow down the front end]** → Measure parse speed on both targets. If the gap is large, consider a separate source package compiled into both.
- **[Generated code bloats binaries]** → Record binary size per kilobyte of Lua, and the embedded bytecode overhead.
- **[Mods expect to replace compiled scripts]** → Resolver precedence is covered by a test, and the go recommendation must keep it.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.

## Open Questions

None.
