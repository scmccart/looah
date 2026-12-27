# looah architecture

These are the normative architecture docs for looah, a Lua 5.1 implementation for .NET with LuaJIT's extensions. "Normative" means code review enforces each doc's **Rules** section, and reviewers cite rule numbers (`engine R3`). Numbers are stable: a dropped rule is marked "(retired)", never renumbered.

The reasons and measurements behind these rules are in the [spike decision log](../spikes/decision-log.md), cited as `D-nnn`. The log explains why; these docs say what to do. If a new measurement overturns a decision, change both in the same PR.

Spike code under `spikes/` is throwaway and not governed by these docs.

## Dependency rule

```
Looah.StdLib ──▶ Looah.Runtime ──▶ Looah.Frontend
Looah.IlTier ──▶ Looah.Runtime
Looah.Generators ··▶ Looah.Frontend   (sources compiled in, no assembly reference)
```

References point only along the arrows. `Looah.StdLib` and `Looah.IlTier` don't know each other. `Looah.StdLib` sees only the runtime's public API, and shows its own internals only to its own tests (host-ports R9). The runtime shows its internals to `Looah.IlTier`, to its own tests and the conformance tests, which compare the tiers' frames, and to the projects under `bench/`.

- **Looah.Frontend** (`netstandard2.0` and `net10.0`): lexer, parser, compiler and the IR. Pure: source text in, IR or diagnostics out.
- **Looah.Runtime** (`net10.0`): values, strings, tables, threads, the interpreter, the call API, the scheduler, and the interop attributes and helpers that generated code calls.
- **Looah.StdLib** (`net10.0`): the Lua standard library, one opt-in library at a time, plus the host ports it needs and their default adapters.
- **Looah.IlTier** (`net10.0`): the optional `DynamicMethod` tier. The only place allowed to generate code at run time.
- **Looah.Generators** (`netstandard2.0`): Roslyn generators and analyzers for interop bindings and build-time Lua. Its *output* uses `Looah.Runtime`; the generator itself never references it.

They ship as two NuGet packages, which `packaging/` lists (D-103): `Looah.IlTier`, and `Looah` with all the others.

## Read by layer

| Touching | Read first |
| --- | --- |
| anything | this page |
| `src/Looah.Frontend/**` | [pure-core](pure-core.md), [types-and-errors](types-and-errors.md) |
| `src/Looah.Runtime/**` | [engine](engine.md), [types-and-errors](types-and-errors.md) |
| `src/Looah.StdLib/**` | [host-ports](host-ports.md), [engine](engine.md) |
| `src/Looah.IlTier/**` | [engine](engine.md) |
| `src/Looah.Generators/**` | [pure-core](pure-core.md), [types-and-errors](types-and-errors.md) |
| `tests/**`, `bench/**` | [testing](testing.md) |

## The docs

| Doc | One line |
| --- | --- |
| [engine.md](engine.md) | The execution contract shared by every tier, hot-path rules, and limits that contain untrusted scripts |
| [pure-core.md](pure-core.md) | The front end and generators are pure functions over immutable values |
| [types-and-errors.md](types-and-errors.md) | Closed types for exclusive cases; diagnostics as values, Lua errors as exceptions |
| [host-ports.md](host-ports.md) | Files, console, clock and module loading reach scripts only through host-supplied ports |
| [testing.md](testing.md) | Conformance, differential testing across tiers, allocation tests and benchmarks |
| [enforcement.md](enforcement.md) | Which rules the build and tests check, and which rely on review |

## Shared vocabulary

- **Host:** the .NET application embedding looah.
- **Engine:** one Lua state and everything it owns. Single-threaded.
- **Thread:** a Lua coroutine or the main Lua thread, never a .NET thread.
- **Tier (back end):** one way of executing the IR: the interpreter, the IL tier, or build-time generated C#.
- **Frame:** a `CallInfo` entry plus its slice of the thread's value stack. Every tier runs on the same frames.
- **IR:** the register bytecode and its prototypes (`Proto`), the contract between the front end and the tiers.
- **Port / adapter:** an interface for something only the host can provide, and an implementation of it.
- **Hot path:** code that runs per instruction, per table access, per call, or per crossing between Lua and .NET.

## Exceptions in force

None.
