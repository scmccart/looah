# Proposal

## Why

The runtime compiler needs a .NET that makes code at run time. iOS, consoles and NativeAOT have none, so scripts there run interpreted. A game knows the scripts it ships when it is built, so they can become C# then. The spike measured 1.2 to 2.4 times the speed under NativeAOT (D-035).

## What Changes

- **A class marked `[LuaScripts("folder")]` becomes a set of scripts:** the project's `.lua` files (as `AdditionalFiles`) under that folder. The generator turns each script's functions into C# and puts its source beside them.
- **A host loads a script from the set** with `engine.Load(script)`, or gives the set to the `package` library, where `require` finds its modules after the host's overrides and before the module source (D-036). So a mod's version of a script still replaces a compiled one.
- **Scripts behave the same** as when they are loaded from source: results, errors, tracebacks, limits, yields and hooks. A script with a syntax error fails the build, at its line.
- **Debug builds interpret the scripts,** so that building stays fast.
- **BREAKING:** none. Helpers that generated code calls become public, hidden from code completion.

**Out of scope:** typed .NET functions for a script's API, and generated code that counts instructions: a thread with a hook interprets these scripts, or uses the runtime compiler.

## Capabilities

### New Capabilities
- `build-time-lua`: scripts compiled to C# when the host is built.

### Modified Capabilities
- `package-library`: `require` finds modules of a script set.

## Impact

- **Code:** `Looah.Generators` (a second generator), `Looah.Runtime` (script sets, the helpers' access, the choice of loop), `Looah.StdLib` (`LuaPackageOptions`), `Looah.Frontend` (what both back ends need to know of the IR).
- **Public API:** `LuaScriptsAttribute`, `LuaScript`, `LuaScriptSet`, `LuaEngine.Load(LuaScript, …)`, `LuaPackageOptions.Scripts`, and the namespace `Looah.CompilerServices`.
- **Docs:** `docs/embedding.md`, `docs/architecture/`, the decision log.
