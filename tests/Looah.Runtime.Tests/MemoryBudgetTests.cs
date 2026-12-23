using System.Text;
using Looah.Runtime.Tests.Interpreter;
using Looah.Tests;

namespace Looah.Runtime.Tests;

/// <summary>
/// The memory budget (engine R4, D-080): what is charged and when, what a refusal leaves, and what a measurement counts.
/// The attacks it is for are the StdLib tests' <c>MemoryAttackTests</c>.
/// </summary>
public sealed class MemoryBudgetTests
{
    private const string Refused = "not enough memory";
    private const long Megabyte = 1 << 20;

    private static LuaEngine Engine(long max = 4 * Megabyte) => TestLua.Engine(new LuaEngineOptions { MaxMemory = max });

    // What running a function, already compiled, charges.
    private static long Charged(LuaEngine engine, Action action)
    {
        var before = engine.Memory.Remaining;
        action();
        Assert.Equal(0, engine.Memory.Measurements);
        return before - engine.Memory.Remaining;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(Megabyte - 1)]
    public void A_limit_too_small_for_an_engine_is_the_hosts_mistake(long max) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaEngine(new LuaEngineOptions { MaxMemory = max }));

    [Fact]
    public void Any_larger_limit_works()
    {
        Assert.Equal(256 * Megabyte, new LuaEngineOptions().MaxMemory);
        Assert.Equal("1", Engine(Megabyte).Eval("return 1"));
        Assert.Equal("1", Engine(long.MaxValue).Eval("return 1"));
    }

    // Each script makes one thing, or doubles one, per run; the charge is what .NET allocates.
    [Theory]
    [InlineData("a table", "function f() local t = {} end", MemoryBudget.TableSize)]
    [InlineData("a constructor's items", "function f() local t = { 1, 2, 3, 4 } end", MemoryBudget.TableSize + 24 + (4 * 16))]
    [InlineData("a constructor's fields", "function f() local t = { x = 1, y = 2 } end", MemoryBudget.TableSize + 24 + (2 * 16))]
    [InlineData("a closure", "function f() local g = function() end end", MemoryBudget.ClosureSize)]
    [InlineData("a captured variable", "local a = 1 function f() local g = function() return a end end", MemoryBudget.ClosureSize + 24 + (2 * 8))]
    [InlineData("a new captured variable", "function f() local a = 1 local g = function() return a end end", MemoryBudget.ClosureSize + 24 + (2 * 8) + MemoryBudget.UpvalueSize)]
    [InlineData("a short string", "local n = 0 function f() n = n + 1 local s = 'key' .. n end", 32 + 24 + 8)]
    [InlineData("a long string", "local s = ('0123456789') s = s .. s .. s .. s .. s function f() local t = s .. s end", 32 + 24 + 104)]
    [InlineData("arithmetic", "local n = 0 function f() n = n * 2 + 1 end", 0)]
    [InlineData("a cached string", "function f() local s = 'a' .. 'b' end", 0)]
    public void What_a_script_allocates_is_charged(string what, string source, long expected)
    {
        Assert.NotEmpty(what);
        var engine = Engine();
        engine.Eval(source);
        var f = engine.Globals[engine.CreateString("f")];
        engine.Call(f);
        engine.Call(f);
        Assert.Equal(expected, Charged(engine, () => engine.Call(f)));
    }

    [Theory]
    [InlineData("for i = 1, 1000 do t[i] = i end")]
    [InlineData("for i = 1, 1000 do t['k' .. i] = i end")]
    [InlineData("for i = 1, 1000 do t[i + 0.5] = i end")]
    [InlineData("for i = 1, 10 do t['k' .. i] = i end")]
    public void Growing_a_table_is_charged_at_least_what_it_ends_with(string grow)
    {
        var engine = Engine();
        engine.Eval("t = {} function f() " + grow + " end");
        var before = engine.MeasureMemory();
        var remaining = engine.Memory.Remaining;
        engine.Call(engine.Globals[engine.CreateString("f")]);
        var charged = remaining - engine.Memory.Remaining;
        var grown = engine.MeasureMemory() - before;

        // Shapes are counted but not charged: whether one is made again depends on the collector, and there is a cap.
        const int Shapes = 16 * (MemoryBudget.ShapeSize + MemoryBudget.ArrayHeader + (8 * ShapeTree.MaxKeys));
        Assert.InRange(charged, grown - Shapes, (grown * 4) + 4096);
    }

    [Fact]
    public void Stack_frames_and_coroutines_are_charged()
    {
        var engine = Engine();
        engine.Eval("function deep(n) if n > 0 then return 1 + deep(n - 1) end return 0 end");
        var deep = engine.Globals[engine.CreateString("deep")];
        Assert.True(Charged(engine, () => engine.Call(deep, 1000)) > 1000 * 16);
        Assert.Equal(LuaThread.NewCoroutineBytes, Charged(engine, () => engine.CreateThread((LuaFunction)deep.AsFunction())));
    }

    [Fact]
    public void Making_a_table_weak_is_charged_for_its_store_and_a_refusal_changes_nothing()
    {
        var engine = Engine();
        engine.Eval("mode = { __mode = 'k' } plain = {} t = {} setmetatable({}, mode) function weaken() setmetatable(t, mode) end");
        var mode = engine.Globals[engine.CreateString("mode")].AsTable();
        var t = engine.Globals[engine.CreateString("t")].AsTable();
        Assert.True(Charged(engine, () => engine.CreateTable().Metatable = mode) >= MemoryBudget.TableSize + MemoryBudget.MetaCacheSize + MemoryBudget.WeakStoreSize + WeakSweeper.StoreSize);

        engine.Globals[engine.CreateString("fill")] = Fill(engine);
        Assert.Equal("false\tnot enough memory", engine.Eval("return pcall(function() fill() weaken() end)"));
        Assert.Null(t.Metatable);
        Assert.False(t.IsWeak);
    }

    // 75,000 items in 2^17 slots take 2 MB as an array, and 12 MB in a weak store.
    [Theory]
    [InlineData("v")]
    [InlineData("k")]
    [InlineData("kv")]
    public void A_large_table_becomes_weak_and_strong_again_in_a_budget_it_fits(string mode)
    {
        var engine = Engine(32 * Megabyte);
        engine.Eval($$"""
            mode, t = { __mode = '{{mode}}' }, {}
            for i = 1, 75000 do t[i] = i end
            function check(n) local c = 0 for k, v in pairs(t) do c = c + 1 if k ~= c or v ~= c then return k end end return c == n and #t == n end
            """);
        Assert.Equal("true", engine.Eval("setmetatable(t, mode) return check(75000)"));
        var t = engine.Globals[engine.CreateString("t")].AsTable();
        Assert.True(t.IsWeak);
        Assert.Equal("true", engine.Eval("setmetatable(t, nil) return check(75000)"));
        Assert.False(t.IsWeak);
        Assert.InRange(engine.MeasureMemory(), 2 * Megabyte, 3 * Megabyte);
    }

    [Fact]
    public void An_emptied_weak_table_becomes_strong_for_what_is_left_in_it()
    {
        var engine = Engine();
        engine.Eval("mode, t = { __mode = 'v' }, setmetatable({}, { __mode = 'v' }) for i = 1, 5000 do t[i] = i end for i = 11, 5000 do t[i] = nil end");
        var weaken = engine.Compile("setmetatable(t, nil)");
        Assert.InRange(Charged(engine, () => engine.Call(weaken)), 1, 4096);
        Assert.Equal("10", engine.Eval("return #t"));
    }

    [Theory]
    [InlineData("setmetatable({}, { __mode = 'k' })", "nil")]
    [InlineData("setmetatable({}, { __mode = 'k' })", "{ __mode = 'v' }")]
    [InlineData("{}", "{ __mode = 'kv' }")]
    public void A_change_of_mode_refused_half_way_leaves_the_table_as_it_was(string from, string to)
    {
        // The new storage ends at 2.6 MB of nodes or 5.5 MB of weak entries, and grows to it by doubling.
        var engine = Engine(16 * Megabyte);
        engine.Eval($$"""
            t, to = {{from}}, {{to}}
            for i = 1, 48000 do t['k' .. i] = i end
            function change() setmetatable(t, to) end
            function check() local n = 0 for k, v in pairs(t) do n = n + 1 if k ~= 'k' .. v then return k end end return n end
            """);
        var t = engine.Globals[engine.CreateString("t")].AsTable();
        var (metatable, weak) = (t.Metatable, t.Weak);
        var before = engine.Eval("return check()");
        var held = new Held();
        engine.AddMemoryHolder(held);
        var change = engine.Compile("return pcall(change)");
        held.Bytes = (16 * Megabyte) - engine.MeasureMemory() - 2_200_000;
        engine.MeasureMemory();
        var results = new LuaValue[2];
        engine.Call(change, [], results);
        Assert.Equal(Refused, results[1].ToString());
        Assert.Same(metatable, t.Metatable);
        Assert.Same(weak, t.Weak);
        Assert.Equal("48000", before);
        held.Bytes = 0;
        engine.MeasureMemory();
        Assert.Equal("48000", engine.Eval("return check()"));
        engine.Eval("change()");
        Assert.Equal("48000", engine.Eval("return check()"));
    }

    [Fact]
    public void What_a_change_of_mode_allocates_is_charged()
    {
        var engine = Engine(256 * Megabyte);
        engine.Eval("mode, t = { __mode = 'v' }, {} for i = 1, 20000 do t[i] = i t['k' .. i] = i end setmetatable({}, mode)");
        foreach (var change in new[] { "setmetatable(t, mode)", "setmetatable(t, nil)" })
        {
            var f = engine.Compile(change);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var charged = Charged(engine, () => engine.Call(f));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, charged / 3, charged + 1024);
        }
    }

    private static string LongName(int length) => new('x', length);

    // A name can be as long as a script likes. A traceback shows up to 22, can't be refused, and is made in full.
    [Fact]
    public void A_traceback_cuts_long_names()
    {
        const int Length = 100_000;
        var name = LongName(Length);
        var cut = "in function '" + LongName(256) + "...'";
        foreach (var source in new[] { $"function {name}() {name}() end {name}()", $"local function {name}() local a = {name}() end local b = {name}()" })
        {
            var engine = Engine(64 * Megabyte);
            var chunk = engine.Compile(source, "=c");
            var e = Assert.Throws<LuaException>(() => engine.Call(chunk));
            Assert.Contains(cut, e.LuaTraceback, StringComparison.Ordinal);
            Assert.InRange(e.LuaTraceback!.Length, 256, 22 * 400);
        }
    }

    [Theory]
    [InlineData(256, "")]
    [InlineData(257, "...")]
    public void Only_names_over_256_bytes_are_cut(int length, string dots)
    {
        var engine = Engine();
        foreach (var declare in new[] { "", "local " })
        {
            var e = Assert.Throws<LuaException>(() => engine.Eval($"{declare}function {LongName(length)}() error('x') end {LongName(length)}() return 1"));
            Assert.Contains("'" + LongName(256) + dots + "'", e.LuaTraceback, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("local ")]
    public void A_name_is_cut_between_characters(string declare)
    {
        var engine = Engine();
        var name = "x" + new string('é', 300);
        var e = Assert.Throws<LuaException>(() => engine.Eval($"{declare}function {name}() error('x') end {name}() return 1"));
        Assert.Contains("'x" + new string('é', 127) + "...'", e.LuaTraceback, StringComparison.Ordinal);
    }

    // Messages keep whole names, as PUC-Rio's do, so what making them takes is charged: the name as a .NET string, the
    // message, and its bytes.
    [Theory]
    [InlineData("NAME()")]
    [InlineData("local NAME NAME()")]
    [InlineData("local t = {} return t.NAME.x")]
    [InlineData("NAME = error_ NAME()")]
    [InlineData("NAME = pcall NAME()")]
    public void Names_in_messages_are_charged(string source)
    {
        const int Length = 100_000;
        var engine = Engine(64 * Megabyte);
        engine.Globals[engine.CreateString("error_")] = engine.CreateFunction("error_", static (ref LuaCallContext c) =>
        {
            c.ArgumentError(0, "no");
            return 0;
        });
        engine.Eval("function run() " + source.Replace("NAME", LongName(Length), StringComparison.Ordinal) + " end");
        var run = engine.Globals[engine.CreateString("run")];
        string? message = null;
        var pcall = engine.Compile("return pcall(run)");
        var results = new LuaValue[2];
        long allocated = 0;
        var charged = Charged(engine, () =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            engine.Call(pcall, [], results);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        });
        message = results[1].ToString();
        Assert.Contains("'" + LongName(Length) + "'", message, StringComparison.Ordinal);
        Assert.InRange(allocated, Length, charged + 65_536);
        Assert.False(run.IsNil);
    }

    [Fact]
    public void A_functions_long_name_is_charged_when_it_is_asked_for()
    {
        const int Length = 100_000;
        var engine = Engine(64 * Megabyte);
        long charged = 0;
        string? name = null;
        engine.Globals[engine.CreateString("ask")] = engine.CreateFunction("ask", (ref LuaCallContext c) =>
        {
            var level = c.GetLevel(1);
            charged = Charged(c.Engine, () => name = level.Name);
            return 0;
        });
        engine.Eval($"function {LongName(Length)}() ask() end {LongName(Length)}()");
        Assert.Equal(LongName(Length), name);
        Assert.InRange(charged, 2 * Length, 5 * Length);
    }

    // Takes all the memory a script has left and a byte more, so that not even the slack is given again. fill(true) frees it.
    private static LuaFunction Fill(LuaEngine engine)
    {
        var held = new Held();
        engine.AddMemoryHolder(held);
        return engine.CreateFunction("fill", (ref LuaCallContext c) =>
        {
            held.Bytes = 0;
            if (c.ArgumentCount > 0)
            {
                return 0;
            }

            held.Bytes = Math.Max(0, c.Engine.Memory.Max - c.Engine.MeasureMemory()) + 1;
            c.Engine.MeasureMemory();
            Assert.Equal(0, c.Engine.Memory.Remaining);
            return 0;
        });
    }

    private sealed class Held : ILuaMemoryHolder
    {
        public long Bytes;

        public void MeasureMemory(LuaMemoryMeter meter) => meter.AddBytes(Bytes);
    }

    private const string Greedy = "local n, t = 0, {} local ok, e = pcall(function() while true do n = n + 1 t[n] = { n, tostring_(n) } end end) t = nil return n, e";

    // The refusal must not depend on when .NET collects: a replay fails at the same instruction.
    [Fact]
    public void A_refusal_comes_at_the_same_allocation_whatever_the_collector_does()
    {
        string Run(int collectEvery)
        {
            var engine = Engine();
            var calls = 0;
            engine.Globals[engine.CreateString("tostring_")] = engine.CreateFunction("tostring_", (ref LuaCallContext c) =>
            {
                if (collectEvery > 0 && ++calls % collectEvery == 0)
                {
                    GC.Collect(0);
                }

                return c.Return(c.Engine.CreateString("item " + c.CheckInt(0)));
            });
            return engine.Eval(Greedy);
        }

        var expected = Run(0);
        Assert.EndsWith(Refused, expected, StringComparison.Ordinal);
        Assert.Equal(expected, Run(0));
        Assert.Equal(expected, Run(500));
    }

    [Fact]
    public void Below_the_limit_nothing_is_measured()
    {
        var engine = Engine();
        engine.Eval("for i = 1, 1000 do local t = { i } end");
        Assert.Equal(0, engine.Memory.Measurements);
    }

    [Fact]
    public void Near_the_limit_measurements_come_at_most_once_per_eighth_of_it()
    {
        var engine = Engine();
        engine.Eval("hold = {} for i = 1, 1e9 do hold[i] = i if i == 100000 then break end end function churn(n) for i = 1, n do local t = {} end end");
        var before = engine.Memory.Measurements;
        engine.Eval("churn(100000)");
        Assert.InRange(engine.Memory.Measurements - before, 1, (100_000 * MemoryBudget.TableSize / (4 * Megabyte / MemoryBudget.SlackDivisor)) + 1);
    }

    [Fact]
    public void A_host_can_recover_an_engine_over_its_limit()
    {
        var engine = Engine();
        Assert.Throws<LuaException>(() => engine.Eval("hold = {} for i = 1, 1e9 do hold[i] = {} end"));
        engine.MeasureMemory();
        engine.Memory.ChargeAlways(long.MaxValue / 2);   // nothing left at all

        // The host's own calls are never refused, whatever they allocate, nor do they measure.
        var measured = engine.Memory.Measurements;
        var name = engine.CreateString("a name long enough that the engine doesn't share it, so it is allocated");
        engine.Globals[name] = engine.CreateTable(1000, 1000);
        engine.CreateFunction("f", static (ref LuaCallContext c) => 0);
        Assert.Equal(measured, engine.Memory.Measurements);

        engine.Globals[engine.CreateString("hold")] = LuaValue.Nil;
        Assert.Equal("100", engine.Eval("local t = {} for i = 1, 100 do t[i] = {} end return #t"));
    }

    [Fact]
    public void Loading_over_the_limit_is_rejected_not_thrown()
    {
        var engine = Engine();
        var held = new Held { Bytes = 5 * Megabyte };
        engine.AddMemoryHolder(held);
        engine.MeasureMemory();
        Assert.Equal(Refused, Reject(engine.Load("return 1", "=x")));
        Assert.Equal(Refused, Reject(engine.Load(Pieces("return 1"), "=x")));
        held.Bytes = 0;
        Assert.Equal("1", engine.Eval("return 1"));

        static string Reject(LuaLoadResult result) => Assert.IsType<LuaLoadResult.Rejected>(result).Message;
    }

    private static LuaSourceReader Pieces(params string[] pieces)
    {
        var next = 0;
        return () => next < pieces.Length ? Encoding.UTF8.GetBytes(pieces[next++]) : default(ReadOnlySpan<byte>);
    }

    // Sources with few tokens and large buffers, which only the count of the buffers stops.
    [Theory]
    [InlineData("")]
    [InlineData("--[[")]
    [InlineData("x = '")]
    [InlineData("x = [==[")]
    [InlineData("return x")]
    [InlineData("x = 1")]
    public void An_endless_source_is_stopped(string start)
    {
        var engine = Engine();
        var filler = Encoding.UTF8.GetBytes(new string(start.Length == 0 ? ' ' : start[^1] == '1' ? '1' : 'x', 4096));
        long read = 0;
        var first = true;
        var result = engine.Load(
            () =>
            {
                if (first)
                {
                    first = false;
                    return Encoding.UTF8.GetBytes(start + " "[..(start.Length == 0 ? 1 : 0)]);
                }

                read += filler.Length;
                return filler;
            },
            "=endless");
        Assert.Equal(Refused, Assert.IsType<LuaLoadResult.Rejected>(result).Message);
        Assert.InRange(read, 100_000, 4 * Megabyte);
        Assert.Equal(0, engine.Memory.InFlight);
    }

    [Fact]
    public void Failed_loads_and_readers_that_throw_leave_nothing_in_flight()
    {
        var engine = Engine();
        Assert.IsType<LuaLoadResult.Rejected>(engine.Load(Pieces("x = = 1"), "=x"));
        Assert.Throws<InvalidOperationException>(() => engine.Load(() => throw new InvalidOperationException(), "=x"));
        Assert.Equal(0, engine.Memory.InFlight);
    }

    // A resume the budget refuses must not keep the nesting level it was about to take.
    [Fact]
    public void A_refused_resume_keeps_no_nesting_level()
    {
        var engine = TestLua.Engine(new LuaEngineOptions { MaxMemory = 4 * Megabyte, MaxNesting = 10 });
        var arguments = new LuaValue[200];
        engine.Globals[engine.CreateString("fill")] = Fill(engine);
        var idle = engine.CreateThread(engine.Compile("return 1"));
        var refused = 0;
        engine.Globals[engine.CreateString("resume")] = engine.CreateFunction("resume", (ref LuaCallContext c) =>
        {
            try
            {
                idle.Resume(arguments, []);
            }
            catch (LuaException e) when (e.Message == Refused)
            {
                refused++;
            }

            return 0;
        });
        engine.Eval("fill() for i = 1, 50 do resume() end fill(true)");
        Assert.Equal(50, refused);
        Assert.Equal(LuaThreadStatus.Suspended, idle.Status);
        Assert.Equal("true\t1", engine.Eval("return pcall(function() return 1 end)"));
    }

    // A deep structure of any kind is measured without recursion, and in time linear in its size.
    [Theory]
    [InlineData("for i = 1, 20000 do t = { t } end")]
    [InlineData("for i = 1, 20000 do local u = t t = function() return u end end")]
    [InlineData("for i = 1, 20000 do t = setmetatable({}, t) end")]
    [InlineData("w = setmetatable({}, { __mode = 'k' }) local k = t for i = 1, 20000 do local n = {} w[k] = n k = n end")]
    [InlineData("for i = 1, 20000 do t = setmetatable({ [t] = t }, { __mode = 'k' }) end")]
    public void Deep_structures_are_measured_on_a_small_stack(string build)
    {
        var steps = TestThread.Run(
            () =>
            {
                var engine = Engine(64 * Megabyte);
                engine.Eval("t = {} " + build);
                Assert.True(engine.MeasureMemory() > 20_000 * 100);
                var trace = new MemoryTrace();
                trace.Begin();
                trace.Begin();   // the engine's own trace had number 1
                engine.MeasureRoots(trace);
                trace.Finish();
                return trace.Steps;
            },
            maxStackSize: 256 * 1024);
        Assert.InRange(steps, 20_000 * 8, 20_000 * 100);
    }

    // Shared objects count once, cycles end, and what is dropped stops counting without a collection.
    [Fact]
    public void Only_what_is_reachable_counts()
    {
        var engine = Engine(64 * Megabyte);
        var empty = engine.MeasureMemory();
        engine.Eval("a = {} for i = 1, 1000 do a[i] = {} end b = { a, a } a.self = b");
        var full = engine.MeasureMemory();
        Assert.InRange(full - empty, 1000 * MemoryBudget.TableSize, 120_000);
        engine.Eval("a, b = nil, nil");
        Assert.InRange(engine.MeasureMemory() - empty, 0, 2048);
    }

    [Fact]
    public void Dropping_a_chunk_but_not_a_function_in_it_keeps_the_chunks_name()
    {
        var engine = Engine(64 * Megabyte);
        var name = new string('n', 100_000);
        var chunk = ((LuaLoadResult.Loaded)engine.Load("return function() end", name)).Function;
        var empty = engine.MeasureMemory();
        engine.Globals[1] = engine.Call(chunk);
        Assert.InRange(engine.MeasureMemory() - empty, 200_000, 202_000);
    }

    [Fact]
    public void An_exception_a_script_caught_counts()
    {
        var engine = Engine(64 * Megabyte);
        engine.Globals[engine.CreateString("fail")] = engine.CreateFunction("fail", static (ref LuaCallContext c) => throw new InvalidOperationException());
        engine.Eval("hold = {}");
        var empty = engine.MeasureMemory();
        engine.Eval("for i = 1, 100 do hold[i] = select_(pcall(fail)) end".Replace("select_(pcall(fail))", "(function(ok, e) return e end)(pcall(fail))", StringComparison.Ordinal));
        Assert.True(engine.MeasureMemory() - empty > 100 * MemoryBudget.HostErrorSize);
    }

    // Two engines may measure at once and hold the same strings: their counts may be off by those strings, no more.
    [Fact]
    public void Engines_on_two_threads_share_strings_without_harm()
    {
        const int Shared = 1000;
        var text = new string('s', 100);
        var maker = new LuaEngine();
        var strings = Enumerable.Range(0, Shared).Select(i => maker.CreateString(text + i)).ToArray();
        long sharedBytes = strings.Sum(s => MemoryBudget.StringBytes(s.Length));

        (long Least, long Most) Work()
        {
            var engine = Engine(64 * Megabyte);
            var hold = engine.CreateTable(Shared, 0);
            engine.Globals[engine.CreateString("hold")] = hold;
            for (var i = 0; i < Shared; i++)
            {
                hold[i + 1] = strings[i];
            }

            long least = long.MaxValue, most = 0;
            for (var i = 0; i < 300; i++)
            {
                var live = engine.MeasureMemory();
                least = Math.Min(least, live);
                most = Math.Max(most, live);
                Assert.Equal(strings[i].ToString(), engine.Eval($"return hold[{i + 1}]"));
            }

            return (least, most);
        }

        var alone = Work();
        var other = Task.Factory.StartNew(Work, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var mine = Work();
#pragma warning disable xUnit1031 // the other thread always ends
        foreach (var (least, most) in new[] { mine, other.Result })
#pragma warning restore xUnit1031
        {
            Assert.InRange(least, alone.Most - sharedBytes - 4096, long.MaxValue);
            Assert.InRange(most, 0, alone.Most + sharedBytes + 4096);
        }
    }

    private static (LuaEngine Engine, List<int> Events) Hooked(int count, Action<LuaEngine, int>? onEvent = null)
    {
        var engine = Engine();
        var events = new List<int>();
        var hook = engine.CreateFunction("hook", (ref LuaCallContext c) =>
        {
            events.Add(c.Engine.Memory.Measurements);
            onEvent?.Invoke(c.Engine, events.Count);
            return 0;
        });
        engine.MainThread.SetHook(hook, LuaHookMask.Count, count);
        return (engine, events);
    }

    // Retrying at the limit costs a measurement a time. A host's instruction budget must see that work.
    [Fact]
    public void A_measurement_counts_toward_the_hosts_count_hook()
    {
        const int Count = 1000, Tries = 20;
        const string Setup = "hold = {} pcall(function() for i = 1, 1e9 do hold[i] = {} end end) function try() hold.x = { {}, {}, {}, {} } end ";
        var (engine, events) = Hooked(Count);
        engine.Eval(Setup);
        engine.Globals[engine.CreateString("fill")] = Fill(engine);
        events.Clear();
        var measured = engine.Memory.Measurements;
        engine.Eval($"for i = 1, {Tries} do fill() pcall(try) end for i = 1, 100000 do end");
        Assert.True(engine.Memory.Measurements - measured >= Tries);

        // About 40,000 tables at 8 steps each, a third of a million per measurement, against 100,000 for the loop.
        Assert.InRange(events.Count, Tries * 100, int.MaxValue);
    }

    [Fact]
    public void The_events_after_a_measurement_are_the_same_every_run()
    {
        int Events()
        {
            var (engine, events) = Hooked(100);
            engine.Eval("local t = {} pcall(function() for i = 1, 1e9 do t[i] = {} end end) t = nil for i = 1, 1000 do end");
            return events.Count;
        }

        var expected = Events();
        Assert.True(expected > 1000);
        Assert.Equal(expected, Events());
    }

    [Fact]
    public void A_hook_that_ends_the_script_ends_it_right_after_a_measurement()
    {
        var limit = 0;
        var (engine, events) = Hooked(1000, (_, n) =>
        {
            if (limit > 0 && n >= limit)
            {
                throw new LuaException("too many instructions");
            }
        });
        engine.Eval("hold = {} pcall(function() for i = 1, 1e9 do hold[i] = {} end end) n = 0");
        events.Clear();
        limit = 50;
        var e = Assert.Throws<LuaException>(() => engine.Eval("while true do pcall(function() hold[#hold + 1] = { {} } end) n = n + 1 end"));
        Assert.Equal("too many instructions", e.Message);
        Assert.InRange(engine.Globals[engine.CreateString("n")].AsNumber(), 0, 5000);
    }

    // A hook set again by itself, as an instruction budget may, still gets what the script owes.
    [Fact]
    public void A_hook_that_sets_itself_again_loses_no_debt()
    {
        LuaValue hook = default;
        var events = 0;
        var engine = Engine();
        hook = engine.CreateFunction("hook", (ref LuaCallContext c) =>
        {
            events++;
            c.Engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
            return 0;
        });
        engine.Eval("hold = {} for i = 1, 10000 do hold[i] = {} end");
        engine.Globals[engine.CreateString("measure")] = engine.CreateFunction("measure", static (ref LuaCallContext c) =>
        {
            c.Engine.MeasureMemory();
            return 0;
        });
        engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
        engine.Eval("measure() for i = 1, 5000 do end");
        Assert.InRange(events, 800, 2000);   // 10,000 tables, 80,000 steps and the scan of the array

        // The next run starts with a hook the host sets afresh, and owes nothing.
        engine.Eval("measure()");
        events = 0;
        engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
        engine.Eval("for i = 1, 50 do end");
        Assert.InRange(events, 0, 1);
    }

    [Fact]
    public void A_coroutine_hands_what_it_owes_to_its_resumer()
    {
        var (engine, events) = Hooked(100);
        engine.Eval("hold = {} for i = 1, 10000 do hold[i] = {} end");
        engine.Globals[engine.CreateString("run")] = engine.CreateFunction("run", (ref LuaCallContext c) =>
        {
            var body = c.Engine.CreateFunction("body", static (ref LuaCallContext inner) =>
            {
                inner.Engine.MeasureMemory();
                return 0;
            });
            c.Engine.CreateThread(body).Resume([], []);
            return 0;
        });
        events.Clear();
        engine.Eval("run() for i = 1, 5000 do end");
        Assert.InRange(events.Count, 800, 2000);
    }

    [Fact]
    public void Without_a_count_hook_nothing_is_owed()
    {
        var engine = Engine();
        engine.Eval("pcall(function() hold = {} for i = 1, 1e9 do hold[i] = {} end end) hold = nil");
        Assert.True(engine.Memory.Measurements > 0);
        Assert.Equal(0, engine.MainThread.HookOwed);
    }

    // The stack and the frames are exactly full and no memory is left: the watchdog must run all the same.
    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(1000)]
    public void A_script_at_its_memory_limit_cant_refuse_the_hosts_hook(int depth)
    {
        var events = 0;
        var engine = Engine();
        engine.Globals[engine.CreateString("fill")] = Fill(engine);
        var hook = engine.Compile("local a, b, c = ... if a == 'count' then b = c end return a, b, c");
        var counted = engine.CreateFunction("counted", (ref LuaCallContext c) =>
        {
            c.Call(hook, [c[0]], []);
            events++;
            return 0;
        });
        engine.Eval("function deep(n) if n > 0 then return 1 + deep(n - 1) end fill() for i = 1, 100 do end return 0 end");
        engine.MainThread.SetHook(counted, LuaHookMask.Count, 10);
        Assert.Equal(depth.ToString(System.Globalization.CultureInfo.InvariantCulture), engine.Eval($"return deep({depth})"));
        Assert.True(events >= 10);
    }

    [Fact]
    public void Host_functions_are_told_when_they_ask_for_too_much()
    {
        var engine = Engine();
        engine.Globals[engine.CreateString("buffer")] = engine.CreateFunction("buffer", static (ref LuaCallContext c) =>
        {
            c.Engine.ChargeMemory(c.CheckInt(0));
            return c.Return(true);
        });
        Assert.Equal("true", engine.Eval("return buffer(1000000)"));
        Assert.Equal("false\tnot enough memory", engine.Eval("return pcall(buffer, 5000000)"));
        Assert.Equal("true", engine.Eval("return buffer(1000000)"));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.ChargeMemory(-1));
    }

    // A closure's mark is in its array of upvalues, and the marks are used in turn: more measurements than there are marks.
    [Theory]
    [InlineData("function() end")]
    [InlineData("function() return a end")]
    [InlineData("function() return a, b end")]
    public void A_function_counts_once_in_every_measurement(string function)
    {
        var engine = Engine();
        engine.Eval("local a, b = 1, 2 t = { false, false, false } f = " + function);
        var f = engine.Globals[engine.CreateString("f")];
        Assert.True(engine.Globals[engine.CreateString("t")].TryGetTable(out var t));
        var once = engine.MeasureMemory();
        for (var i = 1; i <= 3; i++)
        {
            t[i] = f;
        }

        for (var i = 0; i < 300; i++)
        {
            Assert.Equal(once, engine.MeasureMemory());
        }
    }

    [Fact]
    public void A_measurement_leaves_a_functions_upvalues_as_they_were()
    {
        var engine = Engine();
        engine.Eval("local a, b = 1, 2 f = function() return a, b end g = function() end");
        for (var i = 0; i < 2; i++)
        {
            Assert.True(engine.Globals[engine.CreateString("f")].TryGetFunction(out var f));
            Assert.True(engine.Globals[engine.CreateString("g")].TryGetFunction(out var g));
            Assert.Equal(2, f.UpvalueCount);
            Assert.Equal("b", f.GetUpvalue(2, out _));
            Assert.Null(f.GetUpvalue(3, out _));
            Assert.Null(f.SetUpvalue(3, 1));
            Assert.Null(f.GetUpvalueIdentity(3));
            Assert.Throws<ArgumentOutOfRangeException>(() => f.JoinUpvalue(3, f, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => f.JoinUpvalue(1, f, 3));
            Assert.Equal(0, g.UpvalueCount);
            Assert.Null(g.GetUpvalue(1, out _));
            engine.MeasureMemory();
        }
    }

    [Fact]
    public void A_long_constant_is_measured_with_the_front_ends_copy()
    {
        var engine = Engine();
        var before = engine.MeasureMemory();
        engine.Eval("f = function() return '" + new string('x', 100_000) + "' end");
        Assert.InRange(engine.MeasureMemory() - before, 200_000, 210_000);
    }

    [Fact]
    public void A_measurement_allocates_nothing_once_warm()
    {
        var engine = Engine(64 * Megabyte);
        engine.Eval("t = {} for i = 1, 5000 do t[i] = { x = i, f = function() return i end } end");
        engine.MeasureMemory();
        engine.MeasureMemory();
        var before = GC.GetAllocatedBytesForCurrentThread();
        engine.MeasureMemory();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
