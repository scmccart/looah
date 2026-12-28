# .NET objects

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

Give scripts an object as a global:

```csharp
var engine = new LuaEngine();
var player = new Player();
engine.SetGlobal("player", player);
LuaValue health = engine.Run("player.health = 5 player:heal(3) return player.health");
Console.WriteLine(health.AsNumber()); // 8
```

`Invoke`, `GetGlobal<Player>` and `c.Argument<Player>(i)` take and give the class too, and nothing has to be registered. For a
`LuaValue`, to put in a table for example, write `engine.Binding<Player.LuaBinding>().ToLua(player)`. The engine makes one of
each binding.

- **Names are snake_case to scripts:** `MaxHealth` is `max_health`. `[LuaMember("hp")]` gives another name, and
  `[assembly: LuaNaming(LuaNaming.AsDeclared)]` or `CamelCase` another rule.
- **A derived class marked `[LuaObject]` adds to its base.** An object is one value to scripts, with all its own class
  offers, whatever type a member declares. A derived class that isn't marked looks like its base. It can't redefine a member
  of its base's; an override of a marked member needs no mark.
- **A C# operator can be a metamethod,** as can any static method: put `[LuaMetamethod(LuaMetamethod.Add)]` on it.
- **A type converts** if it is a number, a string, `bool`, `char`, an enum, one of looah's own types such as `LuaTable`, a
  class with a binding, or something [copied to a table](tables.md#exchange-tables). For others, write an `ILuaMarshaler<T>` and name it in `[LuaMarshal(typeof(...))]` on the member or
  parameter, or in `[assembly: LuaDefaultMarshaler(typeof(...))]`.
- **A method can take `ref LuaCallContext`** alone and return its number of results, to read any arguments itself.
- **What can't be bound is a build error** at the member.

## Bind a class you can't change

Mark a partial class as the binding of the other:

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

The class doesn't know this binding, so register it: `engine.RegisterBinding<Version, VersionBinding>()`. Then `SetGlobal`,
`GetGlobal`, `Invoke` and `c.Argument<Version>(i)` take and give a `Version`.

`Extends = typeof(...)` names the binding of a base class, whose members this one then adds to. To **hide** members from some
scripts, use a second binding that extends nothing: a binding accepts the objects of those that extend it, so a script could
get back what one of them left out. Give scripts the object as `engine.Binding<ThatBinding>().ToLua(value)`, which `SetGlobal`
takes: with the object itself, `SetGlobal` uses the class's own binding, and shows everything.

## Overloads and other parameters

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

- **The narrowest overload that takes the arguments is called,** wherever it is declared: `int` before `long` before
  `double`, `char` before `string`, a class before its base, a `[LuaTable]` type before a list, a dictionary and then
  `LuaTable`, and `LuaValue` last. Earlier parameters decide before later ones. As elsewhere, `"10"` isn't a number. A
  `[LuaTable]` type without required members takes any table, and so hides the overloads for lists.
- **Two overloads that a call can't tell apart are a build error,** such as `Give(float)` and `Give(double)`. Give one another name.
- **If none fits,** the script gets an error such as `no overload of 'find' takes (boolean): expected (integer) or
  (string [, integer])`.
- **A `[LuaDefaultMarshaler]` of your own is tried before all else.** One that takes any value hides the overloads after it.
- **Nil or no argument gives an optional parameter its default.** Trailing nils don't count as arguments, so an overload
  isn't picked by them.
- **`out` and `ref` parameters are further results,** after the method's own. An `out` parameter takes no argument.
- **A span makes no garbage** for up to 2,000 numbers. A `Span<T>` is written back to the script's table when the method
  returns, and not if it throws, so it can't be one of copied tables. `ReadOnlySpan<char>` and `ReadOnlySpan<byte>` take a string.
- **`params` can be an array or a `ReadOnlySpan<T>`.** An array is new at each call.
- **`[LuaInclude]` takes all of a method's overloads.** To pick one, list its types:
  `[LuaInclude("Parse", Parameters = new[] { typeof(string) })]`.

## Give scripts a class, an enum or a generic method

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

## Events and callbacks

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

- **.NET's rules apply.** A function added twice is called twice, and removing it takes one away. Removing one that isn't
  there does nothing. Only a function can be added, not a table with `__call`.
- **Set `HandlerError`.** It gets the Lua errors of handlers and callbacks, and the delegate then returns the default of its
  type. Without it they are thrown to the code that raised the event, and the handlers after it aren't called. If a handler
  raises another event, an error in that one's handlers is the first handler's error, which it can catch with `pcall`.
- **Disposing the engine takes its handlers off the events,** so a mod can be reloaded while your objects live on. A delegate
  you kept yourself does nothing from then on, while calling a `LuaFunction` throws an `ObjectDisposedException`. An object to
  which scripts added more than 16,384 handlers keeps them, as taking them off could take hours. They do nothing either, and nor do those added through a view object that is gone.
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

## What scripts see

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

`engine.CreateUserdata(value)` wraps an object that scripts only pass around.

## Without the generator

A binding is a class that can be written by hand, for what the attributes don't cover. Its base class is in the namespace
`Looah.Interop`:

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

- **Register it** as any binding that isn't generated with its class: `engine.RegisterBinding<Door, DoorBinding>()`.
- **For a collection, override `GetItem` and `SetItem`,** which get the keys that aren't members' names.
- **For the class object,** call `DefineStaticMethod` and `DefineStaticProperty`, and override `GetStaticProperty` and
  `SetStaticProperty`. A constructor is a static method named `new`. Argument 0 is the first one a script passes.
- **`extends`,** a parameter of the base constructor, names the binding of a base class. What `GetItem` and `SetItem` refuse
  is no restriction then, as a script can use the object through the base's binding.
