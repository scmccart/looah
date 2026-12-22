using System.Buffers;
using System.Text;

namespace Looah;

/// <summary>
/// Lua 5.1's module system (§5.3): <c>require</c>, <c>module</c> and the <c>package</c> table, with PUC-Rio 5.1.5's
/// results and messages (add-debug-and-package-libraries D1–D3), on the runtime's public API (host-ports R9). Modules
/// come only from <c>package.preload</c>, the host's overrides, build-time compiled modules (M4) and the host's module
/// source, in that order (host-ports R10, D-036); nothing reads a file or the environment on its own. Every call into
/// Lua goes through <see cref="LuaCallContext.CallThen"/>, so a module's main chunk may yield (D-069).
/// </summary>
internal sealed class PackageLibrary : LuaLibrary
{
    // The libraries 5.1's luaL_register records in package.loaded as it opens them; those already open when package is
    // installed are recorded the same way.
    private static readonly string[] StandardNames = ["_G", "coroutine", "string", "table", "math", "io", "os", "debug"];

    private readonly ILuaModuleSource? _source;
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _overrides;

    public PackageLibrary(ILuaModuleSource? source, LuaPackageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _source = source;
        _overrides = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        foreach (var (name, text) in options.Overrides ?? new Dictionary<string, ReadOnlyMemory<byte>>())
        {
            ArgumentNullException.ThrowIfNull(name, nameof(options));
            _overrides[name] = text;
        }
    }

    public override string Name => "package";

    public override void Install(LuaEngine engine)
    {
        var package = engine.CreateTable(0, 8);
        var state = new PackageState(engine, package, _source, _overrides);
        void Set(LuaTable table, string name, LuaHostFunction body) => table[engine.CreateString(name)] = engine.CreateFunction(name, body);

        var loaders = engine.CreateTable(4, 0);
        loaders[1] = engine.CreateFunction("loader", (ref LuaCallContext c) => PreloadLoader(ref c, state));
        loaders[2] = engine.CreateFunction("loader", (ref LuaCallContext c) => LuaLoader(ref c, state));
        loaders[3] = engine.CreateFunction("loader", (ref LuaCallContext c) => NativeLoader(ref c, state, allInOne: false));
        loaders[4] = engine.CreateFunction("loader", (ref LuaCallContext c) => NativeLoader(ref c, state, allInOne: true));

        package[state.LoadersKey] = loaders;
        package[state.PreloadKey] = engine.CreateTable();
        package[state.LoadedKey] = state.Loaded;
        package[state.PathKey] = engine.CreateString("?.lua;?/init.lua"); // no LUA_PATH: that would be the environment (host-ports R2)
        package[state.CPathKey] = LuaString.Empty;
        package[engine.CreateString("config")] = engine.CreateString("/\n;\n?\n!\n-");
        Set(package, "loadlib", LoadLib);
        Set(package, "seeall", SeeAll);

        foreach (var name in StandardNames)
        {
            var key = engine.CreateString(name);
            if (engine.Globals.RawGet(key).IsTable)
            {
                state.Loaded[key] = engine.Globals.RawGet(key);
            }
        }

        state.Loaded[engine.CreateString("package")] = package;
        engine.Globals[engine.CreateString("package")] = package;
        Set(engine.Globals, "require", (ref LuaCallContext c) => Require(ref c, state));
        Set(engine.Globals, "module", (ref LuaCallContext c) => Module(ref c, state));
    }

    // require(name): package.loaded first; else each of package.loaders in turn, with the name, until one returns a
    // function, which is called with the name while the sentinel marks the module as loading (ll_require). The values
    // pushed while searching are the state, the loaders table, the message so far and the next index.
    private static int Require(ref LuaCallContext c, PackageState state)
    {
        var name = c.CheckString(0);
        var loaded = state.Loaded.RawGet(name);
        if (loaded.IsTruthy)
        {
            if (loaded == state.Sentinel)
            {
                c.Error(Message(c.Engine, "loop or previous error loading module '", name, "'"));
            }

            return c.Return(loaded);
        }

        var loaders = c.Index(state.Package, state.LoadersKey);
        if (!loaders.IsTable)
        {
            c.Error("'package.loaders' must be a table");
        }

        c.Push(state.Self);
        c.Push(loaders);
        c.Push(LuaString.Empty);
        c.Push(1);
        return Search(ref c);
    }

    private const int SearchSlots = 4; // state, loaders, message, index

    private static int Search(ref LuaCallContext c)
    {
        var slots = c.Pushed(SearchSlots);
        var name = c.CheckString(0);
        var index = (int)slots[3].AsNumber();
        var loader = slots[1].AsTable().RawGet(index);
        if (loader.IsNil)
        {
            c.Error(Message(c.Engine, "module '", name, "' not found:", slots[2].AsString()));
        }

        return c.CallThen(loader, [name], static (ref LuaCallContext c, bool ok, int count) =>
        {
            var found = count > 0 ? c.Pushed(count)[0] : LuaValue.Nil;
            c.Pop(count);
            var slots = c.Pushed(SearchSlots);
            var state = (PackageState)slots[0].AsUserdata().Value;
            var name = c.CheckString(0);
            if (found.IsFunction)
            {
                c.Pop(SearchSlots);
                c.Push(state.Self);
                state.Loaded[name] = state.Sentinel;
                return c.CallThen(found, [name], static (ref LuaCallContext c, bool ok, int count) =>
                {
                    var result = count > 0 ? c.Pushed(count)[0] : LuaValue.Nil;
                    c.Pop(count);
                    var state = (PackageState)c.Pushed(1)[0].AsUserdata().Value;
                    var name = c.CheckString(0);
                    if (!result.IsNil)
                    {
                        state.Loaded[name] = result;
                    }

                    var value = state.Loaded.RawGet(name);
                    if (value == state.Sentinel)
                    {
                        value = LuaValue.True;
                        state.Loaded[name] = value;
                    }

                    return c.Return(value);
                });
            }

            var message = slots[2].AsString();
            var index = slots[3].AsNumber();
            if (found.IsString || found.IsNumber) // lua_isstring: a number's text joins the message too
            {
                var piece = c.Engine.ToText(found);
                if ((long)message.Length + piece.Length > c.Engine.Options.MaxStringLength)
                {
                    c.Error("memory allocation error: block too big"); // the message is a string a script builds
                }

                message = Message(c.Engine, message, piece);
            }

            c.Pop(2);
            c.Push(message);
            c.Push(index + 1);
            return Search(ref c);
        });
    }

    // Loader 1: package.preload[name], or the line saying it isn't there.
    private static int PreloadLoader(ref LuaCallContext c, PackageState state)
    {
        var name = c.CheckString(0);
        var preload = c.Index(state.Package, state.PreloadKey);
        if (!preload.IsTable)
        {
            c.Error("'package.preload' must be a table");
        }

        var loader = c.Index(preload, name);
        return loader.IsNil ? c.Return(Message(c.Engine, "\n\tno field package.preload['", name, "']")) : c.Return(loader);
    }

    // Loader 2, the Lua loader: the host's overrides by name, then build-time compiled modules, then the module source
    // through package.path (D2). Returns the compiled chunk, or the lines naming the places tried.
    private static int LuaLoader(ref LuaCallContext c, PackageState state)
    {
        var name = c.CheckString(0);
        if (state.Overrides.Count > 0 && state.Overrides.TryGetValue(name.ToString(), out var text))
        {
            var label = "=" + name;
            return Compiled(ref c, name, "override", c.Engine.Load(Capped(ref c, text), label));
        }

        if (TryCompiledModule(name, out var compiled))
        {
            return c.Return(compiled);
        }

        var path = PathTemplates(ref c, state, state.PathKey);
        var file = Slashed(name.AsSpan());
        var limit = c.Engine.Options.MaxStringLength;
        var tried = new ArrayBufferWriter<byte>();
        var candidate = new ArrayBufferWriter<byte>();
        var rest = CText.UpToZero(path.AsSpan());
        while (NextTemplate(ref rest, out var template))
        {
            Expand(template, file, candidate, limit);
            var bytes = candidate.WrittenSpan;
            if (state.Source is { } source && LuaPath.TryNormalize(bytes, out var normalized) && source.TryRead(normalized, limit, out var module))
            {
                var label = Encoding.UTF8.GetString(bytes); // valid UTF-8: the policy refuses anything else
                return Compiled(ref c, name, "file '" + label + "'", c.Engine.Load(Capped(ref c, module), "@" + label));
            }

            // A candidate the policy refuses is listed like a missing one: for the script, no such file exists.
            AppendTried(tried, bytes, limit);
        }

        return c.Return(c.Engine.CreateString(tried.WrittenSpan));
    }

    // M4's seam (D-036, host-ports R10): modules compiled to C# at build time are found here, by name, between the
    // overrides and the module source. None exist yet.
    private static bool TryCompiledModule(LuaString name, out LuaFunction? function)
    {
        _ = name;
        function = null;
        return false;
    }

    private static ReadOnlyMemory<byte> Capped(ref LuaCallContext c, ReadOnlyMemory<byte> source)
    {
        if (source.Length > c.Engine.Options.MaxStringLength)
        {
            c.Error("memory allocation error: block too big");
        }

        return source;
    }

    private static int Compiled(ref LuaCallContext c, LuaString name, string from, LuaLoadResult result)
    {
        if (result is LuaLoadResult.Rejected rejected)
        {
            c.Error(Message(c.Engine, "error loading module '", name, "' from " + from + ":\n\t" + rejected.Message));
        }

        return c.Return(((LuaLoadResult.Loaded)result).Function);
    }

    // Loaders 3 and 4, the C loaders: they search package.cpath (for the all-in-one loader, by the name's root, and only
    // for a dotted name), and since no library can be loaded, a hit fails as loadlib does.
    private static int NativeLoader(ref LuaCallContext c, PackageState state, bool allInOne)
    {
        var name = c.CheckString(0).AsSpan();
        if (allInOne)
        {
            var dot = name.IndexOf((byte)'.');
            if (dot < 0)
            {
                return 0;
            }

            name = name[..dot];
        }

        var cpath = PathTemplates(ref c, state, state.CPathKey);
        var file = Slashed(name);
        var limit = c.Engine.Options.MaxStringLength;
        var tried = new ArrayBufferWriter<byte>();
        var candidate = new ArrayBufferWriter<byte>();
        var rest = CText.UpToZero(cpath.AsSpan());
        while (NextTemplate(ref rest, out var template))
        {
            Expand(template, file, candidate, limit);
            AppendTried(tried, candidate.WrittenSpan, limit);
        }

        return c.Return(c.Engine.CreateString(tried.WrittenSpan));
    }

    // package.path or package.cpath, which must be a string (or a number, as lua_tostring reads it).
    private static LuaString PathTemplates(ref LuaCallContext c, PackageState state, LuaString key)
    {
        var path = c.Index(state.Package, key);
        if (!path.IsString && !path.IsNumber)
        {
            c.Error("'package." + key + "' must be a string");
        }

        return c.Engine.ToText(path);
    }

    // The module name with each '.' turned into the directory separator, '/'.
    private static byte[] Slashed(ReadOnlySpan<byte> name)
    {
        var file = name.ToArray();
        file.AsSpan().Replace((byte)'.', (byte)'/');
        return file;
    }

    // The next ';'-separated template of a path, skipping empty ones; false when none is left. Templates are taken one
    // at a time, so a long path costs only the candidate being tried.
    private static bool NextTemplate(ref ReadOnlySpan<byte> rest, out ReadOnlySpan<byte> template)
    {
        while (!rest.IsEmpty && rest[0] == (byte)';')
        {
            rest = rest[1..];
        }

        var end = rest.IndexOf((byte)';');
        template = end < 0 ? rest : rest[..end];
        rest = end < 0 ? default : rest[end..];
        return !template.IsEmpty;
    }

    // The template with every '?' replaced by the file name, into candidate, refused before it is built if it would be
    // longer than a string may be: a script controls both the path and the name (engine R4).
    private static void Expand(ReadOnlySpan<byte> template, ReadOnlySpan<byte> file, ArrayBufferWriter<byte> candidate, int limit)
    {
        var marks = template.Count((byte)'?');
        if (template.Length - marks + ((long)marks * file.Length) > limit)
        {
            throw new LuaException("string length overflow");
        }

        candidate.ResetWrittenCount();
        while (true)
        {
            var mark = template.IndexOf((byte)'?');
            candidate.Write(mark < 0 ? template : template[..mark]);
            if (mark < 0)
            {
                return;
            }

            candidate.Write(file);
            template = template[(mark + 1)..];
        }
    }

    // Adds "\n\tno file 'candidate'" to the message, refused if the message would pass the string limit.
    private static void AppendTried(ArrayBufferWriter<byte> tried, ReadOnlySpan<byte> candidate, int limit)
    {
        var prefix = "\n\tno file '"u8;
        if ((long)tried.WrittenCount + prefix.Length + candidate.Length + 1 > limit)
        {
            throw new LuaException("string length overflow");
        }

        tried.Write(prefix);
        tried.Write(candidate);
        tried.Write("'"u8);
    }

    // package.loadlib(path, init): no dynamic libraries, as a PUC-Rio built without dlopen.
    private static int LoadLib(ref LuaCallContext c)
    {
        c.CheckString(0);
        c.CheckString(1);
        c.Push(LuaValue.Nil);
        c.Push(c.Engine.CreateString("dynamic libraries not enabled; check your Lua installation"));
        c.Push(c.Engine.CreateString("absent"));
        return 3;
    }

    // package.seeall(module): the module's metatable gets __index = the globals. Unlike PUC-Rio's ll_seeall, a
    // protected metatable (one with a __metatable field) is refused as setmetatable refuses it, so a script can't
    // rewrite the __index of a metatable the host protected.
    private static int SeeAll(ref LuaCallContext c)
    {
        var module = c.CheckTable(0);
        var mt = module.Metatable;
        if (mt is not null && !mt.RawGet(c.Engine.CreateString("__metatable")).IsNil)
        {
            c.Error("cannot change a protected metatable");
        }

        if (mt is null)
        {
            mt = c.Engine.CreateTable();
            module.Metatable = mt;
        }

        mt[c.Engine.CreateString("__index")] = c.Engine.Globals;
        return 0;
    }

    // module(name, ...): package.loaded[name], else the global table of that dotted name, created as needed; _M, _NAME
    // and _PACKAGE unless it has a _NAME; then the environment of the calling Lua function, then each option called
    // with the module (ll_module, D3). The values pushed while calling options are the module and the next index.
    private static int Module(ref LuaCallContext c, PackageState state)
    {
        var name = c.CheckString(0);
        var engine = c.Engine;
        var found = state.Loaded.RawGet(name);
        if (!found.TryGetTable(out var module))
        {
            if (!FindTable(engine, engine.Globals, name.AsSpan(), out module))
            {
                c.Error(Message(engine, "name conflict for module '", name, "'"));
            }

            state.Loaded[name] = module;
        }

        if (c.Index(module, state.NameKey).IsNil)
        {
            module[engine.CreateString("_M")] = module;
            module[state.NameKey] = name;
            var dot = name.AsSpan().LastIndexOf((byte)'.');
            module[engine.CreateString("_PACKAGE")] = engine.CreateString(name.AsSpan()[..(dot + 1)]);
        }

        var caller = c.GetLevel(1);
        if (caller.Function is not { } function || !engine.TrySetEnvironment(function, module))
        {
            c.Error("'module' not called from a Lua function");
        }

        c.Push(module);
        c.Push(1);
        return NextOption(ref c);
    }

    private static int NextOption(ref LuaCallContext c)
    {
        var slots = c.Pushed(2);
        var module = slots[0];
        var index = (int)slots[1].AsNumber();
        if (index >= c.ArgumentCount)
        {
            return 0;
        }

        c.Pop(1);
        c.Push(index + 1);
        return c.CallThen(c[index], [module], static (ref LuaCallContext c, bool ok, int count) =>
        {
            c.Pop(count);
            return NextOption(ref c);
        });
    }

    // luaL_findtable: walks a dotted name from the globals, making a table for each missing part; false if a part holds
    // something other than a table. Parts are read and written raw (luaL_findtable writes through lua_settable, which
    // differs only for a __newindex on the globals or on a table a script put there).
    private static bool FindTable(LuaEngine engine, LuaTable from, ReadOnlySpan<byte> name, out LuaTable table)
    {
        table = from;
        while (true)
        {
            var dot = name.IndexOf((byte)'.');
            var part = engine.CreateString(dot < 0 ? name : name[..dot]);
            var value = table.RawGet(part);
            if (value.IsNil)
            {
                var created = engine.CreateTable();
                table.RawSet(part, created);
                table = created;
            }
            else if (value.TryGetTable(out var existing))
            {
                table = existing;
            }
            else
            {
                return false;
            }

            if (dot < 0)
            {
                return true;
            }

            name = name[(dot + 1)..];
        }
    }

    // A message from text and Lua strings, keeping the strings' bytes.
    private static LuaString Message(LuaEngine engine, params ReadOnlySpan<object> parts)
    {
        var buffer = new ArrayBufferWriter<byte>();
        foreach (var part in parts)
        {
            if (part is LuaString s)
            {
                buffer.Write(s.AsSpan());
            }
            else
            {
                buffer.Write(Encoding.UTF8.GetBytes((string)part));
            }
        }

        return engine.CreateString(buffer.WrittenSpan);
    }

    private sealed class PackageState
    {
        public PackageState(LuaEngine engine, LuaTable package, ILuaModuleSource? source, Dictionary<string, ReadOnlyMemory<byte>> overrides)
        {
            Package = package;
            Loaded = engine.CreateTable();
            Source = source;
            Overrides = overrides;
            Self = new LuaUserdata(this);
            Sentinel = new LuaUserdata(new object());
            LoadersKey = engine.CreateString("loaders");
            PreloadKey = engine.CreateString("preload");
            LoadedKey = engine.CreateString("loaded");
            PathKey = engine.CreateString("path");
            CPathKey = engine.CreateString("cpath");
            NameKey = engine.CreateString("_NAME");
        }

        /// <summary>The <c>package</c> table, whose fields the loaders read each time, as 5.1's read their environment.</summary>
        public LuaTable Package { get; }

        /// <summary>The loaded modules: what <c>package.loaded</c> starts as, and keeps being for <c>require</c> if replaced.</summary>
        public LuaTable Loaded { get; }

        public ILuaModuleSource? Source { get; }

        public Dictionary<string, ReadOnlyMemory<byte>> Overrides { get; }

        /// <summary>This state as a value, pushed so static continuations find it.</summary>
        public LuaUserdata Self { get; }

        /// <summary>What <c>package.loaded[name]</c> holds while the module loads, and after it failed to.</summary>
        public LuaUserdata Sentinel { get; }

        public LuaString LoadersKey { get; }

        public LuaString PreloadKey { get; }

        public LuaString LoadedKey { get; }

        public LuaString PathKey { get; }

        public LuaString CPathKey { get; }

        public LuaString NameKey { get; }
    }
}
