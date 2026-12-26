# lua-syntax Specification

## Purpose

Defines the Lua source text looah accepts and how its literals, names, operators and statements are read, so that scripts written for Lua 5.1 compile unchanged.

## Requirements

### Requirement: The complete Lua 5.1 grammar is accepted
The system SHALL accept every chunk that the grammar in the Lua 5.1 manual (§2 and §8) allows, including variable arguments, method definitions and calls, and generic `for`.

#### Scenario: Every statement and expression form
- **WHEN** a chunk uses each production of manual §8 at least once
- **THEN** it compiles without a diagnostic

#### Scenario: Variable arguments
- **WHEN** the chunk `local a, b = ... return select('#', ...), {...}` is compiled
- **THEN** it compiles, because a chunk is itself a vararg function (§2.4.1)

#### Scenario: Statement after return
- **WHEN** the chunk `return 1 x=2` is compiled
- **THEN** it is rejected, because `return` must end a block (§2.4.4)

### Requirement: Source and string literals are bytes
The system SHALL treat source as a sequence of bytes and SHALL preserve every byte inside a string literal exactly, whatever its encoding. As in LuaJIT 2.1, the bytes 128–255 SHALL be accepted in names.

#### Scenario: Non-ASCII text in a literal
- **WHEN** a literal contains `é` encoded in UTF-8
- **THEN** the string constant has the two bytes C3 A9

#### Scenario: Invalid UTF-8 in a literal
- **WHEN** a literal contains the single byte FF
- **THEN** the string constant has the single byte FF

#### Scenario: Non-ASCII byte in a name
- **WHEN** the chunk `local café = 1 return café` is compiled with the source in UTF-8
- **THEN** it compiles, and the local's name has the bytes of `café`

### Requirement: String escapes follow Lua 5.1
The system SHALL support the escapes of manual §2.1 in quoted strings, treat an unknown escaped character as itself, and normalise line endings inside strings to one newline. As in LuaJIT 2.1, it SHALL also support `\xXX`, `\z` and `\u{XXX}`, and reject their malformed forms with LuaJIT's messages.

#### Scenario: Decimal and unknown escapes
- **WHEN** the literal `'a\65\0\q'` is read
- **THEN** it has the bytes `a`, `A`, 0 and `q`

#### Scenario: Long string
- **WHEN** a long string `[==[` … `]==]` starts with a line break
- **THEN** the first line break is dropped, no escape is interpreted, and CR LF, LF CR and CR each become one newline

#### Scenario: Hexadecimal escape
- **WHEN** the literal `"\x41\x7a"` is read
- **THEN** it has the bytes `A` and `z`

#### Scenario: Skipping white space
- **WHEN** a literal is `"a\z`, a newline, spaces, and `b"`
- **THEN** it has the bytes `a` and `b`

#### Scenario: Unicode escape
- **WHEN** the literal `"\u{48}\u{20AC}"` is read
- **THEN** it has the bytes 48, E2, 82 and AC

#### Scenario: Malformed hexadecimal escape
- **WHEN** the literal `"\x4"` followed by a quote is read
- **THEN** the chunk is rejected with the message LuaJIT 2.1 gives

### Requirement: Number literals are read exactly
The system SHALL read decimal and hexadecimal number literals as the nearest double, with the same result on every platform and in every host that runs the front end. As in LuaJIT 2.1, hexadecimal literals SHALL accept a fraction and a binary exponent with an optional sign, and underscores after a literal's first digit SHALL be ignored. Conversion of strings to numbers SHALL NOT accept underscores.

#### Scenario: Correct rounding
- **WHEN** the literals `0.1`, `2.2250738585072011e-308`, `9007199254740993` and a 700-digit decimal are read
- **THEN** each equals the IEEE 754 round-to-nearest-even result

#### Scenario: Hexadecimal
- **WHEN** the literals `0xff` and `0xffffffffffffffffff` are read
- **THEN** they are 255 and the nearest double to the full value, without wrapping

#### Scenario: Same result in both builds
- **WHEN** the number corpus is read by the .NET Standard and the .NET 10 builds of the front end
- **THEN** every result is bit-identical

#### Scenario: Hexadecimal floating point
- **WHEN** the literals `0x1.8p-3`, `0x.8` and `0x1P2` are read
- **THEN** they are 0.1875, 0.5 and 4

#### Scenario: Underscores
- **WHEN** the literals `1_000`, `0x_ff`, `0b1_0`, `1_.5` and `1e+1_0` are read, and `tonumber("1_000")` is called
- **THEN** the literals are 1000, 255, 2, 1.5 and 1e10, and `tonumber` returns nil

### Requirement: Operator precedence and evaluation order match the reference
The system SHALL apply the precedence and associativity of manual §2.5.6, and SHALL evaluate operands, arguments and multiple assignments in PUC-Rio 5.1.5's order.

#### Scenario: Associativity
- **WHEN** `2^3^2`, `-2^2` and `1 .. 2 .. 3` are compiled
- **THEN** they mean `2^(3^2)`, `-(2^2)` and `1 .. (2 .. 3)`

#### Scenario: Multiple assignment
- **WHEN** `i, t[i] = i+1, 20` is compiled
- **THEN** `t[i]` uses the value `i` had before the assignment (§2.4.3)

### Requirement: Compilation is deterministic and free of side effects
The system SHALL produce the same output for the same source and chunk name, independent of culture, time, earlier compilations and concurrent ones.

#### Scenario: Different culture
- **WHEN** `x = 1.5` is compiled under a culture that uses a decimal comma
- **THEN** the result is identical to the one under the invariant culture

#### Scenario: Concurrent compilation
- **WHEN** many threads compile the same chunks at once
- **THEN** every result equals the single-threaded one

### Requirement: goto and labels are accepted
The system SHALL accept `goto name` and `::name::` statements with Lua 5.2's visibility rules, as LuaJIT 2.1 does by default, and SHALL keep `goto` an ordinary name wherever it does not start a `goto` statement.

#### Scenario: Continue idiom
- **WHEN** a loop body ends with `::continue::` and skips odd numbers with `goto continue`
- **THEN** it compiles and runs, with the same output as LuaJIT 2.1

#### Scenario: goto as a name
- **WHEN** the chunk `local goto = 1 return goto` is compiled
- **THEN** it compiles and returns 1

#### Scenario: Jump into a local's scope
- **WHEN** a `goto` jumps forward past a `local` declaration to a label that is not at the end of the block
- **THEN** the chunk is rejected with LuaJIT 2.1's message naming the local

#### Scenario: Closing captured locals
- **WHEN** a loop creates a closure over a local and leaves the block with `goto`, on each iteration
- **THEN** every closure sees its own iteration's value, as in LuaJIT 2.1

### Requirement: Lua 5.1 programs keep their meaning
The system SHALL compile every valid Lua 5.1 chunk to the same code and line information with the LuaJIT 3.0 syntax as without it. The one exception SHALL be a line that starts with `#` and a decimal number between two tokens, which is a line number directive.

#### Scenario: Unchanged code
- **WHEN** the 13 scripts of the listing corpus are compiled
- **THEN** each listing still equals `luac5.1`'s

#### Scenario: continue and const as names
- **WHEN** the chunk `local continue, const = 1, 2 continue = continue + const return continue` is compiled and run
- **THEN** it returns 3

#### Scenario: A label named continue
- **WHEN** a loop skips an iteration with `goto continue` and ends with `::continue::`
- **THEN** it runs as before

#### Scenario: Length operator at the start of a line
- **WHEN** a chunk is `local t = {1, 2} return`, a line break, and `#t`
- **THEN** it returns 2

### Requirement: LuaJIT 3.0 operators have LuaJIT's precedence
The system SHALL accept the operators `!`, `&&`, `||`, `!=`, `~`, `&`, `|`, `<<`, `>>`, `~>>`, `??` and `?:` with the precedence and associativity of LuaJIT 2.1. Unary `~` and `!` SHALL bind as `not` does. Below `..`, from tightest, SHALL come the shifts, `&`, `~`, `|`, the comparisons, `and` with `&&`, `or` with `||` and `??`, and last `?:`, which is right-associative.

#### Scenario: Bit operators against each other and comparisons
- **WHEN** a script evaluates `1 << 2 + 1`, `6 & 1 << 1`, `5 | 3 ~ 1`, `1 | 2 == 3` and `~2 ^ 2`
- **THEN** the results are 8, 2, 7, true and -5

#### Scenario: Coalescing shares a level with or
- **WHEN** a script evaluates `nil ?? false or 3` and `nil or false ?? 5`
- **THEN** the results are 3 and false

#### Scenario: Customary spellings
- **WHEN** a script evaluates `!nil`, `1 && 2`, `nil || 3` and `1 != 2`
- **THEN** the results are true, 2, 3 and true

### Requirement: The conditional operator chooses one value
The system SHALL evaluate `a ? b : c` to `b` when `a` is neither nil nor false and to `c` otherwise, evaluating only the chosen operand and giving exactly one value. A method call SHALL be allowed in the middle operand only inside brackets of some kind or a function's block, as in LuaJIT 2.1.

#### Scenario: False in the middle
- **WHEN** a script evaluates `true ? false : 42`
- **THEN** the result is false

#### Scenario: One value
- **WHEN** `f` returns 1 and 2, and a script evaluates `select("#", false ? 1 : f())`
- **THEN** the result is 1

#### Scenario: Method call in the middle
- **WHEN** the chunks `return true ? o:m() : 1` and `return true ? (o:m()) : 1` are compiled
- **THEN** the first is rejected with LuaJIT 2.1's message and the second compiles

#### Scenario: Label after a conditional
- **WHEN** the chunk `local a, b = 1, 2 local c = true ? a : b ::l:: return c` is compiled and run
- **THEN** it returns 1

### Requirement: Nil coalescing tests for nil only
The system SHALL evaluate `a ?? b` to `a` when it is not nil and to `b` otherwise, evaluating `a` once and `b` only when needed.

#### Scenario: False is kept
- **WHEN** a script evaluates `false ?? 1` and `nil ?? nil ?? 3`
- **THEN** the results are false and 3

### Requirement: Safe navigation skips the rest of the chain
The system SHALL accept `?.` before a field name, `[`, a call's arguments or `:`, and after a method name. When the value on its left is nil, the system SHALL skip the remaining suffixes without evaluating their keys and arguments, and the chain SHALL be nil. The chain SHALL end at a closing parenthesis.

#### Scenario: Nothing after the nil is evaluated
- **WHEN** `a` is nil and a script evaluates `a?.b.c`, `a?.[f()]`, `a?.:m(f())` and `a?.(f())`
- **THEN** each is nil and `f` is not called

#### Scenario: Parentheses end the chain
- **WHEN** `a` is nil and a script evaluates `(a?.b).c`
- **THEN** it raises `attempt to index a nil value`

#### Scenario: Only nil is tested
- **WHEN** `a` is false and a script evaluates `a?.b`
- **THEN** it raises an error for indexing a boolean

#### Scenario: Results of a safe call
- **WHEN** `f` returns 1, 2 and 3, and a script runs `local a, b, c = f?.()` and `select("#", f?.())`
- **THEN** `a`, `b` and `c` are 1, 2 and 3, and `select` returns 1

#### Scenario: Assignment
- **WHEN** `a` is nil and a script runs `a?.x = f()` and `a?.x += f()`
- **THEN** both do nothing and `f` is not called

#### Scenario: Several targets
- **WHEN** the chunks `a?.b, c = 1, 2` and `c, a?.b = 1, 2` are compiled
- **THEN** both are rejected with LuaJIT 2.1's messages

### Requirement: Compound assignment evaluates its target once
The system SHALL accept `target op= expression` for `+`, `-`, `*`, `/`, `%`, `&`, `|`, `~`, `<<`, `>>`, `~>>` and `..`, with one target and no space inside the operator. It SHALL evaluate an indexed target's table and key once, and otherwise behave as `target = target op (expression)`.

#### Scenario: Order of evaluation
- **WHEN** a script runs `b()[k()] += v()` with functions and metamethods that record their calls
- **THEN** the order is `b`, `k`, `__index`, `v`, `__newindex`

#### Scenario: Not equal and exclusive or
- **WHEN** a script runs `local a = 5 a ~= 3` and then evaluates `a ~= 3`
- **THEN** `a` is 6 and the expression is true

#### Scenario: Rejected forms
- **WHEN** the chunks `a + = 1`, `a ^= 1`, `a != 1`, `a ??= 1` and `a, b += 1, 2` are compiled
- **THEN** each is rejected with LuaJIT 2.1's message

### Requirement: continue starts the next iteration
The system SHALL accept `continue` as the last statement of a block inside a loop, and continue with the condition of the innermost `while` or `repeat`, or the next step of the innermost `for`. It SHALL be a statement only when followed by the end of a block or `;`.

#### Scenario: Skipping
- **WHEN** a script runs `local s = 0 for i = 1, 5 do if i % 2 == 0 then continue end s += i end return s`
- **THEN** it returns 9

#### Scenario: Captured locals
- **WHEN** each iteration creates a closure over a local of the loop body, and one iteration ends with `continue`
- **THEN** every closure keeps its own iteration's variable

#### Scenario: Into the scope of a local
- **WHEN** a `repeat` body has a `continue` before `local x`
- **THEN** the chunk is rejected with `<continue> jumps into the scope of local 'x'`

#### Scenario: Outside a loop
- **WHEN** the chunk `do continue end` is compiled
- **THEN** it is rejected with `no loop to continue`

### Requirement: const declares locals that cannot change
The system SHALL accept `const` in place of `local` when a name or `function` follows. It SHALL reject any assignment to such a variable, and any declaration of the same name while it is in scope, including parameters, loop variables and declarations in nested functions.

#### Scenario: Assignment
- **WHEN** the chunks `const x = 1 x = 2`, `const x = 1 x += 1` and `const x = 1 local function f() x = 2 end` are compiled
- **THEN** each is rejected with `attempt to assign to const variable 'x'`

#### Scenario: Redeclaration
- **WHEN** the chunks `const x = 1 local x = 2` and `const x = 1 local function f(x) end` are compiled
- **THEN** each is rejected with `attempt to re-declare const variable 'x'`

#### Scenario: Table contents
- **WHEN** a script runs `const t = {} t.x = 1 t.x += 1 return t.x`
- **THEN** it returns 2

#### Scenario: The compatibility arg
- **WHEN** the chunk `const arg = 1 local function f(...) end` is compiled
- **THEN** it compiles

### Requirement: Short functions are function expressions
The system SHALL accept `name -> body` and `|parameters| -> body` wherever a function expression is allowed, with `||` for no parameters. A body is one expression, whose results are returned, or `do … end`.

#### Scenario: Forms
- **WHEN** a script evaluates `(x -> x + 1)(2)`, `(|a, b| -> a * b)(3, 4)` and `(|| -> do return 7 end)()`
- **THEN** the results are 3, 12 and 7

#### Scenario: In an argument list
- **WHEN** a script evaluates `select("#", x -> x, 1)`
- **THEN** the result is 2, because the body ends at the comma

#### Scenario: Results of a call
- **WHEN** `g` returns 1 and 2, and a script evaluates `select("#", (|| -> g())())`
- **THEN** the result is 2

### Requirement: Empty statements are allowed anywhere
The system SHALL accept any number of semicolons before, between and after statements.

#### Scenario: Semicolons
- **WHEN** the chunks `;;local a = 1;;; ;return a;;` and `;` are compiled
- **THEN** both compile

### Requirement: Line number directives renumber the source
The system SHALL treat a line of `#`, a decimal line number and an optional double-quoted name, starting in the first column, as a line number directive: the next line gets that number, and the name, if given, becomes the chunk name shown in messages. A file whose first line starts with `#` and is not a well-formed directive SHALL load as in PUC-Rio 5.1.5, with that line skipped.

#### Scenario: Number and name
- **WHEN** a chunk is `# 100 "foo.lua"` followed by a line `error("x")`, and is run
- **THEN** the error is `foo.lua:100: x`

#### Scenario: Inside a long string
- **WHEN** a long string contains the line `# 5 "x"`
- **THEN** the string keeps it, and later lines are not renumbered

#### Scenario: Malformed
- **WHEN** the chunk `# 5 foo` is compiled
- **THEN** it is rejected with `malformed line number directive near 'f'`

#### Scenario: Comment on a file's first line
- **WHEN** a file starts with the line `# 2024 My script` and is loaded
- **THEN** the line is skipped and the rest runs, with its own line numbers
