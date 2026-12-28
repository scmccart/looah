---
name: looah-scripting
description: 'Invoke when writing, editing, reviewing or debugging Lua that runs on looah, the Lua 5.1 engine for .NET: mods, game scripts, configuration files, or .lua files in a project that references the Looah package. Covers the dialect (Lua 5.1 with LuaJIT''s extensions and LuaJIT 3''s syntax, and what is missing from Lua 5.2 to 5.4), which libraries a host may have left out, how .NET objects, collections, enums and events look from Lua, wait() in jobs, and the errors a script can meet. Skip for C# host code (looah-embedding) and for limiting untrusted scripts (looah-sandboxing).'
---

# Writing Lua for looah

looah runs **Lua 5.1 with LuaJIT 2.1's extensions**, inside a .NET program. Two things go wrong most often: using Lua 5.3 or 5.4 features that
aren't there, and expecting libraries that the host didn't open.

## The dialect

Everything in Lua 5.1 works. These habits from newer versions don't:

| Lua 5.2 to 5.4 | Here |
| --- | --- |
| `a // b` | `math.floor(a / b)` |
| Integers and `1 << 40` | All numbers are doubles. Bit operators and `bit.*` work on signed 32-bit integers |
| `table.unpack(t)`, `table.pack(...)` | `unpack(t)`, `{ n = select("#", ...), ... }` |
| `_ENV` | `setfenv`, if the host opened it, or `load(text, name, "t", env)` |
| `utf8.*`, `string.pack` | Not there. Strings are bytes; `"\u{20AC}"` works |
| `<const>`, `<close>` | `const x = 1`; nothing for `<close>` |
| `__len`, `__pairs`, `__gc` on tables | Not called for tables, as in 5.1 |
| `math.type`, `math.tointeger` | `x % 1 == 0` |

And these work here, though not in plain 5.1:

```lua
const limit = 3                              -- can't be assigned again
local total, seen = 0, {}
for i, name in ipairs({ "ada", "", "bob", "cy" }) do
  if name == "" then continue end
  total += #name                             -- also -= *= /= %= ..=
  seen[#seen + 1] = #name > 2 ? name : name .. "?"
  if #seen == limit then break end
end
print(total, table.concat(seen, " "))        --> 8	ada bob cy?

local config = { window = { width = 800 } }
print(config.window?.width, config.audio?.volume, config.audio?.volume ?? 5)  --> 800	nil	5
local double = x -> x * 2
print(double(21), 0b101, 1_000, 6 & 3)       --> 42	5	1000	2
goto done
print("skipped")
::done::
```

If the same file must also run on plain Lua 5.1, use none of these. `references/dialect.md` has the full list, with the rules that surprise.

## What the host opened

**Assume only the safe libraries:** the basic functions, `string`, `table`, `math`, `coroutine` and `bit`. The host opens `io`, `os`, `require`,
`debug` and `getfenv` one by one, and usually leaves some out. Look at the host's code (`engine.Open(...)`) or its modding documentation before
you use them. If a script must work either way, test for them:

```lua
local clock = os and os.clock
print(clock and "timed" or "no clock")       --> no clock
```

- **`print` goes where the host sends it,** often a log, and nowhere if it set no output.
- **`require("a.b")` finds `a/b.lua` or `a/b/init.lua`** in the host's module source. C modules and `package.loadlib` never work.
- **Paths are relative to a root the host chose.** Absolute paths, `..` out of the root and Windows device names give
  `nil`, `"<path>: path not allowed"` and 13.
- **No precompiled code:** `string.dump` isn't there and `load` refuses bytecode.

## .NET objects

What the host gives a script usually looks like this. Names are `snake_case` unless the host chose otherwise.

```lua syntax
player.health = 5                      -- a property, if it can be set
player:heal(3)                         -- a method: with a colon
local ok, price = shop:try_get_price("rope")   -- C#'s out parameter is a second result
local spell = Spell.new(Element.fire, 2)       -- a class object: a dot, for constructors and static members
local item = caster:get(Spell)         -- a generic method takes the type first

local function on_damaged(amount) print("ouch", amount) end
boss:add_damaged(on_damaged)           -- an event
boss:remove_damaged(on_damaged)        -- the same function takes it off

for i, note in camp.notes:iter() do print(i, note) end   -- a .NET list or dictionary: not ipairs or pairs
camp.notes:insert("rained")            -- and not table.insert
local first, count = camp.notes[1], #camp.notes
```

- **A misspelt member reads as nil,** and only assigning to one is an error. `attempt to call method 'heel' (a nil value)` means a wrong
  name, or a member that the host didn't mark.
- **A method called with a dot fails,** as in `player.heal(3)`: the object is missing. Use the colon.
- **Conversions are strict.** `"10"` isn't a number to a .NET method, nor `1.5` an `int`.
- **A list property may be a copy.** If `player.items[1] = x` has no effect, change the table and assign it back:
  `local items = player.items; items[1] = x; player.items = items`.
- **.NET exceptions are Lua errors,** and `pcall` catches them. The error value is then a userdata without a readable text, so check
  `type(message) == "string"` before using it as one.

## Scripts that wait

If the host uses looah's scheduler, a script can sleep, and can call .NET methods that take time. Both look like ordinary calls:

```lua syntax
local enemies = world.load_level("forest")   -- goes on once it is loaded
wait(2)                                      -- two seconds of game time
boss:taunt()
```

This works only in a job, which the host starts. Elsewhere, also in a coroutine that the script made itself, it is the error "can only wait in a
scheduled coroutine". Nor can a script wait in a callback, in `table.sort`'s comparison function or in `string.gsub`'s. For the host's own update loop use `coroutine.yield`, and only as the
host documents it.

## Errors and limits

```lua
local ok, message = pcall(function()
  local target
  return target.health
end)
print(ok, message:match("attempt.*"))        --> false	attempt to index local 'target' (a nil value)
print(select(2, pcall(error, { code = 7 })).code)   --> 7
```

| Message | Meaning |
| --- | --- |
| `not enough memory` | The script keeps more than the host allows. Drop references. Garbage doesn't count |
| `stack overflow` | Recursion without an end, or too deep |
| `string length overflow`, `pattern too complex` | One library call would do too much. Work in smaller pieces, and avoid patterns such as `.-.-.-x` |
| `attempt to yield across a .NET call boundary` | A yield inside a callback that .NET waits for |
| The script stops without an error it could catch | The host's time limit or instruction budget ended it. Do less per call, or spread the work over frames |

Don't wrap a main loop in `pcall` and ignore the result: the error message is the only sign of what is wrong.

## Fast scripts

- **Make locals of what a loop uses:** `local floor = math.floor`. Globals and fields are lookups.
- **Reuse tables between frames** (`table.clear` from `require("table.clear")`, if `require` is there) and don't make closures in a loop.
- **Join many strings with `table.concat`,** not `..` in a loop.
- **Give objects all their fields at once,** in one constructor and one order.
- **Keep hot loops in functions of their own,** below about 50 lines. Longer functions may not be compiled.

## More depth

- The dialect: https://github.com/scmccart/looah/blob/main/docs/guide/dialect.md
- The standard library: https://github.com/scmccart/looah/blob/main/docs/guide/standard-library.md
- Lua 5.1's manual: https://www.lua.org/manual/5.1/
