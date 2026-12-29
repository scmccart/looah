# Design

## D1. The scheduler is given per interface and engine

An engine can have several schedulers, such as one for the game, which stops while it is paused, and one for menus. So the engine can't choose one, and a process-wide one would mix up engines. `RegisterContract` is where the host connects an interface with an engine already, so it takes the scheduler. The engine keeps it by the contract's class.

A contract asks the engine at each call rather than keeping its scheduler. Contracts are also made without the registration: as parameters of bound methods, as members of other contracts, and with `new`. All of them get the same scheduler this way.

The generated class says whether it has such methods (`ILuaContract<TSelf>.UsesScheduler`), so that a missing scheduler is found when the host registers it. A contract that was never registered finds out at the call, with an `InvalidOperationException`.

## D2. What the script does wrong fails the task

A function that raises an error, one that is missing, and arguments that don't fit in the memory limit all fail the task. C#'s own async methods do that, and a host that awaits needs one `catch`. The generated method has a `try` for it, as finding the function and converting the arguments happen before there is a job.

What the host does wrong, such as a disposed scheduler, is thrown by the call. So is what no script can catch, which fails the task too (D-107).

## D3. The job is `RunAsync`'s, with the contract's conversion

`RunAsync<T>` converts its result by the engine's registrations, but a contract by the marshaler that the generator chose. The job gets a virtual method for that. All else is the same: when it runs, what it counts, who gets errors.

`RunAsync` takes a function. A table with `__call` in its place is called through it, with the table first, as in Lua.

## D4. Starting a job is a step that can be stopped

An error that fails a task doesn't unwind. A host function that starts two jobs, each of which calls it again, so makes 2^n calls up to the nesting limit, and needs no Lua instruction for it. Neither a time limit nor an instruction budget saw that, as both wait for the next instruction. Each start now counts as one, and runs the count hook if it is due. So does each use of a contract, as a body of the interface can call itself through a script's tables, and an `__index` function can use the contract again. An `async` body has the exception that stops it in its task, where the generated method finds it and throws it.

This was so for hosts that call `RunAsync` in a host function too, but contracts would have made it ordinary.

An exception that no script can catch was caught and thrown again by each job it passed. .NET takes more of the stack for each such level, and 60 nested jobs overflowed a stack of 1 MB. An exception filter now records it, and the job is ended as the stack unwinds.
