namespace MiniVm.Interop.Tests;

/// <summary>Task 2.3: generated adapters for <c>[LuaContract]</c> interfaces and delegates.</summary>
public class ContractTests
{
    [Fact]
    public void Interface_adapter_calls_methods_on_a_Lua_class_instance()
    {
        var e = Lua.New();
        e.Run("""
            Goblin = {}
            Goblin.__index = Goblin
            function Goblin.new(name) local o = { name = name, hits = 0 } setmetatable(o, Goblin) return o end
            function Goblin:Score(hp, target) return hp * 2 + #target end
            function Goblin:on_hit(d) self.hits = self.hits + d end
            function Goblin:Name() return self.name end
            g = Goblin.new("grub")
            """);
        var ai = IEnemyAiLua.Wrap(e, e.Globals["g"]);
        Assert.Equal(13.0, ai.Score(5, "you"));
        ai.OnHit(3);
        ai.OnHit(4);
        Assert.Equal(7.0, ((LuaTable)e.Globals["g"].Ref!)["hits"].Number);
        Assert.Equal("grub", ai.Name());
    }

    [Fact]
    public void Interface_adapter_reports_a_missing_method()
    {
        var e = Lua.New();
        e.Run("t = {}");
        var ai = IEnemyAiLua.Wrap(e, e.Globals["t"]);
        Assert.Contains("contract method 'Name' is not a function", Assert.Throws<LuaException>(() => ai.Name()).Message);
    }

    [Fact]
    public void Delegate_adapter_wraps_a_Lua_function()
    {
        var e = Lua.New(new StringWriter());
        e.Run("function dist(x, y) return x * x + y * y end  function say(m) print(m) end");
        Scorer s = ScorerLua.Wrap(e, e.Fn("dist"));
        Assert.Equal(25.0, s(3, 4));
        Notify n = NotifyLua.Wrap(e, e.Fn("say"));
        n("hi");
        Assert.Equal("hi", e.Output.ToString()!.Trim());
    }

    [Fact]
    public void Adapter_calls_allocate_nothing()
    {
        var e = Lua.New();
        e.Run("function dist(x, y) return x * x + y * y end  o = { Score = function(self, hp, t) return hp end }");
        var s = ScorerLua.Wrap(e, e.Fn("dist"));
        var ai = IEnemyAiLua.Wrap(e, e.Globals["o"]);
        for (var i = 0; i < 100; i++) s(i, 1);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++)
        {
            s(i, 1);
            ai.Score(i, "t");
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Exported_functions_are_callable_from_Lua()
    {
        var e = Lua.New();
        GameApi.RegisterLua(e.Globals);
        Assert.Equal(5.0, e.Run("return Add(2, 3)").Number);
    }
}
