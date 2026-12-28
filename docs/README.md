# Documentation

Every C# sample in the guide is run as a test.

## Start here

- [Getting started](guide/getting-started.md): install, run a script, give it an object, handle its errors.
- [The agent plugin](guide/agent-plugin.md): skills that teach Claude Code and Antigravity to use looah.

## Run scripts

- [Running scripts](guide/scripts.md): load, call from .NET, errors, threads.
- [The standard library](guide/standard-library.md): what each part gives scripts, files, the clock, random numbers.
- [Modules and `require`](guide/modules.md): where modules come from, and how mods replace them.
- [The dialect](guide/dialect.md): Lua 5.1, LuaJIT's extensions, and what may surprise.
- [Coroutines and jobs](guide/coroutines.md): scripts that wait for time or for .NET tasks.

## Connect .NET and Lua

- [.NET functions](guide/functions.md): write one by hand, or make a library from a class.
- [.NET objects](guide/objects.md): properties, methods, overloads, constructors, enums and events.
- [Tables and collections](guide/tables.md): copy a table to a class, use it in place or as an interface, share a list.
- [Build errors](guide/build-errors.md): what `LUA001` to `LUA017` mean, and what to do.

## Run them well

- [Untrusted scripts](guide/untrusted-scripts.md): a checklist, limits, a time limit, memory.
- [Performance](guide/performance.md): compile scripts while they run or with your program.
- [Debugging and hooks](guide/debugging.md): the `debug` library, stack levels, hooks.
- [Finalizers](guide/finalizers.md): `__gc` and when it runs.

## Reference

- [Public API](api.md): every public type and member.
- [Benchmarks](benchmarks/m4.md): looah's tiers against each other and against MoonSharp, Lua-CSharp and NLua.

## Work on looah

- [Contributing](../CONTRIBUTING.md): report a bug, or change something.
- [Security](../SECURITY.md): report a way out of the sandbox.
- [Architecture](architecture/README.md): the rules that the code follows.
- [Decision log](spikes/decision-log.md): why, with the measurements (`D-nnn`).
