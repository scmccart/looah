using Looah.Runtime.Tests.Interpreter;

namespace Looah.Runtime.Tests;

/// <summary>Typed calls (host-calls "Typed calls convert arguments and results", "A failed result conversion is reported"; design D5, D7).</summary>
public sealed class InvokeTests
{
    private readonly LuaEngine _engine = TestLua.Engine();

    public readonly record struct Point(double X, double Y);

    private LuaValue Global(string name) => _engine.Globals[_engine.CreateString(name)];

    private void Define(string source) => _engine.Run(source);

    // host-calls "Numbers": two doubles in, a double out, 1000 times after a warm-up, with no bytes allocated.
    [Fact]
    public void Numbers_are_right_and_allocate_nothing()
    {
        Define("function add(a, b) return a + b end");
        var add = Global("add");
        Calls(_engine, add);
        Calls(_engine, add);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var wrong = Calls(_engine, add);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, wrong);
        Assert.Equal(0, allocated);

        static int Calls(LuaEngine engine, LuaValue add)
        {
            var wrong = 0;
            for (var i = 0; i < 1000; i++)
            {
                var result = engine.Invoke<double, double, double>(add, i, 0.5);
                wrong += result == i + 0.5 ? 0 : 1;
            }

            return wrong;
        }
    }

    [Fact]
    public void Other_value_signatures_allocate_nothing()
    {
        Define("function f(a, b, c, d) if c then return a * b, d, not c end return 0, 0, false end");
        var f = Global("f");
        Calls(_engine, f);
        Calls(_engine, f);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var total = Calls(_engine, f);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(total > 0);

        static long Calls(LuaEngine engine, LuaValue f)
        {
            long total = 0;
            for (var i = 0; i < 1000; i++)
            {
                var (product, day, flag) = engine.Invoke<int, long, bool, DayOfWeek, long, DayOfWeek?, bool>(f, i, 3, true, DayOfWeek.Friday);
                engine.Invoke(f, i, 2.0);
                total += product + (int)day!.Value + (flag ? 1 : 0);
            }

            return total;
        }
    }

    // host-calls "Several results": a pair is the first two results, converted.
    [Fact]
    public void A_pair_is_the_first_two_results()
    {
        Define("function three() return 1, 'two', 3 end");
        var (one, two) = _engine.Invoke<int, string>(Global("three"));
        Assert.Equal(1, one);
        Assert.Equal("two", two);

        var (a, b, c) = _engine.Invoke<int, string, double>(Global("three"));
        Assert.Equal((1, "two", 3.0), (a, b, c));
    }

    [Fact]
    public void A_missing_result_is_nil()
    {
        Define("function one() return 1 end function none() end");
        var (first, second) = _engine.Invoke<int, int?>(Global("one"));
        Assert.Equal(1, first);
        Assert.Null(second);
        Assert.True(_engine.Invoke<LuaValue>(Global("none")).IsNil);

        var e = Assert.Throws<LuaException>(() => _engine.Invoke<int, double>(Global("one")));
        Assert.Equal("result #2 of 'one' is nil where a number was expected", e.Message);
    }

    // host-calls "Wrong result type".
    [Fact]
    public void A_result_of_the_wrong_type_names_the_function_position_and_types()
    {
        Define("function add(a, b) return {} end");
        var e = Assert.Throws<LuaException>(() => _engine.Invoke<double, double, double>(Global("add"), 1, 2));
        Assert.Equal("result #1 of 'add' is a table where a number was expected", e.Message);
    }

    [Fact]
    public void Failed_results_say_what_was_wrong()
    {
        Define("function f() return 1, 2.5, 'x', true end");
        var f = Global("f");
        Assert.Equal(
            "result #2 of 'f' is the number 2.5 where a whole number that fits int was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<int, int>(f)).Message);
        Assert.Equal(
            "result #3 of 'f' is a string where a whole number that fits int or nil was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<int, double, int?>(f)).Message);
        Assert.Equal(
            "result #1 of 'f' is the number 1 where a string was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<string>(f)).Message);
        Assert.Equal(
            "result #1 of 'f' is the number 1 where a boolean was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<bool>(f)).Message);
        Assert.Equal(
            "result #2 of 'f' is the number 2.5 where a whole number that fits DayOfWeek was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<int, DayOfWeek>(f)).Message);
    }

    [Fact]
    public void Functions_without_a_global_are_named_by_where_they_are()
    {
        var local = _engine.Run("return function() return {} end", "=chunk")[0];
        Assert.Equal(
            "result #1 of function <chunk:1> is a table where a number was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<double>(local)).Message);

        var host = _engine.CreateFunction("lookup", static (ref LuaCallContext c) => c.Return(LuaValue.True));
        Assert.Equal(
            "result #1 of 'lookup' is true where a number was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<double>(host)).Message);

        var main = _engine.Compile("return {}", "@main.lua");
        Assert.Equal(
            "result #1 of main chunk main.lua is a table where a number was expected",
            Assert.Throws<LuaException>(() => _engine.Invoke<double>(main)).Message);
    }

    // host-calls "Unregistered type": the exception names the type and how to register one, before Lua code runs.
    [Fact]
    public void An_unregistered_type_throws_before_Lua_runs()
    {
        Define("ran = false function f(p) ran = true return p end");
        var f = Global("f");

        var argument = Assert.Throws<InvalidOperationException>(() => _engine.Invoke<Point, double>(f, new Point(1, 2)));
        Assert.Contains(typeof(Point).FullName!, argument.Message);
        Assert.Contains("RegisterMarshaler", argument.Message);
        Assert.False(Global("ran").AsBoolean());

        var result = Assert.Throws<InvalidOperationException>(() => _engine.Invoke<double, Point>(f, 1));
        Assert.Contains(typeof(Point).FullName!, result.Message);
        Assert.False(Global("ran").AsBoolean());

        Assert.Throws<InvalidOperationException>(() => _engine.Invoke<int, int, Point>(f, 1, 2));
        Assert.Throws<InvalidOperationException>(() => _engine.Invoke<int, Point, int, int>(f, 1, default));
        Assert.Throws<InvalidOperationException>(() => _engine.Invoke(f, new object()));
        Assert.False(Global("ran").AsBoolean());
    }

    [Fact]
    public void A_registered_type_passes_both_ways()
    {
        _engine.RegisterMarshaler<Point, PointMarshaler>();
        Define("function mirror(p) return { x = -p.x, y = -p.y } end");
        Assert.Equal(new Point(-1, 2), _engine.Invoke<Point, Point>(Global("mirror"), new Point(1, -2)));
    }

    [Fact]
    public void Eight_arguments()
    {
        Define("function sum(a, b, c, d, e, f, g, h) return a + b + c + d + e + f + g + h, h end");
        var sum = Global("sum");
        Assert.Equal(36, _engine.Invoke<int, int, int, int, int, int, int, int, int>(sum, 1, 2, 3, 4, 5, 6, 7, 8));
        Assert.Equal((36.0, 8L), _engine.Invoke<byte, short, int, long, float, double, decimal, ulong, double, long>(sum, 1, 2, 3, 4, 5, 6, 7, 8));
        Assert.Equal(15, _engine.Invoke<int, int, int, int, int, int, int, int, int>(sum, 0, 0, 0, 0, 0, 0, 7, 8));
    }

    [Fact]
    public void Every_arity_passes_its_arguments_in_order()
    {
        Define("function join(...) local s = '' for i = 1, select('#', ...) do s = s .. tostring(select(i, ...)) end return s, select('#', ...) end");
        var join = Global("join");
        Assert.Equal("", _engine.Invoke<string>(join));
        Assert.Equal("a", _engine.Invoke<string, string>(join, "a"));
        Assert.Equal("ab", _engine.Invoke<string, string, string>(join, "a", "b"));
        Assert.Equal("abc", _engine.Invoke<string, string, string, string>(join, "a", "b", "c"));
        Assert.Equal("abcd", _engine.Invoke<string, string, string, string, string>(join, "a", "b", "c", "d"));
        Assert.Equal("abcde", _engine.Invoke<string, string, string, string, string, string>(join, "a", "b", "c", "d", "e"));
        Assert.Equal("abcdef", _engine.Invoke<string, string, string, string, string, string, string>(join, "a", "b", "c", "d", "e", "f"));
        Assert.Equal("abcdefg", _engine.Invoke<string, string, string, string, string, string, string, string>(join, "a", "b", "c", "d", "e", "f", "g"));
        Assert.Equal(("abcdefgh", 8), _engine.Invoke<string, string, string, string, string, string, string, string, string, int>(join, "a", "b", "c", "d", "e", "f", "g", "h"));
        Assert.Equal(("a1true", 3, LuaValue.Nil), _engine.Invoke<string, int, bool, string, int, LuaValue>(join, "a", 1, true));
    }

    [Fact]
    public void A_call_for_side_effects_runs_and_discards_results()
    {
        Define("count = 0 function bump(n, m) count = count + n + (m or 0) return {} end");
        var bump = Global("bump");
        _engine.Invoke(bump, 1);
        _engine.Invoke(bump, 2, 3);
        _engine.Invoke<int, int, int, int, int, int, int, int>(bump, 1, 1, 0, 0, 0, 0, 0, 0);
        Assert.Equal(8, _engine.Invoke<int>(_engine.Compile("return count")));
        _engine.Invoke(_engine.Compile("count = 0"));
        Assert.Equal(0.0, Global("count").AsNumber());
    }

    [Fact]
    public void Lua_errors_propagate_with_a_traceback()
    {
        Define("function fail(m) error(m) end");
        var e = Assert.Throws<LuaException>(() => _engine.Invoke<string, int>(Global("fail"), "boom"));
        Assert.Equal("test:1: boom", e.Message);
        Assert.NotNull(e.LuaTraceback);

        Assert.Throws<LuaException>(() => _engine.Invoke<int>(LuaValue.Nil));
        Assert.Throws<LuaException>(() => _engine.Invoke(Global("fail"), "x"));
    }

    [Fact]
    public void The_engine_works_after_failed_calls()
    {
        Define("function add(a, b) return a + b end function bad() return {} end");
        for (var i = 0; i < 100; i++)
        {
            Assert.Throws<LuaException>(() => _engine.Invoke<double>(Global("bad")));
            Assert.Throws<LuaException>(() => _engine.Invoke<string, double, double>(Global("add"), "x", 1));
        }

        Assert.Equal(3, _engine.Invoke<int, int, int>(Global("add"), 1, 2));
        Assert.Equal("1\t2", _engine.Eval("return 1, 2"));
    }

    [Fact]
    public void A_callable_table_is_invoked_through_call()
    {
        Define("callable = setmetatable({}, { __call = function(self, a) return a * 2 end })");
        Assert.Equal(42, _engine.Invoke<int, int>(Global("callable"), 21));
    }

    [Fact]
    public void Lua_values_and_objects_pass_through()
    {
        Define("function id(...) return ... end");
        var t = _engine.CreateTable();
        var (table, value, function) = _engine.Invoke<LuaTable, LuaValue, LuaFunction, LuaTable, LuaValue, LuaFunction>(
            Global("id"), t, LuaValue.False, Global("id").AsFunction());
        Assert.Same(t, table);
        Assert.Equal(LuaValue.False, value);
        Assert.Same(Global("id").AsFunction(), function);
        Assert.Equal("ok", _engine.Invoke<LuaString, LuaString>(Global("id"), _engine.CreateString("ok")).ToString());
    }

    [Fact]
    public void A_host_function_can_invoke_Lua()
    {
        Define("function double(x) return 2 * x end");
        _engine.Globals[_engine.CreateString("host")] = _engine.CreateFunction("host", static (ref LuaCallContext c) =>
        {
            var engine = c.Engine;
            var d = engine.Globals[engine.CreateString("double")];
            return c.Return(engine.Invoke<double, double>(d, c.CheckNumber(0)) + 1);
        });
        Assert.Equal("11\t7", _engine.Eval("local a = 1 local b = host(5) return b, a + 6"));
    }

    [Fact]
    public void Invoke_runs_on_the_running_coroutine()
    {
        var coroutine = _engine.CreateThread(_engine.CreateFunction("body", static (ref LuaCallContext c) =>
        {
            var engine = c.Engine;
            var value = engine.Invoke<int, int>(engine.Globals[engine.CreateString("f")], 4);
            return c.Return(value);
        }));
        Define("function f(x) return x * 10 end");
        Span<LuaValue> results = new LuaValue[1];
        coroutine.Resume([], results);
        Assert.Equal(40.0, results[0].AsNumber());
        Assert.Equal(LuaThreadStatus.Dead, coroutine.Status);
    }

    private readonly struct PointMarshaler : ILuaMarshaler<Point>
    {
        public static string Expected => "a point table";

        public static LuaValue ToLua(LuaEngine engine, Point value)
        {
            var t = engine.CreateTable(0, 2);
            t[engine.CreateString("x")] = value.X;
            t[engine.CreateString("y")] = value.Y;
            return t;
        }

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Point result)
        {
            var engine = reading.Engine;
            result = default;
            if (!value.TryGetTable(out var t)
                || !t[engine.CreateString("x")].TryGetNumber(out var x)
                || !t[engine.CreateString("y")].TryGetNumber(out var y))
            {
                return false;
            }

            result = new Point(x, y);
            return true;
        }
    }
}
