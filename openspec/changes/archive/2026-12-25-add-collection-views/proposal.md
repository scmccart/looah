# Proposal

## Why

A collection crosses to Lua as a copy (D-087). `player.items[1] = x` then changes a table made for that one expression, and each read of `player.items` copies the whole list. A host that wants scripts to work on its own list has to write a binding for each collection type by hand, and a member of type `IList<T>` doesn't build.

## What Changes

- **Live views:** a member, parameter or result of type `IList<T>` or `IDictionary<TKey, TValue>` crosses as a userdata over the host's own collection. `[LuaCollectionView]` does the same for other collection types, such as `List<T>`, arrays and `ObservableCollection<T>`.
- **What scripts do with one:** `v[i]`, `v[i] = x`, `#v`, `v:insert(...)`, `v:remove(...)` and `for i, x in v:iter() do` on a list; `d.key`, `d.key = x`, `d.key = nil`, `#d` and `for k, x in d:iter() do` on a dictionary.
- **Read-only views:** `[LuaCollectionView(ReadOnly = true)]`, or the attribute on an `IReadOnlyList<T>` or `IReadOnlyDictionary<TKey, TValue>`.
- **A view is accepted where a copy is expected,** and is copied, so a script can pass `player.items` to any method that takes a list. A table is accepted where a view is expected, if a new collection of that type can be made from it.
- **What scripts add to a host's collection counts against `MaxMemory`,** for as long as it is there.
- **Warning LUA009** on a bound property that copies a collection each time it is read.

**Milestone:** M3, 3 of 6, second part. `add-generated-views` was split: `add-table-views` follows, with typed .NET views over a Lua table (D-016).

**Out of scope:** `[LuaTableView]`; sets, queues and other collections without an index; a code fix for LUA009.

## Capabilities

### New Capabilities

- `collection-views`: what a view of a host's collection does for scripts, and when one is made.

### Modified Capabilities

- `script-containment`: what scripts add to a host's collections is budgeted.

## Impact

- Code: view bindings and marshalers in `Looah.Runtime`; `[LuaCollectionView]` and LUA009 in `Looah.Generators`.
- Decisions: D-088. D-030's views and warning are built.
