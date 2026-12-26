# Design

## Context

A measurement (D-080) starts at the engine's roots and follows what Lua reaches. `HostGrowth` (D-088) adds what scripts put into collections through views. Nothing adds what a property or a method argument gives to the host.

## Goals / Non-Goals

**Goals:** a script can't hold a multiple of `MaxMemory` through conversions looah makes; a script that passes new values at each call isn't refused; nothing allocates once warm.

**Non-goals:** knowing the size of a host's own objects, or what a host function does with a raw value.

## Decisions

### D1: The engine remembers weakly what conversions hand over

`HostKept` has a weak handle for each object a conversion gave to the host. A measurement marks the Lua values still alive and adds the recorded size of .NET's objects, after everything else, as weakly held.

Alternatives:
- **Generated bindings report their properties during a measurement.** That runs the host's getters at any allocation (rejected in D-088), and misses objects Lua no longer reaches, as well as what a method stores.
- **Only property assignments.** `h:set_leader(t)` would stay open.
- **Strong references until the next measurement.** The host's garbage would live long enough to reach older generations, which are slow to collect.

### D2: Handles are used again

An object is found by its identity hash, so a table passed at each call has one entry. The handles of dead objects are filled again before the record grows, so a script that passes a new table each time allocates nothing here once warm. Entries, buckets and handles count against the limit too.

### D3: .NET objects count from 256 bytes

A string or copied collection is an object of its own, and counts with what was made for it. Below 256 bytes a handle would cost about as much as what it counts. Each string, collection or class within a larger conversion is judged by itself, so one in a struct counts although the struct can't be watched. What is left out is less than 256 bytes for each member of the struct, a number the host's type fixes and no script can grow.

A bound object counts 64 bytes, as only the host knows more.

### D4: A quick collection first

Garbage passed to the host counts until .NET collects it. The budget already had .NET collect before a refusal, at most once per eighth of the limit charged. It now collects the young generations first, and everything only if that didn't make room. A full collection takes in the host's whole heap, and the usual garbage here is young.

The quick collection isn't limited: there is at most one for each measurement, which the script's instruction budget pays for. A full one comes at most once per sixteenth of the limit charged, or per 16 refusals. With an eighth, a script near its limit was refused for garbage: a measurement grants an eighth, but what is left of that when a charge doesn't fit isn't charged. `Load` and `MeasureMemory` called by the host, not a script, allow one at once, so that a host that let go of what scripts gave it can go on.

## Risks / Trade-offs

- [Each argument or assignment of a Lua value or a bound object costs a lookup] → measured before and after; numbers, booleans and short strings do none.
- [Within a sixteenth of the limit after a full collection, a script can still be refused for older garbage, mostly for a large request] → it can retry; more full collections would let a hostile script stall the host.
- [The storage of a copied list is charged twice, as it is made and as it is handed over] → engines are measured a little more often; what a measurement counts is right.
- [`AllowCollect = false` with a small limit can refuse a script for garbage] → documented, as for weak tables.
