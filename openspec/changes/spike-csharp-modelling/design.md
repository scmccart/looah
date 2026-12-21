# Design

## Context

See proposal.md (Why). The front end in `src/MiniVm.Frontend` builds for `netstandard2.0` and `net10.0`, and the build-time generator compiles those sources in (D-037). `LuaThread` allocates `NativeResults = new Value[16]`, plus its stack and frame arrays.

## Goals / Non-Goals

**Goals:**
- Numbers that settle the front end's input type and where `[InlineArray]` is used.

**Non-Goals:**
- Rewriting the front end beyond what spans need.

## Decisions

### D1. Span-based front end

- **Lexer input:** the lexer takes `ReadOnlyMemory<char>`, a span reachable from a field, and scans with `IndexOfAny` where it helps: identifiers, long strings and comments.
- **Tokens:** tokens hold offsets and lengths. Strings are materialised only for names and string constants.
- **Where the APIs differ:** `netstandard2.0` gets `IndexOfAny` from System.Memory. `SearchValues` sits behind `#if NET`.
- **What is compared:** the current `string` front end against the span one, on both targets, in `FrontEnd` (parse time and bytes per script) and `gencost` (50 files, warm and incremental).
- **Gate:** `BuildTime.Tests` (including `GeneratorTests` with the driver) and a real `dotnet build` of `BuildTime.Sample` both pass. A design-time build log shows the generator ran.

### D2. `[InlineArray]` storage

- **Native results:** `NativeResults` becomes an `[InlineArray(16)]` struct field of `LuaThread`, which saves one array object and one indirection per thread.
- **Varargs:** a `VarargBuffer` `[InlineArray(8)]` is used for calls with 8 or fewer extra arguments, with a fallback to the stack.
- **What is compared:** `Callbacks`, `CallStyles`, the `fib` and `closures` scripts, and bytes per coroutine creation.
- **Gate:** the conformance corpus passes on every tier. The IL tier and build-time code go through `TierOps`, so they pick the change up without edits.

## Risks / Trade-offs

- **[Spans can make the lexer harder to read without a measurable gain]** → The recommendation is to keep `string` unless parse time or allocation improves by at least 10%.
- **[An inline array inside a class gives no locality benefit when the class is large]** → Measure, and don't assume.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.
