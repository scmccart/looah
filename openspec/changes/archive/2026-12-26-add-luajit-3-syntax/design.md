# Design

## Context

The front end reads Lua 5.1 as PUC-Rio 5.1.5 does and adds LuaJIT 2.1's older extensions (D-044, D-046, D-048, D-076). Its IR is 5.1's 38 opcodes, with one departure: `JMP`'s A field closes upvalues.

The reference is the build D-076 pins: vanilla LuaJIT b82d612, `LuaJIT 2.1.1795877850`, default options. It includes the four later commits that completed or fixed the backport (empty statements, line directives, `?.` parsing, nesting in `?:`). Behaviour below comes from three sources:
- the extensions page, and the documentation in LuaJIT issues #1475 and #1476;
- `lj_parse.c` and `lj_lex.c`, read to settle behaviour only;
- probes run on the pinned binary. A quoted result, written `source` → result, is a probe unless the text says otherwise.

**Layers:** Frontend for all the syntax. Runtime for the bit opcodes and chunk names. StdLib for `BitLibrary`'s shared conversion and the first line of files. No new references.

**Rules:** pure-core R1–R4; engine R1, R2, R4, R5, R12, R13 and R14; types-and-errors R3 and R4; host-ports R9; testing R1–R3, R5, R9 and R11.

**Tiers:** the interpreter is the only one today. The IL tier and build-time C# must implement seven more opcodes through the shared helper (D10). **Interop:** no effect.

## Goals / Non-Goals

**Goals:**
- A script using these extensions gives the output the pinned LuaJIT gives, including which programs are rejected.
- 5.1 code compiles to the same IR as before, instruction for instruction.

**Non-Goals:**
- LuaJIT's bytecode, its 32,767-instruction jump limit, or its nesting limit to the exact level (D12).
- Accepting programs LuaJIT rejects because they look reasonable, such as a method call in the middle of `?:`.

## Decisions

### D1. Precedence and associativity

From tightest to loosest. Rows marked * are 5.1's, unchanged relative to each other.

| Operators | Associativity |
| --- | --- |
| suffixes `.` `[]` `:` `()` `?.` * | left |
| `^` * | right |
| `not` `!` `-` `~` `#` (unary) * | |
| `*` `/` `%` * | left |
| `+` `-` * | left |
| `..` * | right |
| `<<` `>>` `~>>` | left |
| `&` | left |
| `~` (exclusive or) | left |
| `\|` | left |
| `==` `~=` `!=` `<` `>` `<=` `>=` * | left |
| `and` `&&` * | left |
| `or` `\|\|` `??` * | left |
| `? :` | right |

- **Bit operators bind tighter than comparisons**, unlike C: `1 | 2 == 3` → true.
- **They bind looser than `..`:** `1 .. 2 << 1` is `(1 .. 2) << 1`, and raises an error because the left side is a string (D10).
- **`??` and `or` share one level:** `nil ?? false or 3` → 3, and `nil or false ?? 5` → false.
- **`->` takes the longest body it can**, and may follow a tighter operator: in `1 + x -> x` the right operand of `+` is the function.

The parser's priority numbers are renumbered to make room. `BinaryTerm` lists still hold left-associative chains, so long ones compile without recursion.

### D2. What stays valid, and the one form that changes

**Tokens.** No new token can appear in valid 5.1 source outside strings and comments:
- `!`, `?`, `&`, `|` and a single `~` are bytes 5.1 rejects.
- `->`, `<<` and `>>` are pairs of operators that no 5.1 production puts side by side.
- A numeral with an underscore was "malformed number".
- An operator after a variable at the start of a statement was "'=' expected". So `a ~= 3` as a statement can mean exclusive-or assignment, while `~=` in an expression stays "not equal". `!=` never assigns: `a != 3` as a statement → `'=' expected near '!'`.

**Words.** `continue` and `const` are names except at the start of a statement, and only when the next token rules out a 5.1 statement:

| Word | Is a statement when followed by | Otherwise |
| --- | --- | --- |
| `continue` | `end`, `else`, `elseif`, `until`, `;` or the end of the source | a name |
| `const` | a name or `function` | a name |

A 5.1 statement that starts with a name continues with `=`, `,`, `.`, `[`, `:`, `(`, a string or `{`, so the sets don't overlap. Probed as valid:
- `continue = continue + 1`, `continue()`, `const"y"`, `const, y = 1, 2`;
- `goto continue` with `::continue::`, and `{const = 1}`;
- `local const a = 1`, which is two statements, `local const` and `a = 1`.

**The exception is a line directive.** `return` followed by a line `#5` is valid 5.1. It now reads as `return` and a directive.
- In 5.1 the expression is the length of a number, which always raises an error, unless the debug library gave numbers a metatable with `__len`.
- LuaJIT accepted the same exception for the same reason (#1475), and looah follows it.
- `return` followed by `#t` is unaffected.

**Lines of 5.1 code must not move.** Reading a token ahead moves the scanner's line, which PUC-Rio's messages and line information use. A plain lookahead after `const` or `continue` would change them for code that uses the words as names. LuaJIT has this flaw: it accepts `continue` with `()` on the next line, where 5.1 reports ambiguous syntax. looah peeks and restores the line, and keeps 5.1's error there.

### D3. The conditional operator and the colon

`a ? b : c` is `ConditionalExpr`, parsed after a whole binary expression, so it is looser than every binary operator.

- **Middle operand:** parsed with method calls off, since `:` ends it. `true ? o:m() : 1` → `'<name>' expected near '1'`; `true ? (o:m()) : 1` works.
  - The restriction passes through operators. From reading LuaJIT's parser it also passes into a short function's expression body, which was not probed (open question 3).
  - It is lifted inside parentheses, brackets, arguments, constructors and block bodies.
- **Last operand:** parsed with method calls on, even when the whole conditional is itself a middle operand.
  - So `true ? true ? a : b : 3` is rejected (`b : 3` reads as a method call), while `true ? true ? 1 : 2 : 3` → 1.
  - looah follows this. Passing the restriction inward would reject programs LuaJIT accepts, such as an inner `… : o:m() + 1 : 3`.
- **Labels:** `::` stays one token (D-076), so `true ? a::b` → `':' expected near '::'`, and `true ? a : b ::l::` is a conditional followed by a label.
- **Numbers:** `?.` is always one token, so `x ?.5 : 1` is an error and `x ? .5 : 1` works.
- **Results:** exactly one value. `return c ? f() : g()` is not a tail call.

### D4. Safe navigation

`?.` tests the value on its left against nil only: `false?.b` indexes false and raises an error. If it is nil, the rest of the suffix chain is skipped, including keys, arguments and later indexes.

- **The chain ends where the suffixes do.** `a?.b.c.d` is nil when `a` is. `(a?.b).c` raises an error, because parentheses end the chain. `a?.b .. "x"` concatenates nil.
- **Only the marked step is guarded:** with `a = {}`, `a?.b.c` raises an error.
- **Forms:** `a?.k`, `a?.[k]`, `f?.(…)`, `f?."s"`, `f?.{…}`, `o?.:m(…)`, `o:m?.(…)`. The last tests the method after looking it up.
- **Results:** in a declaration, an assignment and a `for … in` list, a chain that ends in a call gives all its results: `local a, b, c = f?.()` → 1, 2, 3, and all nil when `f` is nil. Everywhere else it gives one value, including `return f?.()`, arguments and constructors, where a plain call gives all. `return f?.()` is therefore not a tail call.
- **Statements:** a call statement is skipped. An assignment is skipped with its right-hand side unevaluated: `a?.x = f()` doesn't call `f`.
- **Several targets:** rejected in either position. `a?.b, b = 1, 2` → `syntax error near ','`, and `b, a?.b = 1, 2` → `'=' expected near '?.'`.
- **Function names:** not allowed in `function a?.b()`.

### D5. Compound assignment

`target op= expr` takes one target and one expression, and is a statement.

- **The operator and `=` must touch:** `a + = 3` is rejected. The parser asks the lexer whether the byte after the operator is `=`, so there are no new tokens. LuaJIT then skips a whole token that starts with `=`, so `a +== 1` adds 1; looah does the same.
- **Single evaluation:** the table and key of an indexed target are evaluated once. With tracing functions, `b()[k()] += v()` runs base, key, get, value, set.
- **When the old value is read:** before the right-hand side, except that a local is used in place, exactly as in `a = a + f()`.
  - If `f` sets a local `a` to 10 and returns 1, `a += f()` → 11.
  - The same with a global or upvalue → 2, and with `..=` the old local is used.
  - looah gets each case by generating what the long form generates, minus the second evaluation of table and key.
- **Right-hand side:** a full expression, one value. `a *= 3 + 4` multiplies by 7.
- **Metamethods:** `__index`, `__newindex` and the arithmetic events run as in the long form, with two arguments (`__add` receives no `true`).

### D6. `continue`

It ends its block, as `break` does, and jumps to the innermost loop's next step: the condition of `while` and `repeat`, the step of `for`.

- **It is a forward jump to a hidden label,** so it uses the rules `goto` already has (D-076). It closes captured locals through `JMP`'s A field. In `repeat … until`, jumping past a `local` that the condition can see is `<continue> jumps into the scope of local 'x'`.
- **Pending `continue`s are kept per loop, apart from the function's labels.** A function with labels compiles its breaks more conservatively (D-076), and `continue` must not trigger that. It can't reach a `break` after a later capture: it starts a new iteration, whose locals are new.
- **Outside a loop,** the message is `no loop to continue`, found at the end of the function, so an earlier syntax error wins. Its line is that of the token after `continue`. looah reports undefined labels at the same point.

### D7. `const`

`const` declares locals that the compiler refuses to assign. It leaves nothing in the IR.

- **Assignment** through any form (`=`, `op=`, `function x()`), also from a nested function: `attempt to assign to const variable 'x'`. Fields of a constant table can be assigned.
- **Redeclaration** while the constant is in scope, by a local, constant, parameter or loop variable, also in nested functions: `attempt to re-declare const variable 'x'`. This includes the `self` of a method.
- **5.1's hidden `arg` is exempt.** looah gives each vararg function a local `arg`, as PUC-Rio does; LuaJIT doesn't. `const arg = 1` followed by a vararg function must compile, so the hidden local is not checked. It is another variable, so the function may assign it, where LuaJIT finds the constant.
- **How it is checked:** each active local carries a const flag, which name resolution returns for upvalues too. Redeclaration looks up a count of visible constants by name. Walking the enclosing scopes for every new local instead would let a script make compilation quadratic.

### D8. Short functions

`x -> e`, `|a, b, ...| -> e` and `|| -> do … end` build an ordinary `FunctionNode`.

- **Expression body:** one expression. `|| -> 1, 2` ends at the comma, so it works in argument lists and constructors. A call in that position returns all its results and is a tail call, as after `return`.
- **Block body:** as a function's.
- **Tokens:** `||` is one token. It means "no parameters" where an operand is expected and `or` where an operator is, so `nil || || -> 4` works. `| | -> 7` works too.
- **No statement form:** `x -> x` as a statement is an error; `(x -> x)(1)` is a call.
- **No hidden `arg`:** in `|...| -> arg`, `arg` is a global, as in LuaJIT. No 5.1 code relies on the local here.

### D9. Numbers, empty statements and line directives

**Underscores** are dropped anywhere after a numeral's first digit: `1_000`, `0_x10`, `0x_ff`, `1e+1_0`, `1_.5`.
- The lexer copies the numeral without them only when it saw one, so other numerals are still read in place.
- `LuaNumber.TryParse` is unchanged, so `tonumber("1_0")` stays nil.
- Messages quote the numeral without its underscores (`1_x` → `malformed number near '1x'`).

**Empty statements:** `;` is allowed wherever a statement is, and any number may follow `return`, `break` or `continue`.

**Line directives.** `#`, optional spaces or tabs, decimal digits, an optional double-quoted name, and the end of the line. They are recognised where the lexer meets a line break between tokens, and at the start of the chunk; not in long strings or comments, and not after spaces.
- **Lines:** the next line gets the given number. Everything that reports a line uses it: messages, tracebacks, `debug`, line hooks.
- **Names:** a name that doesn't start with `@`, `=` or a space gets `@`. Escapes work, except `\z` across a line break.
- **A function has one name:** the one in force when its body ends, as in LuaJIT. A directive just before a function's `end` renames all of it.
- **`linedefined` and `lastlinedefined`** are the smallest and largest line in the function, as in LuaJIT.
- **A malformed directive** is `malformed line number directive`. `#` without a digit stays the length operator.
- **The main chunk gets its own flag in `Proto`.** The runtime recognises it today by `LineDefined == 0`, which `# 0` would forge. LuaJIT has that bug: a function defined on line 0 reports `what` as `main`. looah reports `Lua`.

**The first line of a file.** `ChunkFiles.SkipHeader` skips a first line that starts with `#`, as PUC-Rio does. It now keeps the line if it is a well-formed directive.
- LuaJIT rejects a file that starts `# a comment` or `# 2024 My script`. PUC-Rio runs both, so looah keeps skipping them.
- The test is one front-end function. StdLib may use only the runtime's public API (host-ports R9), so it is exposed as `LuaEngine.StartsWithLineDirective`.
- `loadstring("#!…")` stays a syntax error (D-048).

### D10. Bit operators: seven opcodes over one conversion

New opcodes after `VARARG`, numbered 38 to 44: `BAND`, `BOR`, `BXOR`, `SHL`, `SHR`, `SAR` (`R(A) = RK(B) op RK(C)`) and `BNOT` (`R(A) = ~R(B)`). The 6-bit field has room for 64, and 5.1's opcodes keep their numbers.

**Why not call the `bit` functions:**
- A global lookup is wrong: after `bit = nil`, `5 & 4` → 4 on LuaJIT, and a host may not have opened the library.
- A hidden function constant would need the IR to name a runtime object, against pure-core R2.
- A call costs a frame's argument set-up and a .NET delegate, for an operation that is one instruction in every tier.
- The semantics differ, as below.

**One implementation (engine R2):**
- `LuaArithmetic.ToInt32(double)` in the front end holds the conversion `BitLibrary` has today: nearest integer, ties to even, low 32 bits. The compiler folds constants with it, and the interpreter and later tiers call it.
- `BitLibrary` reaches it through a public wrapper, `LuaBits.ToInt32`, and loses its own copy.
- The operations, with shift counts masked to five bits, sit beside the conversion.
- `BitConverter.DoubleToInt64Bits` exists on both targets. A test compares folded and computed results.

**Operands must be numbers:**
- `"3" | 0` → `attempt to perform arithmetic on a string value`, although `bit.bor("3", 0)` → 3 and #1475 says the semantics are the same. looah follows the binary; see open question 2.
- The first operand that is not a number is named: with `a = "x"` and `b = {}`, `a & b` names `a`. `LuaErrors.Arithmetic` skips convertible strings, so this needs its own check.
- Metamethods are not looked up, not even `__band`. The slow path only raises an error, so there is no metamethod frame to resume.

**The interpreter loop changes, so engine R14 applies.** Seven cases in a large `switch` can shift the JIT's layout and register choices for the others.
- `ScriptBenchmarks` runs before and after with a full job.
- If any script slows by more than the ±3% noise D-076 measured, the seven cases become one that calls a non-inlined helper, and both forms are measured. (nbody and strings did, so it is the helper: D-098.)
- A new `bitops.lua` compares the operators with `bit.*` calls.

### D11. Everything else uses existing opcodes

| Construct | IR |
| --- | --- |
| `!` `&&` `\|\|` `!=` | as `not`, `and`, `or`, `~=` |
| `a ? b : c` | condition as in `if`; `b` to register r; `JMP`; `c` to r |
| `a ?? b` | `a` to r; `EQ r nil` and `JMP` past `b` when not nil; `b` to r |
| `?.` in an expression | each guarded value goes to the chain's first register r; `EQ r nil` and `JMP` past the chain, where r holds the result, or still the nil |
| `?.` in a statement | the same tests, jumping to the end of the statement |
| `t[k] op= e` | `GETTABLE` to a temporary, the operation, `SETTABLE` on the same table and key registers |
| `continue` | `JMP`, with A set when it leaves captured locals |
| `const`, `;`, directives, underscores | nothing |
| short function | `CLOSURE` |

- **`EQ` with a nil constant is exact.** Lua 5.1 looks up `__eq` only for two values of the same type, so comparing with nil never runs a script's code.
- **`ExpKind` gains `SafeCall`,** a call whose nil exit follows it. Only the three contexts of D4 widen it to several results. The exits then need a `LOADNIL` for the results after the first, and the call a `JMP` over it.
- **Alternative:** a `TESTNIL` opcode. It would save one constant operand per test, but every tier would carry it. It waits for a benchmark that needs it.
- **New tree nodes:** `ConditionalExpr` and `CompoundAssignStmt`; new `BinaryOp` and `UnaryOp` members; a "safe" flag on suffixes; a hidden label on loops, to which `continue` is a `GotoStmt`. All immutable (pure-core R3).
- **Names in run-time errors:** 5.1's search for what set a register follows forward jumps. After `a ?? b` it must not skip `b`, which is what LuaJIT names, and after a chain with `?.` it names nothing, as LuaJIT does. `LuaErrors.LastSetter` knows both by their test of that register for nil, with nothing after the jump that sets it again. After 5.1's operators something does.

### D12. Limits, and time linear in the source

- **Nesting:** each `?:` and each short function is a level. LuaJIT stops at 197 nested conditionals or parentheses. looah keeps its limit of 198 (D-046) and counts the same constructs.
- **Stack:** new recursive productions go through `EnterLevel` and `CodeGenerator.Enter`, so `StackGuard` covers them on small threads. `LuaErrors.LastSetter` (D11) scans in a loop: the limit on nesting doesn't bound how many jumps it meets, since `a == nil and a == nil and ...` is flat in the source.
- **Registers and jumps:** existing checks apply. looah's jumps reach 131,071 instructions, so it accepts longer chains than LuaJIT (10,922 `?.` links).
- **Jumps are added at the front of their jump lists:** the exits of `?.`, and those of `and` (`&&`), `or` (`||`), `if` and `break`, which PUC-Rio appends too. Appending walks the list. LuaJIT appends the exits of `?.`, and its compile time grows fourfold per doubling: 4,000 links take 17 ms, 8,000 take 64 ms, 16,000 take 285 ms.
- **`continue` jumps** are resolved as `goto`s are, each once.
- **Chunk names:** `LuaProto.Load` shortens the name once per chunk. With directives, functions can have different names, so it keeps the last one: functions with the same name follow each other in the order in which they end. Otherwise a one-megabyte name and many functions would cost their product.

### D13. Line directives and what a host can trust

An untrusted script can use a directive to report any file and line: `# 1 "host/core.lua"` makes its errors and tracebacks read as the host's.

**What is new is small, but real:**
- Scripts can already forge message text with `error("core.lua:1: …", 0)`. They can name chunks they load themselves with `load(source, "=core.lua")`.
- Until now, though, a function in a chunk the host loaded always carried the host's name.
- Names can contain line breaks and control characters, as error messages already can.

**Decision:** honour directives by default, as LuaJIT does, and keep the host's name beside the script's:
- `LuaFunction.ChunkName` and `LuaCallLevel.ChunkName` return the name the chunk was loaded with. `Source`, `ShortSource`, messages and tracebacks show the directive's.
- `LuaLoadResult.Rejected.ChunkName` already returns the host's name, and stays so.
- `docs/embedding.md` says: attribute scripts by `ChunkName`, treat messages and tracebacks as text the script controls, and escape control characters before logging.
- The name is kept once, in the runtime's `LuaChunk`; `Proto` has only the one the source gives.

**Alternatives:**
- *Ignore names in directives unless the host opts in.* Safer for hosts that parse messages, but it differs from LuaJIT by default, breaks preprocessors, and doesn't make messages trustworthy.
- *Ignore directives in host-loaded chunks only.* These are the chunks preprocessors produce.

**Tools need the real position.** `LuaDiagnostic` keeps the directive's line for its message and adds the physical line, which the lexer counts anyway. M4's generator places errors in the source file with it. A code-generation limit has no token and reports no physical line once a chunk has directives.

### D14. Tests this touches

- **Syntax-error corpus:** compiling all 100 scripts on the pinned LuaJIT shows only `unexpected-tilde.lua` is affected. It moves to a recorded `luajit/syntax/` script. `x = $1` replaces it, recorded from PUC-Rio, so an unknown byte is still covered. Errors in the new syntax get `.luajit` entries. (`nested-long-string.lua` and `nested-long-comment.lua` also compile on LuaJIT; that is a 5.1 rule looah keeps.)
- **Official suite:** the pinned LuaJIT compiles every file but `main.lua`, whose first line is a `#` comment. `errors.lua` lines 39 to 41 assert that `;`, `a=1;;` and `return;;` fail, and become `luajit` skips. Whichever of the two changes lands second adds them.
- **Listings:** the 13 `luac` listings must not change. That is the check that 5.1 code compiles as before.
- **Fuzzing:** the new tokens join `Fragments`, and new-syntax scripts join the seeds, because the listings hold none. `IrVerifier` learns the opcodes.
- **Both builds:** corpus, fuzz and folding tests run on `netstandard2.0` and `net10.0`.

### D15. Failures, allocation and AOT

- **Diagnostics:** new `LuaDiagnosticKind` members for continue outside a loop, continue into a scope, assignment to a constant, redeclaration of a constant, and a malformed directive. Their text is LuaJIT's.
- **Lua errors:** the bit operators' operand error only.
- **Host misuse:** none new.
- **Allocation:** none on any new path at run time, by test. Short functions allocate a closure as any function does.
- **AOT:** no reflection or dynamic code.

## Risks / Trade-offs

- [The new cases slow the interpreter loop] → D10's measurement and fallback.
- [The backport is five months old and still being fixed] → The pin holds behaviour still, and every rule has a recorded script. Moving the pin is its own change, and re-recording shows each difference.
- [Surprising rules users may report as looah bugs: numeric strings refused by `|`, one result from `return f?.()`, nested conditionals needing parentheses] → `docs/embedding.md` lists them as LuaJIT's.
- [Variable names in run-time errors after `?:` and `??`. LuaJIT names the variable written last, which may not be the one the value came from] → A recorded script covers the cases, and looah names the same (D11).
- [A chunk with directives has lines that go backwards] → Line hooks and `activelines` already handle any order. A recorded script covers it.

## Open Questions

All are settled, or have a default that the tasks follow. D-098 in the decision log has the answers.

1. **Directive names in chunks the host loads: settled.** The owner confirmed on 2026-12-23 that looah matches LuaJIT, so D13 stands: directives are honoured by default, and `ChunkName` keeps the host's name.
2. **Numeric strings and the bit operators.** LuaJIT's documentation and binary disagree (D10). Is it a bug? Ask upstream. looah follows the pinned binary until it moves.
3. **Cases not probed: settled by recording** (`luajit/syntax/forms.lua`).
   - `a ? || -> o:m() : c` is rejected: the restriction passes into a short function's expression body. `|| -> n += 1` is rejected near `=`: a body is an expression.
   - The largest line a directive accepts is 2147483379, and line 2147483392 is `chunk has too many lines`.
   - `goto` past a `const` is a jump into a local's scope. `const` with `(3)` on the next line keeps 5.1's ambiguous-syntax error (D2); LuaJIT accepts it.
   - Not checked: that D2's exception runs without an error on PUC-Rio 5.1 once numbers have a `__len`.
