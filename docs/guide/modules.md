# Modules and `require`

`LuaLibraries.Package(source, options)` adds `require`, `module` and the `package` table of §5.3. Modules come from
an `ILuaModuleSource`, a port with one method, `TryRead(path, maxLength, out source)`:

- **`LuaModuleSources.FromFileSystem(files)`:** reads through any `ILuaFileSystem`, such as a `LuaFolder` or a
  `LuaMemoryFileSystem`. It stops reading past `maxLength`, the engine's `MaxStringLength`.
- **`LuaModuleSources.FromDictionary(...)`:** serves modules held in memory, by path.

```csharp
var modules = LuaModuleSources.FromDictionary(new Dictionary<string, string>
{
    ["util.lua"] = "return { double = function(x) return 2 * x end }",
});
var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Package(modules)); // last: package.loaded lists the libraries already open
var chunk = (LuaLoadResult.Loaded)engine.Load("return require('util').double(21)", "=sample");
Console.WriteLine(engine.Call(chunk.Function)); // 42
```

`require` tries `package.loaders` in Lua 5.1's order, so a script that inserts a loader at a position keeps working:

1. `package.preload`, where scripts and hosts put loaders written in Lua.
2. The Lua loader. It tries, by module name:
   - first the host's overrides (`LuaPackageOptions.Overrides`, source bytes by module name, for mods that replace
     a module);
   - then the host's own scripts (`LuaPackageOptions.Scripts`, [compiled with it](performance.md#compile-your-scripts-with-your-program));
   - then the module source, through `package.path`.
3. and 4. The C loaders. They always fail and add nothing to the message: looah never loads native libraries, and
   `package.loadlib` says so.

`package.path` defaults to `?.lua;?/init.lua`, with `.` in a module name turned into `/`. `LUA_PATH` isn't read. Every
candidate passes the same path policy as `io` before the source sees it, so a script that sets `package.path` to
`../?.lua` or `/etc/?` finds nothing outside the source. A module that fails to compile gives 5.1's message:
`error loading module 'x' from file 'x.lua':` and the diagnostic.

`package` is not in `LuaLibraries.Safe`, because `module` sets the environment of the Lua function that calls it. A
script that passes `module` to a function the host loaded with an environment of its own would make that function's
environment the module table. Open `Package` for scripts that share the globals.

`LuaLibraries.FileLoading(files, io)` adds `loadfile` and `dofile`. They read through the file port and its path
policy, compile source only, and refuse precompiled chunks. Without a file name they read standard input: pass the
same `LuaIoOptions` given to `LuaLibraries.Io`, and both read the same stream.
