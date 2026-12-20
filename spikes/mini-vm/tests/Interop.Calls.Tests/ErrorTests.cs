namespace MiniVm.Interop.Tests;

/// <summary>Task 4.2: the error model (design D5).</summary>
public class ErrorTests
{
    [Fact]
    public void A_Lua_error_reaches_dotnet_as_LuaException_with_value_and_traceback()
    {
        var e = Lua.New();
        e.Run("""
            function inner() error("deep failure") end
            function middle() inner() end
            function outer() middle() end
            """);
        var ex = Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("outer")));
        Assert.Equal("deep failure", ex.Value.Ref);
        Assert.Equal("deep failure", ex.Message);
        Assert.Equal("stack traceback:\n\tin function 'inner'\n\tin function 'middle'\n\tin function 'outer'", ex.LuaTraceback);
    }

    [Fact]
    public void Any_Lua_value_can_be_an_error()
    {
        var e = Lua.New();
        e.Run("function f() error({ code = 42 }) end");
        var ex = Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("f")));
        Assert.Equal(42.0, ((LuaTable)ex.Value.Ref!)["code"].Number);
        Assert.Equal(13.0, e.Run("local ok, err = pcall(function() error({ code = 13 }) end) return err.code").Number);
    }

    [Fact]
    public void A_dotnet_exception_is_a_Lua_error_that_pcall_catches()
    {
        var e = Lua.New();
        e.Globals["explode"] = new NativeFunction("explode", (_, _) => throw new ArgumentException("bad arg from .NET"));
        e.Globals["explode2"] = new ContextFunction("explode2", static (ref LuaCallContext _) => throw new FormatException("from context fn"));
        e.Run("""
            function viaLua() local ok, err = pcall(function() explode() end) return ok, tostring(err), type(err) end
            function direct() local ok, err = pcall(explode) return ok, tostring(err) end
            function ctx() local ok, err = pcall(function() explode2() end) return ok, tostring(err) end
            """);
        Span<Value> r = new Value[3];
        e.Call(e.Fn("viaLua"), [], r);
        Assert.Equal((false, "bad arg from .NET", "userdata"), (r[0].IsTruthy, r[1].Ref, r[2].Ref));
        e.Call(e.Fn("direct"), [], r);
        Assert.Equal((false, "bad arg from .NET"), (r[0].IsTruthy, r[1].Ref));
        e.Call(e.Fn("ctx"), [], r);
        Assert.Equal((false, "from context fn"), (r[0].IsTruthy, r[1].Ref));
    }

    [Fact]
    public void Rethrowing_keeps_the_original_exception_as_inner()
    {
        var e = Lua.New();
        var original = new InvalidOperationException("original");
        e.Globals["explode"] = new NativeFunction("explode", (_, _) => throw original);
        e.Run("""
            function unguarded() explode() end
            function rethrow() local ok, err = pcall(explode) error(err) end
            """);
        Assert.Same(original, Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("unguarded"))).InnerException);
        var ex = Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("rethrow")));
        Assert.Same(original, ex.InnerException);
        Assert.Equal("original", ex.Message);
    }

    [Fact]
    public void The_engine_stays_usable_after_errors_at_any_depth()
    {
        var e = Lua.New();
        e.Run("function deep(n) if n == 0 then error('bottom') end return deep(n - 1) end");
        for (var i = 0; i < 3; i++) Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("deep"), 50.0));
        Assert.Equal(0, e.Thread.Depth + 1);
        Assert.Equal(3.0, e.Run("return 1 + 2").Number);
        Assert.Equal("bottom", e.Run("local ok, err = pcall(deep, 30) return err").Ref);
    }

    [Fact]
    public void Unbounded_nested_resumes_fail_cleanly_instead_of_overflowing_the_stack()
    {
        // Each resume of a new coroutine from inside a coroutine nests the .NET stack; untrusted code must not crash the host.
        var e = Lua.New();
        e.Run("""
            function nest(n)
              local co = coroutine.create(nest)
              local ok, err = coroutine.resume(co, n + 1)
              if not ok then error(err) end
              return err
            end
            """);
        var ex = Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("nest"), 0.0));
        Assert.Equal("C stack overflow", ex.Message);
        Assert.Equal(3.0, e.Run("return 1 + 2").Number);
    }

    [Fact]
    public void Unbounded_host_callback_recursion_fails_cleanly()
    {
        var e = Lua.New();
        e.Globals["again"] = new NativeFunction("again", (args, r) =>
        {
            r[0] = e.Invoke<double, double>((LuaFunction)e.Globals["f"].Ref!, args[0].Number + 1);
            return 1;
        });
        e.Run("function f(n) return again(n) end");
        Assert.Equal("C stack overflow", Assert.Throws<LuaException>(() => e.InvokeAction(e.Fn("f"), 0.0)).Message);
        Assert.Equal(3.0, e.Run("return 1 + 2").Number);
    }
}
