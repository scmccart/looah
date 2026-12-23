# luajit-extensions Specification

## Purpose

Defines the LuaJIT 2.1 extensions that looah provides without the FFI or the JIT, as LuaJIT's default build enables them, with LuaJIT 2.1's results as the reference.

## Requirements

### Requirement: Extensions are recorded from LuaJIT 2.1
The system SHALL give, for every conformance script under `tests/conformance/luajit`, output equal to what a pinned LuaJIT 2.1 build recorded for it.

#### Scenario: Reference corpus
- **WHEN** the conformance runner runs the scripts under `tests/conformance/luajit` on every tier
- **THEN** each output equals its recorded `.luajit` file

### Requirement: Only the default build's extensions are provided
The system SHALL provide LuaJIT 2.1's extensions that its default build enables, and none that need `LUAJIT_ENABLE_LUA52COMPAT`, the FFI or the `jit` module.

#### Scenario: 5.2 compatibility features are absent
- **WHEN** a script reads `rawlen`, `table.pack`, `package.searchers` and `jit`, and calls `coroutine.running()` on the main thread
- **THEN** all four are nil and `select("#", coroutine.running())` is 1

### Requirement: The bit library works on 32-bit integers
The system SHALL provide `bit.tobit`, `tohex`, `bnot`, `band`, `bor`, `bxor`, `lshift`, `rshift`, `arshift`, `rol`, `ror` and `bswap` with LuaJIT 2.1's results, as a global in the safe set and through `require "bit"`.

#### Scenario: Signed results
- **WHEN** a script prints `bit.tobit(0xffffffff)`, `bit.bnot(0)`, `bit.band(0xff, 0x0f)` and `bit.lshift(1, 33)`
- **THEN** it prints -1, -1, 15 and 2

#### Scenario: Hex text
- **WHEN** a script prints `bit.tohex(255)`, `bit.tohex(255, 2)` and `bit.tohex(255, -4)`
- **THEN** it prints `000000ff`, `ff` and `00FF`

#### Scenario: Allocation
- **WHEN** each `bit` function runs 10,000 times after warm-up
- **THEN** `GC.GetAllocatedBytesForCurrentThread` shows zero bytes

### Requirement: table.new and table.clear are reached through require
The system SHALL provide `require "table.new"`, returning a function that creates a presized table, and `require "table.clear"`, returning a function that removes every entry of a table and keeps its storage.

#### Scenario: Clearing
- **WHEN** a script fills a table with 1,000 entries, clears it with the function from `require "table.clear"` and reads `next(t)`
- **THEN** `next(t)` is nil and the table accepts new entries

#### Scenario: Presizing
- **WHEN** a script fills a table from `require("table.new")(100, 0)` with 100 array entries
- **THEN** the filling allocates nothing beyond the table itself

### Requirement: String extensions follow LuaJIT 2.1
The system SHALL accept a separator in `string.rep`, the `%a` and `%A` conversions, a `%q` whose result reads back to the same string, and `%s` with `__tostring` in `string.format`, and the `%g` class in patterns.

#### Scenario: Separator
- **WHEN** a script calls `string.rep("ab", 3, ",")`
- **THEN** the result is `ab,ab,ab`

#### Scenario: tostring in format
- **WHEN** `string.format("%s", t)` is called with a table whose `__tostring` returns `T`
- **THEN** the result is `T`

#### Scenario: Reversible quoting
- **WHEN** a script loads `"return " .. string.format("%q", s)` for every string `s` of one byte, 0 to 255
- **THEN** each loaded function returns `s`

#### Scenario: Printable class
- **WHEN** a script calls `string.gsub("a b\tc", "%g", "x")`
- **THEN** it returns `x x\tx` and 3

### Requirement: math.log takes a base
The system SHALL accept a second argument to `math.log` as the base, with LuaJIT 2.1's results.

#### Scenario: Base two
- **WHEN** a script prints `math.log(8, 2)` and `math.log(100, 10)`
- **THEN** it prints 3 and 2

### Requirement: table.move copies ranges
The system SHALL provide `table.move(a1, f, e, t [, a2])` with LuaJIT 2.1's results, including overlapping ranges.

#### Scenario: Overlap
- **WHEN** a script calls `table.move(t, 1, 3, 2)` on `t = {1, 2, 3}`
- **THEN** `t` is `{1, 1, 2, 3}`

#### Scenario: A range far larger than the tables
- **WHEN** a script calls `table.move(t, 1, 1/0, 1, u)` or `table.move(t, -2^31, 2^31, 5)`
- **THEN** the call returns after work proportional to the entries in `t` and `u`, with the same result as an element-by-element copy (LuaJIT loops instead)

### Requirement: assert raises any error object
The system SHALL make `assert(false, v)` raise `v` unchanged, whatever its type.

#### Scenario: Table message
- **WHEN** `pcall(assert, false, t)` is called with a table `t`
- **THEN** it returns false and the same table

### Requirement: isyieldable tells whether a yield would succeed
The system SHALL make `coroutine.isyieldable()` return true exactly when `coroutine.yield` called at the same point would not raise an error.

#### Scenario: Main thread and coroutine
- **WHEN** a script calls `coroutine.isyieldable()` on the main thread, inside a coroutine, and inside a .NET function's call back into Lua inside a coroutine
- **THEN** the results are false, true and false

### Requirement: io and os accept LuaJIT's forms
The system SHALL accept `"*L"`, read formats without `*`, formats in `lines`, and `os.exit(true|false [, close])`, with LuaJIT 2.1's results, when the host has opened those libraries.

#### Scenario: Keeping the newline
- **WHEN** a file holds `a\nb` and a script reads `"L"` twice
- **THEN** it gets `a` followed by a newline, then `b`

#### Scenario: Boolean exit status
- **WHEN** a host's process port records the code and a script calls `os.exit(false)`
- **THEN** the port receives 1

### Requirement: package.searchpath uses the module source
The system SHALL provide `package.searchpath(name, path [, sep [, rep]])`, trying each candidate through the path policy and the host's module source, and returning the first found or nil and the list of places tried.

#### Scenario: Found and missing
- **WHEN** the module source holds `lib/a.lua` and a script calls `package.searchpath("lib.a", "?.lua")` and `package.searchpath("b", "?.lua")`
- **THEN** the first returns `lib/a.lua`, and the second nil and a message containing `no file 'b.lua'`

### Requirement: debug extensions follow LuaJIT 2.1
The system SHALL provide `getinfo`'s `nparams` and `isvararg`, `getlocal` on a function and with negative indexes for varargs, `upvalueid` and `upvaluejoin`, and `namewhat` `"metamethod"`, when the host has opened the debug library.

#### Scenario: Parameters
- **WHEN** a script calls `debug.getinfo(function(a, b, ...) end, "u")` and `debug.getlocal(function(a, b) end, 2)`
- **THEN** the first has `nparams` 2 and `isvararg` true, and the second returns `b`

#### Scenario: Shared upvalue identity
- **WHEN** two closures share an upvalue, and a script compares their `debug.upvalueid` for it
- **THEN** the two values are equal, and differ from another closure's own upvalue
