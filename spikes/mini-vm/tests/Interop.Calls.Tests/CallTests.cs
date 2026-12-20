namespace MiniVm.Interop.Tests;

/// <summary>Task 2.1/2.2: untyped span calls and generic <c>Invoke</c> (design D1).</summary>
public class CallTests
{
    private static LuaEngine WithFunctions()
    {
        var e = Lua.New();
        e.Run("""
            function add(a, b) return a + b end
            function swap(a, b) return b, a end
            function three() return 1, 2, 3 end
            function none() end
            function count(a, b, c) if c ~= nil then return 3 elseif b ~= nil then return 2 elseif a ~= nil then return 1 end return 0 end
            function greet(name) return "hello " .. name end
            function make() return { x = 1 } end
            """);
        return e;
    }

    [Fact]
    public void Untyped_call_passes_arguments_and_returns_every_result()
    {
        var e = WithFunctions();
        Span<Value> r = new Value[4];
        Assert.Equal(1, e.Call(e.Fn("add"), [2.0, 3.0], r));
        Assert.Equal(5.0, r[0].Number);

        Assert.Equal(2, e.Call(e.Fn("swap"), [1.0, "x"], r));
        Assert.Equal("x", r[0].Ref);
        Assert.Equal(1.0, r[1].Number);

        Assert.Equal(3, e.Call(e.Fn("three"), [], r));
        Assert.Equal([1.0, 2.0, 3.0], r[..3].ToArray().Select(v => v.Number));
        Assert.True(r[3].IsNil);

        Assert.Equal(0, e.Call(e.Fn("none"), [], r));
    }

    [Fact]
    public void Missing_arguments_are_nil_and_a_short_result_buffer_truncates()
    {
        var e = WithFunctions();
        Span<Value> r = new Value[1];
        e.Call(e.Fn("count"), [1.0], r);
        Assert.Equal(1.0, r[0].Number);
        e.Call(e.Fn("count"), [1.0, 2.0, 3.0], r);
        Assert.Equal(3.0, r[0].Number);
        Assert.Equal(3, e.Call(e.Fn("three"), [], r)); // count reports all three; one fits
        Assert.Equal(1.0, r[0].Number);
    }

    [Fact]
    public void Rented_slice_call_writes_arguments_in_place()
    {
        var e = WithFunctions();
        var call = e.BeginCall(e.Fn("swap"), 2);
        call.Args[0] = 10.0;
        call.Args[1] = 20.0;
        var r = call.Invoke();
        Assert.Equal(2, r.Length);
        Assert.Equal(20.0, r[0].Number);
        Assert.Equal(10.0, r[1].Number);
    }

    [Fact]
    public void Typed_invoke_marshals_arguments_and_result()
    {
        var e = WithFunctions();
        Assert.Equal(7.0, e.Invoke<double, double, double>(e.Fn("add"), 3, 4));
        Assert.Equal(7, e.Invoke<int, int, int>(e.Fn("add"), 3, 4));
        Assert.Equal("hello lua", e.Invoke<string, string>(e.Fn("greet"), "lua"));
        Assert.Equal(1.0, e.Invoke<LuaTable>(e.Fn("make"))["x"].Number);
        Assert.Null(e.Invoke<string?>(e.Fn("none")));
        e.InvokeAction(e.Fn("none"));
    }

    [Fact]
    public void Typed_invoke_reports_conversion_errors()
    {
        var e = WithFunctions();
        var ex = Assert.Throws<LuaConversionException>(() => e.Invoke<string, double>(e.Fn("greet"), "x"));
        Assert.Contains("number expected, got string", ex.Message);
        Assert.Throws<LuaConversionException>(() => e.Invoke<double, double, int>(e.Fn("add"), 0.5, 0.25));
        Assert.Throws<LuaConversionException>(() => e.Invoke<double, double, string>(e.Fn("add"), 1, 2));
    }

    [Fact]
    public void Calls_nest_through_dotnet_callbacks()
    {
        var e = WithFunctions();
        e.Globals["twice"] = new NativeFunction("twice", (args, r) =>
        {
            var f = (LuaFunction)args[0].Ref!;
            r[0] = e.Invoke<double, double, double>(f, args[1].Number, args[1].Number);
            return 1;
        });
        Assert.Equal(12.0, e.Run("return twice(add, 6)").Number);
    }

    [Fact]
    public void Typed_and_untyped_calls_allocate_nothing()
    {
        var e = WithFunctions();
        var add = e.Fn("add");
        var swap = e.Fn("swap");
        var r = new Value[2];
        Value[] args = [1.0, 2.0];
        for (var i = 0; i < 100; i++)
        {
            e.Invoke<double, double, double>(add, i, 1);
            e.Call(swap, args, r);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++)
        {
            e.Invoke<double, double, double>(add, i, 1);
            e.Call(swap, args, r);
            e.InvokeAction(add, 1.0, 2.0);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
