using System.Runtime.CompilerServices;

namespace Looah.StdLib.Tests;

internal class BoundPlayer
{
    public double Health { get; set; } = 10;

    public string Name { get; set; } = "ann";

    public string Password { get; set; } = "secret";

    public LuaValue Callback { get; set; }

    public Exception? Failure { get; set; }

    public void Heal(double amount) => Health += amount;
}

internal sealed class BoundMage : BoundPlayer;

/// <summary>A binding as the generator is to write it.</summary>
internal sealed class BoundPlayerBinding : LuaObjectBinding<BoundPlayer>, ILuaBinding<BoundPlayerBinding>
{
    private BoundPlayerBinding(LuaEngine engine)
        : base(engine, "Player")
    {
        DefineProperty("health", 0, canWrite: true);
        DefineProperty("name", 1);
        DefineProperty("password", 2, canRead: false, canWrite: true);
        DefineProperty("callback", 3, canWrite: true);
        DefineProperty("failure", 4, canWrite: true);
        DefineProperty("friend", 5, canWrite: true);
        DefineMethod("heal", Heal);
        DefineMethod("name_of", NameOf);
        DefineMetamethod("__tostring", (ref c) => c.Return(Engine.CreateString("Player " + Self(ref c).Name)));
        DefineMetamethod("__len", (ref c) => c.Return(Self(ref c).Name.Length));
    }

    public static BoundPlayerBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(BoundPlayer self, int id) => id switch
    {
        0 => self.Health,
        1 => Engine.CreateString(self.Name),
        3 => Engine.Call(self.Callback),
        4 => throw self.Failure!,
        _ => base.GetProperty(self, id),
    };

    protected override bool SetProperty(BoundPlayer self, int id, LuaValue value)
    {
        switch (id)
        {
            case 0:
                if (!TryConvert<double>(value, out var health))
                {
                    return false;
                }

                self.Health = health;
                return true;
            case 2:
                if (!TryConvert<string>(value, out var password))
                {
                    return false;
                }

                self.Password = password;
                return true;
            case 3:
                self.Callback = value;
                return true;
            case 4:
                throw self.Failure!;
            case 5:
                return TryFromLua(value, out _) || Expected("a Player");
            default:
                return base.SetProperty(self, id, value);
        }
    }

    private int Heal(ref LuaCallContext c)
    {
        Self(ref c).Heal(c.Argument<double>(1));
        return 0;
    }

    private int NameOf(ref LuaCallContext c) => c.Return(Engine.CreateString(Argument(ref c, 1).Name));
}

/// <summary>Another view of the same type, which hides everything but the name, and gives no identity.</summary>
internal sealed class StrangerBinding : LuaObjectBinding<BoundPlayer>, ILuaBinding<StrangerBinding>
{
    private StrangerBinding(LuaEngine engine)
        : base(engine, "Stranger", identity: false) => DefineProperty("name", 0);

    public static StrangerBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(BoundPlayer self, int id) => Engine.CreateString(self.Name);
}

/// <summary>How .NET objects look to scripts (object-bindings, D-085).</summary>
public sealed class ObjectBindingTests
{
    private static Lua With(BoundPlayer player)
    {
        var lua = new Lua();
        Set(lua, "p", lua.Engine.Binding<BoundPlayerBinding>().ToLua(player));
        return lua;
    }

    private static void Set(Lua lua, string name, LuaValue value) => lua.Engine.Globals[lua.Engine.CreateString(name)] = value;

    [Fact]
    public void Properties_and_methods()
    {
        var player = new BoundPlayer();
        Assert.Equal("8\tann\tnil\tPlayer ann\t3\n", With(player).Run("p.health = 5 p:heal(3) print(p.health, p.name, p.Health, tostring(p), #p)"));
        Assert.Equal(8, player.Health);
    }

    [Theory]
    [InlineData("p.health = 'x'", "'health' of Player can't be a string: a number was expected")]
    [InlineData("p.health = nil", "'health' of Player can't be nil: a number was expected")]
    [InlineData("p.friend = {}", "'friend' of Player can't be a table: a Player was expected")]
    [InlineData("p.name = 'bob'", "'name' of Player can't be assigned to")]
    [InlineData("p.heal = 1", "'heal' of Player can't be assigned to")]
    [InlineData("p.nothing = 1", "Player has no member 'nothing'")]
    [InlineData("p[{}] = 1", "Player has no member a table key")]
    [InlineData("p[('x'):rep(1e5)] = 1", "Player has no member a string key")]
    [InlineData("local x = p.password", "'password' of Player can't be read")]
    [InlineData("p.heal({}, 1)", "bad argument #1 to 'heal' (Player expected, got table)")]
    [InlineData("p:heal('1')", "bad argument #1 to 'heal' (number expected, got string)")]
    [InlineData("p:heal()", "bad argument #1 to 'heal' (number expected, got no value)")]
    [InlineData("p:name_of(io)", "bad argument #1 to 'name_of' (Player expected, got nil)")]
    [InlineData("setmetatable(p, {})", "bad argument #1 to 'setmetatable' (table expected, got userdata)")]
    public void Misuse_is_an_error_with_the_scripts_position(string source, string message)
    {
        var player = new BoundPlayer();
        var error = Assert.Throws<LuaException>(() => With(player).Run(source));
        Assert.Equal("test:1: " + message, error.Message);
        Assert.Equal(10, player.Health);
    }

    [Fact]
    public void Unknown_members_and_odd_keys_read_as_nil() =>
        Assert.Equal("nil\tnil\tnil\tnil\n", With(new BoundPlayer()).Run("print(p.nothing, p[1], p[{}], p[0/0])"));

    [Fact]
    public void The_metatable_is_out_of_reach()
    {
        var lua = With(new BoundPlayer());
        Assert.Equal("Player\n", lua.Run("print(getmetatable(p))"));

        // debug, which a host opts in to, sees it. Its functions check what they are given.
        lua.Engine.Open(LuaLibraries.Debug);
        Assert.Equal(
            """
            10	function
            false	Player expected, got table
            false	Player expected, got nil
            false	Player expected, got userdata

            """.ReplaceLineEndings("\n"),
            lua.Run("""
                local mt = debug.getmetatable(p)
                print(mt.__index(p, 'health'), type(mt.__index(p, 'heal')))
                print(pcall(mt.__index, {}, 'health'))
                print(pcall(mt.__newindex))
                print(pcall(mt.__index, newproxy(), 'health'))
                """));
    }

    [Fact]
    public void A_table_can_inherit_from_an_object() =>
        Assert.Equal("10\t2\n", With(new BoundPlayer()).Run("local t = setmetatable({ x = 2 }, { __index = p }) print(t.health, t.x)"));

    [Fact]
    public void An_object_is_one_key()
    {
        var player = new BoundPlayer();
        var lua = With(player);
        lua.Run("score = { [p] = 7 } q = p");
        Set(lua, "p", lua.Engine.Binding<BoundPlayerBinding>().ToLua(player));
        Assert.Equal("7\ttrue\ttrue\n", lua.Run("print(score[p], rawequal(p, q), p == q)"));
    }

    [Fact]
    public void Without_identity_objects_are_only_equal()
    {
        var player = new BoundPlayer();
        var lua = new Lua();
        var binding = lua.Engine.Binding<StrangerBinding>();
        Set(lua, "p", binding.ToLua(player));
        Set(lua, "q", binding.ToLua(player));
        Set(lua, "r", binding.ToLua(new BoundPlayer()));
        Assert.Equal("true\tfalse\tfalse\n", lua.Run("print(p == q, rawequal(p, q), p == r)"));
    }

    [Fact]
    public void Each_binding_shows_only_its_own_members()
    {
        var player = new BoundPlayer();
        var lua = With(player);
        Set(lua, "s", lua.Engine.Binding<StrangerBinding>().ToLua(player));
        Assert.Equal("ann\tnil\t10\n", lua.Run("print(s.name, s.health, p.health)"));
    }

    [Fact]
    public void Null_is_nil_and_a_derived_object_is_what_its_binding_says()
    {
        var lua = new Lua();
        var binding = lua.Engine.Binding<BoundPlayerBinding>();
        Assert.True(binding.ToLua(null).IsNil);
        Set(lua, "p", binding.ToLua(new BoundMage()));
        Assert.Equal("10\tann\n", lua.Run("print(p.health, p:name_of(p))"));
    }

    [Fact]
    public void An_exception_in_an_accessor_is_its_error()
    {
        var failure = new TimeoutException("late");
        var lua = With(new BoundPlayer { Failure = failure });
        lua.Run("ok, read = pcall(function() return p.failure end) ok2, written = pcall(function() p.failure = 1 end)");
        foreach (var name in new[] { "read", "written" })
        {
            Assert.True(lua.Engine.Globals[lua.Engine.CreateString(name)].TryGetUserdata(out var error));
            Assert.Same(failure, error.Value);
        }

        Assert.Equal("false\tfalse\n", lua.Run("print(ok, ok2)"));
    }

    [Fact]
    public void An_accessor_can_call_Lua_but_not_yield()
    {
        var lua = With(new BoundPlayer());
        Assert.Equal("42\n", lua.Run("p.callback = function() return 42 end print(p.callback)"));
        Assert.Equal("false\tinner\n", lua.Run("p.callback = function() error('inner', 0) end print(pcall(function() return p.callback end))"));
        Assert.Equal(
            "false\tattempt to yield across a .NET call boundary\n",
            lua.Run("p.callback = coroutine.yield print(coroutine.resume(coroutine.create(function() return p.callback end)))"));
    }

    [Fact]
    public void An_accessor_that_calls_itself_ends_in_an_error()
    {
        var error = Assert.Throws<LuaException>(() => With(new BoundPlayer()).Run("p.callback = function() return p.callback end return p.callback"));
        Assert.Contains("stack overflow", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bound_type_converts_in_typed_calls()
    {
        var lua = new Lua();
        lua.Engine.Binding<BoundPlayerBinding>();
        var player = new BoundPlayer();
        Assert.Equal(10, lua.Engine.Invoke<BoundPlayer, double>(lua.Compile("return (...).health"), player));
        Assert.Same(player, lua.Engine.Invoke<BoundPlayer, BoundPlayer>(lua.Compile("return ..."), player));
        var error = Assert.Throws<LuaException>(() => lua.Engine.Invoke<BoundPlayer>(lua.Compile("return 1")));
        Assert.Contains("where a Player was expected", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_binding_belongs_to_one_engine()
    {
        LuaEngine first = new(), second = new();
        Assert.Same(first.Binding<BoundPlayerBinding>(), first.Binding<BoundPlayerBinding>());
        Assert.NotSame(first.Binding<BoundPlayerBinding>(), second.Binding<BoundPlayerBinding>());
        Assert.Same(second, second.Binding<BoundPlayerBinding>().Engine);
    }

    [Fact]
    public void Userdata_without_a_metatable_is_opaque()
    {
        var lua = new Lua();
        var value = new object();
        Set(lua, "u", lua.Engine.CreateUserdata(value));
        Assert.Equal("userdata\tnil\n", lua.Run("print(type(u), getmetatable(u))"));
        var error = Assert.Throws<LuaException>(() => lua.Run("return u.x"));
        Assert.Equal("test:1: attempt to index global 'u' (a userdata value)", error.Message);
    }

    [Theory]
    [InlineData("read and assign", "return function() for i = 1, 100 do p.health = p.health + 1 end end")]
    [InlineData("call", "return function() for i = 1, 100 do p:heal(1) end end")]
    [InlineData("read a short string", "return function() for i = 1, 100 do local n = p.name end end")]
    [InlineData("pass a held object", "return function() for i = 1, 100 do local n = again() end end")]
    public void Members_allocate_nothing_when_warm(string name, string source)
    {
        _ = name;
        var player = new BoundPlayer();
        var lua = With(player);
        var binding = lua.Engine.Binding<BoundPlayerBinding>();
        Set(lua, "again", lua.Engine.CreateFunction("again", (ref c) => c.Return(binding.ToLua(player))));
        lua.AssertWarmLoopAllocatesNothing(source);
    }

    [Fact]
    public void Keeping_objects_without_end_is_refused()
    {
        var lua = MemoryAttacks.Lua();
        DefineSpawn(lua);
        Assert.EndsWith(MemoryAttacks.Refused, MemoryAttacks.Error(lua, "hold = {} for i = 1, 1e9 do hold[i] = spawn() end"), StringComparison.Ordinal);
        Assert.InRange(lua.Engine.MeasureMemory(), 0, MemoryAttacks.Budget * 9 / 8);
        MemoryAttacks.AssertUsable(lua);
    }

    [Fact]
    public void Dropped_objects_dont_add_up()
    {
        var lua = MemoryAttacks.Lua(budget: 2 << 20);
        DefineSpawn(lua);
        lua.Run("for i = 1, 3e5 do spawn() end");
        Assert.InRange(lua.Engine.MeasureMemory(), 0, 2 << 20);
        MemoryAttacks.AssertUsable(lua);
    }

    private static void DefineSpawn(Lua lua)
    {
        var binding = lua.Engine.Binding<BoundPlayerBinding>();
        Set(lua, "spawn", lua.Engine.CreateFunction("spawn", (ref c) => c.Return(binding.ToLua(new BoundPlayer()))));
    }
}

/// <summary>What outlives a collection, so alone in the process.</summary>
[Collection(nameof(ProcessCollections))]
public sealed class BoundObjectLifetimeTests
{
    [Fact]
    public void A_dropped_object_goes_and_a_kept_one_gets_a_new_userdata()
    {
        var lua = new Lua();
        var kept = new BoundPlayer();
        var (player, userdata) = PassAndDrop(lua, kept);
        GC.Collect();
        Assert.False(player.IsAlive);
        Assert.False(userdata.IsAlive);
        Assert.True(lua.Engine.Binding<BoundPlayerBinding>().ToLua(kept).TryGetUserdata(out var again));
        Assert.Same(kept, again.Value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Player, WeakReference Userdata) PassAndDrop(Lua lua, BoundPlayer kept)
    {
        var binding = lua.Engine.Binding<BoundPlayerBinding>();
        var player = new BoundPlayer();
        binding.ToLua(player);
        return (new WeakReference(player), new WeakReference(binding.ToLua(kept).AsObject()));
    }

    [Fact]
    public void A_dropped_engine_with_bound_objects_goes_in_one_collection()
    {
        var kept = new BoundPlayer();
        var engine = BindAndDrop(kept);
        GC.Collect();
        Assert.False(engine.IsAlive);
        GC.KeepAlive(kept);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BindAndDrop(BoundPlayer kept)
    {
        var lua = new Lua();
        var binding = lua.Engine.Binding<BoundPlayerBinding>();
        lua.Engine.Globals[lua.Engine.CreateString("p")] = binding.ToLua(kept);
        lua.Run("p.health = 1");
        return new WeakReference(lua.Engine, trackResurrection: true);
    }
}
