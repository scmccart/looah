# Proposal

## Why

Since commit a2ce8114 (2026-07-20), LuaJIT 2.1 accepts a set of syntax extensions backported from LuaJIT 3.0, on by default. looah's dialect is Lua 5.1 with the extensions LuaJIT 2.1 enables by default, so a mod that uses `+=`, `?.` or `continue` runs on current LuaJIT and is a syntax error on looah. D-076 left them to this change.

## What Changes

Everything the "Backported Syntax Extensions from LuaJIT 3.0" section of LuaJIT 2.1's extensions page lists, as the pinned build (b82d612) behaves:

- **Bit operators:** unary `~`; binary `&`, `|`, `~`, `<<`, `>>` and `~>>`, on signed 32-bit integers.
- **Customary operators:** `!`, `&&`, `||` and `!=`, the same as `not`, `and`, `or` and `~=`.
- **Conditional, safe navigation and coalescing:** `a ? b : c`, `a?.b` (and `?.[k]`, `?.(…)`, `?.:m(…)`, `:m?.(…)`), `a ?? b`.
- **Compound assignment:** `+=`, `-=`, `*=`, `/=`, `%=`, `&=`, `|=`, `~=`, `<<=`, `>>=`, `~>>=` and `..=`.
- **Statements:** `continue`; `const` declarations, checked by the compiler; empty statements anywhere.
- **Short functions:** `x -> x + 1`, `|a, b| -> a + b`, `|| -> do … end`.
- **Underscores in number literals:** `1_000_000`, in source only.
- **Line number directives:** `# 123 "input.lua"` in the first column. The host can still read the name it loaded the chunk under.
- **IR:** seven new opcodes for the bit operators, after Lua 5.1's 38. Everything else compiles to existing opcodes.

`continue` and `const` stay ordinary names wherever Lua 5.1 allows a name. One valid 5.1 form changes meaning: a line that starts with `#` and a digit in the middle of an expression (`return` then `#5` on the next line). In 5.1 it always raises an error, unless the debug library gave numbers a `__len`. No other 5.1 program and no current looah program changes (design D2).

**Out of scope:**
- What LuaJIT 3.0 has and 2.1 did not backport: metamethods for the bit operators (`__band` and the rest), `//` and `//=`, a third argument to metamethods in compound assignment, and named varargs (`...name`).
- Extensions LuaJIT rejects or only considers: `??=`, `&&=`, `||=`, `^=`, `++`, `switch`, labelled `break`.
- 64-bit integers in the bit operators, and `NULL` pointers comparing equal to nil: both need the FFI.
- A host option to turn the syntax off. looah has one dialect (D-076).
- Moving the reference to a newer LuaJIT commit.

## Capabilities

### New Capabilities

None. The syntax belongs to capabilities that already exist.

### Modified Capabilities
- `lua-syntax`: the new operators, statements, short functions, number separators and line directives, their precedence, and which words stay names.
- `lua-execution`: what the bit operators compute and which operands they refuse.
- `syntax-errors`: which line a diagnostic reports after a directive, messages for the new constructs, and compile time on hostile source.
- `host-engine-api`: the chunk name the host gave stays readable when a script renames itself.

## Impact

- **Milestone: M3**, after `add-official-test-suite` lands and before any M4 work.
  - M2 is defined by the official 5.1 suite. Changing the grammar while its failures are triaged would mix two causes, and the finished suite is this change's best regression test.
  - M4's IL tier and build-time compiler must implement every opcode, so the opcode set has to settle first.
  - It is independent of M3's generated interop, and can run beside it.
- **Code:** `src/Looah.Frontend` (lexer, parser, tree, code generator, IR), `src/Looah.Runtime` (interpreter, `LuaOps`, `LuaErrors`, `LuaProto`), `src/Looah.StdLib` (`BitLibrary`, `ChunkFiles`), `tests/`, and one benchmark script.
- **Tests that change:** `unexpected-tilde.lua` leaves the syntax-error corpus, because `x = ~1` is now valid. Three assertions in the official suite's `errors.lua` (lines 39 to 41: `;`, `a=1;;` and `return;;` must fail) become `luajit` skips.
- **Decisions updated:** D-044 (new opcodes; `continue` also sets `JMP`'s A), D-048 (underscores; a first `#` line), D-076 (its follow-up).
- **Public API (additions):** `LuaFunction.ChunkName`, `LuaCallLevel.ChunkName`, `LuaBits.ToInt32`, `LuaEngine.StartsWithLineDirective`.
- **Generators:** they compile the front end from source, so build-time Lua (M4) accepts the syntax. The `netstandard2.0` build is tested for it.
