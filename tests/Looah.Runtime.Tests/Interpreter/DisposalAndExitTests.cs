namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// What add-host-libraries adds to the engine (task 1.2): resources given to <see cref="LuaEngine.Own"/> are disposed
/// once, the last first (D6), and <see cref="LuaExitException"/> passes every protected call to reach the host (D7).
/// </summary>
public sealed class DisposalAndExitTests
{
    private sealed class Resource(List<string> log, string name, bool fail = false) : IDisposable
    {
        public void Dispose()
        {
            log.Add(name);
            if (fail)
            {
                throw new InvalidOperationException(name);
            }
        }
    }

    [Fact]
    public void Owned_resources_are_disposed_once_in_reverse_order()
    {
        var log = new List<string>();
        var engine = new LuaEngine();
        engine.Own(new Resource(log, "a"));
        engine.Own(new Resource(log, "b"));
        engine.Own(new Resource(log, "c"));
        engine.Dispose();
        engine.Dispose();
        Assert.Equal(["c", "b", "a"], log);
        Assert.Throws<ObjectDisposedException>(() => engine.Own(new Resource(log, "d")));
    }

    [Fact]
    public void A_failing_resource_does_not_stop_the_others()
    {
        var log = new List<string>();
        var engine = new LuaEngine();
        engine.Own(new Resource(log, "a"));
        engine.Own(new Resource(log, "b", fail: true));
        engine.Own(new Resource(log, "c", fail: true));
        var e = Assert.Throws<InvalidOperationException>(engine.Dispose);
        Assert.Equal("c", e.Message); // the first to fail, which is the last given
        Assert.Equal(["c", "b", "a"], log);
    }

    [Theory]
    [InlineData("exit(3)")]
    [InlineData("pcall(exit, 3)")]
    [InlineData("pcall(pcall, exit, 3)")]
    [InlineData("xpcall(function() exit(3) end, function(m) return m end)")]
    [InlineData("pcall(function() local ok = pcall(exit, 3) error('not reached') end)")]
    public void An_exit_reaches_the_host_through_protected_calls(string source)
    {
        var engine = WithExit();
        var e = Assert.Throws<LuaExitException>(() => engine.RunAll(source));
        Assert.Equal(3, e.Code);
        Assert.Equal("1", engine.Eval("return 1")); // the engine stays usable
    }

    [Fact]
    public void An_exit_inside_a_coroutine_reaches_the_host()
    {
        var engine = WithExit();
        var body = engine.RunAll("return function() pcall(exit, 7) end")[0];
        var thread = engine.CreateThread(body.AsFunction());
        var e = Assert.Throws<LuaExitException>(() => thread.Resume([], []));
        Assert.Equal(7, e.Code);
        Assert.Equal("1", engine.Eval("return 1"));
    }

    [Fact]
    public void TryCall_does_not_catch_an_exit()
    {
        var engine = WithExit();
        var f = engine.RunAll("return function() exit(5) end")[0];
        Assert.Equal(5, Assert.Throws<LuaExitException>(() => engine.TryCall(f, [], [])).Code);
    }

    private static LuaEngine WithExit()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("exit")] = engine.CreateFunction(
            "exit", static (ref LuaCallContext c) => throw new LuaExitException(c.CheckInt(0)));
        return engine;
    }
}
