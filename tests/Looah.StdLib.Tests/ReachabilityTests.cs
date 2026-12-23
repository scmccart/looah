namespace Looah.StdLib.Tests;

/// <summary>
/// The sandbox, read from the outside (host-ports R1): everything a script can reach from the globals of an engine with
/// the safe set, through tables, metatables, the types' metatables and functions' environments, against a reviewed list.
/// A change to this list is a change to what untrusted scripts can do; review it as one.
/// </summary>
public sealed class ReachabilityTests
{
    private static readonly string[] Reviewed =
    [
        "(string metatable): table",
        "(string metatable).__index: table (_G.string)",
        "_G: table (the globals)",
        "_G._G: table (the globals)",
        "_G._VERSION: string",
        "_G.assert: function",
        "_G.bit: table",
        "_G.bit.arshift: function",
        "_G.bit.band: function",
        "_G.bit.bnot: function",
        "_G.bit.bor: function",
        "_G.bit.bswap: function",
        "_G.bit.bxor: function",
        "_G.bit.lshift: function",
        "_G.bit.rol: function",
        "_G.bit.ror: function",
        "_G.bit.rshift: function",
        "_G.bit.tobit: function",
        "_G.bit.tohex: function",
        "_G.collectgarbage: function",
        "_G.coroutine: table",
        "_G.coroutine.create: function",
        "_G.coroutine.isyieldable: function",
        "_G.coroutine.resume: function",
        "_G.coroutine.running: function",
        "_G.coroutine.status: function",
        "_G.coroutine.wrap: function",
        "_G.coroutine.yield: function",
        "_G.error: function",
        "_G.gcinfo: function",
        "_G.getmetatable: function",
        "_G.ipairs: function",
        "_G.load: function",
        "_G.loadstring: function",
        "_G.math: table",
        "_G.math.abs: function",
        "_G.math.acos: function",
        "_G.math.asin: function",
        "_G.math.atan: function",
        "_G.math.atan2: function",
        "_G.math.ceil: function",
        "_G.math.cos: function",
        "_G.math.cosh: function",
        "_G.math.deg: function",
        "_G.math.exp: function",
        "_G.math.floor: function",
        "_G.math.fmod: function",
        "_G.math.frexp: function",
        "_G.math.huge: number",
        "_G.math.ldexp: function",
        "_G.math.log: function",
        "_G.math.log10: function",
        "_G.math.max: function",
        "_G.math.min: function",
        "_G.math.mod: function (_G.math.fmod)",
        "_G.math.modf: function",
        "_G.math.pi: number",
        "_G.math.pow: function",
        "_G.math.rad: function",
        "_G.math.random: function",
        "_G.math.randomseed: function",
        "_G.math.sin: function",
        "_G.math.sinh: function",
        "_G.math.sqrt: function",
        "_G.math.tan: function",
        "_G.math.tanh: function",
        "_G.newproxy: function",
        "_G.next: function",
        "_G.pairs: function",
        "_G.pcall: function",
        "_G.print: function",
        "_G.rawequal: function",
        "_G.rawget: function",
        "_G.rawset: function",
        "_G.select: function",
        "_G.setmetatable: function",
        "_G.string: table",
        "_G.string.byte: function",
        "_G.string.char: function",
        "_G.string.find: function",
        "_G.string.format: function",
        "_G.string.gfind: function (_G.string.gmatch)",
        "_G.string.gmatch: function",
        "_G.string.gsub: function",
        "_G.string.len: function",
        "_G.string.lower: function",
        "_G.string.match: function",
        "_G.string.rep: function",
        "_G.string.reverse: function",
        "_G.string.sub: function",
        "_G.string.upper: function",
        "_G.table: table",
        "_G.table.concat: function",
        "_G.table.foreach: function",
        "_G.table.foreachi: function",
        "_G.table.getn: function",
        "_G.table.insert: function",
        "_G.table.maxn: function",
        "_G.table.move: function",
        "_G.table.remove: function",
        "_G.table.setn: function",
        "_G.table.sort: function",
        "_G.tonumber: function",
        "_G.tostring: function",
        "_G.type: function",
        "_G.unpack: function",
        "_G.xpcall: function",
    ];

    [Fact]
    public void The_safe_set_reaches_only_the_reviewed_functions()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        Assert.Equal(Reviewed.Order(StringComparer.Ordinal), Reachable(engine));
    }

    // What each library that reaches outside adds to the safe set (add-host-libraries task 5.1, library-opt-in): exactly
    // these, reviewed as the safe set's list is. io's handles share one metatable, reached first through io.stdin.
    private static readonly Dictionary<string, string[]> HostAdditions = new()
    {
        ["io"] =
        [
            "(metatable of _G.io.stderr): table ((metatable of _G.io.stdin))",
            "(metatable of _G.io.stdin).__gc: function",
            "(metatable of _G.io.stdin).__index: table ((metatable of _G.io.stdin))",
            "(metatable of _G.io.stdin).__tostring: function",
            "(metatable of _G.io.stdin).close: function",
            "(metatable of _G.io.stdin).flush: function",
            "(metatable of _G.io.stdin).lines: function",
            "(metatable of _G.io.stdin).read: function",
            "(metatable of _G.io.stdin).seek: function",
            "(metatable of _G.io.stdin).setvbuf: function",
            "(metatable of _G.io.stdin).write: function",
            "(metatable of _G.io.stdin): table",
            "(metatable of _G.io.stdout): table ((metatable of _G.io.stdin))",
            "_G.io.close: function",
            "_G.io.flush: function",
            "_G.io.input: function",
            "_G.io.lines: function",
            "_G.io.open: function",
            "_G.io.output: function",
            "_G.io.read: function",
            "_G.io.stderr: userdata",
            "_G.io.stdin: userdata",
            "_G.io.stdout: userdata",
            "_G.io.tmpfile: function",
            "_G.io.type: function",
            "_G.io.write: function",
            "_G.io: table",
        ],
        ["os time"] = ["_G.os.clock: function", "_G.os.date: function", "_G.os.difftime: function", "_G.os.setlocale: function", "_G.os.time: function", "_G.os: table"],
        ["os files"] = ["_G.os.remove: function", "_G.os.rename: function", "_G.os.tmpname: function", "_G.os: table"],
        ["os environment"] = ["_G.os.getenv: function", "_G.os: table"],
        ["os process"] = ["_G.os.execute: function", "_G.os.exit: function", "_G.os: table"],
        ["package"] =
        [
            "_G.module: function",
            "_G.package.config: string",
            "_G.package.cpath: string",
            "_G.package.loaded._G: table (the globals)",
            "_G.package.loaded.bit: table (_G.bit)",
            "_G.package.loaded.coroutine: table (_G.coroutine)",
            "_G.package.loaded.math: table (_G.math)",
            "_G.package.loaded.package: table (_G.package)",
            "_G.package.loaded.string: table (_G.string)",
            "_G.package.loaded.table: table (_G.table)",
            "_G.package.loaded: table",
            "_G.package.loaders.[number]: function", // the four loaders: the list compares as a set
            "_G.package.loaders: table",
            "_G.package.loadlib: function",
            "_G.package.path: string",
            "_G.package.preload: table",
            "_G.package.preload.table.clear: function", // loaders that put table.clear and table.new in _G.table
            "_G.package.preload.table.new: function",
            "_G.package.searchpath: function", // LuaJIT 2.1's, through the module source (add-luajit-extensions D4)
            "_G.package.seeall: function",
            "_G.package: table",
            "_G.require: function",
        ],
        ["loadfile"] = ["_G.dofile: function", "_G.loadfile: function"],
    };

    public static TheoryData<string> HostLibraryNames() => [.. HostAdditions.Keys];

    [Theory]
    [MemberData(nameof(HostLibraryNames))]
    public void Each_host_library_adds_only_its_reviewed_functions(string name)
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(HostLibrary(name, new LuaMemoryFileSystem()));
        var found = Reachable(engine);
        Assert.Empty(Reviewed.Except(found)); // the safe set is all still there
        Assert.Equal(HostAdditions[name].Order(StringComparer.Ordinal), found.Except(Reviewed));
    }

    [Fact]
    public void Everything_but_the_process_piece_grants_no_process()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var files = new LuaMemoryFileSystem();
        engine.Open(HostLibrary("io", files), HostLibrary("os time", files), HostLibrary("os files", files), HostLibrary("os environment", files));
        var found = Reachable(engine);
        Assert.DoesNotContain("_G.os.execute: function", found);
        Assert.DoesNotContain("_G.os.exit: function", found);
        Assert.Contains("_G.os.getenv: function", found);
    }

    // What the debug library adds (add-debug-and-package-libraries task 4.1, library-opt-in): its functions, and the
    // registry table getregistry returns, walked as a root of its own since only a call reaches it.
    private static readonly string[] DebugAdditions =
    [
        "(debug registry): table",
        "(debug registry).stored: string",
        "_G.debug.getfenv: function",
        "_G.debug.gethook: function",
        "_G.debug.getinfo: function",
        "_G.debug.getlocal: function",
        "_G.debug.getmetatable: function",
        "_G.debug.getregistry: function",
        "_G.debug.getupvalue: function",
        "_G.debug.setfenv: function",
        "_G.debug.sethook: function",
        "_G.debug.setlocal: function",
        "_G.debug.setmetatable: function",
        "_G.debug.setupvalue: function",
        "_G.debug.traceback: function",
        "_G.debug.upvalueid: function", // LuaJIT 2.1's (add-luajit-extensions D4)
        "_G.debug.upvaluejoin: function",
        "_G.debug: table",
    ];

    [Fact]
    public void The_debug_library_adds_only_its_reviewed_functions_and_registry()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Debug);
        var getRegistry = engine.Globals[engine.CreateString("debug")].AsTable()[engine.CreateString("getregistry")];
        var registry = engine.Call(getRegistry).AsTable();
        registry[engine.CreateString("stored")] = engine.CreateString("by a script");
        var found = Reachable(engine, ("(debug registry)", registry));
        Assert.Empty(Reviewed.Except(found));
        Assert.Equal(DebugAdditions.Order(StringComparer.Ordinal), found.Except(Reviewed));
    }

    [Fact]
    public void A_null_port_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.Io(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsTime(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsFiles(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsEnvironment(null!));
        Assert.Throws<ArgumentNullException>(() => LuaLibraries.OsProcess(null!));
    }

    private static LuaLibrary HostLibrary(string name, LuaMemoryFileSystem files) => name switch
    {
        "io" => LuaLibraries.Io(files),
        "os time" => LuaLibraries.OsTime(new TestClock(DateTimeOffset.UnixEpoch)),
        "os files" => LuaLibraries.OsFiles(files),
        "os environment" => LuaLibraries.OsEnvironment(new AllowList()),
        "package" => LuaLibraries.Package(LuaModuleSources.FromFileSystem(files)),
        "loadfile" => LuaLibraries.FileLoading(files),
        _ => LuaLibraries.OsProcess(new RecordingProcess()),
    };

    [Fact]
    public void An_added_function_is_found()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var hidden = engine.CreateTable();
        hidden[engine.CreateString("escape")] = engine.CreateFunction("escape", static (ref LuaCallContext c) => 0);
        var mt = engine.CreateTable();
        mt[engine.CreateString("__index")] = hidden;
        engine.SetTypeMetatable(LuaType.String, mt);
        var found = Reachable(engine);
        Assert.NotEqual(Reviewed.Order(StringComparer.Ordinal), found);
        Assert.Contains("(string metatable).__index.escape: function", found);
    }

    [Fact]
    public void A_function_environment_is_walked()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var env = engine.CreateTable();
        env[engine.CreateString("secret")] = engine.CreateFunction("secret", static (ref LuaCallContext c) => 0);
        var function = ((LuaLoadResult.Loaded)engine.Load("return 1", "=f", env)).Function;
        engine.Globals[engine.CreateString("f")] = function;
        Assert.Contains("(environment of _G.f).secret: function", Reachable(engine));
    }

    // Every value reachable from the globals, as "path: type", once per path; a table seen before is named, not walked.
    // Breadth first, so each object is named by its shortest path (_G.string, not _G.package.loaded.string), whichever
    // libraries alias it. Extra roots are what only a call reaches, such as debug's registry.
    private static List<string> Reachable(LuaEngine engine, params (string Path, LuaValue Value)[] roots)
    {
        var found = new List<string>();
        var seen = new Dictionary<LuaObject, string>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<(string Path, LuaObject Object)>();
        void Visit(string path, LuaValue value)
        {
            if (value.AsObject() is { } obj && seen.TryGetValue(obj, out var name))
            {
                found.Add($"{path}: {value.TypeName} ({name})");
                return;
            }

            if (value.TryGetTable(out var table))
            {
                seen[table] = path == "_G" ? "the globals" : path;
                found.Add(path == "_G" ? "_G: table (the globals)" : $"{path}: table");
                pending.Enqueue((path, table));
            }
            else if (value.TryGetFunction(out var function))
            {
                seen[function] = path;
                found.Add($"{path}: function");
                pending.Enqueue((path, function));
            }
            else if (value.TryGetUserdata(out var userdata))
            {
                seen[userdata] = path;
                found.Add($"{path}: userdata");
                pending.Enqueue((path, userdata));
            }
            else
            {
                found.Add($"{path}: {value.TypeName}");
            }
        }

        Visit("_G", engine.Globals);
        foreach (var type in Enum.GetValues<LuaType>())
        {
            if (engine.GetTypeMetatable(type) is { } mt)
            {
                Visit($"({type.ToString().ToLowerInvariant()} metatable)", mt);
            }
        }

        foreach (var (rootPath, rootValue) in roots)
        {
            Visit(rootPath, rootValue);
        }

        while (pending.TryDequeue(out var next))
        {
            var (path, obj) = next;
            switch (obj)
            {
                case LuaTable table:
                    foreach (var (k, v) in table)
                    {
                        Visit($"{path}.{(k.IsString ? k.AsString().ToString() : "[" + k.TypeName + "]")}", v);
                    }

                    if (table.Metatable is { } mt)
                    {
                        Visit($"(metatable of {path})", mt);
                    }

                    break;
                case LuaFunction function when engine.GetEnvironment(function) is { } env:
                    Visit($"(environment of {path})", env);
                    break;
                case LuaUserdata { Metatable: { } umt }:
                    Visit($"(metatable of {path})", umt);
                    break;
            }
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    }
}
