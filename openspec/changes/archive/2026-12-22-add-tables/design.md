# Design

## Context

Builds on D-021 (array part plus chained nodes), D-038 (shapes for string-keyed records), D-023 (metamethod cache) and D-024 (`DependentHandle` for weak tables). In the spikes, `NodeTable`, `ShapedTable` and `WeakStore` are separate classes, shapes are global and unbounded, and an empty `{}` starts shaped and pays when it becomes an array.

Layer: Runtime only. Constrained by engine R2, R4, R5, R9 and R12.

## Goals / Non-Goals

**Goals:**
- One sealed `LuaTable` class whose storage changes without callers noticing.
- Access helpers the interpreter and later tiers share (engine R2).

**Non-Goals:**
- Matching PUC-Rio's traversal order. It isn't specified, and depends on its hash function.

## Decisions

### D1. One class, storage chosen at the first key
`LuaTable` holds an array part, an optional hash part and a metatable. The hash part is one of:
- **none:** an empty table, or one with only array items;
- **shaped:** up to 16 string keys, with a `Shape` and a slot array (D-038);
- **nodes:** D-021's chained node array, for everything else;
- **weak:** D-024's store.

The first key decides: a string makes it shaped, an integer in sequence uses the array part, and anything else makes nodes. Leaving "shaped" is one-way.
- **Array items and a shape together:** unlike the spike, a table may have both, since `{ n = 3, 1, 2, 3 }` is common. An integer key past a shaped table's array part grows the array if Lua's counting rule would put it there; any other key leaves the shape (D-052).
- **Host-built tables:** the public constructor makes a table with no shapes; the engine passes its tree to an internal constructor (D-051).
- **Alternative:** subclasses per storage. A table's identity can't change class, so that needs a wrapper object, an extra 24 bytes or more per table.

### D2. Shapes: per engine, capped, held weakly by the engine
A shape is an immutable key list with a dictionary of transitions. Each engine has a root shape. Limits: 16 keys, 64 transitions per shape, 4,096 shapes per engine to start. Past a limit, the table uses nodes.
- **Releasing shapes:** transitions refer to child shapes weakly, so layouts no table uses are collected. That way one mod can't use up the budget for good; the count is recomputed when it reaches the cap.
- **Constructors:** the interpreter asks for the shape of a constructor's constant keys once per prototype and reuses it.
- **Alternative:** strong transitions with only the cap: simpler, but a hostile script could disable shapes for every other mod in the engine.

### D3. Node part and array sizing follow Lua 5.1's rules
The array part grows at rehash to the largest `n` where more than half the slots are used, constructors presize it, and length uses a binary search in the array part, then an unbound search. These rules made layout B match PUC-Rio on 20 of 20 borders. The implementation is written from the description of the rules and the spike, not from PUC-Rio's source.
- Removed keys stay as dead nodes until rehash, which keeps `next` valid.
- Lookups by string compare references first, then hash and bytes, because equal strings may be different objects.

### D4. Metamethod cache
A table used as a metatable has one cached value and one validity bit for each metamethod the interpreter knows, allocated on first use as a metatable. Any raw write to that table clears the validity bits. The common case, no metatable at all, is one null check.

### D5. Weak store
The store is a separate class reached through one branch on the slow path. An entry holds a `DependentHandle` for a weak key and a weak handle for a weak value. Handles are freed when their entry is swept, and by the store's finalizer if the table itself is dropped.
- **`__mode` changes after `setmetatable`:** the mode is read when the metatable is set, as LuaJIT and PUC-Rio programs do in practice. PUC-Rio rereads it at each collection; that difference is documented (D-053).

### D6. Failures
Invalid keys and a bad `next` key are Lua errors through the throw helpers. A host presizing with a negative number is misuse: `ArgumentOutOfRangeException`. Table memory as a whole isn't limited: a script can still exhaust memory with tables it keeps, as in PUC-Rio.

## Risks / Trade-offs

- [Combining storages adds branches to the hot path] → Benchmark against each spike layout; a regression over 5% on any script blocks the change until explained.
- [Weak transitions cost a handle per shape] → Shapes are few and long-lived. Measure creating a new layout.
- [Reproducible order and object keys] → Table and function keys hash by identity, so their order can vary between runs, as in PUC-Rio. The spec excludes them.
- [Finalizers on weak stores] → Only weak tables have one.
- [Allocations] → Get and set allocate nothing except growth. AOT-safe.
