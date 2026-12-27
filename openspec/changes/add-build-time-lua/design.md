# Design

## Context

D-035 chose a generator that lowers each script's IR to C# on the frame contract the runtime compiler uses. Since then that contract changed (D-099: entries at saved pcs, `CompiledResult`; D-100: `FieldSite`; D-101: a counting form). The IL tier's `Emitter` is the model for the lowering, and `CompiledOps` has the helpers.

## Goals / Non-Goals

**Goals:** scripts shipped with a host run compiled under NativeAOT and wherever there is no dynamic code; the same behaviour as from source; mods still replace scripts; a project that doesn't use it pays nothing.

**Non-Goals:** a counting form of generated code; typed facades; compiling scripts that aren't in the build.

## Decisions

### D1. A marked class is a set of scripts
```csharp
[LuaScripts("scripts")]
internal static partial class GameScripts;      // gets: public static LuaScriptSet All { get; }
```
The set has every `.lua` file among the project's `AdditionalFiles` under the folder, by a path relative to the project. `scripts/ui/button.lua` is the module `ui.button` with the chunk name `@ui/button.lua`, as `require` would name it with the default `package.path`; `ui/init.lua` is `ui`.

**Alternatives:**
- MSBuild metadata on each file: settings that a compiler can't check, and a `.props` file to ship.
- Registering scripts in a static list from a `[ModuleInitializer]` (the spike, D-035): every engine in the process would see every library's scripts, and engine R9 forbids mutable statics. An explicit set also shows the trimmer what is used.

### D2. The assembly has the source, not the IR
Each script embeds its source and a fingerprint of the IR the generator made from it. `engine.Load` compiles the source with the runtime's front end, as for any script, and binds the generated functions if the fingerprint of the result is the same. If it isn't, as when a library was built with another version of looah, the script is interpreted.

- There is no second format of a chunk to write, read, verify and version, and nothing that loads bytecode.
- Lines, names and constants for errors, tracebacks and `debug` come from the same place as ever.
- It costs a compile at load (nbody: 50 µs), and the source can be read in the assembly.

**Alternative:** the IR as a blob (D-035). Smaller load time, but a trusted binary format that the runtime can't check against anything.

The fingerprint covers the code, constants, upvalues and shape of every function, and a version number of the helpers' contract, which changes when the meaning of a helper does.

### D3. Lowering
Each Lua function becomes a method with the signature of `CompiledFunction`, over the same helpers as the IL tier. The method is in a private class that derives from `CompiledData`, the function's constants and field sites, so its delegate is an ordinary one with that data as its target. What both back ends need to know of the IR is written once in the front end: jump targets, tests, and the number of inline sites. The pcs where a saved frame can go on are those that the generated code has labels for, so the generated code tells them to the runtime. A function past a size limit gets no method and is interpreted, since the JIT would not optimize it; the build says so with LUA017.

Methods are ordinary ones, without `AggressiveOptimization`: ReadyToRun can hold them, and tiering works. Their .NET frames before optimization must fit the stack that `HasStack` leaves, which a test checks with the largest functions.

### D4. The helpers become public
Generated code is in the host's assembly, so `CompiledOps` and the types in its signatures become public in the namespace `Looah.CompilerServices`, hidden from completion, documented as for generated code only. Types that show engine internals are opaque. Interop's helpers are public for the same reason (D-085).

### D5. The loop runs generated code without a compiler
An engine that has loaded a script with generated functions uses the tiered loop from then on. Without a runtime compiler nothing is counted for heat. With one, generated functions stay as they are and others are compiled when hot. A thread with a hook interprets them, or uses the runtime compiler's counting form (D-101).

### D6. Debug builds
When the compilation isn't optimized, the generator writes only the sources. The JIT would not optimize the methods, which makes them slower than the interpreter, and compiling them is most of the build's cost (20 times the size of the Lua source). Syntax errors are still found.

### D7. Two pipeline steps
One step per file turns text into a model of strings: C# text, fingerprint, problems. Only files under some set's folder are lowered. The step for a class combines names. So editing C# lowers nothing, and editing a script lowers that one.

## Risks / Trade-offs

- **Two lowerings, IL and C#, drift apart** → the whole conformance corpus and the official suite run as a build-time tier too, against the same recorded output.
- **Public helpers with unchecked access** → hidden and documented; calling them wrongly is like using `Unsafe`.
- **Size:** about 200 B of native code for each Lua instruction → opt-in by folder, and measured.
- **Text that isn't UTF-8** reaches a generator already decoded, with its bytes lost → an error. With a warning, a script missing from its set would show only when something requires it.
