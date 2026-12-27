# Proposal

## Why

looah's interpreter trails NLua, whose Lua is C, on most of the benchmark scripts. The spike showed that compiling hot functions to IL makes looah's own loop 1.2 to 2.5 times faster with the same frames and helpers (D-032). M4 builds it for the product.

## What Changes

- **A runtime compiler in `Looah.IlTier`**, which a host turns on with `LuaEngineOptions.Compiler`. Without it nothing changes, and the interpreter runs everything the compiler doesn't.
- **Every instruction compiles.** A function is left to the interpreter only when it is too long, or when the engine's compiled code has reached its limit.
- **Hot functions and hot loops:** a function is compiled after enough calls or loop iterations, by default on a background thread. A loop that is already running moves into the compiled code.
- **Same behaviour:** results, errors, tracebacks, memory limits, yields and collections are the interpreter's. While a thread has a hook, the interpreter runs it, so an instruction budget works unchanged, at the interpreter's speed. A later change compiles for budgets too.
- **Bounds:** compiled code has a limit of its own, and what an engine drops makes room again.
- **NativeAOT:** the compiler is behind a dynamic-code check and the feature switch `Looah.IlTier`, so a NativeAOT build has none of it.
- **A third form of the interpreter's loop**, used only by engines with a compiler, counts calls and iterations and enters compiled code.

**Out of scope:** inline caches and other work on table access, compiled code under a count hook, and the build-time compiler, which are M4's next changes.

## Capabilities

### New Capabilities
- `runtime-compiler`: turning the compiler on, what is compiled and when, sameness with the interpreter, and limits.

### Modified Capabilities

None. The compiler must not change what the others specify.

## Impact

- **Code:** `src/Looah.Runtime/Execution` (the loop, shared slow paths, a helper class for compiled code), `LuaEngineOptions`, `LuaEngine`; `src/Looah.IlTier` (new); `tests/`; `bench/`.
- **Public API (additions):** `LuaRuntimeCompiler` and `LuaEngineOptions.Compiler` in the runtime; `LuaIlCompiler` and `LuaIlCompilerOptions` in the tier.
- **Architecture:** engine R1 and R3 and the contract in `engine.md`; the layer test lists the runtime's friend assemblies.
- **Decisions updated:** D-032, D-033, D-034, D-042, and a new entry.
