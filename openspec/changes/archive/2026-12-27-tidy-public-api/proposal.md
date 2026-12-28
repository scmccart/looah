# Proposal

## Why

The review of the public API before the first release (`docs/api.md`) found names that mislead, members that only generated code or the standard library needs in everyone's way, and marks that do nothing. They are free to change only until the packages ship.

## What Changes

- **BREAKING: what only generated code calls moves away.** The namespace `Looah.Interop` has the marshalers, binding base classes and `LuaCallSupport`, which has thirteen members of `LuaCallContext`.
- **BREAKING: one way to convert a type.** `LuaConverter<T>` and `RegisterConversion` go; a marshaler does the same. `[LuaMarshaler]` becomes `[LuaDefaultMarshaler]`.
- **BREAKING: what only libraries need** is on `ILuaLibrarySupport`, which the engine implements explicitly.
- **BREAKING: names.** `ThrowError` and its like say that they throw. `LuaStreamOutput`, `LuaSystemEnvironment` and `LuaSystemProcess` have the prefix of their neighbours.
- **`ReadOnly` on a method or an event is a build error,** and so is it in a contract.
- **Public documentation has no references to decisions and rules,** and a test keeps it so.

**Out of scope:** the additions the review asks for (running a script in one call, globals by name, a time limit, a disposed engine that refuses), which follow in a change of their own.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `generated-bindings`: a mark that can't apply fails the build.
- `host-calls`: a host's conversion is a marshaler.

## Impact

- **Changed:** `Looah.Runtime`, `Looah.StdLib` (names only), `Looah.Generators`, tests, benchmarks, the guide, the agent plugin and `docs/api.md`.
- **No change to what scripts see,** and none meant to speed.
