# Design

## Context

D-030 decided that collections copy by default and that views are opt-in userdata. The spike built them on tables of functions and a generated `ILuaElement<T>`. Since then bindings (D-085) and composable marshalers (D-087) exist. Governing rules: engine R2, R4, R5 and R9, pure-core R5–R8, testing R5.

## Goals / Non-Goals

**Goals:** scripts change the host's own collection with the syntax of a table where Lua 5.1 allows it; no allocation to read an element; no way around `MaxMemory`.

**Non-Goals:** `pairs`, `ipairs` and the `table` library on a view. Lua 5.1 and LuaJIT give those tables only.

## Decisions

### D1. A view is a binding over the collection's interface
`ListView<T, TMarshaler>` is a `LuaObjectBinding<IList<T>>`, and `DictionaryView<…>` one of `IDictionary<TKey, TValue>`. Their elements cross by the marshalers of D-087. So identity, the protected metatable, the rule that only a binding's own userdata are accepted, and the direct call from the index operation all come from D-085, and nothing is generated per collection. The bindings are internal; a marshaler, `LuaListViewMarshaler<TList, T, TMarshaler>`, is what generated code and hosts name.
- One list is one userdata whether the host declares it as `IList<T>` or `List<T>`, as the binding depends on the element only.
- **Alternative:** a generated binding per collection type, which repeats this code in every host.

### D2. Which types become views
`IList<T>` and `IDictionary<TKey, TValue>` are views without an attribute, as D-030 has it. `[LuaCollectionView]` marks any class or interface that has one of them, or `IReadOnlyList<T>` or `IReadOnlyDictionary<TKey, TValue>`, for which the view is read-only. Without the attribute, the read-only interfaces stay copies, as D-087 has them. A `[LuaBinding]` for the type wins over the default, and the attribute wins over the binding. Marking a type that is none of these is LUA001.

### D3. What scripts see
- **List:** indices from 1. Reading outside 1 to `#v` gives nil. Assigning at `#v + 1` appends, further is an error. nil is stored only if the element can be null, and is otherwise an error: it doesn't remove, as that would move the later elements. `insert(x)`, `insert(i, x)`, `remove()` and `remove(i)` are those of the `table` library.
- **Dictionary:** a key that doesn't convert reads as nil and is an error to assign. Assigning nil removes the entry. The key `iter` is the method unless there is such an entry, which wins. Calling the view, `for k, x in d() do`, always iterates; lists allow it too.
- **Iteration:** a list's iterator is one function per view type and keeps no state. A dictionary's holds a .NET enumerator, one object a loop. Changing or removing entries during it is allowed where the collection allows it, as `Dictionary` does; adding is an error.
- **Fixed and read-only collections:** arrays can be assigned to but not grown. What a collection refuses is a Lua error.

### D4. Copies and views meet
- Where a copy is expected, a view of the same element type is copied, within the bounds of D-087. Otherwise, making a member a view would break the scripts that pass it on.
- Where a view is expected, a table becomes a new collection, if `List<T>`, `T[]` or `Dictionary<TKey, TValue>` is one of that type: `player.items = { "rope" }` works. A method that changes a list it is given then changes one the script doesn't see.
- A read-only view isn't accepted where one that can be changed is expected.

### D5. What scripts add is budgeted while it is there
The engine can't see a host's collection, and a loop that appends would otherwise fill the process under any `MaxMemory`. The engine keeps an entry with a weak reference for each collection that scripts have added to: the storage it grew by, the size of its elements, and how many are the scripts'. So a queue that the host drains costs nothing but its storage. Lua values in such a collection are marked like a table's.
- **What a conversion makes has an entry too,** if it is a collection for a view or an object that becomes an element, with the Lua values nested in it. A script can keep such a collection by its view after the host's member has another.
- **A script chooses what it replaces,** so an unknown size is never estimated in its favour: a struct that holds references takes off the least any of them took, and nothing while the element could be the host's. The elements together never count for more than their number times the largest, so the excess of that can't add up.
- **A measurement runs none of the host's code.** It counts no more than is really in a `List<T>`, array or `Dictionary<TKey, TValue>`; others are looked at when a script next uses the view. Lua strings and objects are refused in those others under a limit.
- **Alternatives:** the average for an element of unknown size, which small elements bring down while large ones stay; a limit on the count alone, which long strings evade; charging for ever, which refuses a queue's script in the end; walking each collection, whose elements' sizes only strings and Lua values tell.

### D6. Keys a script chooses
.NET hashes a number to itself, so a script can fill a host's `Dictionary<int, T>` with keys that collide. The view can't change the host's comparer. A dictionary it makes from a table has the keyed one (D-082), and `LuaMarshal.KeyComparer<TKey>()` gives it to hosts. The guide says when to use it.

### D7. LUA009, a warning
Reported for a readable property or field of a bound class whose value is a copied collection, or a view of copied collections. Both the cost and the surprise are the same: `p.items[1] = x` is lost. Not reported for shapes, which have no view to turn to and are often small structs such as a position, nor for methods, whose call shows that something happens, nor parameters. Its location is in the syntax tree, so that `#pragma warning disable LUA009` works on one member. Only that last step sees the compilation, and it runs for warnings alone (pure-core R5).

## Failure cases

| Case | Result |
| --- | --- |
| Index past the end, wrong element type | a Lua error that names the index; nothing changes |
| Appending to an array, any write to a read-only view | a Lua error |
| Endless appending | "not enough memory" under `MaxMemory` |
| Collection throws | a Lua error with the exception, as for a property (D-085) |

## Risks

- **An interface call per element.** → Benchmarked against a table and a hand-written binding.
- **Element types that differ only in nullability** have different views, which don't accept each other. → In the guide.
