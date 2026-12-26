# Design

## Context

D-029 decided how overloads are ranked and how parameters cross, from a spike on stand-in types. The product's conversions are marshalers that bound what a script can cost (D-087) and tell the memory limit what the host keeps (D-090). Governing rules: engine R4, R5, R14; pure-core R5–R8; types-and-errors R4; testing R5, R6, R9.

## Goals / Non-Goals

**Goals:** the overload a script gets is decided by rules a host can read, and never depends on the order of declaration; a method with one signature costs what it did; picking among scalar overloads allocates nothing.

**Non-Goals:** C#'s own overload rules, which rest on static types Lua doesn't have; coercion.

## Decisions

### D1. The number of arguments
Lua doesn't tell a missing argument from nil in most uses, so trailing nils don't count. An overload takes from *min* to *max* arguments: *min* is up to its last parameter that needs a value (no default, not nullable), *max* is all of them, or unlimited with `params`. `out` parameters take none, and `params` gets no trailing nils.
- More arguments than any overload takes is an error, as the script's intent can't be known. A method without overloads ignores extra arguments, as Lua functions do, and as before.
- An operator's metamethod always gets its operands, so there the number isn't looked at.

### D2. One order, fixed at build time
Overloads are tried in an order given by their parameters from left to right, the narrower first:

| Values | Order |
| --- | --- |
| Any | a host's own marshaler, before all else, as only it knows what it takes |
| Numbers | integers and enums up to 32 bits, 64-bit integers, then `float`, `double`, `decimal` |
| Strings | `char`, then `string`, `LuaString` and spans of `char` and `byte` |
| Tables | `[LuaTable]` types, lists, dictionaries, then `LuaTable` and `[LuaTableView]` types, which take any table |
| Objects | a class before its bases and interfaces, then `LuaUserdata` |
| Any | `LuaObject`, then `LuaValue` |

If all of them tie, the one with fewer parameters comes first, then the one without `params`.
- **Ambiguous** is a pair that some number of arguments can't tell apart: at each of those positions both take the same values, or both take nil, and neither is narrower. That is LUA003, and names the number of arguments. A host then gives one another name.
- **Alternatives:** the order of declaration, which changes with a refactoring; scoring candidates when called, which costs time at each call and reports nothing at build time.

### D3. Trying is converting
An overload is tried by converting its arguments. The first for which all convert is called. So nothing is converted twice, and a list of the wrong elements falls through to the next. Within an overload, scalars and objects are converted before strings, and strings before tables, whatever their position: a mismatch is then mostly found before anything is allocated.
- **If no other overload takes as many arguments as an overload does,** its arguments convert as those of a method without overloads, whose errors say what is wrong with which argument.
- **If none fits:** `no overload of 'add' takes (string, boolean): expected (integer) or (number, string)`. It is raised without a .NET exception (`Raise`).

### D4. The call reaches the marked method
Each argument has exactly its parameter's type, so C# prefers the marked method to any sibling in the same class. What remains is a method of a base class, or an override, which C# ignores if a class further down has a sibling that fits. Then the object is cast to the class that first declared the method. A static method's first argument is cast to its parameter's type.

A cast doesn't help if the first declaration is protected, obsolete as an error, or returns another type than a covariant override, nor against a sibling with a higher `[OverloadResolutionPriority]`. If such a sibling takes the marked method's arguments, that is LUA004: calling an unmarked method silently would let scripts reach what the host didn't expose.

### D5. Results
The return value comes first, then `ref` and `out` parameters in order. `bool TryGet(string key, out int value)` gives `true, 5` or `false, 0`. There is no rule that hides the value after `false`: the generator can't know what it means.

### D6. Lists in buffers
A span can't outlive the call, so its buffer comes from .NET's shared pool and goes back when the method returns or throws. That is for plain values up to 16 KB. The memory limit doesn't see a pooled buffer, and scripts can nest calls that each hold one (engine R4). Longer ones, and those with references in them, are arrays that are charged and counted while the call uses them.
- A `Span<T>` of shapes or collections is LUA004: storing the copies back would replace the script's tables, with their metatables and other keys.
- Reading is bounded as for lists (D-087). `Span<T>` takes only a table, and its elements are stored back once the method returns, not if it throws. `ReadOnlySpan<T>` also takes a view of a list.
- `params T[]` is a new array, as the method can keep it.
- `[LuaMarshal]` on a span or `params` parameter names the elements' marshaler.

### D7. Including a foreign method takes all of its overloads
As C# sees them: of the bound class and its bases, without those that are overridden or hidden. One that can't be bound, or a pair that is ambiguous, is an error as elsewhere. `Parameters` then picks the wanted ones, each with a name of its own if need be. Leaving out silently what can't be bound would hide mistakes.

## Failure cases

| Case | Result |
| --- | --- |
| Overloads that some number of arguments can't tell apart | LUA003 at the later one |
| A property, or a method that takes the call context, with the name of another member | LUA003 |
| A `params` collection other than `T[]` and `ReadOnlySpan<T>`; a span by reference; a `Span<T>` of what is copied; `__arglist` | LUA004 |
| A method that C# would pass over for another, whatever the cast | LUA004 |
| Method that returns a span | LUA001 |
| `Parameters` that no method has | LUA006 |

## Risks

- **A host's marshaler that takes anything** hides the overloads after it. → Documented; such a marshaler can't be known at build time.
- **More code per method.** → Only what a method uses is printed; snapshot of each kind.
