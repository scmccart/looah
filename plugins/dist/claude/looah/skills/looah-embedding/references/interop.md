# Exposing .NET to Lua, and Lua to .NET

Each sample compiles and runs as shown. All types are in the namespace `Looah`, and all marked types must be `partial`, except enums and interfaces.

## Contents

- Objects, overloads and other parameters
- Class objects, enums and generic methods
- Events and callbacks
- Modules, and single functions
- Tables: copies, views and contracts
- Collections that scripts change
- What converts

## Objects, overloads and other parameters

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
engine.SetGlobal("shop", new Shop());
LuaValue answers = engine.Run(
    """
    local found, price = shop:try_get_price("rope")
    local prices = { 3, 1, 2 }
    shop:sort(prices)
    return shop:find(2) .. ", " .. shop:find("rope") .. ", " .. price .. ", " .. shop:pack("box", "a", "b") .. ", " .. prices[1]
    """);
Console.WriteLine(answers.AsString()); // shelf 2, 1 rope, 1.5, box: a+b, 1
```

- For a `LuaValue` of an object, to put in a table for example: `engine.Binding<Shop.LuaBinding>().ToLua(shop)`.
- `out` and `ref` parameters are further results. A `Span<T>` is written back to the script's table.
- Two overloads that a call can't tell apart, such as `Give(float)` and `Give(double)`, are a build error.
- A C# operator or a static method can be a metamethod: `[LuaMetamethod(LuaMetamethod.Add)]`.
- `[LuaMember("hp")]` gives another name.
- A derived class needs its own `[LuaObject]` to add members. An override of a marked member needs no mark.

For a class you can't change:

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

Here the class itself is the binding. Register it once, `engine.RegisterBinding<Version, VersionBinding>()`, and then `SetGlobal`, `GetGlobal`,
`Invoke` and `c.Argument<Version>(i)` take and give a `Version`. Without it they throw an `InvalidOperationException`.

## Class objects, enums and generic methods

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
engine.SetGlobal("Spell", engine.Binding<Spell.LuaBinding>().ClassObject);
engine.SetGlobal("Element", ElementLua.CreateTable(engine));
engine.SetGlobal("caster", new Caster());
LuaValue result = engine.Run(
    """
    local dark = Spell.new(Element.dark_matter, 3)
    local both = Spell.combine(dark, caster:get(Spell))
    return both.power .. " of " .. Spell.max_power .. ", " .. caster:get("string")
    """);
Console.WriteLine(result.AsString()); // 7 of 9, a wand
```

Scripts reach constructors and static members only if you give them the `ClassObject`.

## Events and callbacks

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
engine.SetGlobal("boss", boss);
LuaValue log = engine.Run(
    """
    local log = "hit for"
    local function on_damaged(amount) log = log .. " " .. amount end
    boss:add_damaged(on_damaged)
    boss:hit(3)
    boss:remove_damaged(on_damaged)
    boss:add_damaged(function() error("no more", 0) end)
    return boss:check(function(health) return health == 7 end) and log
    """);
Console.WriteLine(log.AsString()); // hit for 3
boss.Hit(1); // script: no more
engine.Dispose();
boss.Hit(1); // the script's handler is gone
```

- Raise events on the engine's thread. A handler can't yield.
- Disposing the engine takes its handlers off. A delegate of a script's function that you kept does nothing then.

## Modules, and single functions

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
LuaValue result = engine.Run(
    """
    for i = 1, game.max_players / 4 do game.spawn("orc", i) end
    return game.distance(3, 4) + float.cbrt(8)
    """);
Console.WriteLine(result); // 7
Console.WriteLine(string.Join(", ", spawned)); // 1 orc, 2 orc
```

A property, or a field that can change, is a build error in a module: make it a method.

A function written by hand reads its arguments from a `LuaCallContext`:

```csharp
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.SetGlobal("take", engine.CreateFunction("take", static (ref LuaCallContext c) =>
    c.CheckNumber(0) > 10 ? c.Raise(c.Engine.CreateString("not enough gold"), level: 1) : c.Return(true)));
LuaValue error = engine.Run("local ok, message = pcall(function() take(50) end) return message");
Console.WriteLine(error.AsString()); // script:1: not enough gold
```

- `CheckNumber(0)` and its like raise Lua's usual messages. The first argument is number 0.
- `return c.Return(…)` gives results. `return c.Raise(value, level)` raises an error cheaply. `c.ThrowError(…)` throws one.
- Make the lambda `static`, so that it holds on to nothing by accident.

## Tables: copies, views and contracts

A copy, for configuration and other data:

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

```csharp
var engine = new LuaEngine();
engine.RegisterMarshaler<Level, Level.LuaShape>();
LuaFunction file = engine.LoadOrThrow("return { name = 'Cave', spawns = { { kind = 'bat', x = 1, y = 2 } } }", "@cave.lua");
Level level = engine.Invoke<Level>(file);
Console.WriteLine($"{level.Name} {level.Width} {level.Spawns[0].Kind}"); // Cave 80 bat
LuaFunction wrong = engine.LoadOrThrow("return { name = 'Cave', spawns = { { kind = 'bat', x = 1 } } }", "@mine.lua");
try
{
    engine.Invoke<Level>(wrong);
}
catch (LuaException e)
{
    Console.WriteLine(e.Message); // result #1 of main chunk mine.lua: 'spawns[1].y' is nil: a number was expected
}
```

An interface that a script's table implements, for behaviours and plugins:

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
LuaFunction script = engine.LoadOrThrow(
    """
    local Goblin = {}
    Goblin.__index = Goblin
    function Goblin:score(distance, target) return self.greed / distance + #target end
    return setmetatable({ name = "Grub", greed = 10 }, Goblin)
    """,
    "@goblin.lua");
IEnemy enemy = engine.Invoke<IEnemy>(script);
enemy.OnTick(0.1);
Console.WriteLine($"{enemy.Name} {enemy.Score(5, "you")}"); // Grub 5
```

If a method of the interface returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>`, the script's function runs as a job (see `jobs.md`) and can
wait. Give the scheduler when you register it:

```csharp
[LuaContract]
public interface IDoor
{
    Task<int> Open(double seconds);
}
```

```csharp
var engine = new LuaEngine();
var scheduler = new LuaScheduler(engine);
engine.Open(scheduler); // gives scripts wait
engine.RegisterContract<IDoor, IDoorLua>(scheduler);
LuaFunction script = engine.LoadOrThrow(
    """
    local door = { creaks = 3 }
    function door:open(seconds)
      wait(seconds)
      return self.creaks
    end
    return door
    """,
    "@door.lua");
IDoor door = engine.Invoke<IDoor>(script);
Task<int> opened = door.Open(2); // runs until the script waits
scheduler.Tick(1);
Console.WriteLine(opened.IsCompleted); // False
scheduler.Tick(1);
Console.WriteLine(opened.Result); // 3
```

The script's errors fail the task, also a missing function, and aren't thrown by the call: await it, or the error is lost.

A view, to read or change single entries of a table in place:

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
engine.Run("unit = { name = 'Ada', level = 7, at = { x = 1, y = 2 } }");
var unit = new UnitView(engine, engine.GetGlobal<LuaTable>("unit"));
unit.Level++;
unit.At.X = 5;
LuaValue sum = engine.Run("return unit.level + unit.at.x");
Console.WriteLine($"{unit.Name} {unit.Title ?? "no title"} {sum}"); // Ada no title 13
```

- Names are `snake_case` in the table too: `MaxHealth` is `max_health`.
- Copies and views ignore metamethods. Contracts find members through `__index`.
- A missing or wrong entry is a `LuaException` that names its place.

## Collections that scripts change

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
engine.SetGlobal("camp", camp);
engine.Run(
    """
    local notes, stock = camp.notes, camp.stock
    notes[#notes + 1] = "rained"            -- or notes:insert("rained")
    stock.rope = stock.rope + 1
    stock.lamp = nil                        -- removes the entry
    for i, note in notes:iter() do stock[note] = i end
    """);
Console.WriteLine($"{string.Join(", ", camp.Notes)}; {string.Join(", ", camp.Stock)}"); // arrived, rained; [rope, 3], [arrived, 1], [rained, 2]
```

- `pairs`, `ipairs` and `table.*` don't work on views. Scripts use `v:iter()`, `v:insert(x)` and `v:remove(i)`.
- A plain `List<T>` property is copied at each read, and the build warns of it (LUA009).
- A dictionary with number keys that scripts can add to needs `LuaMarshal.KeyComparer<TKey>()`, from `Looah.Interop`.

## What converts

Numbers, `string`, `bool`, `char`, enums, `LuaValue` and looah's other types, bound classes, `[LuaTable]` types, contracts, lists and dictionaries
of these, and delegates as parameters. For anything else, write an `ILuaMarshaler<T>` and name it in `[LuaMarshal(typeof(…))]` or
`[assembly: LuaDefaultMarshaler(typeof(…))]`.

Conversions are strict: a number becomes an `int` only if it is whole and fits, nil only something nullable, and `"10"` is no number.

`SetGlobal`, `GetGlobal`, `Invoke` and `c.Argument<T>` take a `[LuaObject]` class as it is. These types must be registered with the engine first:
`RegisterBinding<X, XBinding>()` for a class bound with `[LuaBinding(typeof(X))]` or by hand,
`RegisterMarshaler<X, X.LuaShape>()` for a `[LuaTable]`, `RegisterMarshaler<X, X.LuaView>()` for a `[LuaTableView]`, or `RegisterContract<IX, IXLua>()`, with the scheduler if a method returns a task.
For an array of numbers it is `RegisterMarshaler<int[], LuaArrayMarshaler<int, LuaValueMarshaler<int>>>()`, with `using Looah.Interop;`; a list as a member of a `[LuaTable]` type is
simpler. Types of bound members need none.
