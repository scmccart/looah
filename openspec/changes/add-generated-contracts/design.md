# Design

## Context

Table views (D-089) already give a table typed properties, by raw access, and handlers (D-093) already call a function through a generated method. A contract is between them: an object of the script's, with methods, that the host holds as an interface.

## Decisions

### D1. A generated class beside the interface

`[LuaContract] interface IPlugin` gives `sealed class IPluginLua : LuaContract, IPlugin`, named as an enum's class is. It has the constructor `(LuaEngine engine, LuaTable table)`. One marshaler in the runtime, `LuaContractMarshaler<IPlugin, IPluginLua>`, converts all of them. `LuaContract` is a base class in the runtime that holds the engine and the table, and has the calls.

The interface's members are implemented explicitly, so none can clash with a member of the class. The interface needn't be partial.

Inherited interfaces are implemented too: a contract that extends `IDisposable` calls the table's `dispose`.

### D2. Lookups see metatables

A view reads raw entries, as it is data. A contract is an object, and Lua's classes keep methods in a metatable, so members are looked up as `object.name` does. That can run a script's `__index`, and an error in it is the call's error.

The function is looked up at every call. A script can replace a method, as it can for its own code, and nothing has to be invalidated.

### D3. What a call does

It pushes the table and the converted arguments, calls, and converts the first result by the rules of a typed call: strictly, and with an error that names the method. It counts as one instruction, as a handler does, since a script's call can make the host call many objects. So does each lookup or assignment that goes through a metatable: `__index` can be a host function, which has no instructions to count.

Errors go to the caller, never to `HandlerError`: the host calls a contract itself, and can catch.

### D4. A body in the interface makes a member optional

If the table has nil for it, the default implementation runs. C# lets no class call an interface's default body once the class implements the member. So for each optional member the generated class has a small nested one that implements all the others by forwarding, and not that one. Calls that the default body makes to other members reach the script's.

The nested object is made at the first use and kept. It is the body's `this`, so it equals the contract (D5), and is its table to scripts. An optional property is always assigned to the table: a table without the entry can't be told from one that never had it.

For its own member, though, `this` is always the body: C# has no way to implement the member there and still call its body. So an object that a host keeps from a body's `this` doesn't see the function that the table gets later for that member, and assigning an optional property in its own body runs the interface's `set`. Hosts are told to keep the contract itself.

A body runs as a call from Lua does: it counts one instruction and one level of nesting. A script's tables decide how deep bodies call each other (`int Depth => 1 + (Next?.Depth ?? 0)` over a table that is its own `next`), and without the limit that would end the process.

An interface between the contract and the member's can give the body too, as `void IDisposable.Dispose() { }` in `IPlugin`, or take it away.

A member that isn't optional and is missing is an error at the call, which names it. It isn't checked when the table is converted: scripts fill tables afterwards, and a check would run `__index` for members that are never called.

### D5. Identity

Two contracts are `Equals` if they are over the same table of an engine and of the same class, so a host can find one in a list or dictionary. `ReferenceEquals` can differ, as each conversion makes a new one.

`ToLua` gives the table back. Another implementation of the interface, a C# class, has no table, so it is an error that says to bind it.

### D6. What is refused

LUA013 at the interface: generic, local to its file, static abstract members, a taken class name, a member without a body that generated code can't use, two members that a type argument makes the same. LUA004 at the member: events, indexers, generic methods, by-reference, span and pointer parameters or results, `init`, and an overload that C# would pass over for one with a higher `[OverloadResolutionPriority]`. A type without a conversion is LUA001 as elsewhere.

A member with a body is refused too, as otherwise a script's function of that name would never run, and nobody would know why. `[LuaIgnore]` says that the body is meant. Only another assembly's interface, which the host can't mark, has such members left out silently. `[LuaIgnore]` and `[LuaMember]` also count on the contract's own body for a base's member, as in `[LuaIgnore] void IDisposable.Dispose() { }`.

If anything is refused, the class is still generated, with members that only throw, so that the host sees the one error and not those of a missing class.

Overloads call the same function, and it can tell them apart as Lua functions do. Two members of different names or kinds in C# that are one in Lua are LUA003.

### D7. Bounds

A contract keeps its table alive, so its conversion counts as a view's does (D-089): what the script gives the host is budgeted while the host has it (D-090). As with other objects under 256 bytes, the contract itself counts in the conversion, but not afterwards: a host that stores one for each call, of one table, reports that itself.

## Risks

- **Forwarding classes grow with optional members times all members.** Contracts have few of either. The generated code is only size.
- **A contract of a disposed engine** still works, as `Invoke` of a function that the host kept does.
- **A body that walks a script's tables can take exponential time** at a small depth. Its steps count, but the count hook runs only at the next Lua instruction. As with a view, the host's own loop needs its own bound.
