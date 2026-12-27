# Design

## Context

Compiled code runs the frames and helpers of the interpreter (engine R1, R2). A table keeps up to 16 string keys by a layout it shares with others (`Shape`, D-038), and more in a hash (nodes, D-021). Each access by a constant name searched the layout's keys or the hash again.

## Goals / Non-Goals

**Goals:** faster fields, globals, methods, calls and `pcall` in compiled code; the same results, errors, limits and order of events as the interpreter; no allocation; the interpreter no slower.

**Non-Goals:** speed for keys that aren't constants, or for new fields beyond what a layout search saves.

## Decisions

### D1. A site per instruction, which holds numbers
Every GETTABLE, SETTABLE, SELF, GETGLOBAL and SETGLOBAL with a string constant has a `FieldSite`: the id of a layout with the key and the slot there, or the index of a node; and the ids of the last two layouts without the key. The delegate is bound to a `CompiledData` with the constants and the sites.

- **It is a hint.** A slot is used only if the table's layout has the remembered id, and a node only if it holds the very key. A layout never changes, and a key is in one node at most, so nothing has to be told when a table changes.
- **An id, not the `Shape`.** A site that held a layout would keep it from being collected, and with it the engine's room for layouts. Ids count up from 1 in each tree and aren't used twice. After two billion, tables get no new layouts.
- **The layouts without the key** make a method call cheap: the object is known not to have the name, and the slot is the class's. There are two for a method inherited from a base class, which neither the object nor its class has.
- **Alternatives:** the slot alone, checked by the key found there (one more load each time, and nothing for absent keys); several layouts per site (more code at each access; no script measured needs it).

### D2. What is inline
Inline is the hit on an existing value: a layout's slot for fields, a node for globals, since an environment nearly always has more than 16 names. A store also needs a table that isn't itself used as a metatable, whose cached metamethods it would have to drop. All else is one call of a helper, which uses the site too.

Only a function's first 128 sites get the inline form. The JIT stops keeping locals in registers after 1,024, and each inline form adds several: with all of a long function's globals inline, its .NET frame grew to 13 KB, cleared at every call.

### D3. One `Index`, two ways to look
`LuaOps.Index` and `NewIndex` stay the only place that knows `__index` and `__newindex` (engine R2). They are generic over how a table is asked for the key: by the key, or by a site.

A get or set that no metamethod can have a say in returns without looking at whether the loop must be left, as in the interpreter. Otherwise `__gc` handlers would run at other points than there. For the same reason, a store to a table with a metatable does look, even if the key is there: the interpreter does.

### D4. Calls
- **Call:** with a number of arguments in the instruction, no varargs, and room in both arrays, the frame is filled in directly. It still clears all of the new frame's registers. The slots above the caller's registers are *not* always clear, since a small frame can lie below old temporaries of a larger one further down. A version that relied on it failed the official suite in a Debug build that checked.
- **Return:** at most one result, for at most one wanted, to a compiled caller.
- **Tail call:** the old and the new frame's registers are cleared in one pass. The interpreter shares this.

### D5. `pcall` without the loop
The frame that `pcall` pushes is a call's, so its return is handled like any other. The helper now runs it at once if it is compiled and the .NET stack has room. Errors still unwind at the loop: compiled code has no `try`.

## Risks / Trade-offs

- **A stale site gives a wrong value** → `tables/fields-from-one-place.lua` sends one instruction through every kind of table and change, recorded from PUC-Rio.
- **Tables of two engines** could have the same id for different layouts → an engine's tables aren't for another (engine R8); slots stay bounds-checked, so memory is safe in any case.
- **More memory:** 16 bytes per site.
