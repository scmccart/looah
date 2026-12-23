# Proposal

## Why

looah implements Lua 5.1 with LuaJIT's extensions, because LuaJIT 2.1 is what most game and modding Lua is written for: `bit` for flags and hashing, `goto continue`, `\x` escapes, `table.new` to presize. Scripts written for LuaJIT should run unchanged, and give the same results, without the FFI.

This is the fifth of the six M2 changes.

## What Changes

The extensions LuaJIT 2.1 enables by default, checked against https://luajit.org/extensions.html on 2026-12-22, that don't need the FFI or the JIT:

- **Modules:** `bit` (`tobit`, `tohex`, `bnot`, `band`, `bor`, `bxor`, `lshift`, `rshift`, `arshift`, `rol`, `ror`, `bswap`) as a global and through `require "bit"`; `table.new` and `table.clear` through `require "table.new"` and `require "table.clear"`.
- **Syntax (front end):** `goto` and `::labels::`, with `goto` a name everywhere else; `\xXX`, `\z` and `\u{XXX}` escapes; hexadecimal floating-point literals (`0x1.8p-3`); bytes 128–255 in names; a UTF-8 byte-order mark skipped at the start of a chunk.
- **Base:** `load(chunk [, chunkname [, mode [, env]]])`, `loadstring` as an alias of `load`, `loadfile(filename [, mode [, env]])`; `xpcall(f, err, ...)` passing arguments; `assert` raising any error object.
- **string:** `rep(s, n [, sep])`; `format`'s `%a` and `%A`, `%q` that reads back, `%s` calling `__tostring`; the `%g` pattern class.
- **math:** `log(x [, base])`.
- **table:** `move(a1, f, e, t [, a2])`.
- **coroutine:** `isyieldable()`. (`running()` keeps 5.1's single result: the two-result form needs `LUAJIT_ENABLE_LUA52COMPAT`.)
- **io and os:** `read("*L")`, formats with or without `*`, `lines` with formats; `os.exit(status|true|false [, close])`.
- **package:** `searchpath(name, path [, sep [, rep]])`; `loadlib(name, "*")` (fails as every `loadlib` does).
- **debug:** `getinfo`'s `u` with `nparams` and `isvararg`; `getlocal` on a function, and negative indexes for varargs; `upvalueid` and `upvaluejoin`; `namewhat` `"metamethod"`.
- A recorder for LuaJIT 2.1's output, and a corpus recorded from it (testing R1).

**Out of scope:**
- Everything behind `-DLUAJIT_ENABLE_LUA52COMPAT`: `goto` as a reserved word, `break` anywhere, `__lt`/`__le` for mixed types, `__len` on tables and `rawlen`, `__pairs`/`__ipairs`, two results from `coroutine.running`, `string.find` returning nil past the end, `table.pack`/`unpack`, `io.write` returning the file, detailed `os.execute` status, `debug.setmetatable` returning its object, user values, `package.searchers`, and `module` returning its table. looah follows LuaJIT's default build.
- The FFI (`ffi.*`, `1LL`, `1ULL`, `1i` literals, 64-bit `bit` operations on cdata), the `jit.*` module and the profiler. No `jit` global exists, so scripts that test for it take their plain-Lua path.
- `string.dump`'s modes, and loading bytecode in any mode: looah has no bytecode format (D-062).
- The syntax LuaJIT 2.1 lists as backported from LuaJIT 3.0 (bit operators, `!`, `&&`, `||`, `!=`, `?:`, `?.`, `??`, compound assignment, `continue`, `const`, short function expressions, underscores in numbers, line directives). It appeared on the extensions page in 2026, needs LuaJIT 2.1.1784535649 or later, and the page doesn't say whether it is on by default. A later change decides, once a reference build is pinned (design, open question 4).
- LuaJIT's `tonumber` parser, where it rejects text PUC-Rio's `strtod` accepts (`inf`, `nan`): looah keeps D-049.
- `math.randomseed()` from system entropy: refused, `add-table-and-math-libraries` D5.

## Capabilities

### New Capabilities
- `luajit-extensions`: the LuaJIT 2.1 default extensions looah provides, how they're reached, and their results.

### Modified Capabilities
- `lua-syntax`: string escapes add `\x`, `\z` and `\u{}`; names may contain bytes 128–255.
- `base-library`: `load` and its family take a mode and an environment; `xpcall` passes arguments.

## Impact

- Milestone: M2. Depends on `add-debug-and-package-libraries` (`require`, `searchpath`, the debug functions), and through it on the string, table, math, io and os changes it extends.
- Tooling: **no `luajit` binary is installed on the development machine.** Recording needs one: task 1.1. `add-table-and-math-libraries` needs the same recorder for `math.random`, and takes that task first if it lands before this one.
- Code: `src/Looah.Frontend` (lexer, parser, `goto` in the code generator), `src/Looah.Runtime` (`JMP` closing upvalues, design D2; `LuaTable.Clear`), `src/Looah.StdLib` (`BitLibrary` and additions to each library), `tests/conformance/luajit/**`, the conformance runner, the front-end fixtures.
- IR: `JMP`'s `A` field gains a meaning, as in Lua 5.2. Every tier implements it through the shared helper (engine R2); D-044 is updated.
- Public API: `LuaLibraries.Bit`; `LuaTable.Clear()`; `LuaExitException.Close`.
- Generators: compile the front end from source, so they accept the new syntax in build-time Lua (M4) with no change of their own; the `netstandard2.0` build is tested for it.
