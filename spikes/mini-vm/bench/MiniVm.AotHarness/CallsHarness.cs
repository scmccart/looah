using System.Diagnostics;
using MiniVm;
using MiniVm.Interop;

namespace MiniVm.AotHarness;

[LuaContract]
public interface ICounter
{
    double Add(double n);
}

[LuaContract]
public delegate double Mix(double a, double b);

public static partial class HarnessApi
{
    [LuaExport]
    public static async Task<double> SlowSquare(double x)
    {
        await Task.Delay(2).ConfigureAwait(false);
        return x * x;
    }

    [LuaExport]
    public static void Explode() => throw new InvalidOperationException("from .NET");
}

internal static class CallsHarness
{
    private static long _sum = 17;
    private static int _failures;

    public static void Run()
    {
        Check("coroutines", Coroutines(), "131 dead");
        Check("adapter.delegate", Adapter(), "42 11");
        Check("adapter.interface", Contract(), "7");
        Check("scheduler.wait", Wait(), "1:1,1.5:1,1:2,1.5:2,1:3,1.5:3,t=4.5");
        Check("scheduler.async", Async(), "14");
        Check("errors.inner", Errors(), "InvalidOperationException from .NET stack traceback:|in function 'f'");
        Check("pcall.yield", PcallYield(), "Yielded:y Returned:true,back");

        Console.WriteLine();
        Console.WriteLine("| Script | median ms | result |");
        Console.WriteLine("| --- | ---: | ---: |");
        foreach (var script in new[] { "coroutine_pingpong", "coroutine_create", "pcall_ok", "pcall_error", "callback" })
        {
            var e = new LuaEngine(Variant.Resumable);
            e.Globals["inc"] = new NativeFunction("inc", static (a, r) =>
            {
                r[0] = a[0].Number + 1;
                return 1;
            });
            e.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "calls-bench", script + ".lua")));
            var bench = (LuaFunction)e.Globals["bench"].Ref!;
            var times = new List<double>();
            double result = 0;
            for (var i = 0; i < 7; i++)
            {
                var sw = Stopwatch.StartNew();
                result = e.Call(bench).Number;
                times.Add(sw.Elapsed.TotalMilliseconds);
            }

            times.Sort();
            Fold(result);
            Console.WriteLine($"| {script} | {times[3]:F2} | {result:R} |");
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "All checks passed." : $"{_failures} check(s) FAILED.");
        Console.WriteLine($"Checksum: {_sum:X16}");
        Environment.ExitCode = _failures == 0 ? 0 : 1;
    }

    private static void Check(string name, string actual, string expected)
    {
        var ok = actual == expected;
        if (!ok) _failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name,-20} {actual}");
        foreach (var c in actual) _sum = (_sum * 31) + c;
    }

    private static void Fold(double d) => _sum = (_sum * 31) + BitConverter.DoubleToInt64Bits(d);

    private static string Coroutines()
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run("""
            function run()
              local co = coroutine.create(function(a) local b = coroutine.yield(a * 2) local ok, c = pcall(function() return coroutine.yield(b + 1) end) return c * 10 end)
              local _, x = coroutine.resume(co, 5)
              local _, y = coroutine.resume(co, x)
              local _, z = coroutine.resume(co, y)
              return x + y + z, coroutine.status(co)
            end
            """);
        Span<Value> r = new Value[2];
        e.Call((LuaFunction)e.Globals["run"].Ref!, [], r);
        return $"{r[0]} {r[1]}";
    }

    private static string Adapter()
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run("function mix(a, b) return a * 10 + b end");
        var mix = MixLua.Wrap(e, (LuaFunction)e.Globals["mix"].Ref!);
        return $"{mix(4, 2)} {e.Invoke<double, double, double>((LuaFunction)e.Globals["mix"].Ref!, 1, 1)}";
    }

    private static string Contract()
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run("c = { total = 0 } function c:Add(n) self.total = self.total + n return self.total end");
        var counter = ICounterLua.Wrap(e, e.Globals["c"]);
        counter.Add(3);
        return counter.Add(4).ToString();
    }

    private static string Wait()
    {
        var sw = new StringWriter();
        var e = new LuaEngine(Variant.Resumable, sw);
        var s = new LuaScheduler(e);
        e.Run("function w(id) for i = 1, 3 do print(id, i) wait(id) end end");
        s.Start((LuaFunction)e.Globals["w"].Ref!, [1.0]);
        s.Start((LuaFunction)e.Globals["w"].Ref!, [1.5]);
        while (s.Count > 0) s.Tick(0.5);
        return sw.ToString().ReplaceLineEndings(",").Replace("\t", ":") + $"t={s.Time}";
    }

    private static string Async()
    {
        var e = new LuaEngine(Variant.Resumable);
        var s = new LuaScheduler(e);
        HarnessApi.RegisterLua(e.Globals);
        e.Run("function job() local t = 0 for i = 1, 3 do t = t + SlowSquare(i) end return t end");
        var task = s.RunAsync((LuaFunction)e.Globals["job"].Ref!);
        var spins = 0;
        while (!task.IsCompleted && spins++ < 10_000)
        {
            s.RunPending();
            Thread.Sleep(1);
        }

        return task.IsCompletedSuccessfully ? task.Result[0].ToString() : "did not complete";
    }

    private static string Errors()
    {
        var e = new LuaEngine(Variant.Resumable);
        HarnessApi.RegisterLua(e.Globals);
        e.Run("function f() local ok, err = pcall(Explode) error(err) end");
        try
        {
            e.InvokeAction((LuaFunction)e.Globals["f"].Ref!);
            return "no error";
        }
        catch (LuaException ex)
        {
            return $"{ex.InnerException?.GetType().Name} {ex.Message} {ex.LuaTraceback?.Replace("\n", "|").Replace("\t", string.Empty)}";
        }
    }

    private static string PcallYield()
    {
        var e = new LuaEngine(Variant.Resumable);
        e.Run("function body() local ok, v = pcall(coroutine.yield, 'y') return ok, v end");
        var co = e.NewCoroutine((LuaFunction)e.Globals["body"].Ref!);
        Span<Value> r = new Value[2];
        var first = e.Resume(co, [], r, out _);
        var y = r[0].ToString();
        var second = e.Resume(co, ["back"], r, out _);
        return $"{first}:{y} {second}:{r[0]},{r[1]}";
    }
}
