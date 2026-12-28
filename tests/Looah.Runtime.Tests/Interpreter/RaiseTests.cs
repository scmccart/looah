using System.Runtime.ExceptionServices;
using Looah.Tests;

namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Errors a host function raises with <see cref="LuaCallContext.Raise(LuaValue)"/> (D-084): a script can't tell them from
/// thrown ones, and one caught in the same run of Lua code makes no .NET exception.
/// </summary>
public class RaiseTests
{
    // fail(v) raises v, and failAt(m) raises m with its caller's position.
    private static LuaEngine Engine(bool raise)
    {
        var engine = TestLua.Engine();
        engine.Define("fail", raise
            ? static (ref LuaCallContext c) => c.Raise(c[0])
            : static (ref LuaCallContext c) => throw new LuaException(c[0]));
        engine.Define("failAt", raise
            ? static (ref LuaCallContext c) => c.Raise(c.CheckString(0), level: 1)
            : static (ref LuaCallContext c) =>
            {
                c.ThrowError(c.CheckString(0), level: 1);
                return 0;
            });

        // The same from a continuation: calls f protected, and raises its error again.
        engine.Define("again", raise
            ? static (ref LuaCallContext c) => c.CallProtectedThen(c[0], c.Arguments[1..], static (ref LuaCallContext c, bool ok, int count) =>
                ok ? count : c.Raise(c.Pushed(1)[0]))
            : static (ref LuaCallContext c) => c.CallProtectedThen(c[0], c.Arguments[1..], static (ref LuaCallContext c, bool ok, int count) =>
                ok ? count : throw new LuaException(c.Pushed(1)[0])));

        // Yields its argument, and raises what it is resumed with.
        engine.Define("wait", raise
            ? static (ref LuaCallContext c) => c.Yield(c.Arguments, static (ref LuaCallContext c, bool ok, int count) => c.Raise(c.Pushed(count)[0]))
            : static (ref LuaCallContext c) => c.Yield(c.Arguments, static (ref LuaCallContext c, bool ok, int count) =>
                throw new LuaException(c.Pushed(count)[0])));
        engine.Define("handled", static (ref LuaCallContext c) => c.CallProtectedThen(
            c[0], [], static (ref LuaCallContext c, bool ok, int count) => c.Return(ok, c.Pushed(1)[0]), handler: c[1]));
        engine.Define("collect", static (ref LuaCallContext c) =>
        {
            c.Engine.Collect();
            return 0;
        });
        return engine;
    }

    // Each runs with a function that throws and with one that raises.
    [Theory]
    [InlineData("return pcall(fail, 'x')", "false\tx")]
    [InlineData("return pcall(fail, nil)", "false\tnil")]
    [InlineData("return pcall(function() failAt('x') end)", "false\ttest:1: x")]
    [InlineData("local t = {} local ok, e = pcall(fail, t) return ok, e == t", "false\ttrue")]
    [InlineData("return pcall(pcall, fail, 'x')", "true\tfalse\tx")]
    // A tail call, results that are dropped or padded, and registers that keep their values around the call.
    [InlineData("return pcall(function() return fail('x') end)", "false\tx")]
    [InlineData("local a, b = 1, 2 pcall(fail, 'x') local ok, e, n = pcall(fail, 'y') return a, b, ok, e, n", "1\t2\tfalse\ty\tnil")]
    // From deep inside, through captured variables, which are closed as they were.
    [InlineData("local get local function f(n) local v = n if n == 0 then get = function() return v end v = 7 fail('deep') end return f(n - 1) + 1 end local ok, e = pcall(f, 1000) return ok, e, get()", "false\tdeep\t7")]
    // Innermost first, and again from the handler's side.
    [InlineData("return pcall(function() local ok, e = pcall(fail, 'a') fail(e .. 'b') end)", "false\tab")]
    [InlineData("return xpcall(function() fail('x') end, function(m) return m .. '!' end)", "false\tx!")]
    [InlineData("return xpcall(fail, function(m) return tostring(m) .. '!' end)", "false\tnil!")]
    [InlineData("return xpcall(function() fail('x') end, function(m) local ok, e = pcall(fail, m .. '1') return e .. '2' end)", "false\tx12")]
    [InlineData("return xpcall(function() fail('x') end, function(m) fail('again') end)", "false\terror in error handling")]
    // The xpcall is outside the .NET call the error passes.
    [InlineData("local t = setmetatable({}, { __index = function(_, k) fail(k) end }) return xpcall(function() return t.key end, function(m) return m .. '!' end)", "false\tkey!")]
    [InlineData("local t = setmetatable({}, { __index = fail }) local ok, e = pcall(function() return t.key end) return ok, e == t", "false\ttrue")]
    [InlineData("return pcall(again, fail, 'x')", "false\tx")]
    // Iterators.
    [InlineData("return pcall(function() for k in fail, 'x' do end end)", "false\tx")]
    [InlineData("local n = 0 for ok, e in pcall, fail, 'x' do n = n + 1 if n == 2 then return ok, e end end", "false\tfalse")]
    // Continuations.
    [InlineData("return pcall(function() return again(fail, 'x') end)", "false\tx")]
    [InlineData("return pcall(again, again, function() fail('x') end)", "false\tx")]
    [InlineData("return again(function(...) return ... end, 1, 2)", "1\t2")]
    [InlineData("return handled(function() fail('x') end, function(m) return m .. '!' end)", "false\tx!")]
    // A handler that leaves its own loop, for a collection.
    [InlineData("return xpcall(function() local t = {} fail('x') return t end, function(m) collect() return m .. '!' end)", "false\tx!")]
    public void A_raised_error_is_a_thrown_one_to_a_script(string source, string expected)
    {
        var thrown = Engine(raise: false).Eval(source);
        Assert.Equal(expected, thrown);
        Assert.Equal(thrown, Engine(raise: true).Eval(source));
    }

    [Theory]
    [InlineData("local function f() fail('x') end return function() for i = 1, 10 do pcall(f) end end")]
    [InlineData("return function() for i = 1, 10 do pcall(fail, 'x') end end")]
    [InlineData("local function h(m) return m end local function f() fail('x') end return function() for i = 1, 10 do xpcall(f, h) end end")]
    [InlineData("local function f() again(fail, 'x') end return function() for i = 1, 10 do pcall(f) end end")]
    public void A_raised_error_caught_in_Lua_makes_no_exception_and_allocates_nothing(string source)
    {
        var engine = Engine(raise: true);
        var run = engine.RunAll(source)[0];
        engine.Call(run);
        engine.Call(run);

        var thread = Environment.CurrentManagedThreadId;
        var exceptions = 0;
        void Count(object? sender, FirstChanceExceptionEventArgs e) => exceptions += Environment.CurrentManagedThreadId == thread ? 1 : 0;
        AppDomain.CurrentDomain.FirstChanceException += Count;
        try
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            engine.Call(run);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Count;
        }

        Assert.Equal(0, exceptions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_error_after_a_resume_reaches_the_pcall_from_before_the_yield(bool raise)
    {
        var engine = Engine(raise);
        var co = engine.CreateThread(engine.Compile("local ok, e = pcall(wait, 'in') return tostring(ok) .. e"));
        var results = new LuaValue[1];
        Assert.Equal(1, co.Resume([], results).Count);
        Assert.Equal("in", results[0].ToString());
        Assert.Equal(1, co.Resume([engine.CreateString("out")], results).Count);
        Assert.Equal("falseout", results[0].ToString());
    }

    [Fact]
    public void An_uncaught_raised_error_reaches_the_host_with_the_same_traceback()
    {
        const string Source = "local function inner() fail('out') end\nlocal function outer() inner() end\nouter()";
        var thrown = Assert.Throws<LuaException>(() => Engine(raise: false).RunAll(Source));
        var raised = Assert.Throws<LuaException>(() => Engine(raise: true).RunAll(Source));
        Assert.Equal("out", raised.Message);
        Assert.Contains("'fail'", raised.LuaTraceback);
        Assert.Equal(thrown.LuaTraceback, raised.LuaTraceback);
    }

    [Fact]
    public void Called_from_dotnet_it_throws()
    {
        var engine = Engine(raise: true);
        Assert.Equal("x", Assert.Throws<LuaException>(() => engine.Call(engine.Global("fail"),[engine.CreateString("x")], [])).Message);
        Assert.Equal("true\t1", engine.Eval("return pcall(function() return 1 end)"));
    }

    [Fact]
    public void A_collection_asked_for_before_the_error_still_runs()
    {
        // "Interrupted" is one flag for both reasons to leave the loop.
        var engine = Engine(raise: true);
        engine.Define("collectAndFail", static (ref LuaCallContext c) =>
        {
            c.Engine.Collect();
            return c.Raise(c[0]);
        });
        engine.Define("noop", static (ref LuaCallContext c) => 0);
        Assert.Equal(
            "false\tx\t0",
            engine.Eval(
                """
                local weak = setmetatable({}, { __mode = 'v' })
                local function make() weak[1] = {} end
                make()
                local ok, e = pcall(collectAndFail, 'x')
                noop()
                return ok, e, #weak
                """));
    }

    [Fact]
    public void Misuse_is_a_host_error()
    {
        var engine = Engine(raise: true);
        engine.Define("forgot", static (ref LuaCallContext c) =>
        {
            c.Raise(c[0]);
            return 0;
        });
        engine.Define("twice", static (ref LuaCallContext c) =>
        {
            c.Raise(c[0]);
            return c.Raise(c[0]);
        });
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("pcall(forgot, 1)"));
        Assert.IsType<InvalidOperationException>(Assert.Throws<LuaException>(() => engine.RunAll("twice(1)")).InnerException);
        Assert.Equal("false\tx", engine.Eval("return pcall(fail, 'x')"));
    }
}
