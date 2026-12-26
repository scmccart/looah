# Design

## Context

Table views (D-089) already give a table typed properties, by raw access, and handlers (D-093) already call a function through a generated method. A contract is between them: an object of the script's, with methods, that the host holds as an interface.

## Decisions

### D1. A generated class beside the interface

`[LuaContract] interface IPlugin` gives `sealed class IPluginLua : LuaContract, IPlugin`, named as an enum's class is. It has the constructor `(LuaEngine engine, LuaTable table)` and a nested marshaler. `LuaContract` is a base class in the runtime that holds the engine and the table, and has the calls.

The interface's members are implemented explicitly, so none can clash with a member of the class. The interface needn't be partial.

Inherited interfaces are implemented too: a contract that extends `IDisposable` calls the table's `dispose`.

### D2. Lookups see metatables

A view reads raw entries, as it is data. A contract is an object, and Lua's classes keep methods in a metatable, so members are looked up as `object.name` does. That can run a script's `__index`, and an error in it is the call's error.

The function is looked up at every call. A script can replace a method, as it can for its own code, and nothing has to be invalidated.

### D3. What a call does

It pushes the table and the converted arguments, calls, and converts the first result by the rules of a typed call: strictly, and with an error that names the method. It counts as one instruction, as a handler does, since a script's call can make the host call many objects.

Errors go to the caller, never to `HandlerError`: the host calls a contract itself, and can catch.

### D4. A body in the interface makes a member optional

If the table has nil for it, the default implementation runs. C# lets no class call an interface's default body once the class implements the member. So for each optional member the generated class has a small nested one that implements all the others by forwarding, and not that one. Calls that the default body makes to other members reach the script's.

The nested object is made at the first use and kept.

A member that isn't optional and is missing is an error at the call, which names it. It isn't checked when the table is converted: scripts fill tables afterwards, and a check would run `__index` for members that are never called.

### D5. Identity

Two contracts are `Equals` if they are over the same table of an engine and of the same class, so a host can find one in a list or dictionary. `ReferenceEquals` can differ, as each conversion makes a new one.

`ToLua` gives the table back. Another implementation of the interface, a C# class, has no table, so it is an error that says to bind it.

### D6. What is refused

LUA013 at the interface: generic, local to its file, static abstract members, a taken class name. LUA004 at the member, unless it has a body, in which case only the default serves: events, indexers, generic methods, by-reference, span and pointer parameters or results, `init`. A type without a conversion is LUA001 as elsewhere.

Overloads call the same function, and it can tell them apart as Lua functions do. Two different names in C# that are one in Lua are LUA003, unless both are methods named alike.

### D7. Bounds

A contract keeps its table alive, so its conversion counts as a view's does (D-089): what the script gives the host is budgeted while the host has it (D-090).

## Risks

- **Forwarding classes grow with optional members times all members.** Contracts have few of either. The generated code is only size.
- **A host that calls a contract of a disposed engine** gets the error that any call into it gives.
