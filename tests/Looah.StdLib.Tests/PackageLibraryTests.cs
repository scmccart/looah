using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>
/// The package library's scenarios that need a host (add-debug-and-package-libraries D1–D3, tasks 3.1 and 3.2): the
/// module source, overrides, the path policy on templates, yielding while loading, and what <c>module</c> changes.
/// The rest is in the recorded <c>tests/conformance/package</c> scripts.
/// </summary>
public sealed class PackageLibraryTests
{
    private static Lua WithPackage(ILuaModuleSource? source = null, LuaPackageOptions? options = null, LuaEngineOptions? engine = null)
    {
        var lua = new Lua(engine);
        lua.Engine.Open(LuaLibraries.Package(source, options));
        return lua;
    }

    private static ILuaModuleSource Modules(params (string Path, string Source)[] modules) =>
        LuaModuleSources.FromDictionary(modules.Select(m => KeyValuePair.Create(m.Path, m.Source)));

    [Fact]
    public void The_safe_set_has_no_package_functions()
    {
        var lua = new Lua();
        Assert.Equal("nil nil nil nil nil\n", lua.Run("print(type(require) == 'function' or nil, module, package, loadfile, dofile)").Replace('\t', ' '));
    }

    [Fact]
    public void Without_a_source_require_lists_preload_and_the_path_and_reads_nothing()
    {
        var lua = WithPackage();
        Assert.Equal(
            "false\tmodule 'x' not found:\n\tno field package.preload['x']\n\tno file 'x.lua'\n\tno file 'x/init.lua'\n",
            lua.Run("print(pcall(require, 'x'))"));
        Assert.Equal("?.lua;?/init.lua\t\n", lua.Run("print(package.path, package.cpath)"));
    }

    [Fact]
    public void A_module_from_the_source_gets_its_path_as_chunk_name()
    {
        var lua = WithPackage(Modules(("ui/button.lua", "local name = ... return { name = name, fail = function() error('pressed') end }")));
        Assert.Equal("ui.button\tfalse\tui/button.lua:1: pressed\n", lua.Run("local b = require('ui.button') print(b.name, pcall(b.fail))"));
    }

    [Fact]
    public void A_module_source_is_loaded_as_a_file_skipping_a_shebang_line_and_refusing_binary()
    {
        // As luaL_loadfile, which PUC-Rio's Lua loader uses: '#' starts a line to skip, and a 1B after it is binary.
        var lua = WithPackage(Modules(("run.lua", "#!/usr/bin/env lua\nreturn 42"), ("bin.lua", "#!x\n\u001bLua")));
        Assert.Equal("42\n", lua.Run("print(require('run'))"));
        Assert.Contains("from file 'bin.lua':", lua.Run("print(pcall(require, 'bin'))"), StringComparison.Ordinal);
    }

    [Fact]
    public void An_override_wins_over_the_source_which_is_not_asked()
    {
        var source = new RecordingSource(Modules(("ai.lua", "return 'from the source'")));
        var lua = WithPackage(source, new LuaPackageOptions { Overrides = new Dictionary<string, ReadOnlyMemory<byte>> { ["ai"] = "return 'override', ..."u8.ToArray() } });
        Assert.Equal("override\n", lua.Run("print(require('ai'))"));
        Assert.Empty(source.Asked);
    }

    [Fact]
    public void An_override_still_comes_after_preload_and_reports_its_own_errors()
    {
        var overrides = new Dictionary<string, ReadOnlyMemory<byte>> { ["ai"] = "return 'override'"u8.ToArray(), ["broken"] = "x ="u8.ToArray(), ["fails"] = "error('no')"u8.ToArray() };
        var lua = WithPackage(options: new LuaPackageOptions { Overrides = overrides });
        Assert.Equal("preload\n", lua.Run("package.preload.ai = function() return 'preload' end print(require('ai'))"));
        Assert.Equal("false\terror loading module 'broken' from override:\n\tbroken:1: unexpected symbol near '<eof>'\n", lua.Run("print(pcall(require, 'broken'))"));
        Assert.Equal("false\tfails:1: no\n", lua.Run("print(pcall(require, 'fails'))"));
    }

    [Fact]
    public void Overrides_are_copied_when_the_library_is_made()
    {
        var overrides = new Dictionary<string, ReadOnlyMemory<byte>> { ["a"] = "return 1"u8.ToArray() };
        var library = LuaLibraries.Package(options: new LuaPackageOptions { Overrides = overrides });
        overrides["a"] = "return 2"u8.ToArray();
        var lua = new Lua();
        lua.Engine.Open(library);
        Assert.Equal("1\n", lua.Run("print(require('a'))"));
    }

    [Theory]
    [InlineData("../?.lua", "../x.lua")]
    [InlineData("/?.lua", "/x.lua")]
    [InlineData("C:/?.lua", "C:/x.lua")]
    [InlineData("a/../../?.lua", "a/../../x.lua")]
    [InlineData("\\\\server\\?.lua", "\\\\server\\x.lua")]
    public void A_template_the_policy_refuses_is_never_asked_for(string template, string candidate)
    {
        var source = new RecordingSource(Modules(("x.lua", "return 'found'")));
        var lua = WithPackage(source);
        var output = lua.Run($"package.path = [[{template}]] print(pcall(require, 'x'))");
        Assert.Empty(source.Asked);
        Assert.Equal($"false\tmodule 'x' not found:\n\tno field package.preload['x']\n\tno file '{candidate}'\n", output);
    }

    [Fact]
    public void A_module_name_cannot_climb_out_either()
    {
        var source = new RecordingSource(Modules(("x.lua", "return 'found'")));
        var lua = WithPackage(source);
        lua.Run("print(pcall(require, '..x')) print(pcall(require, '/x'))");
        Assert.Empty(source.Asked);
    }

    [Fact]
    public void The_source_is_asked_for_normalised_candidates_in_order()
    {
        var source = new RecordingSource();
        var lua = WithPackage(source);
        lua.Run("package.path = './?.lua;lib\\\\?.lua;?/init.lua' pcall(require, 'a.b')");
        Assert.Equal(["a/b.lua", "lib/a/b.lua", "a/b/init.lua"], source.Asked);
    }

    [Fact]
    public void A_failing_source_is_a_Lua_error()
    {
        var lua = WithPackage(new ThrowingSource());
        Assert.StartsWith("false\t", lua.Run("print(pcall(require, 'x'))"));
    }

    [Fact]
    public void A_module_longer_than_the_string_limit_is_refused()
    {
        var lua = WithPackage(Modules(("big.lua", "return '" + new string('x', 200) + "'")), engine: new LuaEngineOptions { MaxStringLength = 100 });
        Assert.Equal("false\tmemory allocation error: block too big\n", lua.Run("print(pcall(require, 'big'))"));
    }

    [Fact]
    public void Loaders_loadlib_and_config_are_as_in_5_1()
    {
        var lua = WithPackage();
        Assert.Equal("4\n", lua.Run("print(#package.loaders)"));
        Assert.Equal("nil\tdynamic libraries not enabled; check your Lua installation\tabsent\n", lua.Run("print(package.loadlib('x', 'y'))"));
        Assert.Equal("\"/\\\n;\\\n?\\\n!\\\n-\"\n", lua.Run("print(string.format('%q', package.config))"));
        Assert.Equal("false\tbad argument #2 to '?' (string expected, got no value)\n", lua.Run("print(pcall(package.loadlib, 'x'))"));
    }

    [Fact]
    public void Nothing_returned_stores_true_and_a_failed_load_stays_failed()
    {
        var lua = WithPackage(Modules(("bad.lua", "x =")));
        Assert.Equal("true\ttrue\n", lua.Run("package.preload.m = function() end print(require('m'), package.loaded.m)"));
        Assert.Equal(
            "false\ttest:1: boom\nfalse\tloop or previous error loading module 'e'\n",
            lua.Run("package.preload.e = function() error('boom') end print(pcall(require, 'e')) print(pcall(require, 'e'))"));
        Assert.Equal("false\terror loading module 'bad' from file 'bad.lua':\n\tbad.lua:1: unexpected symbol near '<eof>'\n", lua.Run("print(pcall(require, 'bad'))"));
    }

    [Fact]
    public void A_module_main_chunk_may_yield_and_a_second_coroutine_sees_it_loading()
    {
        var lua = WithPackage(Modules(("slow.lua", "local v = coroutine.yield('waiting') return 'slow got ' .. v")));
        Assert.Equal(
            "true\twaiting\nfalse\ttest:3: loop or previous error loading module 'slow'\ntrue\ttrue\tslow got go\n",
            lua.Run("""
                local co = coroutine.create(function() return require('slow') end)
                print(coroutine.resume(co))
                print(coroutine.resume(coroutine.create(function() return require('slow') end)))
                print(package.loaded.slow ~= nil, coroutine.resume(co, 'go'))
                """));
    }

    [Fact]
    public void Yielding_while_loading_outside_a_coroutine_fails_with_the_boundary_message()
    {
        var lua = WithPackage(Modules(("y.lua", "coroutine.yield(1)")));
        Assert.Contains("attempt to yield", lua.Run("print(pcall(require, 'y'))"));
    }

    [Fact]
    public void A_cached_require_allocates_nothing()
    {
        var lua = WithPackage();
        var loop = lua.Engine.Call(lua.Compile("package.preload.m = function() return {} end require('m') return function() for i = 1, 100 do require('m') end end"));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Package_loaded_holds_the_libraries_open_before_it()
    {
        var lua = WithPackage();
        Assert.Equal("true\ttrue\ttrue\ttrue\ttrue\ttrue\tnil\n", lua.Run(
            "local l = package.loaded print(l._G == _G, l.string == string, l.table == table, l.math == math, l.coroutine == coroutine, l.package == package, l.io)"));
    }

    // D3: module passed to a function the host loaded with an environment of its own changes that function's
    // environment to the module table, registers the module, and nothing else: the host's environment gains nothing
    // and the module table holds nothing of it.
    [Fact]
    public void Module_passed_to_a_host_loaded_function_changes_only_what_D3_says()
    {
        var lua = WithPackage();
        var engine = lua.Engine;
        var hostEnv = engine.CreateTable();
        hostEnv[engine.CreateString("secret")] = engine.CreateString("host only");
        var host = engine.Load("local m = ... m('victim') return secret, _NAME", "=host", hostEnv) is LuaLoadResult.Loaded loaded ? loaded.Function : throw new InvalidOperationException();
        engine.Globals[engine.CreateString("host")] = host;

        Assert.Equal("nil\tvictim\n", lua.Run("print(host(module))"));

        var victim = engine.Globals[engine.CreateString("victim")].AsTable();
        Assert.Same(victim, engine.GetEnvironment(host));
        Assert.Equal(victim, engine.Call(lua.Compile("return package.loaded.victim")).AsTable());
        Assert.Equal(["_M", "_NAME", "_PACKAGE"], victim.Select(p => p.Key.ToString()).Order(StringComparer.Ordinal));
        Assert.Null(victim.Metatable);
        Assert.Equal(["secret"], hostEnv.Select(p => p.Key.ToString()));
        Assert.Equal("true\n", lua.Run("print(getfenv == nil and true)")); // the script still has no way to the host's table
    }

    [Fact]
    public void Module_needs_a_Lua_caller()
    {
        var lua = WithPackage();
        Assert.Equal("false\t'module' not called from a Lua function\n", lua.Run("print(pcall(module, 'm'))"));
    }

    // Security fix: candidates and the "no file" text grew with package.path and the name, with no limit, before the
    // final string met it: here 25 MB of candidates, or 9 MB of message, from strings under 10 KB.
    [Theory]
    [InlineData("package.path = string.rep('?', 5000) print(pcall(require, string.rep('a', 5000)))")]
    [InlineData("package.path = string.rep('x?;', 3000) print(pcall(require, string.rep('a', 3000)))")]
    [InlineData("package.cpath = string.rep('?', 5000) print(pcall(package.loaders[3], string.rep('a', 5000)))")]
    [InlineData("package.cpath = string.rep('x?;', 3000) print(pcall(package.loaders[4], string.rep('a', 3000) .. '.b'))")]
    public void A_path_that_would_build_too_long_a_string_is_refused_before_it_grows(string script)
    {
        var lua = WithPackage(Modules(("x.lua", "")), engine: new LuaEngineOptions { MaxStringLength = 10_000 });
        lua.Run("print(1)");
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("false\tstring length overflow\n", lua.Run(script));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_000_000);
    }

    [Fact]
    public void A_path_just_within_the_limit_still_works()
    {
        var lua = WithPackage(engine: new LuaEngineOptions { MaxStringLength = 10_000 });
        Assert.StartsWith("false\tmodule 'mod' not found:", lua.Run("package.path = string.rep('x?;', 100) print(pcall(require, 'mod'))"));
    }

    // Security fix: seeall rewrote the __index of a protected metatable (PUC-Rio's ll_seeall does).
    [Fact]
    public void Seeall_refuses_a_protected_metatable()
    {
        var lua = WithPackage();
        var engine = lua.Engine;
        var mt = engine.CreateTable();
        mt[engine.CreateString("__metatable")] = false; // any non-nil value protects it, as for setmetatable
        var t = engine.CreateTable();
        t.Metatable = mt;
        engine.Globals[engine.CreateString("hosted")] = t;
        Assert.Equal("false\tcannot change a protected metatable\n", lua.Run("print(pcall(package.seeall, hosted))"));
        Assert.True(mt.RawGet(engine.CreateString("__index")).IsNil);
        Assert.Equal("true\n", lua.Run("local u = setmetatable({}, {}) package.seeall(u) print(getmetatable(u).__index == _G)"));
    }

    // Security fix: an over-long module file was read whole before the loader's limit applied.
    [Fact]
    public void An_over_long_module_file_fails_require_without_being_read_whole()
    {
        var files = new HugeFiles(1L << 40);
        var lua = WithPackage(LuaModuleSources.FromFileSystem(files), engine: new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal("false\tmemory allocation error: block too big\n", lua.Run("print(pcall(require, 'huge'))"));
        Assert.Equal(1001, files.Stream!.Delivered);
    }

    [Fact]
    public void Searchpath_asks_the_module_source_through_the_path_policy()
    {
        // add-luajit-extensions D4, the package delta's scenario: found, and missing with the places tried.
        var source = new RecordingSource(Modules(("lib/a.lua", "return 1")));
        var lua = WithPackage(source);
        Assert.Equal("lib/a.lua\tnil\t\n\tno file 'b.lua'\n", lua.Run("""
            local found = package.searchpath("lib.a", "?.lua")
            print(found, package.searchpath("b", "?.lua"))
            """));
        Assert.Equal(["lib/a.lua", "b.lua"], source.Asked);

        // A candidate the policy refuses is never asked for, and is listed like a missing file.
        source.Asked.Clear();
        Assert.Equal("nil\t\n\tno file '../lib/a.lua'\n\tno file '/lib/a.lua'\n", lua.Run("print(package.searchpath('lib.a', '../?.lua;/?.lua'))"));
        Assert.Empty(source.Asked);

        // The result is the candidate as built; the source is asked for its normalised path.
        Assert.Equal("./lib/a.lua\n", lua.Run("print(package.searchpath('lib.a', './?.lua'))"));
        Assert.Equal(["lib/a.lua"], source.Asked);
    }

    [Fact]
    public void Searchpath_without_a_source_finds_nothing()
    {
        Assert.Equal("nil\t\n\tno file 'a.lua'\n", WithPackage().Run("print(package.searchpath('a', '?.lua'))"));
    }

    [Fact]
    public void Searchpath_caps_the_name_and_the_list()
    {
        var lua = WithPackage(engine: new LuaEngineOptions { MaxStringLength = 100 });
        Assert.Equal("false\tstring length overflow\n", lua.Run("print(pcall(package.searchpath, ('a.'):rep(40), '?', '.', '//'))"));
        Assert.Equal("false\tstring length overflow\n", lua.Run("print(pcall(package.searchpath, 'aaaaaaaaaa', ('?;'):rep(20)))"));
    }

    private sealed class ThrowingSource : ILuaModuleSource
    {
        public bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source) => throw new IOException("disk on fire");
    }
}
