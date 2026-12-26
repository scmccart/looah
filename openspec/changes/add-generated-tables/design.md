# Design

## Context

The marshaler spike proved that generated copies cost what hand-written ones do (D-013, D-014), and D-030 made copies the default for collections. The spike examined neither a hostile table nor the product's conversions, which need the engine. Governing rules: engine R4, R5, R7 and R9, pure-core R5–R8, types-and-errors R4 and R5, testing R5, R6 and R9.

## Goals / Non-Goals

**Goals:** a copy that costs what a hand-written one does, but for its bounds, and allocates the same; errors that name the place; no table that crashes or hangs a host.

**Non-Goals:** running a script's metamethods during a conversion; preserving shared references or cycles.

## Decisions

### D1. Every conversion is a marshaler type, and they compose
`ILuaMarshaler<T>` (D-014) is the one contract. The runtime has marshalers for the types `LuaConvert<T>` converts, for bindings and for each collection. A collection's takes its element's as a type argument: `LuaListMarshaler<Item, Item.LuaShape>`. The generator only names a type, so it writes no code per collection, and nesting needs nothing more.
- They are structs, so each combination is compiled for itself, without a lookup or a virtual call.
- **Alternative:** a generated loop per member. More code in every host, and the same bounds repeated in it.

### D2. Reading goes through a `LuaReading`
`TryFromLua(ref LuaReading reading, LuaValue value, out T result)`. The reading has the engine, how deep the conversion is, how many entries it may still take, and, once something failed, where and why. It lives on the stack, so an exception from a host's marshaler leaves nothing behind. A marshaler that could be one of several calls them with `LuaReading.Try`, which forgets the failure and the depth of one that fails, but not its cost.
- **Alternative:** keeping that state in the engine. An exception, or a failure nobody asked about, would leave it wrong for the next conversion.

### D3. What a script's table can cost is bounded
- **Depth:** `MaxNesting`, the limit .NET calls already have. A cyclic table ends there. `RuntimeHelpers.EnsureSufficientExecutionStack` guards what a reading can't see, such as a host's converter that starts another, and .NET object graphs with cycles on the way out.
- **Entries:** `LuaEngineOptions.MaxConvertedEntries`, 10 million by default, for one conversion in all. `t.a = t; t.b = t` doubles with each level, so depth alone would let it run for ever, and no hook can interrupt a conversion.
- **Empty slots:** visiting a table counts by its slots too, or one with a million empty ones, converted many times over, would cost hours and no entries.
- **Memory:** a collection's storage is charged before it is allocated, and one conversion makes no more than `MaxMemory` in all, as the engine can't see what it has made so far. Strings and objects count only towards that total. A list's length is checked against the slots the table has, as a border can lie far beyond them (`t[2^30] = 1`).
- **Colliding keys:** .NET's hash of a number is its value, or its halves combined, so a script can choose numbers that collide. A dictionary with more than 32 number or enum keys hashes them with the process's secret (D-082).

### D4. Conversions are raw
Keys are read and written without metamethods, so no script code runs during a conversion and a table can't change under it. A config that inherits defaults through `__index` must be flattened by the script.

### D5. Shapes
`[LuaTable]` generates the nested struct `LuaShape`, an `ILuaMarshaler<T>`.
- **Members:** public instance properties and fields that can be both read and set, base classes' first. `[LuaIgnore]` leaves one out. `[LuaMember]` renames one, or adds one that is private or can only be read, which then is only written to the table. Names follow the assembly's policy (D-086).
- **Making one:** the constructor without parameters, or else the only constructor there is, whose parameters are matched to members by name. A struct always has one without, so the only one it declares comes first if its parameters match.
- **Missing keys (D-013):** a member keeps the value it has in a new object. A `required` member and a constructor parameter without a default must be present, unless nullable. nil and a missing key are the same thing in Lua.
- **`init` members:** C# sets them only in an initializer, where one can't be skipped, and a default can come from an initializer, a constructor or a base class. So an optional one is set after the object is made, by its own setter, through an `UnsafeAccessor`: no reflection, and safe under NativeAOT. That can't name a member of a generic base class's instance, where an optional `init` member is a build error.
- **Abstract classes** can be marked, so that their members can be. They get no conversion.
- **Other keys** are ignored. `[LuaTable(UnknownKeys = LuaUnknownKeys.Refuse)]` refuses them, and a member marked `[LuaExtra]`, a `LuaTable`, gets them.
- **Keys are made once per engine and shape,** found by an index per type as bindings are, so that a lookup compares references.

### D6. Collections
- A list is the entries 1 to n. A nil among them is an error at its index unless the element can be nil. n is Lua's `#`, or the last value in the table's array part if that is further, as `#` may stop at the first nil. Nils at the end are lost. A table that has only other keys isn't a list: that is an error, where the spike gave an empty one.
- A dictionary's keys may be strings, numbers, enums, `bool` or `char`, or a type a host's marshaler converts, but not a shape, of which each conversion makes another table. Two keys that become one, as rounding can make them, are an error.
- A collection type the host has bound (`[LuaBinding(typeof(List<Item>))]`) goes through its binding and isn't copied.
- `IList<T>`, `IDictionary<TKey, TValue>` and `[LuaCollectionView]` are left for views (D-030), and are refused until then.

### D7. Errors name the place
The path is built only once something failed, from the inside out: `stats.strength`, `items[3]`. It appears in the three messages there are: of an argument, of an assignment and of a call's result.

## Failure cases

| Case | Result |
| --- | --- |
| Wrong type inside a table | a Lua error that names the place; the object isn't changed |
| Cyclic, exponential or enormous table | "table too large to convert" or "tables nested too deeply to convert", as a Lua error |
| Shape with no usable constructor, a required member that isn't read, a member that can't convert | build error at the class or member |
| Cyclic .NET objects | an exception, not a stack overflow |

## Risks

- **Reference-type elements share code** in .NET, so a list of strings may be slower than a hand-written loop. → Benchmarked against one.
- **A copy looks like the host's list to a script,** which may change it and see no effect. → The guide says so. Views and the warning come next.
