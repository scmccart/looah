# events Specification

## Purpose

How scripts handle the host's .NET events and pass Lua functions where methods take delegates, and how the engine bounds, reports and removes those handlers.

## Requirements

### Requirement: Scripts subscribe functions to marked events
The system SHALL give scripts, for each event the host marks or includes, a method that adds a function and one that removes it, with the rules of .NET events.

#### Scenario: Subscribe and unsubscribe
- **WHEN** `Player` has a marked event `Damaged` of `Action<int>`, and a script runs `player:add_damaged(f)`
- **THEN** raising the event with 5 calls `f(5)`, and no longer does after `player:remove_damaged(f)`

#### Scenario: Added twice
- **WHEN** a script adds one function twice and removes it once
- **THEN** raising the event calls it once

#### Scenario: Unknown function
- **WHEN** a script removes a function that it didn't add
- **THEN** nothing happens

#### Scenario: Not a function
- **WHEN** a script adds a value that isn't a function
- **THEN** it gets an error that names the argument

#### Scenario: Static event
- **WHEN** the marked event is static
- **THEN** the two functions are on the class object

### Requirement: Methods take functions as delegates
The system SHALL convert a Lua function to a parameter's delegate type, and within one binding the same function to an equal delegate each time.

#### Scenario: Callback
- **WHEN** a marked method takes `Func<double, bool>`, and a script passes `function(x) return x > 1 end`
- **THEN** the host's call of the delegate runs the function and gets its result

#### Scenario: Wrong result
- **WHEN** the function returns a value that doesn't convert to the delegate's result
- **THEN** the call fails with a Lua error that says which result was expected

#### Scenario: Signature that can't be converted
- **WHEN** the delegate has a `ref` or `out` parameter, or one whose type has no conversion
- **THEN** the build fails with an error at the event or method

### Requirement: The host decides where a handler's errors go
The system SHALL pass a Lua error in a handler to `HandlerError` if the host set it, and otherwise let it escape to the code that called the delegate.

#### Scenario: Option set
- **WHEN** the first of two handlers raises an error
- **THEN** `HandlerError` gets it, the second handler runs, and the code that raised the event sees nothing

#### Scenario: Option not set
- **WHEN** a handler raises an error
- **THEN** the code that raised the event gets the `LuaException`

#### Scenario: Argument that can't be converted
- **WHEN** an event's argument can't be given to a script, as its engine is at the memory limit, and the option is set
- **THEN** `HandlerError` gets the error

#### Scenario: Handler that raises its own event
- **WHEN** a script adds a host function twice to the event that the function raises, and calls it, and the option is set
- **THEN** each of the two handlers fails after at most as many calls as may be nested, and `HandlerError` gets the two errors

### Requirement: Error objects stay in their engine
The system SHALL give scripts that catch an error of another engine its text, if its object isn't a string, a number, a boolean or nil.

#### Scenario: Two engines share an object
- **WHEN** a script raises an event, and a handler of another engine raises an error whose object is a table
- **THEN** `pcall` in the first script returns a string, and the host finds the original in the exception's `InnerException`

### Requirement: Subscriptions are bounded
The system SHALL count each subscription and its function against the memory limit for as long as .NET holds them.

#### Scenario: Endless subscriptions
- **WHEN** a script adds functions, or one function, to an event without end, and `MaxMemory` is set
- **THEN** it gets "not enough memory"

#### Scenario: Event cleared by the host
- **WHEN** the host drops all handlers
- **THEN** they no longer count

#### Scenario: Handlers of a view
- **WHEN** a script subscribes through an object that passes the delegate on to another, and .NET collects the first
- **THEN** the subscription still counts

#### Scenario: Removing from a long list
- **WHEN** a script removes a function while it has thousands of others on events, and the host set a count hook
- **THEN** the removal counts as an instruction for each of them

### Requirement: A disposed engine has no handlers
The system SHALL, when an engine is disposed, remove its handlers from the events scripts added them to, and make those the host still has do nothing.

#### Scenario: Reloaded mod
- **WHEN** a script subscribed to an object that outlives the engine, and the engine is disposed
- **THEN** the event has no handler of that engine, raising it runs no Lua code, and the engine can be collected

#### Scenario: Too many to remove
- **WHEN** a script added more functions to one object's events than can be removed in bounded time
- **THEN** disposing the engine doesn't stall, those handlers stay on the event and do nothing, and those of other objects are removed
