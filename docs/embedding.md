# Embedding looah

A short guide for hosts: creating an engine, running scripts, exposing .NET functions and handling errors. Every
C# sample here is compiled and run by `EmbeddingSampleTests` in `tests/Looah.StdLib.Tests`, so they stay current.

A new engine is empty: no globals, no standard library, and nothing that reaches outside it. The host opens the
libraries a script should have. Loading precompiled code is always refused. `io` and `os` are off unless the host
opens them, each over a port it supplies (see [Give scripts files, a clock or the process](#give-scripts-files-a-clock-or-the-process)).

## Open the standard library

All of Lua 5.1's standard library is here, but for what needs native code or precompiled chunks, and `debug.debug`. It
comes in parts, so a host opens only what its scripts should have.

`LuaLibraries.Safe` is every library that reaches nothing outside the engine:

- **`LuaLibraries.Base`:** the basic functions of §5.1, such as `print`, `pcall`, `pairs` and `tostring`, without
  `loadfile` and `dofile`.
- **`LuaLibraries.Coroutine`:** the `coroutine` table.
- **`LuaLibraries.String`:** the `string` table, and the string metatable that makes `s:upper()` work.
- **`LuaLibraries.Table`:** the `table` table, with 5.1's `foreach`, `foreachi`, `getn` and `setn`.
- **`LuaLibraries.Math`:** the `math` table, whose `random` draws from the engine's own generator (see below).
- **`LuaLibraries.Bit`:** LuaJIT's `bit` table, operations on signed 32-bit integers.

The rest are opened one by one:

| Library | What scripts get | See |
| --- | --- | --- |
| `Environments` | `getfenv`, `setfenv` | below |
| `Io` | `io` and file handles | [io](#io) |
| `OsTime`, `OsFiles`, `OsEnvironment`, `OsProcess` | `os`, in four parts | [os](#os) |
| `Package` | `require`, `module`, `package` | [Load modules](#load-modules) |
| `FileLoading` | `loadfile`, `dofile` | [Load modules](#load-modules) |
| `Debug` | `debug` | [Debugging and hooks](#debugging-and-hooks) |

Open `Package` last, because `package.loaded` lists the libraries already open.

`print` writes to the host's `ILuaOutput`, and without one its text is discarded.

```csharp
var log = new MemoryStream(); // or Console.OpenStandardOutput()
var engine = new LuaEngine(new LuaEngineOptions { Output = new StreamOutput(log) });
engine.Open(LuaLibraries.Safe);
var chunk = (LuaLoadResult.Loaded)engine.Load("print('hello', 6 * 7, nil)", "=sample");
engine.Call(chunk.Function);
Console.Write(Encoding.UTF8.GetString(log.ToArray())); // hello	42	nil
```

A game usually implements `ILuaOutput` itself, to send each line to its log: `Write` gets one line of bytes, newline
included. A host's own library derives from `LuaLibrary` and is opened the same way.

`getfenv` and `setfenv` are a separate library, `LuaLibraries.Environments`, outside the safe set. They reach the
environment of any Lua function a script can get hold of, and of the functions that called it. Open them when
everything shares the globals, not when the host loads code with an environment of its own that scripts must not see.

`setfenv(0, t)` sets the environment of the running thread, as in Lua 5.1: the default for what scripts load on it
later (`load`, `loadstring`, `loadfile`, `dofile`, `require`), which coroutines it then creates start with. It doesn't
touch the host: `engine.Globals` stays the same table, and `engine.Load` uses it unless given another, also from a
function called on that thread. The main thread keeps its environment between calls, so one script's `setfenv(0, t)`
applies to what the next script loads. A host reads or sets it with `LuaThread.Environment`, and a host function that
loads code for a script can pass `c.ThreadEnvironment` to `Load`.

`collectgarbage()` runs a full, blocking .NET collection, which a script can ask for in a loop.
`LuaEngineOptions.AllowCollect = false` makes it do nothing.

## The dialect: Lua 5.1 with LuaJIT 2.1's extensions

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
var engine = new LuaEngine(new LuaEngineOptions { Output = new StreamOutput(log) });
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

## Run a script

`Load` compiles; it never throws for bad source. Calling the loaded function runs the chunk.

```csharp
var engine = new LuaEngine();
switch (engine.Load("return 6 * 7", "@answer.lua"))
{
    case LuaLoadResult.Loaded loaded:
        LuaValue result = engine.Call(loaded.Function);
        Console.WriteLine(result.AsNumber()); // 42
        break;
    case LuaLoadResult.Rejected rejected:
        Console.WriteLine(rejected.Message);  // e.g. answer.lua:1: unexpected symbol near '*'
        break;
}
```

The chunk name follows Lua's convention: `@file.lua` for a file (messages say `file.lua:3:`), `=name` for a name used
as written, or anything else for source text. A chunk runs in `engine.Globals` unless `Load` is given another table as
its environment.

`Load` also takes a `LuaSourceReader`, a delegate that gives the source a piece at a time. The chunk is compiled as it is
read, and nothing is read after the first syntax error. Scripts' `load` works this way with a reader function.

## Call Lua from .NET

`Call` with spans allocates nothing in steady state. It returns how many results there were, which may be more than
the buffer holds; the buffer gets the first ones.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("function add(a, b) return a + b, a - b end", "=sample");
engine.Call(chunk.Function);

LuaValue add = engine.Globals[engine.CreateString("add")];
LuaValue[] results = new LuaValue[2]; // allocate once, reuse for every call
int count = engine.Call(add, [10, 4], results);
Console.WriteLine($"{count}: {results[0].AsNumber()}, {results[1].AsNumber()}"); // 2: 14, 6
```

Keep strings you pass often (`engine.CreateString`) and the functions you call (`LuaValue`) in fields, rather than
looking them up per call.

`Invoke` is the typed form: arguments convert from .NET types, and results convert back, one as a value, or two or
three as a tuple. It allocates nothing for numbers, booleans, enums and looah's own types.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("function add(a, b) return a + b, a - b end", "=sample");
engine.Call(chunk.Function);

LuaValue add = engine.Globals[engine.CreateString("add")];
double sum = engine.Invoke<double, double, double>(add, 10, 4);
(int s, int d) = engine.Invoke<int, int, int, int>(add, 10, 4);
Console.WriteLine($"{sum} {s} {d}"); // 14 14 6
```

Conversions are strict: a number converts to `int` only if it is whole and in range, nil only to a nullable type
(or `LuaValue`), and nothing converts between Lua types. A result that doesn't convert raises a `LuaException` such
as `result #1 of 'add' is a table where a number was expected`. A host's own type needs a `LuaConverter<T>`,
registered with `engine.RegisterConversion<T>`; a call that uses a type without one throws before any Lua runs.

## Expose a .NET function

A host function gets a `LuaCallContext`: its arguments, checks worded as Lua's own, and ways to return results.

```csharp
var engine = new LuaEngine();
engine.Globals[engine.CreateString("spawn")] = engine.CreateFunction("spawn", static (ref LuaCallContext c) =>
{
    double x = c.CheckNumber(0);
    double y = c.OptionalNumber(1, 0);
    return c.Return(x + y); // the number of results
});

var good = (LuaLoadResult.Loaded)engine.Load("return spawn(1, 2)", "=sample");
Console.WriteLine(engine.Call(good.Function).AsNumber()); // 3

var bad = (LuaLoadResult.Loaded)engine.Load("spawn('x')", "=sample");
try
{
    engine.Call(bad.Function);
}
catch (LuaException e)
{
    Console.WriteLine(e.Message); // sample:1: bad argument #1 to 'spawn' (number expected, got string)
}
```

The function is named in messages as the calling code named it, as in PUC-Rio Lua: `spawn('x')` says
`bad argument #1 to 'spawn'`, `local s = spawn; s('x')` says `'s'`, and a call through `pcall` says `'?'`.

A host function can call back into Lua with `c.Call`. Errors pass through in both directions: a Lua error raised
inside the callback unwinds through the host function to the nearest `pcall`.

To raise an error of your own, throw a `LuaException`, call `c.Error`, or return `c.Raise(value)`. Scripts can't tell
them apart. `Raise` is the one to use for errors scripts are expected to catch: a `pcall` in the same Lua code catches
it without a .NET exception, which is many times faster and allocates nothing.

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Globals[engine.CreateString("take")] = engine.CreateFunction("take", static (ref LuaCallContext c) =>
    c.CheckNumber(0) > 10 ? c.Raise(c.Engine.CreateString("not enough gold"), level: 1) : c.Return(true));
var chunk = (LuaLoadResult.Loaded)engine.Load("local ok, message = pcall(function() take(50) end) return message", "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsString()); // sample:1: not enough gold
```

`c.Call` runs the callee in a nested interpreter loop, which counts against `MaxNesting`. A function that calls Lua
and then carries on, as the base library's `print` does with `tostring`, can instead return `c.CallThen(...)`: the
interpreter makes the call on its own frames and then runs the continuation with the results pushed. `CallProtectedThen`
does the same as a protected call. Neither nests, and neither allocates.

```csharp
var engine = new LuaEngine();
engine.Globals[engine.CreateString("twice")] = engine.CreateFunction("twice", static (ref LuaCallContext c) =>
    c.CallThen(c[0], [c[1]], static (ref LuaCallContext c, bool succeeded, int count) =>
        c.Return(count > 0 ? c.Pushed(count)[0].AsNumber() * 2 : 0)));
var chunk = (LuaLoadResult.Loaded)engine.Load("return twice(function(x) return x + 1 end, 20)", "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsNumber()); // 42
```

The `Check` and `Optional` methods convert between numbers and strings as Lua's own functions do. `c.Argument<T>(i)`
reads an argument strictly instead, as typed calls do: `"10"` isn't a number.

### Expose a library of functions

Mark a partial class `[LuaModule]`, and the source generator makes it a library, which `Open` takes as it takes the
standard ones. Its marked methods become functions, static or not, and its constants and readonly fields become values:

```csharp
[LuaModule("game")]
public partial class GameApi(List<string> spawned)
{
    [LuaMember]
    public const int MaxPlayers = 8;

    [LuaMember]
    public int Spawn(string kind, int count = 1)
    {
        spawned.Add($"{count} {kind}");
        return spawned.Count;
    }

    [LuaMember]
    public static double Distance(double x, double y) => Math.Sqrt(x * x + y * y);
}

[LuaModule("float", Type = typeof(MathF))]
[LuaInclude("Cbrt")]
[LuaInclude("Log")]
public partial class FloatFunctions;
```

```csharp
var spawned = new List<string>();
var engine = new LuaEngine();
engine.Open(new GameApi(spawned), new FloatFunctions());
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    for i = 1, game.max_players / 4 do game.spawn("orc", i) end
    return game.distance(3, 4) + float.cbrt(8)
    """,
    "=sample");
Console.WriteLine(engine.Call(chunk.Function)); // 7
Console.WriteLine(string.Join(", ", spawned)); // 1 orc, 2 orc
```

- **What a module can reach is what you give its constructor.** One module object can be opened in several engines. Don't
  keep a `LuaTable` or another Lua value in such a one: scripts of each engine could reach it.
- **Parameters and results are those of [bound objects](#expose-a-net-object):** overloads, optional parameters, lists,
  callbacks and the rest work the same. A marked event gives `game.add_saved(f)` and `game.remove_saved(f)`.
- **Names are snake_case** unless the attribute gives one, or `[assembly: LuaNaming]` another policy. Without a name in
  `[LuaModule]`, the class's is used: `GameApi` is `game_api`.
- **A property or a field that can change is a build error,** because the table would hold a copy of its first value. Make
  it a method, or give scripts a `[LuaObject]`.
- **`Type` takes static members of a class you don't own,** those that `[LuaInclude]` names.
- **`Global = true` puts the functions in the globals** instead of a table.
- **To add something else,** such as a class object, write `partial void OnInstall(LuaEngine engine, LuaTable table)`. It
  runs once the table is filled.
- **Scripts can change the table,** as they can `string` and `math`. A module replaces a global of the same name.
- **`require` doesn't know modules:** scripts reach them as globals.

## Expose a .NET object

Mark a partial class and the members scripts can use. A source generator writes its binding, the nested class `LuaBinding`,
when the project is built. Nothing else about the object can be reached.

```csharp
[LuaObject]
public partial class Player
{
    [LuaMember]
    public double MaxHealth { get; private set; } = 10; // scripts can't assign to it either

    [LuaMember]
    public double Health { get; set; } = 1;

    [LuaMember]
    public Player? Friend { get; set; } // nil is null, as the type is nullable

    [LuaMember]
    public void Heal(double amount) => Health = Math.Min(Health + amount, MaxHealth);

    [LuaMetamethod(LuaMetamethod.ToString)]
    public static string Describe(Player player) => $"a player with {player.Health} health";
}
```

The engine makes one of each binding. `ToLua` turns an object into a value to pass to a script or put in a table:

```csharp
var engine = new LuaEngine();
var player = new Player();
engine.Globals[engine.CreateString("player")] = engine.Binding<Player.LuaBinding>().ToLua(player);
var chunk = (LuaLoadResult.Loaded)engine.Load("player.health = 5 player:heal(3) return player.health", "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsNumber()); // 8
```

- **Names are snake_case to scripts:** `MaxHealth` is `max_health`. `[LuaMember("hp")]` gives another name, and
  `[assembly: LuaNaming(LuaNaming.AsDeclared)]` or `CamelCase` another rule.
- **A derived class marked `[LuaObject]` adds to its base.** An object is one value to scripts, with all its own class
  offers, whatever type a member declares. A derived class that isn't marked looks like its base. It can't redefine a member
  of its base's; an override of a marked member needs no mark.
- **A C# operator can be a metamethod,** as can any static method: put `[LuaMetamethod(LuaMetamethod.Add)]` on it.
- **A type converts** if it is a number, a string, `bool`, `char`, an enum, one of looah's own types such as `LuaTable`, a
  class with a binding, or something [copied to a table](#exchange-tables). For others, write an `ILuaMarshaler<T>` and name it in `[LuaMarshal(typeof(...))]` on the member or
  parameter, or in `[assembly: LuaMarshaler(typeof(...))]`.
- **A method can take `ref LuaCallContext`** alone and return its number of results, to read any arguments itself.
- **What can't be bound is a build error** at the member.

For a class you can't change, mark a partial class as its binding:

```csharp
[LuaBinding(typeof(Version))]
[LuaInclude(nameof(Version.Major))]
[LuaInclude(nameof(Version.Minor), "minor_version")]
public sealed partial class VersionBinding
{
    [LuaMember]
    private static bool IsAtLeast(Version version, int major) => version.Major >= major;

    [LuaProperty("text")]
    private static string GetText(Version version) => version.ToString();
}
```

`Extends = typeof(...)` names the binding of a base class, whose members this one then adds to. To **hide** members from some
scripts, use a second binding that extends nothing: a binding accepts the objects of those that extend it, so a script could
get back what one of them left out.

### Overloads and other parameters

Marked methods of one name are overloads, and scripts can use optional, `params`, `ref`, `out` and span parameters:

```csharp
[LuaObject]
public partial class Shop
{
    private readonly Dictionary<string, double> _prices = new() { ["rope"] = 1.5 };

    [LuaMember]
    public string Find(int shelf) => $"shelf {shelf}";

    [LuaMember]
    public string Find(string name, int count = 1) => $"{count} {name}";

    [LuaMember]
    public bool TryGetPrice(string name, out double price) => _prices.TryGetValue(name, out price);

    [LuaMember]
    public string Pack(string box, params ReadOnlySpan<string> items) => $"{box}: {string.Join("+", items)}";

    [LuaMember]
    public void Sort(Span<double> prices) => prices.Sort(); // the script's table is sorted
}
```

```csharp
var engine = new LuaEngine();
engine.Globals[engine.CreateString("shop")] = engine.Binding<Shop.LuaBinding>().ToLua(new Shop());
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local found, price = shop:try_get_price("rope")
    local prices = { 3, 1, 2 }
    shop:sort(prices)
    return shop:find(2) .. ", " .. shop:find("rope") .. ", " .. price .. ", " .. shop:pack("box", "a", "b") .. ", " .. prices[1]
    """,
    "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsString()); // shelf 2, 1 rope, 1.5, box: a+b, 1
```

- **The narrowest overload that takes the arguments is called,** wherever it is declared: `int` before `long` before
  `double`, `char` before `string`, a class before its base, a `[LuaTable]` type before a list, a dictionary and then
  `LuaTable`, and `LuaValue` last. Earlier parameters decide before later ones. As elsewhere, `"10"` isn't a number. A
  `[LuaTable]` type without required members takes any table, and so hides the overloads for lists.
- **Two overloads that a call can't tell apart are a build error,** such as `Give(float)` and `Give(double)`. Give one another name.
- **If none fits,** the script gets an error such as `no overload of 'find' takes (boolean): expected (integer) or
  (string [, integer])`.
- **An `[LuaMarshaler]` of your own is tried before all else.** One that takes any value hides the overloads after it.
- **Nil or no argument gives an optional parameter its default.** Trailing nils don't count as arguments, so an overload
  isn't picked by them.
- **`out` and `ref` parameters are further results,** after the method's own. An `out` parameter takes no argument.
- **A span makes no garbage** for up to 2,000 numbers. A `Span<T>` is written back to the script's table when the method
  returns, and not if it throws, so it can't be one of copied tables. `ReadOnlySpan<char>` and `ReadOnlySpan<byte>` take a string.
- **`params` can be an array or a `ReadOnlySpan<T>`.** An array is new at each call.
- **`[LuaInclude]` takes all of a method's overloads.** To pick one, list its types:
  `[LuaInclude("Parse", Parameters = new[] { typeof(string) })]`.

### Give scripts a class, an enum or a generic method

A binding's `ClassObject` is the class itself: its marked constructors, as `new`, and its marked static members. Scripts
reach a class only if you give them its class object.

```csharp
[LuaEnum]
public enum Element
{
    Fire,
    DarkMatter,
}

[LuaObject]
public partial class Spell
{
    [LuaMember]
    public const int MaxPower = 9;

    [LuaMember]
    public Spell(Element element, int power = 1) => (Element, Power) = (element, power);

    [LuaMember]
    public Element Element { get; }

    [LuaMember]
    public int Power { get; }

    [LuaMember]
    public static Spell Combine(Spell a, Spell b) => new(a.Element, Math.Min(a.Power + b.Power, MaxPower));
}

[LuaObject]
public partial class Caster
{
    private readonly object[] _slots = [new Spell(Element.Fire, 4), "a wand"];

    [LuaMember]
    [LuaGeneric(typeof(Spell))]
    [LuaGeneric(typeof(string))]
    public T? Get<T>() => _slots.OfType<T>().FirstOrDefault();
}
```

```csharp
var engine = new LuaEngine();
engine.Globals[engine.CreateString("Spell")] = engine.Binding<Spell.LuaBinding>().ClassObject;
engine.Globals[engine.CreateString("Element")] = ElementLua.CreateTable(engine);
engine.Globals[engine.CreateString("caster")] = engine.Binding<Caster.LuaBinding>().ToLua(new Caster());
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local dark = Spell.new(Element.dark_matter, 3)
    local both = Spell.combine(dark, caster:get(Spell))
    return both.power .. " of " .. Spell.max_power .. ", " .. caster:get("string")
    """,
    "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsString()); // 7 of 9, a wand
```

- **Static members are called with a dot.** Objects don't have them, and a derived class's object doesn't have its base's.
- **Scripts can't change a class object,** so one mod can't replace `Spell.new` for the others. It is a userdata, and
  `pairs` doesn't list it. Static properties with a setter can be assigned to, unless marked `ReadOnly = true`. What they
  hold is shared by all engines of the process, so don't keep a `LuaTable` or another Lua value in one.
- **A static method named `New` is an overload of the constructors.** For a class with `required` members, mark the
  constructor `[SetsRequiredMembers]` or bind such a method.
- **Scripts can make any number of objects.** Each counts as 64 bytes against `MaxMemory`, whatever it holds. A
  constructor that allocates much, or a size that a script chooses, should call `engine.ChargeMemory`.
- **In a `[LuaBinding]` class,** `[LuaInclude("new")]` takes the public constructors, and `[LuaInclude]` static members as
  it does others. `[LuaMember(Static = true)]` puts a static method of the binding on the class object, and a marked static
  property or field is always there.
- **`[LuaEnum]` generates a class** named after the enum, here `ElementLua`. Each `CreateTable` gives a new table, which
  scripts can change. `[LuaMember("name")]` renames a value and `[LuaIgnore]` leaves it out. A value that Lua's numbers
  don't hold exactly, such as `ulong.MaxValue`, must be left out.
- **A generic method is bound for the types you list.** A script passes the type first: a class object, or the name as C#
  writes it, such as `"int"`. For a class with a binding it is the binding's name, so two classes that one method lists
  need different ones. `[LuaInclude("Get", TypeArguments = new[] { typeof(int) })]`
  does the same for a class you don't own.

### Events and callbacks

A marked event gives scripts two methods, `add_` and `remove_`, and a parameter of a delegate type takes a Lua function:

```csharp
[LuaObject]
public partial class Boss
{
    [LuaMember]
    public event Action<int>? Damaged;

    [LuaMember]
    public int Health { get; private set; } = 10;

    [LuaMember]
    public void Hit(int amount)
    {
        Health -= amount;
        Damaged?.Invoke(amount);
    }

    [LuaMember]
    public bool Check(Func<int, bool> test) => test(Health);
}
```

```csharp
var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
engine.Open(LuaLibraries.Safe);
var boss = new Boss();
engine.Globals[engine.CreateString("boss")] = engine.Binding<Boss.LuaBinding>().ToLua(boss);
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local log = "hit for"
    local function on_damaged(amount) log = log .. " " .. amount end
    boss:add_damaged(on_damaged)
    boss:hit(3)
    boss:remove_damaged(on_damaged)
    boss:add_damaged(function() error("no more", 0) end)
    return boss:check(function(health) return health == 7 end) and log
    """,
    "=sample");
Console.WriteLine(engine.Call(chunk.Function).AsString()); // hit for 3
boss.Hit(1); // script: no more
engine.Dispose();
boss.Hit(1); // the script's handler is gone
```

- **.NET's rules apply.** A function added twice is called twice, and removing it takes one away. Removing one that isn't
  there does nothing. Only a function can be added, not a table with `__call`.
- **Set `HandlerError`.** It gets the Lua errors of handlers and callbacks, and the delegate then returns the default of its
  type. Without it they are thrown to the code that raised the event, and the handlers after it aren't called. If a handler
  raises another event, an error in that one's handlers is the first handler's error, which it can catch with `pcall`.
- **Disposing the engine takes its handlers off the events,** so a mod can be reloaded while your objects live on. A delegate
  you kept yourself does nothing from then on. An object to which scripts added more than 16,384 handlers keeps them, as
  taking them off could take hours. They do nothing either, and nor do those added through a view object that is gone.
- **A handler and all that its function holds count against `MaxMemory`** for as long as .NET has the delegate. An event
  that holds its handlers weakly loses a script's: nothing else keeps them.
- **The same function gives an equal delegate** for parameters of one type in one class, so an `Off(callback)` of your own
  finds what `On(callback)` added. Two classes, even a base and a derived one, get different ones.
- **`(object sender, T e)` handlers get the sender** if it is an object of the class that declares the event, and otherwise
  nil. A plain `EventArgs` is left out. In a module the sender is always nil. A method's callback can't take an `object`,
  unless its type is `EventHandler`.
- **Raise events on the engine's thread.** A handler runs Lua, and an engine isn't thread-safe. A handler can't yield.
- **Raising an event allocates nothing** if its arguments don't: numbers, and objects that scripts hold.
- **What can't be bound is a build error:** delegates with `ref`, `out`, span or pointer parameters, and delegates as
  properties, results or parts of other types.
- **Two engines can share an object.** An error whose object is a table or a function reaches the other engine's scripts as
  text, so that they get no way into the first. Don't pass a `LuaTable` or another Lua value through such an object yourself.

### What scripts see

- **Reading, assigning and calling allocate nothing**, and neither does passing an object the script still holds.
- **An unknown member reads as nil,** as in a table. Assigning to one is an error.
- **An object is the same value each time** while a script keeps it, so it works as a table key. Once scripts have dropped
  it, it may get a new one. Set `Identity = false` in the attribute for objects made in great numbers and passed once,
  such as events: they are cheaper then, and equal by `==`, but not as table keys. Under two bindings, an object is two
  values.
- **`getmetatable` gives a script the type's name,** and the metatable can't be replaced. The `debug` library can see it.
- **Exceptions become Lua errors,** as in a host function. A property's accessor can call Lua but can't yield.
- **A binding accepts only its own objects,** and those of bindings that extend it, as `self`, as an argument and in
  conversions. One class can have two bindings, such as a full view and one that hides members, and a script can't turn one
  into the other.
- **With `MaxMemory` or a count hook,** where a script that is given objects is stopped can differ between runs by a little,
  as with weak tables: it depends on when .NET collects.
- **`engine.RegisterBinding<Player, Player.LuaBinding>()`** lets `Invoke` and `c.Argument<Player>(i)` take and give the type.

`engine.CreateUserdata(value)` wraps an object that scripts only pass around.

### Without the generator

A binding is a class that can be written by hand, for what the attributes don't cover:

```csharp
public sealed class Door
{
    public double Angle { get; set; }

    public void Push(double degrees) => Angle += degrees;
}

public sealed class DoorBinding : LuaObjectBinding<Door>, ILuaBinding<DoorBinding>
{
    private DoorBinding(LuaEngine engine)
        : base(engine, "Door")
    {
        DefineProperty("angle", id: 0, canWrite: true);
        DefineMethod("push", Push);
    }

    public static DoorBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(Door self, int id) => id switch
    {
        0 => self.Angle,
        _ => base.GetProperty(self, id),
    };

    protected override void SetProperty(Door self, int id, LuaAssignment value)
    {
        switch (id)
        {
            case 0:
                self.Angle = value.Convert<double>(); // or an error that says a number was expected
                break;
            default:
                base.SetProperty(self, id, value);
                break;
        }
    }

    private int Push(ref LuaCallContext c)
    {
        Self(ref c).Push(c.Argument<double>(1)); // argument 0 is the door
        return 0;
    }
}
```

- **For a collection, override `GetItem` and `SetItem`,** which get the keys that aren't members' names.
- **For the class object,** call `DefineStaticMethod` and `DefineStaticProperty`, and override `GetStaticProperty` and
  `SetStaticProperty`. A constructor is a static method named `new`. Argument 0 is the first one a script passes.
- **`extends`,** a parameter of the base constructor, names the binding of a base class. What `GetItem` and `SetItem` refuse
  is no restriction then, as a script can use the object through the base's binding.

## Exchange tables

Mark a partial class, struct or record `[LuaTable]`, and it converts to and from a Lua table by copying. The generator writes
the conversion, the nested struct `LuaShape`:

```csharp
[LuaTable]
public partial class Level
{
    public required string Name { get; set; } // the table must have it
    public int Width { get; set; } = 80;      // 80 if the table lacks it
    public List<Spawn> Spawns { get; set; } = [];
    public Dictionary<string, double>? Prices { get; set; }
}

[LuaTable(UnknownKeys = LuaUnknownKeys.Refuse)] // a misspelt key is an error
public readonly partial record struct Spawn(string Kind, double X, double Y, int Count = 1);
```

Register it to use the type in calls. A configuration file is then a chunk that returns a table:

```csharp
var engine = new LuaEngine();
engine.RegisterMarshaler<Level, Level.LuaShape>();
var file = (LuaLoadResult.Loaded)engine.Load("return { name = 'Cave', spawns = { { kind = 'bat', x = 1, y = 2 } } }", "=cave");
Level level = engine.Invoke<Level>(file.Function);
Console.WriteLine($"{level.Name} {level.Width} {level.Spawns[0].Kind}"); // Cave 80 bat
var wrong = (LuaLoadResult.Loaded)engine.Load("return { name = 'Cave', spawns = { { kind = 'bat', x = 1 } } }", "=wrong");
try
{
    engine.Invoke<Level>(wrong.Function);
}
catch (LuaException e)
{
    Console.WriteLine(e.Message); // result #1 of main chunk wrong: 'spawns[1].y' is nil: a number was expected
}
```

Members and parameters of a bound object can have these types with no registration.

- **The entries are the public properties and fields that can be read and set,** base classes' included, with names as for
  bindings. `[LuaIgnore]` leaves one out. `[LuaMember]` renames one, or adds one that is private. One that can only be read
  is written to the table and not read back.
- **A missing key and nil are the same.** The member keeps the value a new object has. A `required` member, or a constructor
  parameter without a default, must be there unless it can be null.
- **The object is made** with the constructor without parameters, or else with its only one, whose parameters are matched to
  members by name. An abstract class can be marked too, for the attributes of its members, but gets no conversion. A member
  is converted as its declared type: of an object of a derived class, only the base's members are in the table.
- **Other keys are ignored,** unless the type refuses them or a `LuaTable` member marked `[LuaExtra]` collects them.
- **Arrays, `List<T>`, `IReadOnlyList<T>`, `Dictionary<K, V>` and `IReadOnlyDictionary<K, V>` are copied too.** A list has the
  entries 1 to n, so a table with only other keys isn't one. Nulls at its end are lost, as a table can't hold them. Keys are
  strings, numbers, enums, `bool` or `char`; if you write a marshaler for another key type, give the type a hash code that a
  script can't make collide. To use a copy in a call, register its marshaler:
  `engine.RegisterMarshaler<int[], LuaArrayMarshaler<int, LuaValueMarshaler<int>>>()`.
- **A copy is a copy.** `player.items[1] = x` changes a table made for that one expression, and not the player's list. The
  script has to take the list, change it and assign it back. The build warns of a property like that (LUA009); a
  [view](#let-scripts-change-a-collection) is the usual answer.
- **No Lua code runs.** Metamethods are ignored, so a table that inherits defaults through `__index` seems to lack them.
- **What a table can cost is bounded.** Tables nested deeper than `MaxNesting`, which ends one that contains itself, or with
  more than `MaxConvertedEntries` entries in all, 10 million by default, are errors. So is a conversion that would make more
  than `MaxMemory`. A .NET object that contains itself is an
  `InvalidOperationException`.

### Use a table in place

To read a few entries of a large table, or to change a table that scripts keep, declare a view of it. Mark a partial struct or
class `[LuaTableView]` and give it partial properties, whose bodies the generator writes:

```csharp
[LuaTableView]
public readonly partial struct UnitView
{
    public partial string Name { get; }
    public partial int Level { get; set; }
    public partial string? Title { get; set; } // null if the table lacks it
    public partial Position At { get; }
}

[LuaTableView]
public sealed partial class Position
{
    public partial double X { get; set; }
    public partial double Y { get; set; }
}
```

```csharp
var engine = new LuaEngine();
var script = (LuaLoadResult.Loaded)engine.Load("unit = { name = 'Ada', level = 7, at = { x = 1, y = 2 } } return unit", "=unit");
var unit = new UnitView(engine, engine.Invoke<LuaTable>(script.Function));
unit.Level++;
unit.At.X = 5;
var check = (LuaLoadResult.Loaded)engine.Load("return unit.level + unit.at.x", "=check");
Console.WriteLine($"{unit.Name} {unit.Title ?? "no title"} {engine.Invoke<double>(check.Function)}"); // Ada no title 13
```

- **Each use of a property reads or writes the table,** with names as for bindings; `[LuaMember("name")]` gives another.
  Nothing is kept, so you see what scripts change. Metamethods are ignored.
- **An entry that is missing or has the wrong type** is a `LuaException` when you read it:
  `'UnitView.level' is a string: a whole number that fits int was expected`. A property that can be null is null if the entry
  is missing, so `unit.Level ?? 1` on an `int?` gives a default. Assigning null removes the entry.
- **A struct allocates nothing,** nor does reading a nested one. But C# refuses `unit.At.X = 5` if `At` is a struct: put it in
  a variable first. A class allows it, and is an allocation each time it is read.
- **Collections and `[LuaTable]` types are copied,** at each use: read `unit.Scores` once, change it and assign it back.
- **A view converts to and from its table** wherever a `[LuaTable]` type does: as a member, parameter or result of a bound
  object, in a collection or a shape, and in calls after `engine.RegisterMarshaler<UnitView, UnitView.LuaView>()`. No entry is
  looked at until you read it. In a `[LuaTable]` type, a struct view must be in the table unless its type is `UnitView?`.
- **A view can't be a record,** whose `ToString` would read every entry, and a struct can't have fields of its own. A class can,
  with a constructor that calls the generated one: `: this(engine, table)`.

### Use a table as an interface

A plugin or an enemy's behaviour is an object of the script's, whose methods you want to call. Describe it with an interface
marked `[LuaContract]`. The generator writes a class that implements it with a table, `IEnemyLua` for `IEnemy`:

```csharp
[LuaContract]
public interface IEnemy
{
    string Name { get; }
    double Score(double distance, string target);
    void OnTick(double delta) { } // has a body, so scripts can leave it out
}
```

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.RegisterContract<IEnemy, IEnemyLua>();
var script = (LuaLoadResult.Loaded)engine.Load(
    """
    local Goblin = {}
    Goblin.__index = Goblin
    function Goblin:score(distance, target) return self.greed / distance + #target end
    return setmetatable({ name = "Grub", greed = 10 }, Goblin)
    """,
    "=goblin");
IEnemy enemy = engine.Invoke<IEnemy>(script.Function);
enemy.OnTick(0.1);
Console.WriteLine($"{enemy.Name} {enemy.Score(5, "you")}"); // Grub 5
```

- **A method calls the table's function** with the table as `self`, as `enemy:score(5, "you")` does.
  `[LuaContract(PassSelf = false)]` leaves the table out, for tables of plain functions.
- **Members are found as scripts find them,** at each use: through `__index`, so the object can be one of a Lua class, and with
  names as for bindings. A property reads and writes the table's entry.
- **A member with a body is optional.** The body runs if the table has nil for it, and what it calls is the script's again. Any
  other member that is missing is an error when you use it, not before: `'score' of IEnemy is nil where a function was expected`.
  If you keep objects, keep the one you converted, not `this` from a body: that equals it, but for the body's own member it always
  runs the body, also once the script has defined the function.
- **What the script does wrong is a `LuaException` for you to catch,** where you call. It doesn't go to `HandlerError`.
- **A table converts to the interface** wherever a `[LuaTable]` type does, also as a parameter of a bound method, and back to the
  same table. A class of yours that implements the interface has no table, so it can't be given to scripts as one.
- **Two of the same table are equal** by `Equals`, so `list.Remove(enemy)` works. They needn't be the same object.
- **Events, indexers, generic methods, `ref`, `out` and spans can't be in a contract.** With a body, such a member can stay if it
  is marked `[LuaIgnore]`: then its body always runs. For a member of a base interface, mark the body that your contract gives it:
  `[LuaIgnore] void IDisposable.Dispose() { }`.
- **Calling it allocates nothing** for numbers, booleans, enums and looah's own types.

## Let scripts change a collection

A member, parameter or result of type `IList<T>` or `IDictionary<K, V>` is a live view: scripts read and change the host's
own collection. `[LuaCollectionView]` does the same for `List<T>`, arrays, `ObservableCollection<T>` and any other class that
has one of those interfaces.

```csharp
[LuaObject]
public partial class Camp
{
    [LuaMember]
    public IList<string> Notes { get; } = new List<string> { "arrived" };

    [LuaMember, LuaCollectionView]
    public Dictionary<string, int> Stock { get; } = new() { ["rope"] = 2, ["lamp"] = 1 };

    [LuaMember, LuaCollectionView(ReadOnly = true)]
    public List<string> Rules { get; } = ["no fires"];
}
```

```csharp
var engine = new LuaEngine();
var camp = new Camp();
engine.Globals[engine.CreateString("camp")] = engine.Binding<Camp.LuaBinding>().ToLua(camp);
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local notes, stock = camp.notes, camp.stock
    notes[#notes + 1] = "rained"            -- or notes:insert("rained")
    stock.rope = stock.rope + 1
    stock.lamp = nil                        -- removes the entry
    for i, note in notes:iter() do stock[note] = i end
    """,
    "=sample");
engine.Call(chunk.Function);
Console.WriteLine($"{string.Join(", ", camp.Notes)}; {string.Join(", ", camp.Stock)}"); // arrived, rained; [rope, 3], [arrived, 1], [rained, 2]
```

- **Lua's `pairs`, `ipairs` and `table` functions work only on tables.** Use `v:iter()` in a `for`, and `v:insert(x)`,
  `v:insert(i, x)`, `v:remove()` and `v:remove(i)` on a list.
- **A list can only grow at its end or by `insert`.** Assigning nil stores a null if the elements can be null, and is an
  error if not; it doesn't remove.
- **A dictionary's entry named `iter` hides the method.** `for k, x in d() do` always works. Entries can be changed and
  removed during such a loop, but not added.
- **A script can pass a view where a copy is taken,** and a table where a view is, if a new `List<T>`, array or
  `Dictionary<K, V>` fits: `camp.notes = { "new" }` works if the property can be set. A method that changes a list it is
  given then changes one the script never sees.
- **What scripts add counts against `MaxMemory`** while it is in the collection, and so does a collection made of a script's
  table while anything holds it. Values you take out to keep elsewhere no longer count. In a collection of another class
  than `List<T>`, an array or `Dictionary<K, V>`, looah sees what you took out only when a script next uses the view, and
  only by the number of elements. It refuses to put strings or tables into such a collection as Lua values, because it
  couldn't count them; .NET strings are fine.
- **Elements that are references are shared.** A method that takes a `List<List<int>>` and changes an inner list changes your
  own if a script passes it a view. `ReadOnly = true` is about the collection itself: elements that are views can be changed.
- **Give a dictionary with number keys `LuaMarshal.KeyComparer<TKey>()`** if scripts can add to it. .NET hashes a number to
  itself, so a script could choose keys that collide and make every lookup slow. String keys need nothing.
- **Reading and assigning allocate nothing** beside what an element needs, and a `for` over a list doesn't either. String
  keys are free in a `Dictionary` itself, up to 128 bytes long; others make a .NET string at each use. A `for` over a
  dictionary allocates its iterator, which isn't disposed if the script leaves the loop early.
- **To use a view in a call,** register its marshaler:
  `engine.RegisterMarshaler<IList<int>, LuaListViewMarshaler<IList<int>, int, LuaValueMarshaler<int>>>()`. Views whose
  elements differ, if only as `string` and `string?`, aren't accepted for each other.
- **For other members or names,** write a `[LuaBinding(typeof(List<Item>))]`: it replaces the copies and views of the type,
  but for those marked `[LuaCollectionView]`.

## Run coroutines

A coroutine is a `LuaThread`. The host makes one from a function, resumes it, and reads what it yielded or
returned; `LuaResumeResult` says which, or carries the error, so no exception is thrown. A game resumes its scripts
once a frame. Coroutines need no .NET threads, and a resume and yield allocate nothing.

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
var script = (LuaLoadResult.Loaded)engine.Load("for i = 1, 3 do coroutine.yield(i * 10) end return 'done'", "=sample");
LuaThread thread = engine.CreateThread(script.Function);
Span<LuaValue> results = new LuaValue[1];
while (thread.Status == LuaThreadStatus.Suspended)
{
    LuaResumeResult r = thread.Resume([], results);
    Console.WriteLine($"{r.Kind} {results[0]}"); // Yielded 10, Yielded 20, Yielded 30, Completed done
}
```

A coroutine may yield anywhere in Lua code, including inside `pcall`, metamethods and `for` iterators, which PUC-Rio
5.1 refuses. It can't yield through .NET code that is waiting for Lua to return, such as a host function's `c.Call`, or
`load` waiting for its reader function: that raises "attempt to yield across a .NET call boundary", which a script can catch.

A host function can yield too, and continue when the coroutine is resumed. `c.Yield(values, then)` returns the marker
the function must return; `then` runs in its place with the resume's values as the last `count` values pushed. Values
pushed before the yield are still there, so they can carry its state.

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Globals[engine.CreateString("ask")] = engine.CreateFunction("ask", static (ref LuaCallContext c) =>
    c.Yield([c[0]], static (ref LuaCallContext c, bool succeeded, int count) =>
        c.Return(c.Pushed(count)[0])));
var script = (LuaLoadResult.Loaded)engine.Load("return 'hello, ' .. ask('name?')", "=sample");
LuaThread thread = engine.CreateThread(script.Function);
Span<LuaValue> results = new LuaValue[1];
thread.Resume([], results);
Console.WriteLine(results[0]); // name?
thread.Resume([engine.CreateString("Ada")], results);
Console.WriteLine(results[0]); // hello, Ada
```

### Jobs that wait for time and for .NET

A `LuaScheduler` runs functions as jobs: coroutines that sleep until a time comes or a .NET task is done. A method that
returns a task needs nothing else. The script calls it like any other, and goes on with its result:

```csharp
[LuaModule("world")]
public partial class World(Func<string, Task<int>> load)
{
    [LuaMember]
    public Task<int> LoadLevel(string name) => load(name); // or an async method
}
```

```csharp
var file = new TaskCompletionSource<int>();
var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
var scheduler = new LuaScheduler(engine);
engine.Open(new World(name => file.Task), scheduler);
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local enemies = world.load_level("forest") -- until the task is done
    wait(2)                                    -- until two seconds have passed
    return enemies
    """,
    "=sample");
Task<int> intro = scheduler.RunAsync<int>(chunk.Function);
scheduler.Tick(0.5);  // once a frame, with the time since the last one
file.SetResult(3);    // any thread may complete a task
scheduler.Tick(0.5);  // now the script goes on, and sleeps
Console.WriteLine(intro.IsCompleted); // False
scheduler.Tick(2);
Console.WriteLine(intro.Result); // 3
```

- **Lua runs only when you pump it:** in `Start` and `RunAsync` until the job first waits, and then in `Tick` and
  `RunPending`, on the thread that calls them. Each of these looks at the tasks that jobs wait for, so it sees all that
  were completed before it, on any thread.
- **`Tick(seconds)` is the only clock.** Pass 0, or don't call it, while the game is paused. `RunPending()` resumes the jobs
  whose task is done, and lets no time pass. Seconds are added up as `double`s, so ten ticks of 0.1 are a little less than
  1, and `wait(1)` then takes eleven.
- **`wait(seconds)` is there if you open the scheduler as a library.** `wait()` lasts until the next tick, and so does a
  `coroutine.yield()` in a job. Tasks can be awaited without it.
- **`Start` is for a job whose result you don't need.** Its error goes to `HandlerError`, and with none set is thrown by the
  call that ran the job. The other jobs stay due.
- **`RunAsync` gives a task.** It fails with the job's error, and is cancelled if the job is stopped. Code after your `await`
  of it runs outside `Tick`: on your synchronization context, or else on the thread pool, where it must not use the engine.
  Blocking on the task (`Result`, `Wait()`) on the thread that ticks waits for ever.
- **`LuaJob.Stop()` ends a job** without running it again, and a running one when it next waits. A cancellation token given
  to `RunAsync` does so at the next pump. The .NET task a job waits for isn't cancelled.
- **A failed or cancelled task is an error in the script,** which `pcall` catches.
- **Only jobs can wait.** In other code, and in a coroutine that a job made, a method whose task isn't done yet raises "can
  only wait in a scheduled coroutine". The method has been called by then. Only the host starts jobs, unless you give
  scripts a function that calls `Start`. A script can't resume a job.
- **Nor can a job wait while .NET waits for it:** in a comparison function of `table.sort`, a function that `string.gsub`
  calls, an error handler of `xpcall`, or a callback. An operator can't return a task, which is a build error.
- **An async method starts on the engine's thread,** but after its first `await` may be on another. From there it must not
  use the engine, a callback the script passed, or a view of a script's table. A method that returns a task can't have
  `ref`, `out` or `Span` parameters.
- **By hand,** a function returns `c.Await(task)`.
- **A job counts against `MaxMemory`** until it ends, and one whose task never completes doesn't end. Stop those that you no
  longer need, or dispose the scheduler or the engine, which stops all.
- **Set an [instruction budget](#debugging-and-hooks) before you start jobs.** A job has the hook that the main thread had
  when it started. To renew the budget, set the same function and count again on the main thread: all jobs share it.

## Run finalizers

A userdata whose metatable has a `__gc` gets that function called once .NET has found it to be garbage. Scripts make such
userdata with `newproxy(true)`, and a host with `engine.CreateUserdata(value, metatable)`. The functions wait until the
engine may run them, on the thread that uses it. So call `RunFinalizers` now and then, such as once a frame:

```csharp
var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
engine.Open(LuaLibraries.Safe);
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local guard = newproxy(true)
    getmetatable(guard).__gc = function() closed = true end
    """,
    "=sample");
engine.Call(chunk.Function);
engine.RunFinalizers();   // once a frame: runs those of what .NET has collected by itself, and costs nothing if there is none
engine.Collect();         // has .NET collect now, and runs them too: for a loading screen
Console.WriteLine(engine.Globals[engine.CreateString("closed")].AsBoolean()); // True
```

- **A scheduler's `Tick` and `RunPending` do it too,** after the jobs. So do `collectgarbage()` and
  `collectgarbage("step")` in a script. A script that makes more such userdata, or much of anything, while some wait has
  them run as it goes.
- **An error goes to `HandlerError`,** and the next one runs. With none set, the call that ran it throws, or the script
  that was running gets the error, and the rest wait. An error during `collectgarbage` is always raised in the script that
  called it.
- **When .NET collects isn't fixed,** so neither is when a `__gc` runs, or whether it ever does. A host that replays its
  scripts, and needs the same run each time, should set the global `newproxy` to nil.
- **An [instruction budget](#debugging-and-hooks) covers them,** unlike in Lua 5.1, where no hook runs in a `__gc`. They
  can't yield.
- **`Dispose` runs none.** Release what the host must have back in .NET, with `engine.Own(resource)`.
- **The `__gc` must be in the metatable when the userdata gets it,** as from Lua 5.2 on, but for `newproxy`. If yours comes
  later, call `engine.KeepForFinalizer(userdata)`. The objects of a [binding](#expose-a-net-object) have none.
- **If your object has a .NET finalizer,** or holds a `SafeHandle`, that has run by the time its `__gc` gets it, as both die
  in the same collection. Keep such an object in a collection of your own, and take it out in the `__gc`.
- **Userdata that wait don't count against `MaxMemory`,** as other garbage doesn't. What is added to them while they wait
  does. A script could also pass data from one dead userdata to the next, so an engine that runs finalizers has .NET make a
  full, blocking collection now and then, `AllowCollect` or not: at most once for each that .NET has made by itself, and
  for each half of `MaxMemory` allocated. A second follows if dead userdata held much. If they turn out to pass on more
  than the limit, they are dropped, and "not enough memory" is raised like an error in a `__gc`.

## Handle errors

A Lua error reaches the host as a `LuaException`. Its `Value` is the error object (any Lua value, not only a string),
and `LuaTraceback` says where it happened, in PUC-Rio's format. A function name over 256 bytes is cut there.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("local t = nil\nreturn t.x", "@mod.lua");
try
{
    engine.Call(chunk.Function);
}
catch (LuaException e)
{
    Console.WriteLine(e.Message);       // mod.lua:2: attempt to index local 't' (a nil value)
    Console.WriteLine(e.LuaTraceback);  // stack traceback: ...
}
```

`TryCall` is the protected form: it returns the error instead of throwing, and can run a handler while the failed
frames are still in place, as `xpcall` does.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("local t = nil return t.x", "=sample");
Span<LuaValue> results = new LuaValue[1];
LuaCallResult r = engine.TryCall(chunk.Function, [], results);
Console.WriteLine(r.Succeeded);           // False
Console.WriteLine(r.Error.AsString());    // sample:1: attempt to index local 't' (a nil value)
```

An exception thrown by a host function becomes a Lua error whose value is the exception as userdata; when it reaches
the host, the original is the `InnerException`. Out-of-memory, and faults inside looah itself, are not Lua errors:
`pcall` doesn't catch them, and they reach the host unchanged.

**Messages and tracebacks are text that the script controls.** It can raise any message, and a line directive
(`# 1 "host/core.lua"`) makes its errors name another file. To tell which script a function is from, use `ChunkName` of
`LuaFunction` or `LuaCallLevel`: it is the name the chunk was loaded with, and no script can change it. Escape control
characters before you log a message.

```csharp
var engine = new LuaEngine();
var chunk = (LuaLoadResult.Loaded)engine.Load("# 1 \"host/core.lua\"\nreturn function() end", "@mod.lua");
LuaFunction f = engine.Call(chunk.Function).AsFunction();
Console.WriteLine($"{f.ShortSource} {f.ChunkName}"); // host/core.lua @mod.lua
```

## Limits

Scripts are untrusted. Runaway recursion, deep .NET↔Lua nesting and huge argument lists raise catchable Lua errors
("stack overflow", "C stack overflow") rather than crashing the process, and the engine stays usable afterwards. The
limits belong to the host:

```csharp
var engine = new LuaEngine(new LuaEngineOptions
{
    MaxCallDepth = 10_000,   // frames per thread (default 200,000)
    MaxNesting = 100,        // .NET-to-Lua re-entries (default 200)
    CheckedMode = true,      // throw if two .NET threads use the engine at once
});
var chunk = (LuaLoadResult.Loaded)engine.Load("local function f() return 1 + f() end f()", "=sample");
LuaCallResult r = engine.TryCall(chunk.Function, [], []);
Console.WriteLine(r.Error.AsString()); // sample:1: stack overflow
```

Three more limits bound what one library call or conversion can do, since a host can't interrupt it:

- **`MaxStringLength`:** the longest string a script can build, 256 MB by default. `string.rep`, `gsub` and `format`
  check their result against it before building it, and raise "string length overflow".
- **`MaxPatternSteps`:** the most matching steps one `find`, `match` or `gsub` call may take, 100 million by default.
  Past it, the call raises "pattern too complex", so a pattern that backtracks exponentially fails instead of running
  for minutes. An honest `gsub` takes one to two steps per byte, so the default covers subjects up to about 50 MB. A
  host that allows longer strings should raise this limit too.
- **`MaxConvertedEntries`:** the most entries one [conversion of a table](#exchange-tables) reads, 10 million by default. Past
  it, the conversion fails with "table too large to convert".

### Memory

`MaxMemory` bounds what an engine's scripts can keep, 256 MB by default: tables, strings, functions, coroutines, loaded
code and the libraries' buffers. An allocation that would pass it raises "not enough memory", which a script can catch.
Only what scripts can still reach counts, so a script may allocate and drop any amount. The refusal comes at the same
allocation in every run, whatever .NET's collector does, unless the script uses weak tables or [finalizers](#run-finalizers),
or gives values to the host.

```csharp
var engine = new LuaEngine(new LuaEngineOptions { MaxMemory = 8 << 20 }); // 8 MB
var greedy = (LuaLoadResult.Loaded)engine.Load("kept = {} for i = 1, 1e9 do kept[i] = { i } end", "=mod");
LuaCallResult r = engine.TryCall(greedy.Function, [], []);
Console.WriteLine(r.Error.AsString()); // not enough memory
engine.Globals[engine.CreateString("kept")] = LuaValue.Nil; // let go of what the script kept
var next = (LuaLoadResult.Loaded)engine.Load("local t = {} for i = 1, 1000 do t[i] = i end return #t", "=mod");
Console.WriteLine(engine.Call(next.Function).AsNumber()); // 1000
```

What to know when choosing a value:

- **It is measured now and then, not at every allocation.** An engine can hold up to an eighth more than `MaxMemory`
  before it notices. Each measurement visits everything the scripts hold. `engine.MeasureMemory()` makes one when it
  suits the host, such as on a loading screen, and returns the size in bytes.
- **It doesn't bound the process.** What scripts drop stays in the process until .NET collects it, on top of
  `MaxMemory` and of what other engines hold. A script that retries at the limit can make the process several times
  larger than its budget for a while. A host that needs a hard bound sets the collector's heap limit as well
  (`System.GC.HeapHardLimit` in `runtimeconfig.json`, or `DOTNET_GCHeapHardLimit`), well above the budgets' sum:
  passing that one is an `OutOfMemoryException`, which no script can catch.
- **Weak tables depend on the collector.** An entry with a weak key keeps its value until .NET has collected the key, and
  counts until then. Before refusing for such values, the engine runs a blocking collection, first of young objects and
  then, if that didn't make room, of everything. The second comes at most once per sixteenth of `MaxMemory` allocated, or
  per 16 refusals. `AllowCollect = false` turns both off, as it does for `collectgarbage`; a script that fills a
  weak-keyed table with large values may then be refused memory that a collection would have freed.
- **What scripts give to your objects counts too,** until your code lets go of it and .NET has collected it: Lua values,
  bound objects, and strings and copied collections of 256 bytes or more that a binding, `c.Argument<T>`,
  `value.Convert<T>`, `Invoke` or a table view converted. `player.Inventory = null` frees a table as clearing a global
  does; after letting go of much, call `engine.MeasureMemory()`, so that the engine may collect it when it needs room.
  A bound object counts as 64 bytes, whatever it holds. Here too the engine has .NET collect before it refuses, unless
  `AllowCollect` is false: then a small limit can refuse a script that passes a new table at each call.
- **Only a running script is refused.** What the host allocates between calls counts, but never fails. `engine.Load`
  is the exception: it rejects source that doesn't fit, with "not enough memory" as the message.
- **After a refusal the engine stays usable.** If scripts still hold the memory, drop it as above, or drop the engine.
- **A count hook sees the measuring.** The work is taken from the hook's countdown, so an instruction budget also
  stops a script that keeps the engine measuring. A script's own count hook then runs earlier than its count says.

Host functions take part too. Call `engine.ChargeMemory(bytes)` before allocating something whose size a script chooses.
If the memory outlives the call, let its owner implement `ILuaMemoryHolder`. The engine finds a holder that a userdata
wraps or that is the target of a host function's delegate; register any other with `engine.AddMemoryHolder`. A holder
must report Lua values it got in any way but a conversion, such as `c[0]` or `c.CheckTable(0)`, or they aren't counted.
The same goes for a host's own list of many short strings or small arrays.

### Threads

An engine is not thread-safe: use it from one thread at a time. `CheckedMode` detects violations in testing.

## Compile hot functions

Engines interpret Lua unless they are given a compiler. `LuaIlCompiler`, in the package `Looah.IlTier`, turns functions
that run often into .NET code while the script runs:

```csharp
var options = new LuaEngineOptions();
if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsEnabled)
{
    options = options with { Compiler = new LuaIlCompiler() };
}

var engine = new LuaEngine(options);
var sum = (LuaLoadResult.Loaded)engine.Load("local s = 0 for i = 1, 1e6 do s = s + i end return s", "=sum");
Console.WriteLine(engine.Call(sum.Function).AsNumber()); // 500000500000
```

Keep the `if` as it is. Where .NET can't make code at run time or only interprets it, as on iOS or under NativeAOT, it is
false and scripts run in the interpreter. NativeAOT then leaves the compiler out of the program. A trimmed app can do the same by setting the
feature switch `Looah.IlTier` to false.

- **Scripts behave the same.** Results, error messages, tracebacks and the limits above don't change. One line can: a
  traceback of "not enough memory" shows the last line where that function called something, or none, and compiled code
  can have a later one.
- **What gets faster** is Lua's own work: loops, arithmetic and calls. Time spent in the library or in your functions
  stays as it was.
- **A function is compiled after 1,000 calls or 10,000 iterations** of its loops, and later if it is long. That happens on
  the thread pool while the interpreter goes on. A loop that is already running continues in the compiled code.
  `LuaIlCompilerOptions` has these numbers.
- **An instruction budget works with it.** Under a count hook, functions run in a compiled form that counts, and the hook
  is called at the same instructions as without a compiler. Give it a count of thousands: with a few instructions
  between calls, scripts are mostly interpreted. Under a hook with line, call or return events all code is interpreted.
- **Very long functions are interpreted,** from about 400 to 2,000 Lua instructions, depending on what they do, or from
  about 250 under a count hook. .NET wouldn't optimize code that large. Move a hot loop out of a long function.
- **`MaxMemory` doesn't count compiled code.** `LuaIlCompilerOptions.MaxCodeSize` limits it for each engine, to 32 MB by
  default. Past that, further functions are interpreted.

Engines can share one compiler.

## Compile your scripts with your program

Scripts that you ship can become C# in your build. They then run compiled everywhere, also under NativeAOT and on
platforms that forbid making code at run time. List the files in the project:

```xml
<ItemGroup>
  <AdditionalFiles Include="scripts/**/*.lua" />
</ItemGroup>
```

Mark a class, which gets a property `All` with the scripts of a folder:

```csharp
[LuaScripts("scripts")]
internal static partial class GameScripts;
```

Then load a script by its module name, and let `require` find the others:

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Package(options: new LuaPackageOptions { Scripts = GameScripts.All }));
var main = (LuaLoadResult.Loaded)engine.Load(GameScripts.All["main"]);
Console.WriteLine(engine.Call(main.Function).AsString()); // [start]
```

Here `scripts/main.lua` is `return require("ui.button").label("start")`, and `scripts/ui/button.lua` returns a table with
that function. `scripts/ui/init.lua` would be the module `ui`. `require` finds a script by that name only, while a module
source also takes `ui/button` for the same file.

- **Scripts behave as if loaded from source.** Results, error messages, tracebacks, memory limits, yields and hooks are the
  same.
- **Mods can still replace a script.** `LuaPackageOptions.Overrides` comes first, and overrides are interpreted.
- **The build finds syntax errors.** They are reported at the script's file and line, with the message that `load` would
  give.
- **Debug builds interpret the scripts,** since .NET wouldn't optimize the generated code there. Measure in Release.
- **The script's text is in your program.** The engine compiles it to Lua instructions when it loads the script, and then
  uses the C# made from the same instructions. A library that was built with another version of looah may not have the
  same: its scripts are then interpreted until it is built again.
- **It makes the program larger and the build longer.** Generated C# is many times the size of the Lua text. Compile the
  scripts that take time each frame, and leave data and one-time setup to a module source.
- **Very long functions are interpreted,** from about 500 to 3,000 Lua instructions, depending on what they do. The build
  says so with LUA017, which is a message and not a warning.
- **With an instruction budget, scripts are interpreted.** To run them compiled under a count hook too, add the compiler
  of the last section, where the platform allows it.
- **Files must be UTF-8.** Write other bytes in strings as escapes, such as `"\255"`.

## Give scripts files, a clock or the process

`io` and `os` reach outside the engine, so they are not in `LuaLibraries.Safe`. Each is opened over a port: an
interface the host implements or picks a ready-made adapter for. The script reaches what the port allows and nothing
else.

| Library | Port | Ready-made |
| --- | --- | --- |
| `LuaLibraries.Io(files, options)`: `io` and file handles | `ILuaFileSystem` | `LuaFolder`, `LuaMemoryFileSystem`, `LuaFileSystems.ReadOnly` |
| `LuaLibraries.OsTime(clock)`: `os.time`, `date`, `clock`, `difftime`, `setlocale` | `TimeProvider` | `TimeProvider.System`, or the game's clock |
| `LuaLibraries.OsFiles(files)`: `os.remove`, `rename`, `tmpname` | `ILuaFileSystem` | as for `io` |
| `LuaLibraries.OsEnvironment(environment)`: `os.getenv` | `ILuaEnvironment` | `SystemEnvironment` |
| `LuaLibraries.OsProcess(process)`: `os.execute`, `os.exit` | `ILuaProcess` | `SystemProcess` |

The `os` pieces open separately, so a host can give scripts the date without the process. `os.clock` and `os.time` let
a script measure time, which matters for timing side channels in multiplayer: that is why even the clock is a choice.

```csharp
var files = new LuaMemoryFileSystem(); // or new LuaFolder(modRoot) for a folder on disk
files.AddFile("config.txt", "speed=3\n"u8);
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxBytesWritten = 1 << 20 }));
var chunk = (LuaLoadResult.Loaded)engine.Load("""
    local f = assert(io.open("config.txt"))
    local speed = f:read("*l")
    f:close()
    local log = assert(io.open("log.txt", "w"))
    log:write("loaded ", speed, "\n")
    log:close()
    return select(2, io.open("../secret.txt"))
    """, "=sample");
Console.WriteLine(engine.Call(chunk.Function));            // ../secret.txt: path not allowed
Console.Write(Encoding.UTF8.GetString(files.GetFile("log.txt")!)); // loaded speed=3
```

### Paths

Every path a script passes is checked by `LuaPath.TryNormalize` before a port sees it, the same on every platform. The
port gets a relative path with `/` separators and no `.`, `..` or empty segments. Refused, with `nil, "path not
allowed", 13`:

- absolute paths, and anything starting with `/` or `\`: UNC, `\\?\` and `\\.\` paths;
- any `:`, which covers drives and alternate data streams;
- `..` that would leave the root (`a/../b` is fine);
- a Windows device name as a segment (`CON`, `nul.txt`, `COM1`, `CONIN$` and the rest, in any case);
- a segment ending in a dot or a space, `< > " | ? *`, control bytes and invalid UTF-8;
- a path longer than `LuaPath.MaxLength` (32,767 bytes).

`LuaFolder(root)` maps the path under `root`. It then resolves it as the operating system will, one component at a
time, following symbolic links and junctions. If the result leaves the root, the call is refused the same way. Links
that stay inside work, so a host can link an asset folder into a mod's root. `os.remove` and `os.rename` act on a link
itself, but its target must be inside too. Hard links, bind mounts and mount points are not links, and are the host's
to keep out of the root. On a case-insensitive file system, two different names can be the same file. That is harmless
for confinement, but it can surprise a mod.

The check and the open are separate calls. A program other than the script could swap a component for a link
between them. Scripts can't create links, so this matters only if something else writes into the folder. Don't
point a `LuaFolder` at a directory another untrusted program can write to.

`MaxBytesWritten` bounds the bytes a script writes, but not how many files it creates. With write access to a
`LuaFolder`, a script can create files with `io.open(name, "w")` and `os.tmpname()` until the disk runs out of entries,
and they outlive the engine. Give a mod a folder on a volume with a quota, clear it between sessions, or pass
`LuaFileSystems.ReadOnly(...)` when the mod only needs to read. `LuaMemoryFileSystem` charges every file and directory
against its capacity, so it has no such gap.

`LuaMemoryFileSystem` holds files as byte arrays, up to its capacity (64 MiB by default), past which writes fail with
"No space left on device". Each file and directory also takes `LuaMemoryFileSystem.EntrySize(path)` from it (256 bytes
plus two per character of its path), so a script can't fill the host's memory with empty files or long names either. It suits tests and hosts that serve files from an archive. `LuaFileSystems.ReadOnly(inner)`
refuses every write, removal and rename with "Read-only file system".

### io

`LuaIoOptions` sets the rest:

- **`Input`:** the stream behind `io.stdin`. By default there is none, and reading it gives end of file.
- **`ErrorOutput`:** an `ILuaOutput` for `io.stderr`. By default its text is discarded.
- **`MaxOpenFiles`:** 64 by default. Past it, `io.open` gives "Too many open files".
- **`MaxBytesWritten`:** how far an engine's writes may reach, in total, holes left by `seek` included. Unlimited by
  default. Past it, `write` gives "No space left on device".

`io.stdout` and `io.write` go to the engine's `Output`, as `print` does. Files are bytes, with no line-ending translation
on any platform. Failures are `nil, message, code`, with glibc's texts and error numbers on every platform.

A file a script drops without closing it, such as one an unfinished `io.lines` loop held, is closed by its
[finalizer](#run-finalizers), or when the engine is disposed. At the open-file limit, a function that opens a file first has
.NET collect, unless `AllowCollect` is false. Dispose the engine when the script is done. That flushes and closes all of them
and drops any stream failure (a full disk, a file too large), as 5.1 drops `fclose`'s result when it collects a file, so a
script can't make the host's `Dispose` throw. After `Dispose`, `io.open` gives "Bad file descriptor".

### os

- **`os.time` and `os.date`** read the `TimeProvider`'s UTC time and its `LocalTimeZone`, so a host decides both the
  clock and the zone. `os.date` follows C's `strftime` in the C locale. `%Z` comes from the zone's .NET names, which
  can differ from the C library's abbreviation (Lord Howe Island's, for one) and depend on the UI culture. A host that
  needs exact abbreviations gives its `TimeProvider` a custom `TimeZoneInfo` whose standard and daylight names are them.
- **`os.clock`** is the time since the library was opened, by the same clock.
- **`os.setlocale`** accepts only `"C"`, `"POSIX"` and `""`, and reports the C locale. looah has no other.
- **`os.tmpname`** creates an empty file through the file port and returns its relative path.
- **`os.getenv`** asks the `ILuaEnvironment`. A host that wants to show some variables but not others wraps
  `SystemEnvironment` and returns `null` for the rest.
- **`os.execute`** runs a command through `ILuaProcess.Execute` and returns C's wait status, the exit code times 256,
  as PUC-Rio does on Linux.
- **`os.exit`** calls `ILuaProcess.Exit`. `SystemProcess` ends the process. A host's own implementation can return
  instead: the script then unwinds with a `LuaExitException`, which no `pcall` or coroutine catches. The host catches it
  and reads `Code`.

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.OsTime(TimeProvider.System)); // or a clock that pauses with the game
var chunk = (LuaLoadResult.Loaded)engine.Load("return os.date('!%Y-%m-%d %H:%M', 86400 + 90)", "=sample");
Console.WriteLine(engine.Call(chunk.Function)); // 1970-01-02 00:01
```

`LuaEngine.Own(resource)` ties a resource's lifetime to the engine's: `Dispose` disposes what the engine owns, in
reverse order. The io library uses it for its files, and a host's own library can do the same.

## Load modules

`LuaLibraries.Package(source, options)` adds `require`, `module` and the `package` table of §5.3. Modules come from
an `ILuaModuleSource`, a port with one method, `TryRead(path, maxLength, out source)`:

- **`LuaModuleSources.FromFileSystem(files)`:** reads through any `ILuaFileSystem`, such as a `LuaFolder` or a
  `LuaMemoryFileSystem`. It stops reading past `maxLength`, the engine's `MaxStringLength`.
- **`LuaModuleSources.FromDictionary(...)`:** serves modules held in memory, by path.

```csharp
var modules = LuaModuleSources.FromDictionary(new Dictionary<string, string>
{
    ["util.lua"] = "return { double = function(x) return 2 * x end }",
});
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Package(modules)); // last: package.loaded lists the libraries already open
var chunk = (LuaLoadResult.Loaded)engine.Load("return require('util').double(21)", "=sample");
Console.WriteLine(engine.Call(chunk.Function)); // 42
```

`require` tries `package.loaders` in Lua 5.1's order, so a script that inserts a loader at a position keeps working:

1. `package.preload`, where scripts and hosts put loaders written in Lua.
2. The Lua loader. It tries, by module name:
   - first the host's overrides (`LuaPackageOptions.Overrides`, source bytes by module name, for mods that replace
     a module);
   - then the host's own scripts (`LuaPackageOptions.Scripts`, [compiled with it](#compile-your-scripts-with-your-program));
   - then the module source, through `package.path`.
3. and 4. The C loaders. They always fail and add nothing to the message: looah never loads native libraries, and
   `package.loadlib` says so.

`package.path` defaults to `?.lua;?/init.lua`, with `.` in a module name turned into `/`. `LUA_PATH` isn't read. Every
candidate passes the same path policy as `io` before the source sees it, so a script that sets `package.path` to
`../?.lua` or `/etc/?` finds nothing outside the source. A module that fails to compile gives 5.1's message:
`error loading module 'x' from file 'x.lua':` and the diagnostic.

`package` is not in `LuaLibraries.Safe`, because `module` sets the environment of the Lua function that calls it. A
script that passes `module` to a function the host loaded with an environment of its own would make that function's
environment the module table. Open `Package` for scripts that share the globals.

`LuaLibraries.FileLoading(files, io)` adds `loadfile` and `dofile`. They read through the file port and its path
policy, compile source only, and refuse precompiled chunks. Without a file name they read standard input: pass the
same `LuaIoOptions` given to `LuaLibraries.Io`, and both read the same stream.

## Debugging and hooks

`LuaLibraries.Debug` is the `debug` table of §5.9, without the interactive `debug.debug`. It is not in
`LuaLibraries.Safe`. A script with it can read and change everything on its stack, every function's upvalues and
environment, and every value's metatable, including the ones all strings or numbers share. Give it to development
builds and trusted tools, not to mods.

The same information is host API. A host's own debugger or error reporter doesn't need the library:

- **`LuaCallContext.GetLevel(n)` and `LuaThread.GetLevel(n)`:** the level's `Source`, `ShortSource`, `CurrentLine`,
  `Name` and `NameWhat`, and `GetLocal`/`SetLocal`. A suspended coroutine's levels can be read too, and
  those of one a Lua error ended, until it is dropped: it holds its stack as a suspended one does. One made with
  `coroutine.wrap` gives its stack up when it ends, unless the script got hold of it with `coroutine.running`. Unnamed
  temporaries can be read but not written; a .NET function's level shows its arguments that way, and nothing it pushed.
- **`LuaFunction`:** `Source`, `LineDefined`, `GetUpvalue` and `SetUpvalue`.
- **`LuaEngine.Traceback(thread, message, level)`:** the traceback `debug.traceback` prints.
- **`LuaEngine.CreateNameString(name)`:** the Lua string for one of these names, or for a traceback. Names in Lua source
  are bytes, and .NET strings hold any byte that isn't valid UTF-8 as a lone surrogate, which `CreateString` would turn
  into U+FFFD.

Hooks are per thread, as in Lua 5.1: `LuaThread.SetHook(function, mask, count)`, with `LuaHookMask.Call`, `Return`,
`Line` and `Count`. A thread with no hook runs the interpreter's loop without any hook checks. Setting one switches
the running loop to the hooked form when the .NET function that set it returns, also when it continues with `CallThen`
or is a metamethod. A hook the host sets is inherited by every coroutine created after it; one `debug.sethook` sets
is not, as in PUC-Rio. A coroutine that inherited the host's count hook shares its countdown, so a script can't reset
its budget by starting coroutines.

Call `SetHook` on the thread that runs the engine: before or between calls, or from a .NET function or hook the script
calls. It is not a watchdog for another OS thread, which it doesn't synchronise with. For a time limit, set a count
hook and check your clock inside it.

The hook runs with hooks off, and an error it raises comes out of the hooked instruction. It still runs when the script
is at its call depth, nesting or stack limit: a hook gets a small reserve beyond them, given back when it returns. That
makes a count hook an instruction budget, which needs no `debug` library:

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
var budget = engine.CreateFunction("budget", static (ref LuaCallContext c) =>
{
    c.Error(c.Engine.CreateString("instruction budget spent"), 0);
    return 0;
});
engine.MainThread.SetHook(budget, LuaHookMask.Count, count: 1_000_000);
var chunk = (LuaLoadResult.Loaded)engine.Load("while true do end", "=sample");
LuaCallResult r = engine.TryCall(chunk.Function, [], []);
Console.WriteLine(r.Error.AsString()); // instruction budget spent
```

A script can catch that error with `pcall`, but the hook fires again on the next million instructions, including the
ones after the `pcall`. A host that wants the script to stop for good keeps raising the error once the budget is
spent, or throws a `LuaExitException`, which no `pcall` catches.

## Random numbers

Each engine has its own generator, `engine.Random`, which `math.random` and `math.randomseed` use. Nothing is shared
between engines, so one engine's draws never move another's. The sequence is LuaJIT 2.1's: the same seed gives the
same `math.random()` values as `math.randomseed(seed)` there, and the same `math.random(m, n)` values for integer
bounds within 32 bits (other bounds are truncated to integers, as Lua 5.1 does), and an engine starts as if seeded with `LuaEngineOptions.RandomSeed`
(0 by default, which is also LuaJIT's unseeded state). It is not PUC-Rio's, which uses the C library's `rand()`.

A game that replays or runs in lockstep seeds the engine and saves the generator with its own state:

```csharp
var engine = new LuaEngine(new LuaEngineOptions { RandomSeed = 42 });
engine.Open(LuaLibraries.Safe);
var roll = (LuaLoadResult.Loaded)engine.Load("return math.random(6)", "=roll");
Span<byte> saved = stackalloc byte[LuaRandom.StateSize];
engine.Random.SaveState(saved);         // 32 bytes, the same layout on every platform
double first = engine.Call(roll.Function).AsNumber();
engine.Random.RestoreState(saved);      // the next draws repeat
double again = engine.Call(roll.Function).AsNumber();
Console.WriteLine(first == again);      // True
double r = engine.Random.NextDouble();  // the host can draw from the same stream
```

`RestoreState` throws `ArgumentException` for a state of the wrong length or one no generator can be in.
`math.random` and the arithmetic functions other than `sin`, `cos`, `tan`, their inverses, the hyperbolic functions,
`exp`, `log`, `log10`, `pow` and the `^` operator give the same bits on every platform; those come from the platform's
C library and can differ in the last bit between Windows, Linux and macOS (D-072).
