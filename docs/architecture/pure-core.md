# Pure core

The front end and the generators are pure functions over immutable values. Governs `Looah.Frontend` and `Looah.Generators`. It does not govern the engine, which is mutable by design ([engine](engine.md)). Code review enforces the **Rules** section; reviewers cite rules by number (`pure-core R1`).

## Why

The front end runs in two very different places: inside the runtime when a mod loads, and inside Roslyn on every keystroke. Roslyn caches and reruns generator steps and may run them concurrently, so hidden inputs or shared state there show up as stale output or intermittent IDE failures. Being pure also makes both testable with plain values and snapshots.

## The idea

```
source text ─▶ lex ─▶ parse ─▶ compile ─▶ Proto (IR)          Looah.Frontend
Proto       ─▶ lower ─▶ C# text                               Looah.Generators, build-time Lua
symbols     ─▶ model ─▶ C# text                               Looah.Generators, interop
```

Each arrow is a function of its input. The shells are thin: `load` in the runtime, and the `IIncrementalGenerator.Initialize` wiring in the generators.

## Rules

- **R1. `Looah.Frontend` and `Looah.Generators` MUST NOT do IO, read the clock, environment, culture or randomness, or keep mutable static state.** A script's text and chunk name are arguments. `load`'s text comes in pieces from a delegate the caller passes (`LuaCompiler.CompilePieces`): the result depends only on the pieces, what the delegate throws passes through, and only the runtime uses it. A generator reads files only through `AdditionalText`. Number parsing and formatting always use the invariant culture.
- **R2. `Looah.Frontend` MUST NOT depend on the runtime.** It knows no `Value`, table or engine. Constants in the IR are the front end's own types, which the runtime converts when it loads a prototype.
- **R3. The syntax tree and the finished IR MUST be immutable.** Builders may mutate what they created until they return it. Mutable run-time data attached to a function (tier counters, compiled entry, caches) belongs to a runtime object, not to the IR.
- **R4. The front end MUST build for `netstandard2.0` and `net10.0` from one source**, because the generators compile it in (D-037). `System.Memory` is its only package, and only on `netstandard2.0`. `#if NET` is for a faster API with identical results, never for different behaviour.
- **R5. Generator pipeline models MUST be immutable and equatable by value, and hold no Roslyn `ISymbol`, `SyntaxNode` or `Compilation`.** Holding one defeats caching and keeps whole compilations in memory. Extract what is needed in the transform step.
- **R6. A generator MUST decide from the model, then print.** Overload ranking, conversions and diagnostics are functions from model to model; the emitter only writes text. A rule that lives in the emitter can only be tested by reading generated code.
- **R7. Output MUST be deterministic:** the same input gives the same bytes, with no dependence on dictionary order, machine paths or time.
- **R8. Generators MUST NOT reference a Looah assembly or ship a dependency.** Hosts don't reliably load an analyzer's dependencies. Names of runtime types used in generated code are kept together in one file, and tests that compile the output check them.

## Anti-patterns

- **A `Lexer` that takes a `Stream` or a path.** Instead: the caller reads the bytes; the front end takes text, or a delegate that gives it the next piece.
- **Caching parsed files in a static dictionary in a generator.** Instead: let the incremental pipeline cache by value.
- **`#if NET` around a semantic difference,** such as number parsing that rounds differently. Instead: one behaviour, tested on both targets.

## PR checklist

- [ ] No new IO, clock, culture or static state (R1).
- [ ] No new package or Looah reference (R2, R4, R8).
- [ ] New pipeline models are equatable and symbol-free, with a caching test (R5).
- [ ] New binding rules are testable without reading emitted text (R6).

## References

The architecture plugin's `functional-core-imperative-shell` skill; D-011, D-014, D-035, D-037 in the [decision log](../spikes/decision-log.md).
