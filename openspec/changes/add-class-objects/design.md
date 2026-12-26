# Design

## Context

A binding (D-085, D-086) says how a class's objects look to one engine's scripts. D-030 planned "class tables" for what belongs to the class itself, with a `__type` field that names the type. D-029 planned generic methods with a leading type argument.

## Decisions

### D1. A class object is a userdata

Its members are a second `LuaObjectBinding`, private to the first and made when it is first needed. The userdata's object is the instance binding, so nothing a script can write passes for one.

A table, as in D-030, would be shared by all scripts of an engine: one mod could replace `Player.new` for the others, or set `__type` to pass one class off as another. An empty proxy table can still be filled with `rawset`. The cost of a userdata is that `pairs(Player)` doesn't work.

- `getmetatable(Player)` gives `"class Player"`, which is also the name in messages.
- An unknown member reads as nil, and assigning to one is an error, as for objects.
- Methods are called with a dot: argument 0 is the first parameter.

### D2. Static members aren't inherited

`Boss.new` must not make a `Monster`, and a class object that accepted its base's names could not define its own `new`. C# doesn't treat statics as polymorphic either. So the names of the two sides are independent too: an object's `count` and the class's `count` don't clash.

### D3. Constructors are `new`

`[LuaMember]` on a constructor gives `new`, whatever the naming policy, or the name it is given. A marked static method `New` is an overload of it. `[LuaInclude("new")]` takes the accessible constructors of a class the host doesn't own: `new` is a C# keyword, so hardly any member has that name. Refused, at the constructor: an abstract class, and `required` members that the constructor doesn't set, as the generated call couldn't compile.

### D4. Which side a member of a binding class is on

In a `[LuaBinding]` class, a static method marked `[LuaMember]` takes the object first and is a method of objects. A static property or field can't take an object, so it belongs to the class object. `[LuaMember(Static = true)]` puts a method there. In a `[LuaObject]` class the member itself says so, and `Static = true` is an error.

### D5. An enum is a new plain table each time

Scripts want `pairs(Color)`, and it holds only strings and numbers. `ColorLua.CreateTable(engine)` returns a new one per call, so a host can give each mod its own. The values are numbers, as enums convert (D-085).

### D6. A type argument is an ordinary argument

Each `[LuaGeneric]` closes the method once, and the closed methods are overloads. Their type arguments come first, in order, and take a class object of the type or its name in C#'s short form, such as `"int"`. The overload order tries them before other parameters; two with different types are apart. With one closed method the argument is still needed, so that adding a second type changes no script.

Constraints are checked by the generator, as C# would report them in code the host didn't write.

## Risks

- **A script can make any number of objects.** Each counts as 64 bytes, whatever the .NET object holds, as D-090 has it. The guide says so, and that a constructor that allocates much should charge for it.
- **Constraint checking is written by hand,** as Roslyn has no public API for it. What it misses is the compiler's error in the generated file.
