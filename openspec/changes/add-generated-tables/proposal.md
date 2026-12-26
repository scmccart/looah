# Proposal

## Why

Mods describe things in tables: a config file returns one, and a spawn call takes one. A host reads such a table today key by key, with its own checks and messages. A generated binding refuses any member whose type is a list or a plain data class.

## What Changes

- **`[LuaTable]`** on a partial class, struct or record makes it a shape: it converts to and from a table by copying.
- **Collections copy:** `T[]`, `List<T>`, `IReadOnlyList<T>`, `Dictionary<TKey, TValue>` and `IReadOnlyDictionary<TKey, TValue>` of anything that converts, nested to any depth.
- **A failure names the place:** `'spawn.items[3].count' of Level can't be a string: a whole number that fits int was expected`.
- **What a script's table can cost is bounded.** A cyclic table, or a small one that repeats its parts exponentially, is an error and not a crash or a hang.
- **`engine.RegisterMarshaler<T, TMarshaler>()`** makes a shape, or any marshaler, work in `Invoke` and `Argument<T>`: `engine.Invoke<Config>(chunk)`.
- **BREAKING:** `ILuaMarshaler<T>.TryFromLua` takes a `ref LuaReading` in place of the engine. No package is published yet.

**Milestone:** M3, 3 of 6, first half. The second, `add-generated-views`, adds live views of tables and collections and the warning about copies that are likely to be expensive.

**Out of scope:** views; sets, queues and immutable collections; enums by name and class tables (`add-generated-method-shapes`); shapes of classes the host doesn't own, for which a marshaler is written by hand.

## Capabilities

### New Capabilities

- `table-conversions`: how shapes and collections convert to and from tables.

### Modified Capabilities

- `script-containment`: a bound on converting a script's table.
- `host-calls`: a result that fails to convert names the place inside it.

## Impact

- Code: marshalers for the built-in types, bindings and collections, `LuaReading` and shape keys in `Looah.Runtime`; shapes and collections in `Looah.Generators`; `LuaEngineOptions.MaxConvertedEntries`.
- Decisions: D-087. D-013's gap on `init` members is closed, and D-030 is split into copies (here) and views.
