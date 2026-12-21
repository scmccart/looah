# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is measurements and a recommendation for M1.

## Why

The earlier spikes already used most of the newer C# constructs that bear on the design:
- `readonly struct` values and a `ref struct` call context;
- static abstract interface members for marshalers, and partial properties for views;
- records for the syntax tree and the generator models;
- spans and collection expressions in generated code;
- feature switches.

Two remaining choices could change speed or allocation measurably, so they need numbers before M1 fixes them.

**The questions:**
1. Does moving the `netstandard2.0` front end to spans through System.Memory (D-037) make the lexer and parser faster or allocate less, and does the generator still load in every host?
2. Does `[InlineArray]` for fixed-size per-thread and per-call storage beat heap arrays?

## What Changes

This is a throwaway spike in `spikes/mini-vm/`.

- **System.Memory front end:**
  - The lexer and parser read `ReadOnlySpan<byte>`/`ReadOnlySpan<char>` instead of `string`, with System.Memory on `netstandard2.0` and `#if NET` for APIs it lacks.
  - Measured with the `FrontEnd` benchmark (parse time and bytes, both targets) and the build-time generator's `gencost` mode.
  - The generator must still load under `dotnet build` and in a design-time build.
- **`[InlineArray]`:**
  - Two places are tried: the native-call result buffer (`NativeResults`, 16 values) and a small fixed varargs buffer.
  - Each is compared with a heap array on call-heavy scripts and `Callbacks`, for time and for bytes per coroutine.
- **`RESULTS-modelling.md`:** the numbers and a recommendation for each.

**Out of scope:**
- **Typing `Value.Ref` as a closed class hierarchy (D-009):** the maintainer placed it in M1.
- **C# 14 extension members for the interop API:** they change the API's shape, not its speed or allocation, so there is nothing to measure.
- Other syntax-level features with no runtime effect.

**Ordering:** independent of `spike-allocation-flyweights`. It uses the front end and generators from `spike-build-time-compiler`.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New code:** isolated in `spikes/mini-vm/` and not released.
- **Dependency:** System.Memory, for the front end's `netstandard2.0` build only.
- **Feeds M1:** the front end's API (spans) and where M1 uses `[InlineArray]`.
