# Proposal

## Why

The review of the public API before the first release (`docs/api.md`) found that the first things every host does take too much code: running a script needs a cast, and giving it an object needs a string made by the engine and a generated class's name. It also found that nothing stops an endless loop unless the host writes a hook, and that a disposed engine goes on running scripts.

## What Changes

- **`Run`** runs a script under a plain file name and returns its first result. **`LoadOrThrow`** returns the function or throws the syntax error. `Load` stays, for hosts that handle syntax errors where they load.
- **`SetGlobal` and `GetGlobal`** convert as typed calls do. An object of a `[LuaObject]` class converts without registering the class.
- **`LuaEngineOptions.TimeLimit`** stops a script that runs too long, uncatchably. Each call from the host has all of the time again.
- **BREAKING: a disposed engine** throws `ObjectDisposedException` when it is asked to load, call or resume.

**Out of scope:** a limit in instructions, which a count hook gives already.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `host-engine-api`: running in one call, globals by name, a disposed engine.
- `host-calls`: marked classes convert without registration.
- `script-containment`: a time limit.
- `debug-library`: `sethook` under a time limit.
- `agent-plugin`: the sandboxing skill uses the option.

## Impact

- **Changed:** `Looah.Runtime`, `debug.sethook`, tests, the guide, the agent plugin and `docs/api.md`.
- **Speed:** without a time limit, an entry from .NET tests one flag, as before.
