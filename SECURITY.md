# Security

looah runs scripts that you don't trust, so a way out of its sandbox is a security bug.

## Report a problem

**Don't open a public issue.** [Report it privately on GitHub](https://github.com/scmccart/looah/security/advisories/new).
Only the maintainer sees the report until a fix is published. Please include:

- the script, as short as you can make it;
- the `LuaEngineOptions` and libraries of the engine that ran it;
- what the script reached or did, and the version of looah.

One person maintains looah, so there is no promised response time. You will be credited in the advisory unless you
don't want to be.

## What counts

With the settings of the [checklist for untrusted scripts](docs/guide/untrusted-scripts.md), a script must not be able to:

- reach files, the process, the clock or .NET, except through what the host gave it;
- crash the host's process, for example by using up its stack;
- keep much more memory than `MaxMemory`, or run on long after its time limit;
- read or change the state of another engine;
- get an object's members that its binding doesn't offer.

If you aren't sure, report it privately.

## What doesn't

- What the host's own functions and objects allow. The sandbox ends where the host's code begins.
- Scripts that never end or use much time, in a host that sets no time limit or keeps the large default limits. The checklist
  says what to set.
- What the guide says a script can do or see, such as the size of the process's managed heap through `collectgarbage("count")`.
- Libraries outside `LuaLibraries.Safe` doing what their documentation says.

An ordinary bug, such as a wrong result, belongs in a [public issue](https://github.com/scmccart/looah/issues).

## Versions

Before 1.0, only the newest version gets fixes.
