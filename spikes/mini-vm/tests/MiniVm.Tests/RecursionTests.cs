namespace MiniVm.Tests;

/// <summary>Task 3.3: unbounded recursion must end in a Lua error, never a crashed process, on both frame models.</summary>
public class RecursionTests
{
    private const string Unbounded = "local function f(n) return f(n + 1) + 1 end return f(1)";

    [Theory]
    [InlineData(Variant.SwitchPacked)]
    [InlineData(Variant.SwitchStruct)]
    [InlineData(Variant.HandlerTable)]
    [InlineData(Variant.Stack)]
    public void Non_reentrant_overflow_is_a_Lua_error(Variant v)
    {
        var e = new LuaEngine(v, maxDepth: 200_000);
        Assert.Contains("stack overflow", Assert.Throws<LuaException>(() => e.Run(Unbounded)).Message);
        Assert.Equal(2.0, e.Run("return 1 + 1").Number);
    }

    [Theory]
    [InlineData(Variant.SwitchPackedReentrant)]
    [InlineData(Variant.SwitchStructReentrant)]
    public void Reentrant_overflow_is_a_Lua_error(Variant v)
    {
        // Run on a thread with a known 1 MB stack, like a game's main thread on Windows.
        Exception? caught = null;
        var depth = 0;
        var t = new Thread(() =>
        {
            var e = new LuaEngine(v, maxDepth: int.MaxValue);
            try
            {
                e.Run(Unbounded);
            }
            catch (Exception ex)
            {
                caught = ex;
                depth = e.ReentrantDepth;
            }
        }, 1024 * 1024);
        t.Start();
        t.Join();
        Assert.IsType<LuaException>(caught);
        Assert.Contains("stack overflow", caught!.Message);
        // Lua 5.1 itself allows 200 nested C calls (LUAI_MAXCCALLS); the reentrant model must at least match that.
        Assert.True(depth > 200, $"guard tripped too early, at depth {depth}");
        TestContext.Current.SendDiagnosticMessage($"{v}: execution-stack guard tripped at Lua depth {depth} on a 1 MB thread");
    }

    [Theory]
    [InlineData(Variant.SwitchPacked, 150_000)]
    [InlineData(Variant.Stack, 150_000)]
    [InlineData(Variant.SwitchPackedReentrant, 200)]
    public void Deep_but_bounded_recursion_succeeds(Variant v, int n)
    {
        var e = new LuaEngine(v);
        var r = 0.0;
        Exception? caught = null;
        var t = new Thread(() =>
        {
            try
            {
                r = e.Run($"local function f(n) if n == 0 then return 0 end return f(n - 1) + 1 end return f({n})").Number;
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        }, 1024 * 1024);
        t.Start();
        t.Join();
        Assert.Null(caught);
        Assert.Equal(n, r);
    }
}
