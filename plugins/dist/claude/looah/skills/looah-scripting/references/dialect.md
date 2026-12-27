# The dialect in full

Lua 5.1, what LuaJIT 2.1 adds to it by default, and LuaJIT 3's syntax. Not there: the FFI, `jit.*`, C modules and bytecode.

## Syntax beyond 5.1

| Syntax | Notes |
| --- | --- |
| `goto name`, `::name::` | Lua 5.2's scoping rules |
| `"\x41"`, `"\z"`, `"\u{20AC}"` | In 5.1 `\x41` was `x41` |
| `0x1.8p-3`, `0b101`, `1_000_000` | |
| `c ? a : b` | A method call or another `? :` as `a` needs parentheses |
| `a ?? b` | `b` only if `a` is nil, and not if it is false |
| `a?.b`, `t?.[k]`, `f?.(x)`, `o?.:m(x)`, `o:m?.(x)` | nil if the left side is, and the rest of the chain is skipped |
| `x += 1` | Also `-` `*` `/` `%` `..` `&` `\|` `~` `<<` `>>` `~>>`. A statement, not an expression |
| `continue`, `const x = 1` | Both words are still names elsewhere |
| `x -> x * 2`, `\|a, b\| -> a + b`, `\|...\| -> do … end` | Short functions |
| `&` `\|` `~` `<<` `>>` `~>>` | On 32-bit integers, with a signed result |
| `!` `&&` `\|\|` `!=` | The same as `not` `and` `or` `~=` |

## What surprises

```lua
print(0xffffffff & -1)                       --> -1
print((pcall(load("return '3' | 0"))))         --> false
                                             -- bit operators refuse strings, but the functions take them
print(bit.bor("3", 0))                       --> 3
local a = 6
a ~= 3                                       -- as a statement: exclusive or, and then assign
print(a, a != 5, a ~= 5)                     --> 5	false	false
local none
print(select("#", none?.()))                 --> 1
print(false ?? "default", false || "default")  --> false	default
```

`f?.()` as an argument, or after `return`, gives one value.

## Library beyond 5.1

- **Basic:** `load` takes a string, a mode and an environment. `xpcall(f, handler, ...)` passes arguments. `assert` raises any value.
- **`string`:** `rep(s, n, separator)`. `format` has `%a`, `%q` that reads back, and `%s` of any value. Patterns have `%g`.
- **`table`:** `move`. `require("table.new")` and `require("table.clear")`, if the host opened `require`.
- **`math`:** `log(x, base)`.
- **`coroutine`:** `isyieldable`. A coroutine can yield inside `pcall`, metamethods and iterators.
- **`bit`:** `band`, `bor`, `bxor`, `bnot`, `lshift`, `rshift`, `arshift`, `rol`, `ror`, `bswap`, `tobit`, `tohex`.
- **`io`, `os`, `package`, if opened:** formats without `*` (`f:read("l")`), `*L`, `os.exit(true)`, `package.searchpath`.

```lua
print(xpcall(function(a, b) return a + b end, print, 2, 3))  --> true	5
print(("ab"):rep(3, "-"), math.log(8, 2), bit.tohex(255))    --> ab-ab-ab	3	000000ff
print(table.concat(table.move({ 1, 2, 3 }, 2, 3, 1), ","))   --> 2,3,3
print(load("return x", "=chunk", "t", { x = 5 })())          --> 5
```

`math.random` gives LuaJIT's sequence, from seed 0 unless the host or the script seeds it: the same numbers in each run.
