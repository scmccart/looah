# Proposal

## Why

A generated binding takes only methods with one signature and plain parameters. Overloads, optional parameters, `ref`, `out`, `params` and spans are build errors, so a host has to write a wrapper for much of an ordinary .NET class. A review also found that the generated call can reach another method than the marked one, when C# prefers a sibling.

## What Changes

- **Overloads:** members of a class that get one Lua name are overloads, picked by the number and types of a call's arguments. The order is fixed at build time. Two that a call can't tell apart are a build error. This goes for operators and other metamethods too, so `vector * number` and `vector * vector` can be two methods.
- **Optional parameters:** nil or a missing argument gives the default.
- **`out` and `ref` parameters** come back as further results. `ref` and `in` ones take an argument.
- **`params T[]` and `params ReadOnlySpan<T>`** take the rest of the arguments.
- **`ReadOnlySpan<T>` and `Span<T>`** take a list in a pooled buffer. What the method writes to a `Span<T>` is stored back into the table. `ReadOnlySpan<byte>` and `ReadOnlySpan<char>` take a string.
- **`[LuaInclude("Add")]`** includes every overload of the method, those of base classes too. `Parameters = new[] { typeof(int) }` picks one.
- **The generated call always reaches the marked method.**

**Milestone:** M3, 4 of 6, first part.

**Out of scope:** generic methods, static members, constructors and enums (`add-class-tables`); events; passing one table for a `params` parameter; coercion between numbers and strings.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `generated-bindings`: overloads and the further kinds of parameter.

## Impact

- Code: the binding reader, resolver, model and writer in `Looah.Generators`; members of `LuaCallContext` for generated code and `LuaSpanArgument` in `Looah.Runtime`; `LuaIncludeAttribute.Parameters`.
- LUA003 now also means overloads that can't be told apart. **Changed for hosts:** two members with one name used to be an error always; methods are now overloads.
- Decisions: D-091. D-029 is built, but for generic methods.
