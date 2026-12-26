# Proposal

## Why

`add-interop-runtime` gave hosts bindings for their classes, but each is written by hand: every member is named twice and converted by hand. The product's interop is to be generated.

## What Changes

- **`[LuaObject]`** on a partial class generates its binding, with the members marked `[LuaMember]`.
- **`[LuaBinding(typeof(T))]`** on a partial class makes it the binding of a class the host doesn't own.
- **`[LuaMetamethod]`** on a static method defines operators, `tostring`, `#` and calling.
- **Names are snake_case by default:** `MaxHealth` is `max_health` to scripts. An explicit name always wins, and an assembly setting keeps names as declared or makes them camelCase.
- **A derived class** offers its base's members too, is accepted where the base is expected, and is one userdata whichever type the host declares.
- **`[LuaMarshal]`** and the assembly attribute `[LuaMarshaler]` convert a type by the host's own rules.
- What can't be bound is a build error at the member, never a run-time surprise.
- First comparison of member access with MoonSharp, NLua and Lua-CSharp.

**Milestone:** M3, 2 of 6.

**Out of scope:** tables, collections and views of them (`add-generated-tables-and-collections`); overloads, optional, `ref`, `out`, span and generic parameters, static members, constructors and events (`add-generated-method-shapes`); exported functions, contracts and `async` (`add-generated-calls-and-scheduler`); structs as objects; NuGet packaging.

## Capabilities

### New Capabilities

- `generated-bindings`: what the attributes generate, how members are named, and what is refused at build time.

### Modified Capabilities

- `object-bindings`: a binding can extend another.

## Impact

- Code: the first generator in `src/Looah.Generators`, attributes and `ILuaMarshaler<T>` in `Looah.Runtime`, `LuaObjectBinding`'s base binding, new `tests/Looah.Generators.Tests`.
- Decisions: D-086 (names, inheritance, the attribute surface), and D-014 updated: a marshaler's methods take the engine.
