using Looah.Spikes.Interop;
using Looah.Spikes.Reflection;
using Looah.Spikes.Samples;
using Looah.Spikes.Samples.HandWritten;

namespace Looah.Spikes.Tests;

/// <summary>Lua-facing objects (tasks 3.3/6.1/6.2), exercised through the metatable as a VM would.</summary>
public abstract class ObjectTests
{
    protected abstract LuaValue Wrap(Player p);

    protected abstract LuaValue Wrap(Monster m);

    private LuaValue Ada(out Player p)
    {
        p = new Player { Name = "Ada", Health = 10 };
        return Wrap(p);
    }

    [Fact]
    public void Members_read_by_their_Lua_names()
    {
        var lua = Ada(out _);
        Assert.Equal("Ada", LuaOps.Index(lua, "name").ToString());
        Assert.Equal(10, LuaOps.Index(lua, "hp").AsNumber);
        Assert.True(LuaOps.Index(lua, "alive").IsTruthy);
    }

    [Fact]
    public void Unmarked_and_unknown_members_are_nil()
    {
        var lua = Ada(out _);
        Assert.True(LuaOps.Index(lua, "SecretKey").IsNil);
        Assert.True(LuaOps.Index(lua, "secretKey").IsNil);
        Assert.True(LuaOps.Index(lua, "Name").IsNil);
        Assert.True(LuaOps.Index(lua, "Log").IsNil);
    }

    [Fact]
    public void Newindex_sets_writable_members_and_rejects_the_rest()
    {
        var lua = Ada(out var p);
        LuaOps.NewIndex(lua, "hp", 3);
        Assert.Equal(3, p.Health);
        Assert.Throws<LuaRuntimeException>(() => LuaOps.NewIndex(lua, "alive", false));
        Assert.Throws<LuaRuntimeException>(() => LuaOps.NewIndex(lua, "SecretKey", "x"));
        Assert.ThrowsAny<Exception>(() => LuaOps.NewIndex(lua, "hp", "lots"));
    }

    [Fact]
    public void Overloads_dispatch_on_arity()
    {
        var lua = Ada(out var p);
        Lua.Invoke(lua, "heal", 5);
        Assert.Equal(15, p.Health);
        Lua.Invoke(lua, "heal", 1, "potion");
        Assert.Equal(16, p.Health);
        Assert.Equal(["potion"], p.Log);
        Assert.ThrowsAny<Exception>(() => Lua.Invoke(lua, "heal"));
        Assert.ThrowsAny<Exception>(() => Lua.Invoke(lua, "heal", "five"));
    }

    [Fact]
    public void Object_arguments_unwrap()
    {
        var lua = Ada(out _);
        var bob = Wrap(new Player { Name = "Bob" });
        Assert.Equal("Ada greets Bob", Lua.Invoke(lua, "greet", bob).ToString());
        Assert.ThrowsAny<Exception>(() => Lua.Invoke(lua, "greet", "Bob"));
    }

    [Fact]
    public void Metamethods_work_through_the_metatable()
    {
        var lua = Ada(out _);
        Assert.Equal("Player(Ada, 10)", LuaOps.ToLuaString(lua));
        Assert.True(LuaOps.Equal(lua, Wrap(new Player { Name = "Ada" })));
        Assert.False(LuaOps.Equal(lua, Wrap(new Player { Name = "Bob" })));
        Assert.Equal(3, LuaOps.Len(lua).AsNumber);
        Assert.Equal("Ada: HI!", Lua.Call(lua, "hi").ToString());
        var merged = LuaOps.Arith("__add", lua, Wrap(new Player { Name = "Bob", Health = 5 }));
        Assert.Equal("Player(Ada+Bob, 15)", LuaOps.ToLuaString(merged));
    }

    [Fact]
    public void View_exposes_a_foreign_type()
    {
        var m = new Monster("orc", 20);
        var lua = Wrap(m);
        Assert.Equal("orc", LuaOps.Index(lua, "species").ToString());
        Assert.Equal(20, LuaOps.Index(lua, "hp").AsNumber);
        Assert.False(LuaOps.Index(lua, "dead").IsTruthy);
        Assert.True(LuaOps.Index(lua, "InternalState").IsNil);
        LuaOps.NewIndex(lua, "hp", 12);
        Assert.Equal(12, m.HitPoints);
        Assert.Throws<LuaRuntimeException>(() => LuaOps.NewIndex(lua, "species", "elf"));
        Assert.ThrowsAny<Exception>(() => LuaOps.NewIndex(lua, "hp", 1.5));
    }

    [Fact]
    public void View_overloads_dispatch_on_arity_and_argument_type()
    {
        var m = new Monster("orc", 20);
        var lua = Wrap(m);
        Lua.Invoke(lua, "hit", 5);
        Assert.Equal(15, m.HitPoints);
        Lua.Invoke(lua, "hit", 5, 2.0);
        Assert.Equal(5, m.HitPoints);
        Assert.Equal("orc hears 'boo'", Lua.Invoke(lua, "taunt", "boo").ToString());
        Assert.Equal("orc hears noise at 9", Lua.Invoke(lua, "taunt", 9).ToString());
        Assert.ThrowsAny<Exception>(() => Lua.Invoke(lua, "taunt", true));
    }

    [Fact]
    public void View_metamethods()
    {
        var a = Wrap(new Monster("orc", 20));
        var b = Wrap(new Monster("orc", 5));
        Assert.Equal("Monster(orc, 20)", LuaOps.ToLuaString(a));
        Assert.True(LuaOps.Equal(a, b));
        Assert.True(LuaOps.LessThan(b, a));
        Assert.False(LuaOps.LessThan(a, b));
        Assert.Equal(15, LuaOps.Arith("__sub", a, b).AsNumber);
        Assert.Equal(20, LuaOps.Len(a).AsNumber);
    }
}

public sealed class HandWrittenObjectTests : ObjectTests
{
    protected override LuaValue Wrap(Player p) => HandPlayer.ToLua(p);

    protected override LuaValue Wrap(Monster m) => HandMonster.ToLua(m);
}

public sealed class GeneratedObjectTests : ObjectTests
{
    protected override LuaValue Wrap(Player p) => Player.ToLua(p);

    protected override LuaValue Wrap(Monster m) => MonsterView.ToLua(m);
}

public sealed class ReflectionObjectTests : ObjectTests
{
    protected override LuaValue Wrap(Player p) => ReflectionObjects.ToLua(p);

    protected override LuaValue Wrap(Monster m) => ReflectionObjects.ToLua(m);
}

/// <summary>Task 6.3: every <c>__index</c> dispatch strategy finds every member, whether or not the key string is interned.</summary>
public class DispatchStrategyTests
{
    public static TheoryData<string> Kinds => ["switch", "frozen", "interned"];

    private static LuaValue Make(int n, string kind) => (n, kind) switch
    {
        (4, "switch") => Wide4Switch.ToLua(new()),
        (4, "frozen") => Wide4Frozen.ToLua(new()),
        (4, _) => Wide4Interned.ToLua(new()),
        (16, "switch") => Wide16Switch.ToLua(new()),
        (16, "frozen") => Wide16Frozen.ToLua(new()),
        (16, _) => Wide16Interned.ToLua(new()),
        (_, "switch") => Wide64Switch.ToLua(new()),
        (_, "frozen") => Wide64Frozen.ToLua(new()),
        _ => Wide64Interned.ToLua(new()),
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_member_resolves(string kind)
    {
        foreach (var n in new[] { 4, 16, 64 })
        {
            var lua = Make(n, kind);
            for (var i = 0; i < n; i++)
            {
                var runtimeKey = string.Concat("f", i.ToString(System.Globalization.CultureInfo.InvariantCulture)); // not interned
                Assert.Equal(i, LuaOps.Index(lua, runtimeKey).AsNumber);
                Assert.Equal(i, LuaOps.Index(lua, string.Intern(runtimeKey)).AsNumber);
            }

            LuaOps.NewIndex(lua, "f0", 100);
            Assert.Equal(100 + (n * (n - 1) / 2), Lua.Invoke(lua, "sum").AsNumber);
            Assert.True(LuaOps.Index(lua, "nope").IsNil);
        }
    }
}
