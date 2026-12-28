using System.Runtime.CompilerServices;
using Looah.Interop;
using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>Lua functions as .NET delegates, with handlers as the generator writes them (events; D-093).</summary>
[Collection(nameof(ProcessMemory))]
public sealed class HandlerTests
{
    private readonly Source _source = new();

    private sealed class Source
    {
        public event Action<double>? Hit;

        public event Func<double, double>? Asked;

        public event Action<double>? Fails
        {
            add => Hit += value;
            remove => throw new InvalidOperationException("remove");
        }

        public int Count => Hit?.GetInvocationList().Length ?? 0;

        public void Raise(double amount) => Hit?.Invoke(amount);

        public double? Ask(double x) => Asked?.Invoke(x);

        public void Clear() => Hit = null;
    }

    private sealed class HitHandler : LuaHandler<Action<double>>
    {
        public override Action<double> CreateDelegate() => Invoke;

        private void Invoke(double amount)
        {
            if (Engine is { } engine)
            {
                var reports = Reports;
                try
                {
                    Run(amount);
                }
                catch (LuaException error) when (reports)
                {
                    Report(engine, error);
                }
            }
        }
    }

    private sealed class AskHandler : LuaHandler<Func<double, double>>
    {
        public override Func<double, double> CreateDelegate() => Invoke;

        private double Invoke(double x)
        {
            if (Engine is { } engine)
            {
                var reports = Reports;
                try
                {
                    return Run<double, LuaValueMarshaler<double>>(x);
                }
                catch (LuaException error) when (reports)
                {
                    Report(engine, error);
                }
            }

            return default;
        }
    }

    private LuaEngine Engine(LuaEngineOptions? options = null)
    {
        var engine = TestLua.Engine(options);
        var source = _source;
        engine.Define("add", (ref c) => Add(ref c, source));
        engine.Define("remove", (ref c) =>
        {
            source.Hit -= LuaCallSupport.Unsubscribe<Action<double>, HitHandler>(c, 0);
            return 0;
        });
        engine.Define("add_asked", (ref c) =>
        {
            source.Asked += LuaCallSupport.Subscribe<Func<double, double>, AskHandler>(c, 0, source, static (o, d) => ((Source)o!).Asked -= (Func<double, double>)d);
            return 0;
        });
        return engine;
    }

    private static int Add(ref LuaCallContext c, Source source)
    {
        source.Hit += LuaCallSupport.Subscribe<Action<double>, HitHandler>(c, 0, source, static (o, d) => ((Source)o!).Hit -= (Action<double>)d);
        return 0;
    }

    [Fact]
    public void A_function_is_called_as_often_as_it_was_added()
    {
        var engine = Engine();
        engine.RunAll("total = 0 function f(n) total = total + n end add(f) add(f)");
        _source.Raise(2);
        Assert.Equal("4", engine.Eval("return total"));
        engine.RunAll("remove(f)");
        _source.Raise(1);
        Assert.Equal("5", engine.Eval("return total"));
        engine.RunAll("remove(f) remove(f) remove(print)");
        Assert.Equal(0, _source.Count);
    }

    [Fact]
    public void A_function_has_one_handler_of_a_type_for_as_long_as_dotnet_has_it()
    {
        var engine = Engine();
        var f = engine.Compile("return 1");
        var handler = engine.Handler<HitHandler>(f);
        Collect();
        Assert.Same(handler, engine.Handler<HitHandler>(f));
        Assert.Same(handler, engine.Handlers.Find<HitHandler>(f));
        Assert.Null(engine.Handlers.Find<AskHandler>(f));
        Assert.Equal(handler.CreateDelegate(), engine.Handler<HitHandler>(f).CreateDelegate());
        GC.KeepAlive(handler);
    }

    [Fact]
    public void Handlers_are_found_through_growth_and_measurements()
    {
        var engine = Engine();
        engine.RunAll("t = {} for i = 1, 1000 do t[i] = function() n = (n or 0) + 1 end add(t[i]) end");
        Collect();
        engine.MeasureMemory();
        engine.RunAll("for i = 1, 1000, 2 do remove(t[i]) end");
        Collect();
        engine.MeasureMemory();
        _source.Raise(1);
        Assert.Equal("500", engine.Eval("return n"));
        engine.RunAll("for i = 2, 1000, 2 do remove(t[i]) end");
        Assert.Equal(0, _source.Count);
        Collect();
        engine.MeasureMemory();
        Assert.Equal(8, engine.Handlers.Capacity);
        Assert.Equal(8, engine.Subscriptions.Capacity);
    }

    [Fact]
    public void A_result_converts()
    {
        var engine = Engine();
        engine.RunAll("answer = function(x) return x * 2 end add_asked(function(x) return answer(x) end)");
        Assert.Equal(6, _source.Ask(3));
        engine.RunAll("answer = function() return 'six' end");
        var error = Assert.Throws<LuaException>(() => _source.Ask(3));
        Assert.StartsWith("result #1 of function <test:1> is ", error.Message, StringComparison.Ordinal);
        Assert.EndsWith("where a number was expected", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_goes_to_the_caller()
    {
        var engine = Engine();
        engine.RunAll("add(function() error('no', 0) end) add(function() called = true end)");
        Assert.Equal("no", Assert.Throws<LuaException>(() => _source.Raise(1)).Message);
        Assert.Equal("nil", engine.Eval("return called"));
    }

    [Fact]
    public void Or_to_the_hosts_option()
    {
        var errors = new List<string>();
        var engine = Engine(new() { HandlerError = e => errors.Add(e.Message) });
        engine.RunAll("add(function() error('no', 0) end) add(function() called = true end) add_asked(function() error('nor', 0) end)");
        _source.Raise(1);
        Assert.Equal("true", engine.Eval("return called"));
        Assert.Equal(0, _source.Ask(1));
        Assert.Equal(["no", "nor"], errors);
    }

    [Fact]
    public void With_the_exception_of_a_host_function()
    {
        LuaException? error = null;
        var engine = Engine(new() { HandlerError = e => error = e });
        engine.Define("fail", (ref _) => throw new InvalidOperationException("failed"));
        engine.RunAll("add(function() fail() end)");
        _source.Raise(1);
        Assert.IsType<InvalidOperationException>(error?.InnerException);
    }

    [Fact]
    public void Raising_allocates_nothing()
    {
        var engine = Engine();
        engine.RunAll("total = 0 add(function(n) total = total + n end) add_asked(function(x) return x end)");
        Raise(_source);
        Raise(_source);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Raise(_source);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Raise(Source source)
        {
            for (var i = 0; i < 1000; i++)
            {
                source.Raise(i);
                source.Ask(i);
            }
        }
    }

    [Fact]
    public void Dispose_takes_handlers_off_and_leaves_the_hosts()
    {
        var hits = 0;
        _source.Hit += _ => hits++;
        var engine = Engine();
        engine.RunAll("n = 0 function f() n = n + 1 end for i = 1, 100 do add(f) end add_asked(f)");
        engine.Dispose();
        Assert.Equal(1, _source.Count);
        Assert.Null(_source.Ask(1));
        _source.Raise(1);
        Assert.Equal(1, hits);
        Assert.Equal(0, engine.Global("n").AsNumber());
    }

    [Fact]
    public void A_script_that_disposed_its_engine_adds_no_handler()
    {
        var engine = Engine();
        engine.Define("dispose", (ref c) =>
        {
            c.Engine.Dispose();
            return 0;
        });
        Assert.IsType<ObjectDisposedException>(Assert.Throws<LuaException>(() => engine.RunAll("dispose() add(function() end)")).InnerException);
        Assert.Equal(0, _source.Count);
    }

    [Fact]
    public void A_delegate_does_nothing_after_dispose()
    {
        var engine = Engine();
        engine.RunAll("n = 0 function f() n = n + 1 return 7 end");
        var f = engine.Global("f").AsFunction();
        var hit = engine.Handler<HitHandler>(f).CreateDelegate();
        var asked = engine.Handler<AskHandler>(f).CreateDelegate();
        Assert.Equal(7, asked(1));
        engine.Dispose();
        hit(1);
        Assert.Equal(0, asked(1));
        Assert.Equal(1, engine.Global("n").AsNumber());
    }

    [Fact]
    public void A_handler_may_dispose_its_engine()
    {
        var engine = Engine();
        engine.Define("dispose", (ref c) =>
        {
            c.Engine.Dispose();
            return 0;
        });
        engine.RunAll("add_asked(function(x) dispose() return x end)");
        Assert.Equal(3, _source.Ask(3));
        Assert.Null(_source.Ask(3));
    }

    [Fact]
    public void An_accessor_that_throws_does_not_stop_the_others()
    {
        var engine = Engine();
        var source = _source;
        engine.Define("add_fails", (ref c) =>
        {
            source.Fails += LuaCallSupport.Subscribe<Action<double>, HitHandler>(c, 0, source, static (o, d) => ((Source)o!).Fails -= (Action<double>)d);
            return 0;
        });
        var owned = new Owned();
        engine.Own(owned);
        engine.RunAll("n = 0 function f() n = n + 1 end add_fails(f) add(f)");
        Assert.Equal("remove", Assert.Throws<InvalidOperationException>(engine.Dispose).Message);
        Assert.True(owned.IsDisposed);
        Assert.Equal(1, _source.Count);
        _source.Raise(1);
        Assert.Equal(0, engine.Global("n").AsNumber());
    }

    [Fact]
    public void An_event_with_too_many_keeps_them_and_the_others_are_emptied()
    {
        var other = new Source();
        var engine = Engine();
        engine.Define("add_other", (ref c) => Add(ref c, other));
        engine.RunAll("n = 0 function f() n = n + 1 end for i = 1, 20000 do add(f) end add_other(f)");
        engine.Dispose();
        Assert.Equal(20_000, _source.Count);
        Assert.Equal(0, other.Count);
        _source.Raise(1);
        Assert.Equal(0, engine.Global("n").AsNumber());
    }

    // script-containment: each addition makes the event's list longer.
    [Theory]
    [InlineData("local f = function() end while true do add(f) end")]
    [InlineData("while true do local pad = ('x' .. #tostring(add)) add(function() return pad end) end")]
    public void Subscriptions_count_against_the_limit(string source)
    {
        var engine = Engine(new() { MaxMemory = 4 << 20 });
        Assert.Contains("not enough memory", Assert.Throws<LuaException>(() => engine.RunAll(source)).Message, StringComparison.Ordinal);
        Assert.InRange(_source.Count, 1000, 100_000);
        _source.Clear();
        engine.RunAll("add(function() end)");
        Assert.InRange(engine.MeasureMemory(), 1, 1 << 20);
    }

    // script-containment: .NET copies an event's list to take one off, which a host's instruction budget must see.
    [Theory]
    [InlineData("remove(f) add(f)")]
    [InlineData("remove(g)")]   // it has a handler, but isn't on the event
    public void Removing_from_a_long_list_counts_toward_the_hosts_count_hook(string code)
    {
        const int Count = 1000, Handlers = 5000, Times = 100;
        var engine = Engine();
        var events = 0;
        engine.RunAll($"function f() end function g() end add_asked(g) for i = 1, {Handlers} do add(f) end");
        var g = engine.Handler<HitHandler>(engine.Global("g").AsFunction());
        engine.MainThread.SetHook(engine.CreateFunction("hook", (ref _) => ++events * 0), LuaHookMask.Count, Count);
        engine.RunAll($"for i = 1, {Times} do {code} end for i = 1, {Handlers * Times} do end");
        Assert.InRange(events, 2 * Handlers * Times / Count, 3 * Handlers * Times / Count);
        Assert.Equal(Handlers, _source.Count);
        GC.KeepAlive(g);
    }

    [Fact]
    public void Those_left_after_a_removal_still_count_and_come_off()
    {
        var engine = Engine();
        engine.RunAll("function f() end function g() end add(f) add(g) add(f) add(g) remove(f) remove(g)");
        Collect();
        engine.MeasureMemory();
        Assert.Equal(2, _source.Count);
        engine.Dispose();
        Assert.Equal(0, _source.Count);
    }

    // script-containment: a removal may take off another of several equal delegates than the last subscription's, or none.
    [Theory]
    [InlineData("add(f) on(f) remove(f)")]
    [InlineData("add(f) pcall(remove_fails, f)")]
    [InlineData("add_view(f)")]
    public void What_an_event_still_has_counts_however_it_got_there(string code)
    {
        const int Times = 5000;
        var engine = Engine();
        var source = _source;
        engine.Define("on", (ref c) =>
        {
            source.Hit += c.Argument<Action<double>, LuaHandlerMarshaler<Action<double>, HitHandler>>(0);
            return 0;
        });
        engine.Define("remove_fails", (ref c) =>
        {
            source.Fails -= LuaCallSupport.Unsubscribe<Action<double>, HitHandler>(c, 0);
            return 0;
        });
        engine.Define("add_view", (ref c) =>
        {
            source.Hit += LuaCallSupport.Subscribe<Action<double>, HitHandler>(c, 0, new object(), static (_, _) => { });
            return 0;
        });
        engine.RunAll("function f() end");
        var before = engine.MeasureMemory();
        engine.RunAll($"for i = 1, {Times} do {code} end");
        Collect();
        Assert.Equal(Times, _source.Count);
        Assert.InRange(engine.MeasureMemory() - before, Times * LuaHandler.DelegateSize, long.MaxValue);
    }

    [Fact]
    public void An_event_that_removes_the_first_is_emptied()
    {
        var list = new List<Action<double>>();
        var engine = Engine();
        engine.Define("add_first", (ref c) =>
        {
            list.Add(LuaCallSupport.Subscribe<Action<double>, HitHandler>(c, 0, list, static (o, d) => ((List<Action<double>>)o!).Remove((Action<double>)d)));
            return 0;
        });
        engine.Define("remove_first", (ref c) => c.Return(list.Remove(LuaCallSupport.Unsubscribe<Action<double>, HitHandler>(c, 0)!)));
        engine.RunAll("function f() end add_first(f) add_first(f) remove_first(f)");
        Collect();
        engine.MeasureMemory();
        Assert.Single(list);
        engine.Dispose();
        Assert.Empty(list);
    }

    // script-containment: a bug of looah's own isn't an error that a script of another engine may catch (types-and-errors R6).
    [Fact]
    public void A_fault_passes_through_another_engine()
    {
        var other = Engine();
        other.Define("bad", (ref _) => LuaCallContext.Continue);
        other.RunAll("add(function() bad() end)");
        var engine = Engine();
        engine.Define("raise", (ref _) =>
        {
            _source.Raise(1);
            return 0;
        });
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("pcall(raise)"));
    }

    [Fact]
    public void An_error_object_of_another_engines_coroutine_becomes_text()
    {
        var other = Engine();
        var thread = other.CreateThread(other.Compile("error({})"));
        var engine = Engine();
        engine.Define("resume", (ref _) => throw thread.Resume([], []).Exception!);
        Assert.Equal("string", engine.Eval("local _, e = pcall(resume) return type(e)"));
    }

    [Fact]
    public void The_hosts_option_gets_the_traceback()
    {
        LuaException? error = null;
        var engine = Engine(new() { HandlerError = e => error = e });
        engine.Define("raise", (ref _) =>
        {
            _source.Raise(1);
            return 0;
        });
        engine.RunAll("add(function() error('no') end) raise()");
        Assert.Contains("test:1: in function <test:1>", error?.LuaTraceback, StringComparison.Ordinal);
    }

    [Fact]
    public void Dispose_runs_no_handlers()
    {
        var engine = Engine();
        var source = _source;
        engine.Define("add_loud", (ref c) =>
        {
            source.Hit += LuaCallSupport.Subscribe<Action<double>, HitHandler>(c, 0, source, static (o, d) =>
            {
                ((Source)o!).Raise(1);
                ((Source)o).Hit -= (Action<double>)d;
            });
            return 0;
        });
        engine.RunAll("n = 0 function f() n = n + 1 end add_loud(f)");
        engine.Dispose();
        Assert.Equal(0, engine.Global("n").AsNumber());
        Assert.Equal(0, _source.Count);
    }

    // script-containment: the object of an error would lead from one mod's engine into another's.
    [Fact]
    public void An_error_object_becomes_text_in_another_engine()
    {
        var other = Engine();
        other.RunAll("secret = {} add(function() error(secret) end)");
        var engine = Engine();
        engine.Define("raise", (ref _) =>
        {
            _source.Raise(1);
            return 0;
        });
        Assert.Equal("(error object is a table value)", engine.TryCall(engine.Global("raise"), [], []).Error.AsString().ToString());
        var error = Assert.Throws<LuaException>(() => engine.RunAll("raise()"));
        Assert.Equal("(error object is a table value)", error.Message);
        Assert.Equal(other.Global("secret"), Assert.IsType<LuaException>(error.InnerException).Value);
    }

    [Fact]
    public void What_was_removed_does_not_count()
    {
        var engine = Engine(new() { MaxMemory = 4 << 20 });
        engine.RunAll("local f = function() end for i = 1, 2e5 do add(f) remove(f) end");
        Assert.Equal(0, _source.Count);
    }

    [Fact]
    public void What_a_function_holds_counts_while_the_event_has_it()
    {
        var engine = Engine();
        engine.RunAll("local t = {} for i = 1, 1e5 do t[i] = i end add(function() return t end)");
        engine.RunAll("local a, b, c, d, e, f, g, h, i, j");
        Assert.InRange(engine.MeasureMemory(), 1_000_000, 10_000_000);
        engine.RunAll("add(print)");
        _source.Clear();
        Collect();
        Assert.InRange(engine.MeasureMemory(), 1, 500_000);
    }

    [Fact]
    public void An_event_keeps_no_disposed_engine_and_an_engine_no_source()
    {
        var (engine, handler) = Subscribe(_source);
        Collect();
        Assert.False(engine.IsAlive);
        Assert.NotNull(handler);

        var live = Engine();
        var dead = Drop(live);
        Collect();
        Assert.False(dead.IsAlive);
        live.Dispose();

        [MethodImpl(MethodImplOptions.NoInlining)]
        (WeakReference, Action<double>) Subscribe(Source source)
        {
            var engine = Engine();
            engine.RunAll("function f() end add(f)");
            var handler = engine.Handler<HitHandler>(engine.Global("f").AsFunction()).CreateDelegate();
            engine.Dispose();
            return (new(engine), handler);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Drop(LuaEngine engine)
        {
            var source = new Source();
            var hit = engine.Handler<HitHandler>(engine.Compile("return 1")).CreateDelegate();
            engine.Subscriptions.Add(engine.Memory, source, hit, static (o, d) => ((Source)o!).Hit -= (Action<double>)d);
            source.Hit += hit;
            return new(source);
        }
    }

    [Fact]
    public void A_marshaler_makes_the_same_delegate_again()
    {
        var engine = Engine();
        var f = new LuaValue(engine.Compile("return 5"));
        var reading = new LuaReading(engine);
        Assert.True(LuaHandlerMarshaler<Func<double, double>, AskHandler>.TryFromLua(ref reading, f, out var first));
        Assert.True(LuaHandlerMarshaler<Func<double, double>, AskHandler>.TryFromLua(ref reading, f, out var second));
        Assert.Equal(first, second);
        Assert.Equal(5, first(1));
        Assert.False(LuaHandlerMarshaler<Func<double, double>, AskHandler>.TryFromLua(ref reading, 1, out _));
        Assert.Throws<NotSupportedException>(() => LuaHandlerMarshaler<Func<double, double>, AskHandler>.ToLua(engine, first));
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private sealed class Owned : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
