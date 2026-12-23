# Design

## Context

The front end reads Lua 5.1 exactly as PUC-Rio 5.1.5 does (D-044, D-046, D-048), and its IR is 5.1's instruction set. The libraries of the first four M2 changes follow PUC-Rio 5.1.5. D-019 makes LuaJIT 2.1 the reference for its extensions, and the coroutine work already took LuaJIT's side on yields (D-069). This change adds LuaJIT 2.1's default extensions across the stack.

Which behaviour is the reference, per the project's rule (manual, then PUC-Rio 5.1.5, then LuaJIT for its extensions):

- Where LuaJIT adds something 5.1 rejected or lacked (new functions, new arguments, new syntax that was a syntax error), LuaJIT 2.1 is the reference.
- Where LuaJIT's default build changes what valid 5.1 code does, the extensions page decides: changes it lists as enabled by default (`"\x41"` is `A`, not `x41`; `%q`'s output; `string.rep`'s third argument; `math.log`'s second) follow LuaJIT. Differences it doesn't list (`tonumber("inf")`, unknown escapes such as `\q`) stay with PUC-Rio.

Layers: Frontend (syntax, `goto`), Runtime (`JMP`'s close, `LuaTable.Clear`), StdLib (the library additions). Rules: pure-core R1–R4 for the front end; engine R1, R2, R5 and R13; host-ports R1 and R9; testing R1–R3. Builds on D-019, D-044, D-048, D-049, D-062, D-066 and D-069.

Tiers: `goto` reaches the tiers only as `JMP` with a close level (D2), through the shared helper. Everything else is library code. Interop: none.

## Goals / Non-Goals

**Goals:**
- A script that runs on LuaJIT 2.1 without the FFI or `jit.*` gives the same output on looah.
- Every extension recorded from a pinned LuaJIT 2.1 build.

**Non-Goals:**
- LuaJIT's performance characteristics, its `jit.*` controls, or bytecode compatibility.

## Decisions

### D1. Recording from LuaJIT, beside PUC-Rio
`tools/record-luajit.sh` records `tests/conformance/luajit/**/*.lua` into `.luajit` files with a pinned LuaJIT 2.1 (built from a fixed commit of the `v2.1` branch, its version string written into each file's header line by the recorder). The runner compares a script against `.luajit` when that file exists, and against `.puc` otherwise. Scripts under `luajit/` aren't run by `lua5.1`.
- **Existing PUC-Rio scripts** that touch a behaviour this change alters are found by running the whole corpus under the recorder too: any script whose LuaJIT output differs from its `.puc` is either moved to `luajit/` or changed to avoid the behaviour, with the reason in its header. The official suite's lines that differ for this reason go in its skip list (`add-official-test-suite`), never edited.
- **Alternative:** hand-written expectations (testing R1 forbids recording looah's own output, and hand-written ones are the same mistake).

### D2. `goto`: 5.2's rules, and `JMP` closes upvalues
The parser accepts `goto name` where a statement can start and the next token is a name, and `::name::` as a statement; elsewhere `goto` is an ordinary name (`local goto = 1` compiles), as in LuaJIT's default build. Visibility, duplicate labels, and "jumps into the scope of local" follow Lua 5.2's rules, which LuaJIT 2.1 implements, including the rule that a label at the end of a block is outside the scope of the block's locals; messages are recorded from LuaJIT.
- **Closing upvalues:** a `goto` that leaves a block whose locals are captured must close them, as `break` does. 5.1's `JMP` uses only `sBx`; its `A` field is unused. This change gives it 5.2's meaning: `A > 0` closes upvalues from register `A - 1` before jumping. The compiler sets it when a pending `goto` moves out of a block with captured locals, which it learns only at the block's end, so `A` is patched then.
- **Why:** the alternative within 5.1's set, a `CLOSE` emitted before every `JMP` from a `goto` and patched later, costs an instruction on every iteration of a `goto continue` loop. 5.2 made the same change for the same reason.
- **D-044 departs here:** the IR is 5.1's instruction set plus this one field. D-044 is updated with the reason, and the interpreter's `JMP` gains one test on a field that is zero in every chunk without `goto`. Benchmarked (engine R14).

### D3. Lexer additions
- `\xXX` takes exactly two hex digits; `\z` skips the white space that follows, newlines included; `\u{X…}` takes one or more hex digits and writes the UTF-8 encoding, up to the limit LuaJIT accepts (recorded). Malformed forms are errors with LuaJIT's messages.
- Unknown escapes (`\q`) stay 5.1's: the character itself. LuaJIT rejects them; that difference isn't listed as an extension, and changing it would reject valid 5.1 code.
- Bytes 128–255 are name characters, as LuaJIT's lexer has always treated them, so `local café = 1` compiles. The current requirement that they are rejected changes (the lua-syntax delta). The front end's syntax-error corpus entry for this case is re-recorded from LuaJIT.
- Hex numerals follow LuaJIT's scanner: fractions and binary exponents with a sign (`0x1.8p-3`, `0x.8`), which D-048 recorded as malformed. Every new form was a syntax error in PUC-Rio, so no valid program changes. D-048 is updated.
- A byte-order mark (EF BB BF) at the start of a chunk is skipped by every loader, as in LuaJIT.

### D4. Library additions
- **`bit`:** each argument is converted as LuaJIT's `tobit` does: the number modulo 2^32 as a signed 32-bit integer, with a non-integer rounded to nearest-even first. Results are signed (`bit.bnot(0)` is -1, `bit.tobit(0xffffffff)` is -1). Shift counts use their low five bits. `tohex(x [, n])` gives `|n|` digits (default 8), upper case for negative `n`. As built, past 8 it pads with zeros as LuaJIT's default build does (recorded). `bit` is in `LuaLibraries.Safe`, as a global. As built (D-076), the recording shows LuaJIT keeps it in `package.loaded` like the other standard libraries, not in `package.preload`, so looah does the same.
- **`table.new(narray, nhash)`** creates a presized table (`CreateTable`); **`table.clear(t)`** empties it and keeps its storage, through a new public `LuaTable.Clear()`, which also resets the table's shape and clears the metamethod cache (D-023). Both are reached only through `require`, as in LuaJIT: the table library registers `table.new` and `table.clear` in `package.preload` when the package library is open, whichever is opened first. Whether `require` also sets the field in `table` is recorded from LuaJIT and followed.
- **`load`, `loadstring`, `loadfile`:** `mode` is `"t"`, `"b"` or `"bt"` (default `"bt"`). Since looah loads no binary chunk, `"b"` refuses every chunk, with LuaJIT's message for the text case; a binary chunk under `"t"` or `"bt"` keeps D-062's message, or LuaJIT's with the mode when one was given (recorded). `env` sets the loaded function's environment. Neither breaks the sandbox: the script supplies the environment table itself.
- **`xpcall(f, err, ...)`** passes the extra arguments to `f`; the frame-flag protected call (D-064) gains an argument count.
- **`assert(v, message, ...)`** raises `message` as it is, of any type, and returns all its arguments on success.
- **`string.rep(s, n, sep)`** caps `n * #s + (n - 1) * #sep` before building (add-string-library D3). **`format`:** `%a` and `%A` as LuaJIT formats them (recorded, since C libraries differ); `%q` escapes as LuaJIT does, so that the result reads back to the same string; `%s` converts a non-string with `tostring`'s rules, calling `__tostring` through `LuaCallContext.Call`. **`%g`** in patterns is the printable characters other than space.
- **`math.log(x, base)`**: matching LuaJIT's results (recorded). As built (D-076), that is LuaJIT's `log2(x) * (1 / log2(base))` for every base.
- **`table.move`** with indexing that respects metamethods or not, as LuaJIT's does (recorded). As built (D-076), it is raw and truncates keys. A range far larger than the tables touches only the keys that exist, so a script can't stall the host in one call that no hook can interrupt. LuaJIT loops there. One key read for 2^20 or more targets raises "table overflow".
- **`coroutine.isyieldable()`** is true when the running thread is a coroutine with no .NET call waiting below the current frame: exactly when a yield wouldn't raise the boundary error (D-069).
- **`io`:** `*L` keeps the line's newline; formats may drop the `*`; `lines` takes formats. **`os.exit(true)`** is 0 and `false` 1; `close` is passed on in `LuaExitException.Close` for the host. The library never disposes an engine from inside it.
- **`package.searchpath`** builds candidates as the Lua loader does, through the path policy and the module source, returning the first the source has or nil and the "no file" list.
- **`debug`:** `getinfo`'s `u` adds `nparams` and `isvararg`; `getlocal(f, n)` names a function's parameters; negative indexes read varargs as `(*vararg)`; `upvalueid` returns a userdata unique per upvalue cell, cached in an engine-owned weak table so the same cell gives the same value; `upvaluejoin` makes a closure's upvalue share another's cell; a function called as a metamethod reports `namewhat` `"metamethod"` and the event name.

### D5. Failures
- **Diagnostics** (front end): `goto` errors and malformed escapes and numerals, with LuaJIT's messages, as values (types-and-errors R4).
- **Lua errors:** the libraries' argument errors, with LuaJIT's wording where the function is LuaJIT's; mode refusals as `load`'s nil and message.
- **Host misuse:** none new.

### D6. NativeAOT, trimming and allocation
No reflection or dynamic code. `bit` functions allocate nothing, by test. `JMP`'s close test adds no allocation. `upvalueid`'s cache allocates once per cell asked about, in an opt-in library.

## Risks / Trade-offs

- [Following LuaJIT for `\x` breaks a 5.1 script that wrote `"\x41"` meaning `x41`] → It was never a useful spelling; the project's stated dialect is LuaJIT's. Called out in the release notes as a `feat!`.
- [The official 5.1 suite tests a behaviour LuaJIT changed (`%q` of control characters, perhaps)] → Those lines go in the skip list with the reason "LuaJIT 2.1 default behaviour", per D1; the count is reported in `docs/benchmarks/m2.md`'s conformance summary.
- [LuaJIT's `v2.1` branch is a rolling release] → The recorder pins a commit and writes it into every recorded file; re-recording at a newer commit is a deliberate change with its own review.
- [`JMP`'s new field slows every loop] → It is a test of a field already decoded; measured with a full job before and after, and recorded in the D-044 update.

## Open Questions

1. **The pinned LuaJIT commit.** Pick the newest `v2.1` commit that builds on the CI image and on Windows, and record it in `docs/spikes/decision-log.md` (D-019's entry).
2. **Binary literals.** The extensions page says LuaJIT's number parser handles "decimal, hex and binary". Does that mean `0b101` in source or `tonumber` by default? Record it; if yes, add it as a front-end extension here; if it's FFI-only, leave it out.
3. **`table.new` and `table.clear` as fields.** After `require "table.new"`, does LuaJIT set `table.new`? The recording decides.
4. **The LuaJIT 3.0 backports.** Are they on by default in current LuaJIT 2.1, and do mod authors use them yet? If they are default, a follow-up change (likely M3, as it is a large front-end addition: new operators, `continue`, `const`) adds them; otherwise they stay out.

**Also as built (D-076):**
- In a function with a label, a `break` decides whether to close from what its finished blocks capture, because a backward `goto` can reach it after a later closure.
- Labels and gotos are indexed by name, so resolving them is near-linear in the source.
- `LuaEngine.CreateNameString` turns an IR name back into its bytes for errors, tracebacks and `debug`.

**Answered as built (D-076):**
1. Vanilla LuaJIT at `v2.1` commit b82d612, version string `LuaJIT 2.1.1795877850`, built with default options. CI never records, so neither the CI image nor Windows needs a LuaJIT build.
2. Yes: binary numerals are LuaJIT 2.1 proper (commit eb050f9e), in source and in `tonumber`, so the front end adds them.
3. Yes: `require "table.new"` sets `table.new`, and `table.clear` likewise.
4. Yes, they are on by default since commit a2ce8114 (2026-07-20). A follow-up change adds them.
