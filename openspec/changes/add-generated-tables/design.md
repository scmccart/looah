# Design

## Context

The marshaler spike proved that generated copies cost what hand-written ones do (D-013, D-014), and D-030 made copies the default for collections. The spike examined neither a hostile table nor the product's conversions, which need the engine. Governing rules: engine R4, R5, R7 and R9, pure-core R5–R8, types-and-errors R4 and R5, testing R5, R6 and R9.

## Goals / Non-Goals

**Goals:** a copy equal to the hand-written one in time and bytes; errors that name the place; no table that crashes or hangs a host.

**Non-Goals:** running a script's metamethods during a conversion; preserving shared references or cycles.

## Decisions

### D1. Every conversion is a marshaler type, and they compose
`ILuaMarshaler<T>` (D-014) is the one contract. The runtime has marshalers for the types `LuaConvert<T>` converts, for bindings and for each collection. A collection's takes its element's as a type argument: `LuaListMarshaler<Item, Item.LuaShape>`. The generator only names a type, so it writes no code per collection, and nesting needs nothing more.
- They are structs, so each combination is compiled for itself, without a lookup or a virtual call.
- **Alternative:** a generated loop per member. More code in every host, and the same bounds repeated in it.

### D2. Reading goes through a `LuaReading`
`TryFromLua(ref LuaReading reading, LuaValue value, out T result)`. The reading has the engine, how deep the conversion is, how many entries it may still take, and, once something failed, where and why. It lives on the stack, so an exception from a host's marshaler leaves nothing behind.
- **Alternative:** keeping that state in the engine. An exception, or a failure nobody asked about, would leave it wrong for the next conversion.

### D3. What a script's table can cost is bounded
- **Depth:** `MaxNesting`, the limit .NET calls already have. A cyclic table ends there. `RuntimeHelpers.EnsureSufficientExecutionStack` guards what a reading can't see, such as a host's converter that starts another, and .NET object graphs with cycles on the way out.
- **Entries:** `LuaEngineOptions.MaxConvertedEntries`, 10 million by default, for one conversion in all. `t.a = t; t.b = t` doubles with each level, so depth alone would let it run for ever, and no hook can interrupt a conversion.
- **Memory:** a collection's storage is charged before it is allocated. A list's length is checked against the entries the table has, as a border can lie far beyond them (`t[2^30] = 1`).

### D4. Conversions are raw
Keys are read and written without metamethods, so no script code runs during a conversion and a table can't change under it. A config that inherits defaults through `__index` must be flattened by the script.

### D5. Shapes
`[LuaTable]` generates the nested struct `LuaShape`, an `ILuaMarshaler<T>`.
- **Members:** public instance properties and fields that can be both read and set, base classes' first. `[LuaIgnore]` leaves one out. `[LuaMember]` renames one, or adds one that is private or can only be read, which then is only written to the table. Names follow the assembly's policy (D-086).
- **Making one:** the constructor without parameters, or else the only constructor there is, whose parameters are matched to members by name.
- **Missing keys (D-013):** a member keeps the value it has in a new object. A `required` member and a constructor parameter without a default must be present, unless nullable. nil and a missing key are the same thing in Lua.
- **`init` members:** they can be set only while the object is made, where one can't be skipped. One that isn't `required` and has an initializer is therefore a build error, as its initializer would be lost.
- **Other keys** are ignored. `[LuaTable(UnknownKeys = LuaUnknownKeys.Error)]` refuses them, and a member marked `[LuaExtra]`, a `LuaTable`, gets them.
- **Keys are made once per engine and shape,** found by an index per type as bindings are, so that a lookup compares references.

### D6. Collections
- A list is the entries 1 to n. A nil among them is an error at its index unless the element can be nil. A table that has only other keys isn't a list: that is an error, where the spike gave an empty one.
- A dictionary's keys may be strings, numbers, enums, `bool` or `char`.
- `IList<T>`, `IDictionary<TKey, TValue>` and `[LuaCollectionView]` are left for views (D-030), and are refused until then.

### D7. Errors name the place
The path is built only once something failed, from the inside out: `stats.strength`, `items[3]`. It appears in the three messages there are: of an argument, of an assignment and of a call's result.

## Failure cases

| Case | Result |
| --- | --- |
| Wrong type inside a table | a Lua error that names the place; the object isn't changed |
| Cyclic, exponential or enormous table | "table too large to convert" or "tables nested too deeply to convert", as a Lua error |
| Shape with no usable constructor, a lost initializer, a member that can't convert | build error at the class or member |
| Cyclic .NET objects | an exception, not a stack overflow |

## Risks

- **Reference-type elements share code** in .NET, so a list of strings may be slower than a hand-written loop. → Benchmarked against one.
- **A copy looks like the host's list to a script,** which may change it and see no effect. → The guide says so. Views and the warning come next.
