# Tables and collections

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

Register it to use the type in calls and globals. A configuration file is then a chunk that returns a table:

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
  script can't make collide. To use a copy in a call, register its marshaler, from the
  namespace `Looah.Interop`: `engine.RegisterMarshaler<int[], LuaArrayMarshaler<int, LuaValueMarshaler<int>>>()`.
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
engine.Run("unit = { name = 'Ada', level = 7, at = { x = 1, y = 2 } }");
var unit = new UnitView(engine, engine.GetGlobal<LuaTable>("unit"));
unit.Level++;
unit.At.X = 5;
LuaValue sum = engine.Run("return unit.level + unit.at.x");
Console.WriteLine($"{unit.Name} {unit.Title ?? "no title"} {sum}"); // Ada no title 13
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
- **Calling it allocates nothing** for numbers, booleans, enums and looah's own types, unless the method returns a task.

#### Methods that take time

If a method returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>`, the script's function runs as a
[job](coroutines.md#jobs-that-wait-for-time-and-for-net), so it can wait for time and for .NET tasks. Register the interface with the
scheduler that runs it:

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

- **Each interface has one scheduler in an engine.** Two interfaces can have different ones, such as one for the game, which you don't tick while
  it is paused, and one for menus.
- **Register it even if you only use it in a bound method's parameter.** Such a parameter converts without that, but calling a method that returns
  a task is then an `InvalidOperationException`.
- **What the script does wrong fails the task,** also a missing function, and isn't thrown by the call. If you don't await the task, you
  don't see the error.
- **A script can make its tables point at each other.** An `async` body of yours that calls itself through them more than once, as with
  `Task.WhenAll`, needs a depth limit of its own.
- **The task is that of `RunAsync`,** so the same holds for what runs after your `await`, and for blocking on it. To stop such a job, dispose its
  scheduler.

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
- **Give a dictionary with number keys `LuaMarshal.KeyComparer<TKey>()`** (in `Looah.Interop`) if scripts can add to it. .NET
  hashes a number to itself, so a script could choose keys that collide and make every lookup slow. String keys need nothing.
- **Reading and assigning allocate nothing** beside what an element needs, and a `for` over a list doesn't either. String
  keys are free in a `Dictionary` itself, up to 128 bytes long; others make a .NET string at each use. A `for` over a
  dictionary allocates its iterator, which isn't disposed if the script leaves the loop early.
- **To use a view in a call,** register its marshaler:
  `engine.RegisterMarshaler<IList<int>, LuaListViewMarshaler<IList<int>, int, LuaValueMarshaler<int>>>()`. Views whose
  elements differ, if only as `string` and `string?`, aren't accepted for each other.
- **For other members or names,** write a `[LuaBinding(typeof(List<Item>))]`: it replaces the copies and views of the type,
  but for those marked `[LuaCollectionView]`.
