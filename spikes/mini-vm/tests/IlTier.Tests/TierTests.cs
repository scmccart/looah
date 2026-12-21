using MiniVm.IlTier;

namespace MiniVm.Tests.Tier;

/// <summary>The four modes of the differential run (design D6).</summary>
public enum Mode
{
    Interpreter,
    /// <summary>Every function compiled at its first call, shared-stack registers.</summary>
    Threshold1,
    /// <summary>Compiled at the first call on a background thread; the interpreter runs until it's ready.</summary>
    Background,
    /// <summary>Every function compiled at its first call, registers in IL locals.</summary>
    Locals,
}

internal static class T
{
    public static LuaEngine Engine(Mode m, TextWriter? output = null)
    {
        var e = new LuaEngine(Variant.Resumable, output);
        switch (m)
        {
            case Mode.Threshold1: IlCompiler.Install(e, new TierOptions { CallThreshold = 1 }); break;
            case Mode.Background: IlCompiler.Install(e, new TierOptions { CallThreshold = 1, Background = true }); break;
            case Mode.Locals: IlCompiler.Install(e, new TierOptions { CallThreshold = 1, Mode = RegisterMode.Locals }); break;
        }

        return e;
    }

    public static string Dir(string sub) => Path.Combine(AppContext.BaseDirectory, "corpus", sub);

    public static string Read(string sub, string name) => File.ReadAllText(Path.Combine(Dir(sub), name + ".lua"));

    public static string Run(Mode m, string source)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = Engine(m, w);
        try
        {
            e.Run(source);
        }
        catch (LuaException ex)
        {
            w.Write("error: " + ex.Message + "\n");
        }

        return w.ToString();
    }

    /// <summary>Compiles the global function <paramref name="name"/> now, without a tier installed (so nothing else is compiled).</summary>
    public static LuaClosure Compile(LuaEngine e, string name, RegisterMode mode)
    {
        var cl = (LuaClosure)e.Globals[name].Ref!;
        cl.Proto.Compiled = IlCompiler.Compile(cl.Proto, mode, out _);
        return cl;
    }

    public static Value Call(LuaEngine e, string name, params Value[] args) => e.Call((LuaFunction)e.Globals[name].Ref!, args);

    public static TheoryData<RegisterMode> RegisterModes() => new(Enum.GetValues<RegisterMode>());
}

/// <summary>Tasks 2.1, 2.2 and 4.1: the conformance corpus gives the same output in every mode.</summary>
public class ConformanceTests
{
    public static TheoryData<Mode, string> Cases()
    {
        var d = new TheoryData<Mode, string>();
        foreach (var m in Enum.GetValues<Mode>())
            foreach (var f in Directory.GetFiles(T.Dir("conformance"), "*.lua").Order())
                d.Add(m, Path.GetFileNameWithoutExtension(f));
        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Corpus_output_matches_expected(Mode mode, string name)
    {
        var expected = File.ReadAllText(Path.Combine(T.Dir("conformance"), name + ".expected")).ReplaceLineEndings("\n");
        Assert.Equal(expected, T.Run(mode, T.Read("conformance", name)));
    }

    public static TheoryData<Mode, string> Bench()
    {
        var d = new TheoryData<Mode, string>();
        foreach (var m in Enum.GetValues<Mode>())
            foreach (var n in new[] { "fib", "loops", "closures", "strings", "nbody", "spectral" })
                d.Add(m, n);
        return d;
    }

    [Theory]
    [MemberData(nameof(Bench))]
    public void Bench_scripts_agree_with_the_interpreter(Mode mode, string name)
    {
        var source = T.Read("bench", name);
        var reference = T.Engine(Mode.Interpreter);
        reference.Run(source);
        var e = T.Engine(mode);
        e.Run(source);
        Assert.Equal(T.Call(reference, "bench").Number, T.Call(e, "bench").Number);
    }

    [Fact]
    public void Threshold1_really_compiles_everything()
    {
        var e = new LuaEngine(Variant.Resumable);
        var tier = IlCompiler.Install(e, new TierOptions { CallThreshold = 1 });
        e.Run(T.Read("bench", "closures"));
        T.Call(e, "bench");
        Assert.True(tier.Functions >= 3, $"{tier.Functions} compiled");
    }
}

/// <summary>Task 2.3: compiled and interpreted functions call each other freely, including deep mutual recursion.</summary>
public class MixedCallTests
{
    private const string Source = """
        function even(n) if n == 0 then return true end return odd(n - 1) end
        function odd(n) if n == 0 then return false end return even(n - 1) end
        function fib(n) if n < 2 then return n end return fib(n - 1) + fib(n - 2) end
        function viaInterp(n) return fib(n) end
        """;

    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void Compiled_and_interpreted_recurse_into_each_other(RegisterMode mode)
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run(Source);
        T.Compile(e, "even", mode);
        Assert.True(T.Call(e, "even", 10).IsTruthy);
        Assert.False(T.Call(e, "odd", 10).IsTruthy);
        T.Compile(e, "viaInterp", mode);
        Assert.Equal(6765, T.Call(e, "viaInterp", 20).Number);
    }

    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void Deep_mutual_recursion_does_not_overflow_the_dotnet_stack(RegisterMode mode)
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run(Source);
        T.Compile(e, "even", mode);
        T.Compile(e, "odd", mode);
        Assert.True(T.Call(e, "even", 100_000).IsTruthy);
    }
}

/// <summary>Task 3.1: a yield under compiled frames suspends them; the interpreter resumes them from the saved pc.</summary>
public class TierYieldTests
{
    private const string Source = """
        function inner(x) local y = coroutine.yield(x * 2) return y + 1 end
        function outer(a) local b = a + 10 local r = inner(b) return r + b end
        function direct(a) local b = a * 3 local got = coroutine.yield(b) return got + b end
        function gen(n) local s = 0 for i = 1, n do s = s + i coroutine.yield(i) end return s end
        function guarded(a) local ok, v = pcall(inner, a) return v end
        """;

    private static LuaEngine Setup(RegisterMode mode)
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run(Source);
        foreach (var f in new[] { "outer", "direct", "gen", "guarded" }) T.Compile(e, f, mode);
        return e;
    }

    private static (bool Ok, Value V) Resume(LuaEngine e, LuaThread co, params Value[] args)
    {
        var r = new Value[2];
        var res = e.Resume(co, args, r, out _);
        if (res is not (ResumeResult.Yielded or ResumeResult.Returned)) throw new InvalidOperationException($"{res}: {r[0]}");
        return (true, r[0]);
    }

    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void A_callee_yield_suspends_the_compiled_caller(RegisterMode mode)
    {
        var e = Setup(mode);
        var co = e.NewCoroutine((LuaFunction)e.Globals["outer"].Ref!);
        Assert.Equal(22, Resume(e, co, 1).V.Number);
        Assert.Equal(17, Resume(e, co, 5).V.Number);
        Assert.Equal(CoStatus.Dead, co.Status);
    }

    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void A_yield_called_directly_from_compiled_code(RegisterMode mode)
    {
        var e = Setup(mode);
        var co = e.NewCoroutine((LuaFunction)e.Globals["direct"].Ref!);
        Assert.Equal(6, Resume(e, co, 2).V.Number);
        Assert.Equal(16, Resume(e, co, 10).V.Number);
    }

    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void A_compiled_loop_resumes_in_the_interpreter_and_the_next_call_is_compiled_again(RegisterMode mode)
    {
        var e = Setup(mode);
        for (var round = 0; round < 2; round++)
        {
            var co = e.NewCoroutine((LuaFunction)e.Globals["gen"].Ref!);
            var seen = new List<double>();
            var (_, v) = Resume(e, co, 4);
            while (co.Status != CoStatus.Dead)
            {
                seen.Add(v.Number);
                (_, v) = Resume(e, co);
            }

            Assert.Equal([1.0, 2, 3, 4], seen);
            Assert.Equal(10, v.Number);
        }
    }

    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void A_yield_inside_pcall_from_compiled_code(RegisterMode mode)
    {
        var e = Setup(mode);
        var co = e.NewCoroutine((LuaFunction)e.Globals["guarded"].Ref!);
        Assert.Equal(6, Resume(e, co, 3).V.Number);
        Assert.Equal(8, Resume(e, co, 7).V.Number);
    }
}

/// <summary>Task 3.2: counters compile hot functions; results don't change.</summary>
public class TierUpTests
{
    [Fact]
    public void A_function_compiles_at_the_call_threshold()
    {
        var e = new LuaEngine(Variant.Resumable);
        var tier = IlCompiler.Install(e, new TierOptions { CallThreshold = 50 });
        e.Run("function sq(x) return x * x end function run(n) local s = 0 for i = 1, n do s = s + sq(i) end return s end");
        var sq = (LuaClosure)e.Globals["sq"].Ref!;
        Assert.Equal(40425, T.Call(e, "run", 49).Number);
        Assert.Null(sq.Proto.Compiled);
        Assert.Equal(42925, T.Call(e, "run", 50).Number);
        Assert.NotNull(sq.Proto.Compiled);
        Assert.Equal(338350, T.Call(e, "run", 100).Number);
        Assert.True(tier.Functions >= 1);
    }

    [Fact]
    public void A_hot_loop_compiles_its_function_for_the_next_call()
    {
        var e = new LuaEngine(Variant.Resumable);
        IlCompiler.Install(e, new TierOptions { CallThreshold = 1_000_000, LoopThreshold = 1000 });
        e.Run("function count(n) local s = 0 for i = 1, n do s = s + 1 end return s end");
        var count = (LuaClosure)e.Globals["count"].Ref!;
        Assert.Equal(500, T.Call(e, "count", 500).Number);
        Assert.Null(count.Proto.Compiled);
        Assert.Equal(2000, T.Call(e, "count", 2000).Number);
        Assert.NotNull(count.Proto.Compiled);
        Assert.Equal(3000, T.Call(e, "count", 3000).Number);
    }

    [Fact]
    public void Background_compilation_eventually_publishes()
    {
        var e = new LuaEngine(Variant.Resumable);
        var tier = IlCompiler.Install(e, new TierOptions { CallThreshold = 1, Background = true });
        e.Run("function f(x) return x + 1 end");
        var f = (LuaClosure)e.Globals["f"].Ref!;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        double sum = 0;
        while (f.Proto.Compiled is null && DateTime.UtcNow < deadline) sum += T.Call(e, "f", 1).Number;
        Assert.NotNull(f.Proto.Compiled);
        Assert.Equal(3, T.Call(e, "f", 2).Number);
        Assert.True(sum >= 0 && tier.Functions >= 1);
    }
}

/// <summary>Errors raised in and through compiled frames behave as in the interpreter.</summary>
public class TierErrorTests
{
    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void Errors_unwind_through_compiled_frames(RegisterMode mode)
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run("""
            function bad(x) return x + {} end
            function mid(x) local y = bad(x) return y end
            function safe(x) local ok, err = pcall(mid, x) if ok then return 'no' end return err end
            function safeInterp(x) local ok, err = pcall(bad, x) return ok end
            """);
        T.Compile(e, "bad", mode);
        T.Compile(e, "mid", mode);
        T.Compile(e, "safe", mode);
        Assert.Contains("arithmetic on a table", Assert.Throws<LuaException>(() => T.Call(e, "mid", 1)).Message);
        Assert.Contains("arithmetic on a table", T.Call(e, "safe", 1).ToString());
        Assert.False(T.Call(e, "safeInterp", 1).IsTruthy);
        Assert.Equal(3, e.Run("return 1 + 2").Number);
    }
}

/// <summary>Task 4.2's allocation claim: compiled steady state allocates nothing.</summary>
public class TierAllocationTests
{
    [Theory]
    [InlineData(RegisterMode.SharedStack, "fib")]
    [InlineData(RegisterMode.Locals, "fib")]
    [InlineData(RegisterMode.SharedStack, "loops")]
    [InlineData(RegisterMode.Locals, "loops")]
    public void Compiled_steady_state_allocates_nothing(RegisterMode mode, string script)
    {
        var e = new LuaEngine(Variant.Resumable);
        IlCompiler.Install(e, new TierOptions { CallThreshold = 1, Mode = mode });
        e.Run(T.Read("bench", script));
        var bench = (LuaFunction)e.Globals["bench"].Ref!;
        Span<Value> result = [default];
        e.Call(bench, [], result);
        var before = GC.GetAllocatedBytesForCurrentThread();
        e.Call(bench, [], result);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

/// <summary>Tail-call spike, task 2.3: the tail-call corpus matches PUC-Rio in every mode (design D3's trampoline).</summary>
public class TailCallTests
{
    public static TheoryData<Mode, string> Cases()
    {
        var d = new TheoryData<Mode, string>();
        foreach (var m in Enum.GetValues<Mode>())
        foreach (var s in new[] { "deep", "method", "coroutines", "protected" })
            d.Add(m, s);
        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Tail_calls_match_PUC_Rio(Mode mode, string script)
    {
        var expected = File.ReadAllText(Path.Combine(T.Dir("tailcalls"), script + ".puc")).ReplaceLineEndings("\n");
        Assert.Equal(expected, T.Run(mode, T.Read("tailcalls", script)));
    }

    /// <summary>A compiled function tail-calling itself a million times: the trampoline reruns the compiled code in one frame.</summary>
    [Theory]
    [MemberData(nameof(T.RegisterModes), MemberType = typeof(T))]
    public void A_compiled_tail_call_chain_runs_in_one_frame(RegisterMode mode)
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run("function down(n, acc) if n == 0 then return acc end return down(n - 1, acc + 2) end");
        var cl = T.Compile(e, "down", mode);
        Assert.NotNull(cl.Proto.Compiled);
        Assert.Equal(2_000_000.0, T.Call(e, "down", 1_000_000.0, 0.0).Number);
    }

    /// <summary>Design D5 in every mode: compiled frames give the same traceback as the interpreter, tail-call markers included.</summary>
    [Theory]
    [InlineData(Mode.Interpreter)]
    [InlineData(Mode.Threshold1)]
    [InlineData(Mode.Locals)]
    public void A_traceback_through_tail_calls_has_PUC_Rio_s_shape(Mode mode)
    {
        static string[] Shape(string t) =>
            t.ReplaceLineEndings("\n").Split('\n').SkipWhile(l => !l.StartsWith("stack traceback:", StringComparison.Ordinal)).Skip(1)
                .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("[C]", StringComparison.Ordinal))
                .Select(l => l.StartsWith("(tail call)", StringComparison.Ordinal) ? "tail" : "lua").ToArray();
        const string chain = """
            local function c() error("boom") end
            local function b() return c() end
            local function a() return b() end
            local function top() a() end
            top()
            """;
        var ex = Assert.Throws<LuaException>(() => T.Engine(mode).Run(chain));
        var puc = File.ReadAllText(Path.Combine(T.Dir("tailcalls"), "traceback.puc"));
        Assert.Equal(Shape(puc), Shape(ex.LuaTraceback!));
    }

    /// <summary>The strategies compared in RESULTS-tailcalls.md agree on the tail-call benchmark (whose chains fit the frame limit).</summary>
    [Theory]
    [InlineData(TailCallStrategy.Trampoline)]
    [InlineData(TailCallStrategy.Interpret)]
    [InlineData(TailCallStrategy.DirectCall)]
    public void Every_tail_call_strategy_gives_PUC_Rio_s_benchmark_result(TailCallStrategy strategy)
    {
        var e = new LuaEngine(Variant.Resumable);
        IlCompiler.Install(e, new TierOptions { CallThreshold = 1, TailCalls = strategy });
        e.Run(T.Read("bench", "tailcalls"));
        var puc = double.Parse(File.ReadAllText(Path.Combine(T.Dir("bench"), "tailcalls.puc")).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(puc, T.Call(e, "bench").Number);
    }
}
