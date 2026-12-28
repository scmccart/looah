using System.Diagnostics;
using System.Runtime;
using System.Text;
using Looah.CompilerServices;
using Looah.Frontend.Ir;

namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// The runtime compiler (add-il-tier): when it compiles, moving between compiled code and the interpreter, and its
/// limits. That it computes the same is for the conformance corpus and for the runs of this whole project on it
/// (<see cref="TestTier"/>).
/// </summary>
public class CompilerTests
{
    private static LuaIlCompiler Compiler(int calls = 0, int iterations = 0, long code = 32 << 20) =>
        new(new LuaIlCompilerOptions
        {
            CallThreshold = calls,
            LoopThreshold = iterations,
            MaxCodeSize = code,
            Background = false,
            ThrowOnFailure = true,
        });

    // Has compiled(), which tells whether the Lua function that calls it runs compiled: its method is the nearest of
    // the two kinds on the .NET stack.
    private static LuaEngine Engine(LuaIlCompiler? compiler, LuaEngineOptions? options = null)
    {
        var engine = TestLua.Engine((options ?? new LuaEngineOptions()) with { Compiler = compiler });
        engine.Define("compiled", static (ref LuaCallContext c) =>
        {
            foreach (var frame in new StackTrace().GetFrames())
            {
                var name = frame.GetMethod()?.Name;
                if (name is not null && (name.StartsWith("lua:", StringComparison.Ordinal) || name == "Execute"))
                {
                    return c.Return(name != "Execute");
                }
            }

            throw new InvalidOperationException("No Lua function on the stack.");
        });
        return engine;
    }

    private static LuaProto Proto(LuaFunction function) => ((LuaClosure)function).Proto;

    [Fact]
    public void An_engine_without_a_compiler_compiles_nothing()
    {
        var engine = new LuaEngine();
        var f = engine.Compile("local n = 0 for i = 1, 100000 do n = n + i end return n");
        engine.Call(f);
        Assert.Null(engine.Options.Compiler);
        Assert.Null(Proto(f).Compiled);
    }

    [Fact]
    public void A_function_is_compiled_at_the_call_threshold()
    {
        var compiler = Compiler(calls: 10, iterations: 1000);
        var engine = Engine(compiler);
        var f = engine.Compile("return compiled()");
        for (var call = 1; call <= 12; call++)
        {
            Assert.Equal(call >= 10, engine.Call(f).AsBoolean());
        }

        Assert.Equal(1, compiler.CompiledFunctions);
    }

    [Fact]
    public void A_long_function_needs_more_calls()
    {
        var compiler = Compiler(calls: 10, iterations: 1000);
        var engine = Engine(compiler);
        var f = engine.Compile("do return compiled() end " + Repeat("x = 1 ", 200));   // 400 instructions and a few
        var first = Enumerable.Range(1, 100).First(_ => engine.Call(f).AsBoolean());
        Assert.InRange(first, 40, 42);
    }

    [Fact]
    public void A_function_over_the_length_limit_is_interpreted()
    {
        var compiler = Compiler();
        var engine = Engine(compiler);
        var f = engine.Compile("do return compiled() end " + Repeat("x = 1 ", LuaIlCompiler.MaxLength));
        Assert.True(Proto(f).Code.Length > LuaIlCompiler.MaxLength);
        Assert.False(engine.Call(f).AsBoolean());
        Assert.False(engine.Call(f).AsBoolean());
        Assert.Equal(0, compiler.CompiledFunctions);
    }

    [Theory]
    [InlineData("for i = 1, 100 do seen[i] = compiled() end")]
    [InlineData("local i = 1 while i <= 100 do seen[i] = compiled() i = i + 1 end")]
    [InlineData("local i = 0 repeat i = i + 1 seen[i] = compiled() until i == 100")]
    [InlineData("local function iter(n, i) if i < n then return i + 1 end end for i in iter, 100, 0 do seen[i] = compiled() end")]
    [InlineData("for i in host_iter, 100, 0 do seen[i] = compiled() end")]
    public void A_running_loop_goes_on_in_compiled_code(string loop)
    {
        var engine = Engine(Compiler(calls: 1000, iterations: 20_000));
        engine.Define("host_iter", static (ref LuaCallContext c) =>
            c[1].AsNumber() < c[0].AsNumber() ? c.Return(c[1].AsNumber() + 1) : 0);

        // Each loop takes some hundreds from the heat, which the setting above leaves it far above: use it up here.
        var f = engine.Compile("seen = {} " + loop + " return seen");
        Proto(f).Heat = 50;
        var seen = engine.Call(f).AsTable();
        Assert.False(seen[1].AsBoolean());
        Assert.True(seen[100].AsBoolean());
        var changes = Enumerable.Range(1, 99).Count(i => seen[i] != seen[i + 1]);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Every_instruction_compiles()
    {
        // The constants keep some operations from being folded, and give each kind of operand.
        const string Source = """
            local a, b, t, up = 6, 4, {}, 0
            local function va(...) local x, y = ... local all = { ... } return select_count(...), x, y, #all end
            local function inner() up = up + 1 return up end
            g = a; local h = g
            t.x = 1; t[a] = t.x; t[1] = b; local v = t[a]
            local n, m = nil, true
            local function tail(x) return va(x) end
            local z = n or tail(1); if z ~= 1 then return 'wrong' end
            local r = { a + b, a - b, a * b, a / b, a % b, a ^ b, -a, not a, #t, a .. b, a & b, a | b, a ~ b, a << b, a >> b, a ~>> b, ~a }
            if a == b or a ~= 6 or a < b or a <= b or b > a or a == 'x' or n == nil and not m then return 'wrong' end
            for i = 1, 3 do a = a + i end
            for i in function(_, i) if i < 3 then return i + 1 end end, nil, 0 do a = a + i end
            while a > 100 do a = a - 1 end
            do local captured = a; f = function() captured = captured + 1 return captured end end
            function t:m(x) return x end
            local s = t:m(5) and inner() or 0
            repeat local c = s; k = function() return c end; if s > 0 then break end until c
            goto done
            ::done::
            return a, s, f(), va(1, 2, 3)
            """;
        var compiler = Compiler();
        var engine = Engine(compiler);
        engine.Define("select_count", static (ref LuaCallContext c) => c.Return(c.ArgumentCount));
        var chunk = engine.Compile(Source);
        Assert.Equal("[18, 1, 19, 3, 1, 2, 3]", "[" + string.Join(", ", engine.RunAll(Source)) + "]");

        var used = new HashSet<OpCode>();
        AddOpCodes(Proto(chunk), used);
        var engine2 = Engine(compiler);
        var list = engine2.Compile("return {" + Repeat("1,", 30_000) + "}");   // SETLIST, and one with a data word
        AddOpCodes(Proto(list), used);
        Assert.Empty(Enum.GetValues<OpCode>().Except(used));
    }

    private static void AddOpCodes(LuaProto proto, HashSet<OpCode> used)
    {
        for (var pc = 0; pc < proto.Code.Length; pc++)
        {
            used.Add(Instruction.GetOp(proto.Code[pc]));
            pc += Instruction.HasDataWord(proto.Code[pc]) ? 1 : 0;
        }

        foreach (var child in proto.Protos)
        {
            AddOpCodes(child, used);
        }
    }

    [Fact]
    public void A_batch_number_after_SETLIST_is_not_an_instruction()
    {
        // The front end gives a batch number its own word only past the 511th batch, 25,550 items: too long to compile.
        // So this turns a short function's SETLIST into that form.
        var engine = Engine(Compiler());
        var f = engine.Compile("local t = { 7, 8, 9 } local x = 1 return t[101]");
        var proto = Proto(f);
        var at = Array.FindIndex(proto.Code, i => Instruction.GetOp(i) == OpCode.SetList);
        proto.Code[at] = Instruction.WithC(proto.Code[at], 0);
        proto.Code[at + 1] = 3;   // was LOADK x; as an instruction, a MOVE
        Assert.Equal(7, engine.Call(f).AsNumber());
        Assert.NotNull(proto.Compiled);
    }

    [Fact]
    public void Compiled_functions_go_on_compiled_after_a_yield()
    {
        var engine = Engine(Compiler());
        engine.Define("yield", static (ref LuaCallContext c) => c.Yield(c.Arguments, static (ref LuaCallContext c, bool _, int count) => count));
        var body = engine.RunAll("""
            local function deep(n)
              if n == 0 then return yield(1) end
              local v = deep(n - 1)
              seen[#seen + 1] = compiled()
              return v + 1
            end
            seen = {}
            return function() return deep(20) end
            """);
        var thread = engine.CreateThread(body[0].AsFunction());
        var results = new LuaValue[1];
        Assert.Equal(LuaResumeKind.Yielded, thread.Resume([], results).Kind);
        Assert.Equal(LuaResumeKind.Completed, thread.Resume([100], results).Kind);
        Assert.Equal(120, results[0].AsNumber());
        var seen = engine.Global("seen").AsTable();
        Assert.Equal(20, seen.Length);
        Assert.All(Enumerable.Range(1, 20), i => Assert.True(seen[i].AsBoolean()));
    }

    [Fact]
    public void Compiled_functions_go_on_compiled_after_a_metamethod_and_a_caught_error()
    {
        var engine = Engine(Compiler());
        engine.RunAll("""
            seen = {}
            local v = setmetatable({}, { __add = function() return 1 end, __lt = function() return true end, __index = function() return 2 end })
            local n = v + 1            seen[1] = compiled()
            if v < v then n = n + 1 end seen[2] = compiled()
            n = n + v.missing          seen[3] = compiled()
            local ok = pcall(function() local x = nil + 1 end)
            seen[4] = compiled() and not ok and n == 4
            """);
        var seen = engine.Global("seen").AsTable();
        Assert.All(Enumerable.Range(1, 4), i => Assert.True(seen[i].AsBoolean(), $"after step {i}"));
    }

    [Fact]
    public void A_hook_set_from_compiled_code_works_at_once()
    {
        var engine = Engine(Compiler());
        var events = 0;
        var hook = engine.CreateFunction("hook", (ref LuaCallContext _) =>
        {
            events++;
            return 0;
        });
        engine.Define("watch", (ref LuaCallContext c) =>
        {
            c.SetHook(hook, LuaHookMask.Count, 1);
            return 0;
        });
        engine.Define("unwatch", static (ref LuaCallContext c) =>
        {
            c.SetHook(default, LuaHookMask.None);
            return 0;
        });
        var seen = engine.RunAll("""
            local before = compiled()
            watch()
            local during = compiled()
            local x = 1
            unwatch()
            return before, during, compiled()
            """);
        Assert.Equal([true, false, true], seen);
        Assert.InRange(events, 5, 10);
    }

    [Theory]
    [InlineData("while true do n = n + 1 end")]
    [InlineData("local function f() n = n + 1 return f() end f()")]
    [InlineData("local function f() n = n + 1 end while true do f() end")]
    public void An_instruction_budget_ends_a_compiled_loop_where_it_ends_an_interpreted_one(string loop)
    {
        // Twice in one engine, so that the second run has compiled code to go wrong with.
        static double Run(LuaIlCompiler? compiler, string loop)
        {
            var engine = Engine(compiler);
            engine.RunAll("function warm() for i = 1, 100 do end end warm() n = 0");
            var stop = engine.CreateFunction("stop", static (ref LuaCallContext _) => throw new LuaException("budget"));
            var f = engine.Compile(loop);
            for (var i = 0; i < 2; i++)
            {
                engine.MainThread.SetHook(stop, LuaHookMask.Count, 10_000);
                Assert.Throws<LuaException>(() => engine.Call(f));
                engine.MainThread.SetHook(default, LuaHookMask.None);
            }

            return engine.Global("n").AsNumber();
        }

        Assert.Equal(Run(null, loop), Run(Compiler(), loop));
    }

    [Fact]
    public void Functions_run_compiled_under_a_count_hook()
    {
        var compiler = Compiler(calls: 1000, iterations: 1_000);
        var engine = Engine(compiler);
        var events = 0;
        var hook = engine.CreateFunction("hook", (ref LuaCallContext _) =>
        {
            events++;
            return 0;
        });
        const string Source = """
            local interpreted = 0
            for i = 1, 100000 do if i % 100 == 0 and not compiled() then interpreted = interpreted + 1 end end
            return interpreted
            """;
        var f = engine.Compile(Source);
        engine.MainThread.SetHook(hook, LuaHookMask.Count, 10_000);
        Assert.InRange(engine.Call(f).AsNumber(), 5, 50);   // the first 1,000 iterations, and what comes before each event
        Assert.InRange(events, 25, 35);   // three instructions a round
        Assert.NotNull(Proto(f).CompiledCounting);
        Assert.Null(Proto(f).Compiled);

        // Without the hook the function has another form, for itself.
        engine.MainThread.SetHook(default, LuaHookMask.None);
        Assert.InRange(engine.Call(f).AsNumber(), 5, 50);
        Assert.Equal(0, engine.Call(f).AsNumber());
        Assert.NotNull(Proto(f).Compiled);
        Assert.Equal(2, compiler.CompiledFunctions);
    }

    [Fact]
    public void Counting_allocates_nothing()
    {
        var engine = Engine(Compiler());
        var events = 0;
        var hook = engine.CreateFunction("hook", (ref LuaCallContext _) =>
        {
            events++;
            return 0;
        });
        var f = (LuaFunction)engine.RunAll("""
            local t = { x = 1, 2, 3 }
            local meta = setmetatable({}, { __index = function(_, k) return k end })
            local function add(a, b) return a + b end
            return function()
              for i = 1, 10000 do
                t.x = add(t.x, meta[i])
                t[i % 2 + 1] = t.x
                local ok, v = pcall(add, i, t[1])
                if ok and v ~= i then t.x = i end
              end
            end
            """)[0].AsObject()!;
        engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
        engine.Call(f);
        Assert.NotNull(Proto(f).CompiledCounting);

        events = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        engine.Call(f);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.InRange(events, 1_000, 5_000);
    }

    [Theory]
    [InlineData(LuaHookMask.Line)]
    [InlineData(LuaHookMask.Call)]
    [InlineData(LuaHookMask.Return)]
    [InlineData(LuaHookMask.Count | LuaHookMask.Line)]
    public void Functions_are_interpreted_under_other_hooks(LuaHookMask mask)
    {
        var compiler = Compiler();
        var engine = Engine(compiler);
        var hook = engine.CreateFunction("hook", static (ref LuaCallContext _) => 0);
        engine.MainThread.SetHook(hook, mask, 1_000_000);
        Assert.False(engine.RunAll("for i = 1, 100 do end return compiled()")[0].AsBoolean());
        Assert.Equal(0, compiler.CompiledFunctions);
    }

    [Theory]
    [InlineData(LuaHookMask.Line)]
    [InlineData(LuaHookMask.Count | LuaHookMask.Line)]
    [InlineData(LuaHookMask.Count | LuaHookMask.Call | LuaHookMask.Return)]
    public void Compiled_code_that_counts_is_left_when_the_hook_gets_other_events(LuaHookMask mask)
    {
        static List<int> Run(LuaIlCompiler? compiler, LuaHookMask mask)
        {
            var engine = Engine(compiler);
            var events = new List<int>();
            var hook = engine.CreateFunction("hook", (ref LuaCallContext c) =>
            {
                events.Add(c.RunningThread.Frames[c.RunningThread.HookDepth].Pc);
                return 0;
            });
            engine.Define("watch", (ref LuaCallContext c) =>
            {
                c.SetHook(hook, mask, 1_000_000);
                return 0;
            });
            var f = engine.Compile("""
                local function add(a, b) return a + b end
                local n = add(0, 0)
                watch()
                for i = 1, 5 do
                  n = add(n, i)
                end
                """);
            engine.MainThread.SetHook(hook, LuaHookMask.Count, 1_000);
            engine.Call(f);
            return events;
        }

        var events = Run(null, mask);
        Assert.InRange(events.Count, 5, 50);
        Assert.Equal(events, Run(Compiler(), mask));
    }

    // The memory of what a loop makes is measured again and again, which comes out of the countdown (CountSteps). The
    // stores make arrays, shapes and nodes grow in the middle of a segment.
    [Fact]
    public void Measuring_memory_moves_the_events_of_compiled_code_alike()
    {
        static (List<(int, int)> Events, double Rounds) Run(LuaIlCompiler? compiler)
        {
            var engine = Engine(compiler, new LuaEngineOptions { MaxMemory = 4_000_000 });
            var events = new List<(int, int)>();
            var hook = engine.CreateFunction("hook", (ref LuaCallContext c) =>
            {
                var thread = c.RunningThread;
                events.Add((thread.HookDepth, thread.Frames[thread.HookDepth].Pc));
                return 0;
            });
            var f = engine.Compile("""
                rounds = 0
                local kept, last = {}, {}
                while true do
                  local t, n = {}, 1
                  for i = 1, 200 do
                    local x = i * 2
                    t[i] = x n = n + x t[-i] = n x = n - i last[i % 7] = t
                    if i % 50 == 0 then t['k' .. i] = { x = x, y = n } n = n + 1 end
                  end
                  if rounds % 10 == 0 then kept[#kept + 1] = t end
                  rounds = rounds + 1
                end
                """);
            engine.MainThread.SetHook(hook, LuaHookMask.Count, 997);
            Assert.Equal("not enough memory", Assert.Throws<LuaException>(() => engine.Call(f)).Message);
            return (events, engine.Global("rounds").AsNumber());
        }

        var (events, rounds) = Run(null);
        Assert.InRange(rounds, 100, 1_000_000);
        var (compiledEvents, compiledRounds) = Run(Compiler());
        Assert.Equal(rounds, compiledRounds);
        Assert.Equal(events, compiledEvents);
    }

    [Fact]
    public void A_hook_that_stops_itself_leaves_the_loop_as_it_found_it()
    {
        static double[] Run(LuaIlCompiler? compiler)
        {
            var engine = Engine(compiler);
            var hook = engine.CreateFunction("hook", static (ref LuaCallContext c) =>
            {
                c.SetHook(default, LuaHookMask.None);
                return 0;
            });
            engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
            return [.. engine.RunAll("local a, b = 0, 1 for i = 1, 1000 do a = a + b if a > 10 then b = -b end end return a, b").Select(v => v.AsNumber())];
        }

        Assert.Equal(Run(null), Run(Compiler()));
    }

    [Fact]
    public void Recursion_ends_at_the_same_depth()
    {
        const string Source = "local function f() depth = depth + 1 return 1 + f() end depth = 0 local ok, e = pcall(f) return depth, e";
        var options = new LuaEngineOptions { MaxCallDepth = 5_000 };
        Assert.Equal(Engine(null, options).RunAll(Source).Select(v => v.ToString()), Engine(Compiler(), options).RunAll(Source).Select(v => v.ToString()));
    }

    // For code that doesn't count its instructions and code that does.
    public static MatrixTheoryData<string, bool> Statements => new(LongStatements, [false, true]);

    private static readonly string[] LongStatements =
    [
        "t.x = t.y + t[i] ",
        "i = i + 1 ",
        "i = i + x * i - x / i ",
        "i = i .. i ",
        "if i < x then x = i end ",
        "while i ~= x do i = x end ",
        "g = g ",
        "t:m(i, x) ",
        "t[i], t[x], x = x, i, #t ",
        "t = { i, x, y = function() return i end } ",
        "if i < x then x = i end do return end do return end do return end do return end ",
    ];

    // The longest function made of a statement that is compiled. If counting, the engine's thread gets a hook to run it.
    private static LuaFunction Longest(LuaIlCompiler compiler, LuaEngine engine, string source, string statement, bool counting)
    {
        if (counting)
        {
            engine.MainThread.SetHook(engine.CreateFunction("hook", static (ref LuaCallContext _) => 0), LuaHookMask.Count, int.MaxValue);
        }

        for (var count = LuaIlCompiler.MaxLength; ; count = count * 19 / 20)
        {
            var f = engine.Compile(string.Format(System.Globalization.CultureInfo.InvariantCulture, source, Repeat(statement, count)));
            compiler.Request(engine, Proto(f), counting);
            if (Proto(f).CompiledFor(counting) is not null)
            {
                return f;
            }
        }
    }

    // The compiled methods with the largest .NET frames, as deep as they get, with .NET calls between them (D6) that use
    // the levels of nesting the front end takes unasked (StackGuard): on 256 KB, which is less than any host gives.
    [Theory]
    [MemberData(nameof(Statements))]
    public void The_longest_functions_fit_the_smallest_stack(string statement, bool counting)
    {
        TestThread.Run(
            () =>
            {
                var compiler = Compiler();
                var engine = Engine(compiler);
                engine.Define("nest", static (ref LuaCallContext c) =>
                {
                    c.Engine.Load("return " + Repeat("(", 14) + "1" + Repeat(")", 14), "=nested");
                    c.Call(c[0], [], []);
                    return 0;
                });

                const string Source = "local i, x, t = 1, 2, {{}} n = n + 1 if n % 50 == 0 then nest(f) else f() end do return end {0}";
                var f = Longest(compiler, engine, Source, statement, counting);
                engine.Globals[engine.CreateString("f")] = f;
                engine.Globals[engine.CreateString("n")] = 0;
                var e = Assert.Throws<LuaException>(() => engine.Call(f));
                Assert.Contains("stack overflow", e.Message, StringComparison.Ordinal);
                return 0;
            },
            maxStackSize: 256 * 1024);
    }

    // Past limits of its own, the JIT makes unoptimized code, which is slower than the interpreter. Nothing in the
    // process tells how a dynamic method was compiled, but its .NET frame does: unoptimized, these take 3 to 13 KB.
    [Theory]
    [MemberData(nameof(Statements))]
    public void The_longest_functions_are_optimized(string statement, bool counting)
    {
#if DEBUG
        Assert.Skip("The runtime's helpers aren't inlined in a Debug build, which makes the frames larger.");
#endif

        var compiler = Compiler();
        var engine = Engine(compiler);
        var stack = new List<nuint>();
        engine.Define("here", (ref LuaCallContext _) =>
        {
            stack.Add(CompiledOps.StackPointer());
            return 0;
        });

        var f = Longest(compiler, engine, "local i, x, t = 1, 2, {{}} n = n + 1 here() if n < 3 then f() end do return end {0}", statement, counting);
        engine.Globals[engine.CreateString("f")] = f;
        engine.Globals[engine.CreateString("n")] = 0;
        engine.Call(f);
        Assert.True(Proto(f).Code.Length > (counting ? 250 : 300), $"only {Proto(f).Code.Length} instructions");
        Assert.InRange((long)(stack[1] - stack[2]), 100, 2_500);
    }

    [Fact]
    public void A_disposed_engine_compiles_nothing_more()
    {
        var engine = Engine(Compiler());
        var room = engine.CompiledRoom!;
        var proto = Proto(engine.Compile("return 1"));
        Assert.True(room.TryEnqueue(proto, counting: false, out var start) && start);
        Assert.True(room.TryEnqueue(proto, counting: true, out start) && !start);
        Assert.True(room.TryNext(out _));
        engine.Dispose();
        Assert.False(room.TryNext(out _));
        Assert.False(room.TryEnqueue(proto, counting: false, out start) || start);
    }

    [Fact]
    public void Code_past_the_limit_is_interpreted_until_functions_are_dropped()
    {
        // Room for a few functions.
        var compiler = Compiler(code: 10_000);
        var engine = Engine(compiler);
        engine.RunAll("""
            kept, count = {}, 0
            for i = 1, 50 do
              kept[i] = loadstring("return compiled()")
              if kept[i]() then count = count + 1 end
            end
            """);
        Assert.InRange(engine.Global("count").AsNumber(), 1, 6);
        Assert.InRange(engine.CompiledRoom!.Used, 1, 10_000);

        // What is dropped makes room when .NET has collected it.
        engine.RunAll("kept = nil");
        var compiled = false;
        for (var i = 0; i < 100 && !compiled; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            compiled = engine.RunAll("return loadstring('return compiled()')()")[0].AsBoolean();
        }

        Assert.True(compiled);
        Assert.InRange(engine.CompiledRoom.Used, 1, 10_000);
    }

    [Fact]
    public void Compiling_runs_the_JIT_too()
    {
        // Or a function compiled in the background would still hold up its first call, by milliseconds.
        var engine = Engine(Compiler());
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(3, engine.Call(engine.Compile("local x = 2 return x + 1")).AsNumber());   // the helpers
        }

        var f = engine.Compile("local x = 1 return x + 1");
        var proto = Proto(f);
        engine.Options.Compiler!.Request(engine, proto, counting: false);
        Assert.NotNull(proto.Compiled);
        engine.MainThread.EnsureStack(100);
        var before = JitInfo.GetCompiledMethodCount(currentThread: true);
        Assert.Equal(2, engine.Call(f).AsNumber());
        Assert.Equal(before, JitInfo.GetCompiledMethodCount(currentThread: true));
    }

    [Fact]
    public void Functions_are_compiled_in_the_background_while_the_interpreter_goes_on()
    {
        // More functions than the queue holds, so that some ask again.
        var compiler = new LuaIlCompiler(new LuaIlCompilerOptions { CallThreshold = 2, LoopThreshold = 20 });
        var engine = Engine(compiler);
        engine.RunAll("fs = {} for i = 1, 200 do fs[i] = loadstring('local n = ... return n + ' .. i) end");
        var round = engine.Compile("for i = 1, 200 do if fs[i](1) ~= i + 1 then error('wrong') end end");

        // Without a limit: the test host has one for a test that hangs.
        while (compiler.CompiledFunctions < 200)
        {
            engine.Call(round);
            Assert.Null(compiler.Failure);
            Thread.Yield();
        }

        engine.Call(round);
    }

    // Leaving compiled code for the loop and entering it again made pcall slower than in the interpreter.
    [Fact]
    public void A_function_called_by_pcall_runs_without_the_loop()
    {
        var engine = Engine(Compiler());
        var frames = new List<int>();
        engine.Define("frames", (ref LuaCallContext _) =>
        {
            frames.Add(new StackTrace().GetFrames().Count(f => f.GetMethod()?.Name.StartsWith("lua:", StringComparison.Ordinal) ?? false));
            return 0;
        });
        engine.RunAll("""
            local callable = setmetatable({}, { __call = function() frames() return 1 end })
            local function f() frames() return 1 end
            local function g() local ok, v = pcall(f) frames() return v end
            for i = 1, 2 do g() local x = callable() end
            """);
        Assert.Equal([3, 2, 2], frames.TakeLast(3));   // f, called by g, called by the chunk; g again; __call
    }

    // A fast path for each of them would leave the JIT short of registers for all.
    [Theory]
    [InlineData("n = n + g ", 60)]
    [InlineData("n = n + t.x ", 60)]
    [InlineData("t.x = i ", 180)]
    public void A_function_with_many_fields_computes_the_same(string statement, int count)
    {
        var compiler = Compiler();
        var source = "g, n = 2, 0 local t = { x = 3 } local function f(i) " + Repeat(statement, count)
            + " return n + t.x end return f(1) + f(2) + f(3)";
        var expected = TestLua.Engine().Eval(source);
        Assert.Equal(expected, Engine(compiler).Eval(source));
        Assert.Equal(2, compiler.CompiledFunctions);
    }

    [Fact]
    public void Engines_share_a_compiler()
    {
        var compiler = Compiler();
        var (a, b) = (Engine(compiler), Engine(compiler));
        a.RunAll("x = 'a'");
        b.RunAll("x = 'b'");
        Assert.Equal("a", a.Eval("return x"));
        Assert.Equal("b", b.Eval("return x"));
        Assert.True(a.CompiledRoom!.Used > 0 && a.CompiledRoom != b.CompiledRoom);
    }

    [Theory]
    [InlineData(-1, 1, 1)]
    [InlineData(1, -1, 1)]
    [InlineData(1, 1, -1)]
    public void Options_out_of_range_are_refused(int calls, int iterations, long code) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new LuaIlCompiler(new LuaIlCompilerOptions { CallThreshold = calls, LoopThreshold = iterations, MaxCodeSize = code }));

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();
}
