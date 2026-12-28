using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>
/// The public frame API (add-debug-and-package-libraries D7): <see cref="LuaCallLevel"/>, upvalues on
/// <see cref="LuaFunction"/>, <see cref="LuaThread.GetLevel"/> and <see cref="LuaEngine.Traceback"/>, read by a .NET
/// function and compared with what <c>debug.getinfo</c> gives in PUC-Rio 5.1.5 for the same script.
/// </summary>
public sealed class FrameApiTests
{
    // The script, run as "@frame.lua". In PUC-Rio, probe was a Lua function reporting debug.getinfo(level + 1, "nSlu")
    // as "what|source|short_src|currentline|linedefined|lastlinedefined|namewhat|name|nups"; levels from 1 are the same
    // as the .NET probe's.
    private const string Script = """
        out = {}
        local up = 1
        local function leaf(a, b)
          local c = a + b + up
          probe(1) probe(2) probe(3) probe(4) probe(5) probe(6)
          return c
        end
        local function viaTail() return leaf(1, 2) end
        local t = {}
        function t.field() leaf(3, 4) end
        local function main()
          viaTail()
          t.field()
          pcall(leaf, 5, 6)
        end
        main()
        """;

    // Recorded from PUC-Rio 5.1.5 (lua5.1).
    private static readonly string[] Recorded =
    [
        "Lua|@frame.lua|frame.lua|5|3|7||nil|1",
        "tail|=(tail call)|(tail call)|-1|-1|-1|||0",
        "Lua|@frame.lua|frame.lua|12|11|15|local|main|3",
        "main|@frame.lua|frame.lua|16|0|0||nil|0",
        "C|=[C]|[C]|-1|-1|-1||nil|0",
        "none",
        "Lua|@frame.lua|frame.lua|5|3|7|upvalue|leaf|1",
        "Lua|@frame.lua|frame.lua|10|10|10|field|field|1",
        "Lua|@frame.lua|frame.lua|13|11|15|local|main|3",
        "main|@frame.lua|frame.lua|16|0|0||nil|0",
        "C|=[C]|[C]|-1|-1|-1||nil|0",
        "none",
        "Lua|@frame.lua|frame.lua|5|3|7||nil|1",
        "C|=[C]|[C]|-1|-1|-1|global|pcall|0",
        "Lua|@frame.lua|frame.lua|14|11|15|local|main|3",
        "main|@frame.lua|frame.lua|16|0|0||nil|0",
        "C|=[C]|[C]|-1|-1|-1||nil|0",
        "none",
    ];

    private static string Format(LuaCallLevel level)
    {
        if (!level.Exists)
        {
            return "none";
        }

        // PUC-Rio's tail-call record has an empty name rather than none.
        var name = level.IsTailCall ? "" : level.Name ?? "nil";
        return $"{level.What}|{level.Source}|{level.ShortSource}|{level.CurrentLine}|{level.LineDefined}|"
            + $"{level.LastLineDefined}|{level.NameWhat}|{name}|{level.UpvalueCount}";
    }

    [Fact]
    public void Levels_report_what_debug_getinfo_reports_in_PUC_Rio()
    {
        var engine = TestLua.Engine();
        var seen = new List<string>();
        engine.Globals[engine.CreateString("probe")] = engine.CreateFunction("probe", (ref LuaCallContext c) =>
        {
            seen.Add(Format(c.GetLevel((int)c.CheckInteger(0))));
            return 0;
        });
        engine.RunAll(Script, "@frame.lua");
        Assert.Equal(Recorded, seen);
    }

    [Fact]
    public void Level_zero_is_the_running_NET_function()
    {
        var engine = TestLua.Engine();
        string? text = null;
        engine.Globals[engine.CreateString("probe")] = engine.CreateFunction("probe", (ref LuaCallContext c) =>
        {
            text = Format(c.GetLevel(0));
            return 0;
        });
        engine.RunAll("probe()", "@frame.lua");
        Assert.Equal("C|=[C]|[C]|-1|-1|-1|global|probe|0", text);
    }

    [Fact]
    public void Locals_are_read_and_written_by_index()
    {
        var engine = TestLua.Engine();
        var seen = new List<string>();
        engine.Globals[engine.CreateString("probe")] = engine.CreateFunction("probe", (ref LuaCallContext c) =>
        {
            var level = c.GetLevel(1);
            for (var i = 0; i <= 4; i++)
            {
                var name = level.GetLocal(i, out var value);
                seen.Add($"{name ?? "null"}={TestLua.Show(value)}");
            }

            seen.Add(level.SetLocal(3, 100) ?? "null");
            seen.Add(level.SetLocal(4, 100) ?? "null");
            seen.Add(c.GetLevel(0).GetLocal(1, out _) ?? "null");
            return 0;
        });
        Assert.Equal("100", engine.Eval("local function leaf(a, b) local c = a + b probe() return c end return leaf(1, 2)"));

        // As PUC-Rio: the registers below the called function are temporaries; probe was given no arguments.
        Assert.Equal(["null=nil", "a=1", "b=2", "c=3", "null=nil", "c", "null", "null"], seen);
    }

    [Fact]
    public void A_NET_frame_shows_its_arguments_and_nothing_it_pushed()
    {
        var engine = TestLua.Engine();
        var seen = new List<string>();
        engine.Globals[engine.CreateString("probe")] = engine.CreateFunction("probe", (ref LuaCallContext c) =>
        {
            c.Push(new LuaUserdata("secret"));
            var level = c.GetLevel(0);
            foreach (var i in new[] { int.MinValue, -1, 0, 1, 2, 3, 4, int.MaxValue })
            {
                var name = level.GetLocal(i, out var value);
                seen.Add($"{name ?? "null"}={TestLua.Show(value)}");
            }

            seen.Add(level.SetLocal(1, 100) ?? "null");
            seen.Add(TestLua.Show(c[0]));
            c.Pop(1);
            return 0;
        });
        engine.RunAll("probe(1, 2)");
        Assert.Equal(
            ["null=nil", "null=nil", "null=nil", "(*temporary)=1", "(*temporary)=2", "null=nil", "null=nil", "null=nil", "null", "1"],
            seen);
    }

    [Fact]
    public void A_coroutine_an_error_ended_keeps_its_levels()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("fail")] = engine.CreateFunction("fail", static (ref LuaCallContext c) =>
        {
            c.Push(new LuaUserdata("secret"));
            c.ThrowError("failed");
            return 0;
        });
        var thread = engine.CreateThread(engine.RunAll("return function(a) local b = a + 1 fail(b) end")[0].AsFunction());
        Assert.False(thread.Resume([1], []).Succeeded);

        Assert.Equal(LuaThreadStatus.Dead, thread.Status);
        Assert.Equal("(*temporary)", thread.GetLevel(0).GetLocal(1, out var argument));
        Assert.Equal(2.0, argument.AsNumber());
        Assert.Null(thread.GetLevel(0).GetLocal(2, out _));
        Assert.Equal("b", thread.GetLevel(1).GetLocal(2, out var b));
        Assert.Equal(2.0, b.AsNumber());
        Assert.False(thread.GetLevel(2).Exists);
        var traceback = engine.Traceback(thread);
        Assert.Contains("in function 'fail'", traceback);

        // Resuming it is refused, and changes nothing.
        var again = thread.Resume([1, 2, 3], []);
        Assert.Equal("cannot resume dead coroutine", again.Error.ToString());
        Assert.Equal(traceback, engine.Traceback(thread));
    }

    [Fact]
    public void A_script_s_exit_leaves_a_coroutine_no_levels()
    {
        // Not a Lua error: nothing is kept.
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("exit")] = engine.CreateFunction("exit", static (ref LuaCallContext c) => throw new LuaExitException(0));
        var thread = engine.CreateThread(engine.RunAll("return function() exit() end")[0].AsFunction());
        Assert.Throws<LuaExitException>(() => thread.Resume([], []));
        Assert.Equal(LuaThreadStatus.Dead, thread.Status);
        Assert.False(thread.GetLevel(0).Exists);
    }

    [Fact]
    public void Live_registers_without_a_name_are_temporaries()
    {
        var engine = TestLua.Engine();
        string? name = null;
        engine.Globals[engine.CreateString("probe")] = engine.CreateFunction("probe", (ref LuaCallContext c) =>
        {
            name = c.GetLevel(1).GetLocal(2, out _);
            return 0;
        });

        // The first argument of print is evaluated into a register before probe is called.
        engine.RunAll("local a = 1 print(a, probe())");
        Assert.Equal("(*temporary)", name);
    }

    [Fact]
    public void Upvalues_are_read_and_written_and_shared()
    {
        var engine = TestLua.Engine();
        var results = engine.RunAll("local n = 1 local function get() return n end local function set(v) n = v end return get, set");
        var get = results[0].AsFunction();
        Assert.Equal(1, get.UpvalueCount);
        Assert.Equal("n", get.GetUpvalue(1, out var value));
        Assert.Equal(1.0, value.AsNumber());
        Assert.Null(get.GetUpvalue(2, out _));
        Assert.Null(get.GetUpvalue(0, out _));
        Assert.Equal("n", get.SetUpvalue(1, 10));
        Assert.Equal(10.0, engine.Call(get).AsNumber());
        engine.Call(results[1], 20);
        Assert.Equal(20.0, engine.Call(get).AsNumber());

        var host = engine.CreateFunction("host", static (ref LuaCallContext c) => 0);
        Assert.Equal(0, host.UpvalueCount);
        Assert.Null(host.GetUpvalue(1, out _));
        Assert.Null(host.SetUpvalue(1, 1));
        Assert.Equal("C", host.What);
        Assert.Equal("=[C]", host.Source);
        Assert.True(host.InstructionLines.IsEmpty);
    }

    [Fact]
    public void A_function_reports_its_definition()
    {
        var engine = TestLua.Engine();
        var f = engine.RunAll("\nlocal function f()\n  return 1\nend\nreturn f", "@mod.lua")[0].AsFunction();
        Assert.Equal(("Lua", "@mod.lua", "mod.lua", 2, 4), (f.What, f.Source, f.ShortSource, f.LineDefined, f.LastLineDefined));
        Assert.Equal([3, 4], f.InstructionLines.ToArray().Distinct());
        var main = engine.Compile("return 1", "=chunk");
        Assert.Equal(("main", "=chunk", "chunk", 0, 0), (main.What, main.Source, main.ShortSource, main.LineDefined, main.LastLineDefined));
    }

    [Fact]
    public void A_suspended_coroutine_shows_its_frames()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("yield")] = engine.CreateFunction("yield", static (ref LuaCallContext c) =>
            c.Yield(c.Arguments, static (ref LuaCallContext c, bool succeeded, int count) => count));
        var body = engine.Compile("local x = ... local function inner(y) local z = y + 1 yield(z) end inner(x) return 'done'", "@co.lua");
        var co = engine.CreateThread(body);
        Assert.False(co.GetLevel(0).Exists);
        co.Resume([5], new LuaValue[1]);

        Assert.Equal("C|=[C]|[C]|-1|-1|-1|global|yield|0", Format(co.GetLevel(0)));
        Assert.Equal("Lua|@co.lua|co.lua|1|1|1|local|inner|0", Format(co.GetLevel(1)));
        Assert.Equal("main|@co.lua|co.lua|1|0|0||nil|0", Format(co.GetLevel(2)));
        Assert.False(co.GetLevel(3).Exists); // a coroutine has nothing below its function
        Assert.Equal("y", co.GetLevel(1).GetLocal(1, out var y));
        Assert.Equal(5.0, y.AsNumber());
        Assert.Equal("stack traceback:\n\t[C]: in function 'yield'\n\tco.lua:1: in function 'inner'\n\tco.lua:1: in main chunk",
            engine.Traceback(co));
        Assert.Equal("msg\nstack traceback:\n\tco.lua:1: in main chunk", engine.Traceback(co, "msg", 2));

        co.Resume([], new LuaValue[1]);
        Assert.False(co.GetLevel(0).Exists);
        Assert.Equal("stack traceback:", engine.Traceback(co));
    }

    [Fact]
    public void A_level_used_after_its_frame_returned_is_refused()
    {
        var engine = TestLua.Engine();
        LuaCallLevel kept = default;
        engine.Globals[engine.CreateString("probe")] = engine.CreateFunction("probe", (ref LuaCallContext c) =>
        {
            kept = c.GetLevel(0);
            return 0;
        });
        engine.RunAll("probe()");
        Assert.Throws<InvalidOperationException>(() => kept.Function);
        Assert.Throws<InvalidOperationException>(() => default(LuaCallLevel).What);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(30)]
    public void The_public_traceback_equals_an_errors_traceback(int depth)
    {
        // An error's traceback is what the traceback from xpcall's handler gives, level 1 being where the error was raised.
        const string source = "local function deep(n) if n == 0 then fail() else deep(n - 1) end end return deep";
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("fail")] = engine.CreateFunction("fail", static (ref LuaCallContext c) =>
        {
            c.ThrowError("failed");
            return 0;
        });
        var deep = engine.RunAll(source, "@deep.lua")[0];
        var error = Assert.Throws<LuaException>(() => engine.Call(deep, depth));

        string? handled = null;
        var handler = engine.CreateFunction("handler", (ref LuaCallContext c) =>
        {
            handled = c.Engine.Traceback(c.Thread, level: 1);
            return 0;
        });
        engine.Globals[engine.CreateString("handler")] = handler;
        engine.Globals[engine.CreateString("deep")] = deep;
        engine.RunAll($"xpcall(function() deep({depth}) end, handler)");

        // The header, fail and the deep frames but the outermost (named only in the xpcall) are the same lines, truncated the same way; below them the xpcall differs.
        var expected = error.LuaTraceback!.Split('\n');
        var actual = handled!.Split('\n');
        var shared = depth < 10 ? depth + 2 : 12;
        Assert.Equal(expected[..shared], actual[..shared]);
        Assert.Equal("\t[C]: in function 'fail'", actual[1]);
        Assert.Equal(depth >= 10, expected.Contains("\t...") && actual.Contains("\t..."));
    }

    /// <summary>A line directive renames what messages show, and the host can still tell whose code it is (add-luajit-3-syntax D13).</summary>
    [Fact]
    public void A_renamed_chunk_still_has_the_name_its_host_gave()
    {
        var engine = TestLua.Engine();
        var seen = new List<string>();
        engine.Define("probe", (ref LuaCallContext c) =>
        {
            for (var i = 0; i < 3; i++)
            {
                var level = c.GetLevel(i);
                seen.Add($"{level.ChunkName}|{level.Source}|{level.ShortSource}|{level.CurrentLine}");
            }

            return 0;
        });
        var f = engine.RunAll("# 7 \"host/core.lua\"\nlocal function f()\n  probe()\nend\nf()\nreturn f", "@mod.lua")[0].AsFunction();
        Assert.Equal(["=[C]|=[C]|[C]|-1", "@mod.lua|@host/core.lua|host/core.lua|8", "@mod.lua|@host/core.lua|host/core.lua|10"], seen);
        Assert.Equal(("@mod.lua", "@host/core.lua", "host/core.lua"), (f.ChunkName, f.Source, f.ShortSource));

        var rejected = Assert.IsType<LuaLoadResult.Rejected>(engine.Load("# 7 \"host/core.lua\"\nx = = 1", "@mod.lua"));
        Assert.Equal(("@mod.lua", "host/core.lua:7: unexpected symbol near '='"), (rejected.ChunkName, rejected.Message));
    }

    /// <summary>A long name, the host's or a directive's, is shortened and counted once for all the functions that have it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_long_chunk_name_is_shortened_once(bool isDirective)
    {
        const int Length = 1_000_000;
        const int Functions = 10_000;
        var name = "@" + new string('n', Length);
        var functions = string.Concat(Enumerable.Repeat("f = x -> x\n", Functions));
        var engine = TestLua.Engine();
        var main = isDirective ? engine.Compile($"# 1 \"{name}\"\n{functions}") : engine.Compile(functions, name);
        var proto = ((LuaClosure)main).Proto;
        Assert.Equal(Functions, proto.Protos.Length);
        Assert.All(proto.Protos, child => Assert.Same(proto.ChunkId, child.ChunkId));
        Assert.InRange(proto.Chunk.Size, 2L * Length, (2L * Length) + 4096);
    }

    [Fact]
    public void A_thread_of_another_engine_is_refused()
    {
        var engine = TestLua.Engine();
        var other = TestLua.Engine();
        var co = other.CreateThread(other.Compile("return 1"));
        Assert.Throws<ArgumentException>(() => engine.Traceback(co));
    }
}
