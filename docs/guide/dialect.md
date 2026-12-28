# The dialect: Lua 5.1 with LuaJIT 2.1's extensions

Scripts are Lua 5.1, plus the extensions LuaJIT 2.1 enables by default. Without the FFI or `jit.*`, a script that runs
on LuaJIT gives the same output here.

- **Syntax:**
  - `goto` and `::labels::`, with Lua 5.2's scoping rules. `goto` is still an ordinary name where a statement can't
    start with it.
  - `\x41`, `\z` and `\u{20AC}` escapes.
  - Hexadecimal fractions and binary exponents (`0x1.8p-3`), and binary numerals (`0b101`, also in `tonumber`).
  - Bytes 128–255 in names (`local café = 1`).
  - A byte-order mark at the start of a chunk is skipped.
- **LuaJIT 3's syntax,** which LuaJIT 2.1 has too:
  - `c ? a : b`, `a ?? b` (`b` if `a` is nil), and `a?.b`, which is nil if `a` is. After a nil the rest of the chain
    is skipped: `t?.a.b[f()]` doesn't call `f`. Also `t?.[k]`, `f?.(x)`, `o?.:m(x)` and `o:m?.(x)`.
  - `x += 1`, and the same with `-` `*` `/` `%` `..` `&` `|` `~` `<<` `>>` `~>>`.
  - `continue`, and `const x = 1`, which can't be assigned or declared again in its scope. Both words are still names.
  - `x -> x * 2`, `|a, b| -> a + b`, and `|...| -> do … end`.
  - `&` `|` `~` `<<` `>>` `~>>` on 32-bit integers, as in the `bit` library.
  - `!`, `&&`, `||` and `!=` for `not`, `and`, `or` and `~=`.
  - `1_000_000`, semicolons anywhere, and line directives (`# 12 "file.lua"`) for tools that generate Lua.
- **What may surprise in it.** These are LuaJIT's rules:
  - The bit operators refuse a string, even `"3"`, and call no metamethods. `bit.bor("3", 0)` still works.
  - `0xffffffff & -1` is -1: results are signed.
  - `return f?.()` returns one value, and so does `f?.()` as an argument. `local a, b = f?.()` gets both.
  - In `c ? a : b`, a method call as `a` needs parentheses, because of its colon: `c ? (o:m()) : b`. So does another
    `? :` in that place.
  - `a != b` compares and `a ~= b` as a statement assigns: it is exclusive or.
- **Libraries:**
  - `bit`, and `table.new`/`table.clear` through `require`.
  - `load`, `loadstring` and `loadfile` take a mode and an environment.
  - `xpcall` passes extra arguments, and `assert` raises any error value.
  - `string.rep` takes a separator. `format` gains `%a`, a `%q` that reads back, and `%s` of any value. Patterns gain
    `%g`.
  - `math.log` takes a base, and there are `table.move` and `coroutine.isyieldable`.
  - io's `*L` and formats without `*`, `os.exit(true)`, and `package.searchpath`.
  - `debug.upvalueid`, `upvaluejoin`, getinfo's `u` fields, and vararg locals.
- **What changes for 5.1 code:**
  - `"\x41"` is `A`.
  - `%q` escapes control characters as LuaJIT does.
  - `load` accepts a string.
  - `assert(false, nil)` raises nil.
  - A file's `lines` returns one nil at the end of the file.
  - A line that starts with `#` and a number is a line directive. 5.1 reads it as the length of a number, an error.
- **Left out:**
  - The FFI and `jit.*`: they need native code.
  - Loading LuaJIT bytecode: precompiled code is refused.
  - `upvalueid` on .NET functions, which have no upvalues.
  - Where LuaJIT differs from 5.1 in ways its extensions page doesn't list (most argument-error wording,
    `tonumber("inf")`, unknown escapes such as `\q`), looah keeps PUC-Rio 5.1.5's behaviour.

```csharp
var log = new MemoryStream();
var engine = new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(log) });
engine.Open(LuaLibraries.Safe);
var chunk = (LuaLoadResult.Loaded)engine.Load("""
    const items = { { name = "sword" }, {}, { name = "shield" } }
    for i, item in ipairs(items) do
      if !item.name then continue end
      print(i, item.name, #item.name > 5 ? "long" : "short", item.owner?.name ?? "nobody", 0b110 & i)
    end
    """, "=sample");
engine.Call(chunk.Function);
Console.Write(Encoding.UTF8.GetString(log.ToArray())); // 1 sword short nobody 0, then 3 shield long nobody 2
```
