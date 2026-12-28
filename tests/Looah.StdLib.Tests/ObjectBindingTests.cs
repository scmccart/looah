using System.Runtime.CompilerServices;
using Looah.Interop;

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

    protected override void SetProperty(BoundPlayer self, int id, LuaAssignment value)
    {
        switch (id)
        {
            case 0:
                self.Health = value.Convert<double>();
                break;
            case 2:
                self.Password = value.Convert<string>();
                break;
            case 3:
                self.Callback = value.Value;
                break;
            case 4:
                throw self.Failure!;
            case 5:
                value.Convert<BoundPlayer>();
                break;
            default:
                base.SetProperty(self, id, value);
                break;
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

/// <summary>A derived class that says which binding shows all of it, as the generator is to write one.</summary>
internal sealed class BoundWitch : BoundPlayer, ILuaObject
{
    public double Mana { get; set; } = 7;

    public LuaObjectBinding GetLuaBinding(LuaEngine engine) => engine.Binding<WitchBinding>();
}

internal sealed class WitchBinding : LuaObjectBinding<BoundWitch>, ILuaBinding<WitchBinding>
{
    private WitchBinding(LuaEngine engine)
        : base(engine, "Witch", extends: engine.Binding<BoundPlayerBinding>())
    {
        DefineProperty("mana", 0, canWrite: true);
        DefineProperty("spell", 1);
        DefineMethod("cast", (ref c) =>
        {
            Self(ref c).Mana--;
            return 0;
        });
        DefineMetamethod("__len", static (ref c) => c.Return(99));
    }

    public static WitchBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(BoundWitch self, int id) => id == 0 ? self.Mana : Engine.CreateString("hex");

    protected override void SetProperty(BoundWitch self, int id, LuaAssignment value) => self.Mana = value.Convert<double>();
}

/// <summary>A list, as a collection's binding is to be written.</summary>
internal sealed class ItemsBinding : LuaObjectBinding<List<double>>, ILuaBinding<ItemsBinding>
{
    private ItemsBinding(LuaEngine engine)
        : base(engine, "Items") => DefineProperty("count", 0);

    public static ItemsBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(List<double> self, int id) => self.Count;

    protected override LuaValue GetItem(List<double> self, LuaValue key) =>
        LuaConvert<int>.TryFromLua(Engine, key, out var i) && i >= 1 && i <= self.Count ? self[i - 1] : LuaValue.Nil;

    protected override void SetItem(List<double> self, LuaValue key, LuaAssignment value)
    {
        if (LuaConvert<int>.TryFromLua(Engine, key, out var i) && i >= 1 && i <= self.Count)
        {
            self[i - 1] = value.Convert<double>();
        }
        else
        {
            base.SetItem(self, key, value);
        }
    }
}

/// <summary>How .NET objects look to scripts (object-bindings, D-085).</summary>
public sealed class ObjectBindingTests
{
    private static Lua With(BoundPlayer player)
    {
        var lua = new Lua();
        lua.Engine.RegisterBinding<BoundPlayer, BoundPlayerBinding>();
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
    [InlineData("p[3] = 1", "Player has no member [3]")]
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

    // Otherwise a view that hides members would be no protection from a script that also has a full one.
    [Fact]
    public void A_binding_refuses_the_objects_of_another()
    {
        var hidden = new BoundPlayer();
        var lua = With(new BoundPlayer());
        lua.Engine.Open(LuaLibraries.Debug);
        Set(lua, "s", lua.Engine.Binding<StrangerBinding>().ToLua(hidden));
        Set(lua, "opaque", lua.Engine.CreateUserdata(hidden));
        Assert.Equal(
            "false\tbad argument #1 to '?' (Player expected, got userdata)\nfalse\tPlayer expected, got userdata\nfalse\tPlayer expected, got userdata\n",
            lua.Run("""
                local mt = debug.getmetatable(p)
                print(pcall(p.heal, s, 1))
                print(pcall(mt.__index, s, 'health'))
                print(pcall(mt.__newindex, s, 'health', 1))
                """));
        Assert.Equal(10, hidden.Health);

        // Nor as an argument, or in a conversion, which a property could give back with the full view.
        Assert.Equal(
            """
            false	bad argument #1 to '?' (Player expected, got userdata)
            false	bad argument #2 to '?' (Player expected, got userdata)
            false	test:3: 'friend' of Player can't be a userdata: a Player was expected

            """.ReplaceLineEndings("\n"),
            lua.Run("""
                print(pcall(p.heal, opaque, 1))
                print(pcall(p.name_of, p, s))
                print(pcall(function() p.friend = s end))
                """));
    }

    [Fact]
    public void A_binding_can_extend_another()
    {
        var witch = new BoundWitch();
        var lua = With(new BoundPlayer());
        Set(lua, "w", lua.Engine.Binding<WitchBinding>().ToLua(witch));
        Assert.Equal(
            """
            10	7	ann
            13	6
            Player ann	99	Witch
            hex	false	test:4: 'spell' of Witch can't be assigned to
            nil	false	test:5: Witch has no member 'nothing'
            ann	ann

            """.ReplaceLineEndings("\n"),
            lua.Run("""
                print(w.health, w.mana, w.name)
                w:heal(3) w:cast() print(w.health, w.mana)
                print(tostring(w), #w, getmetatable(w))
                print(w.spell, pcall(function() w.spell = 'x' end))
                print(w.nothing, pcall(function() w.nothing = 1 end))
                p.friend = w print(p:name_of(w), w:name_of(w))
                """));
        Assert.Equal(
            "false\tbad argument #1 to '?' (Witch expected, got userdata)\n",
            lua.Run("print(pcall(w.cast, p))"));
    }

    [Fact]
    public void An_object_is_one_value_however_the_host_declares_it()
    {
        var witch = new BoundWitch();
        var lua = With(new BoundPlayer());
        Set(lua, "w", lua.Engine.Binding<WitchBinding>().ToLua(witch));
        Set(lua, "as_player", lua.Engine.Binding<BoundPlayerBinding>().ToLua(witch));
        Set(lua, "converted", LuaConvert<BoundPlayer>.ToLua(lua.Engine, witch));
        Set(lua, "s", lua.Engine.Binding<StrangerBinding>().ToLua(witch));

        // But a binding that hides members, which its own doesn't extend, still hides them.
        Assert.Equal("true\ttrue\tnil\n", lua.Run("print(rawequal(w, as_player), rawequal(w, converted), s.mana)"));
    }

    [Fact]
    public void A_binding_extends_only_a_base_class_in_its_engine()
    {
        LuaEngine first = new(), second = new();
        Assert.Throws<ArgumentException>(() => new View<BoundMage>(first, second.Binding<BoundPlayerBinding>()));
        Assert.Throws<ArgumentException>(() => new View<BoundMage>(first, first.Binding<ItemsBinding>()));
        Assert.Same(first.Binding<BoundPlayerBinding>(), new View<BoundMage>(first, first.Binding<BoundPlayerBinding>()).Extends);
    }

    /// <summary>A binding with what a test needs of it.</summary>
    private sealed class View<T> : LuaObjectBinding<T>
        where T : class
    {
        public View(LuaEngine engine, LuaObjectBinding? extends, string? member = null, bool identity = true)
            : base(engine, "View", identity, extends)
        {
            if (member is not null)
            {
                DefineProperty(member, 0);
            }
        }

        protected override LuaValue GetProperty(T self, int id) => 42;
    }

    // A script could pass the object through the base's binding and use the member it has there.
    [Fact]
    public void A_binding_cant_redefine_what_it_inherits()
    {
        var engine = new LuaEngine();
        var player = engine.Binding<BoundPlayerBinding>();
        var error = Assert.Throws<ArgumentException>(() => new View<BoundMage>(engine, player, "password"));
        Assert.StartsWith("View already has a member 'password', from Player, which it extends.", error.Message, StringComparison.Ordinal);
        var between = new View<BoundMage>(engine, player, "extra");
        Assert.Throws<ArgumentException>(() => new View<BoundMage>(engine, between, "heal"));
        Assert.Throws<ArgumentException>(() => new View<BoundMage>(engine, between, "extra"));
    }

    // Else 'p.friend = view' and then 'p.friend' would give a script the object under its own binding.
    [Fact]
    public void A_view_that_extends_a_binding_refuses_an_object_whose_own_extends_it_too()
    {
        var lua = With(new BoundPlayer());
        var player = lua.Engine.Binding<BoundPlayerBinding>();
        var error = Assert.Throws<InvalidOperationException>(() => new View<BoundWitch>(lua.Engine, player).ToLua(new BoundWitch()));
        Assert.StartsWith("View can't show an object whose own binding is Witch", error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => new View<BoundPlayer>(lua.Engine, new View<BoundPlayer>(lua.Engine, player)).ToLua(new BoundWitch()));

        // One that extends nothing hides what it does for good, and one that adds to the object's own binding hides nothing.
        Set(lua, "v", new View<BoundWitch>(lua.Engine, null, "n").ToLua(new BoundWitch()));
        Set(lua, "more", new View<BoundWitch>(lua.Engine, lua.Engine.Binding<WitchBinding>(), "n").ToLua(new BoundWitch()));
        Assert.Equal(
            "42\tnil\tfalse\n42\t7\t10\n",
            lua.Run("print(v.n, v.mana, (pcall(p.name_of, p, v))) print(more.n, more.mana, more.health)"));
    }

    [Fact]
    public void Equality_is_inherited_with_the_other_operators()
    {
        var lua = new Lua();
        var mage = new BoundMage();
        var based = new View<BoundPlayer>(lua.Engine, null, identity: false);
        Set(lua, "a", based.ToLua(mage));
        Set(lua, "b", new View<BoundMage>(lua.Engine, based, identity: false).ToLua(mage));
        Set(lua, "c", based.ToLua(new BoundMage()));
        Assert.Equal("true\tfalse\tfalse\n", lua.Run("print(a == b, rawequal(a, b), c == b)"));
    }

    [Fact]
    public void A_binding_that_needs_itself_to_be_made_is_misuse()
    {
        var lua = new Lua();
        Assert.Contains("is needed to make itself", Assert.Throws<InvalidOperationException>(lua.Engine.Binding<SelfishBinding>).Message, StringComparison.Ordinal);

        // A script can be the first to need one: it gets an error, and the process goes on.
        Set(lua, "get", lua.Engine.CreateFunction("get", static (ref c) => c.Return(c.Engine.Binding<SelfishBinding>().ToLua([]))));
        Assert.Equal("false\tuserdata\n", lua.Run("local ok, e = pcall(get) print(ok, type(e))"));
    }

    private sealed class SelfishBinding : LuaObjectBinding<object[]>, ILuaBinding<SelfishBinding>
    {
        private SelfishBinding(LuaEngine engine)
            : base(engine, "Selfish") => engine.Binding<SelfishBinding>();

        public static SelfishBinding Create(LuaEngine engine) => new(engine);
    }

    // The class side of a binding written by hand (D-092). The static property has no accessor of its own for id 1.
    private sealed class QueueBinding : LuaObjectBinding<Queue<double>>, ILuaBinding<QueueBinding>
    {
        private double _limit = 3;

        private QueueBinding(LuaEngine engine)
            : base(engine, "Queue")
        {
            DefineProperty("limit", id: 0);
            DefineStaticProperty("limit", id: 0, canWrite: true);
            DefineStaticProperty("broken", id: 1, canWrite: true);
            DefineStaticProperty("secret", id: 2, canRead: false, canWrite: true);
            DefineStaticMethod("new", New);
        }

        public static QueueBinding Create(LuaEngine engine) => new(engine);

        public void DefineAgain() => DefineStaticMethod("new", New);

        protected override LuaValue GetProperty(Queue<double> self, int id) => self.Count;

        protected override LuaValue GetStaticProperty(int id) => id == 0 ? _limit : base.GetStaticProperty(id);

        protected override void SetStaticProperty(int id, LuaAssignment value)
        {
            if (id == 1)
            {
                base.SetStaticProperty(id, value);
            }

            _limit = value.Convert<double>();
        }

        private int New(ref LuaCallContext c) => c.Return(ToLua(new Queue<double>([c.CheckNumber(0)])));
    }

    [Fact]
    public void A_class_object_has_the_static_members_a_binding_defines()
    {
        var lua = new Lua();
        var binding = lua.Engine.Binding<QueueBinding>();
        Set(lua, "Queue", binding.ClassObject);
        Assert.Equal("3\t1\tnil\n", lua.Run("print(Queue.limit, Queue.new(5).limit, Queue.other)"));
        Assert.Equal("7\n", lua.Run("Queue.limit = 7 print(Queue.limit)"));
        Assert.Equal("test:1: 'limit' of class Queue can't be a string: a number was expected", Assert.Throws<LuaException>(() => lua.Run("Queue.limit = 'x'")).Message);
        Assert.Equal("test:1: 'secret' of class Queue can't be read", Assert.Throws<LuaException>(() => lua.Run("print(Queue.secret)")).Message);
        Assert.Contains("doesn't override its accessor", Assert.Throws<LuaException>(() => lua.Run("print(Queue.broken)")).InnerException?.Message, StringComparison.Ordinal);
        Assert.Contains("already has a member 'new'", Assert.Throws<ArgumentException>(binding.DefineAgain).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_class_object_isnt_an_object_of_its_class_and_cant_be_forged()
    {
        var lua = With(new BoundPlayer());
        lua.Engine.Open(LuaLibraries.Debug);
        var binding = lua.Engine.Binding<QueueBinding>();
        Set(lua, "Queue", binding.ClassObject);
        Set(lua, "is_type", lua.Engine.CreateFunction("is_type", (ref c) => c.Return(binding.IsTypeArgument(ref c, 0))));
        Assert.False(binding.TryFromLua(binding.ClassObject, out _));
        Assert.Equal("true\ttrue\tfalse\tfalse\tfalse\tfalse\n", lua.Run("print(is_type(Queue), is_type('Queue'), is_type(Queue.new(1)), is_type(p), is_type(nil), is_type('Player'))"));

        // Another object under the class object's metatable, which only the debug library can set.
        Assert.Equal(
            "false\ttest:1: class Queue expected, got userdata\tfalse\n",
            lua.Run("local x = newproxy() debug.setmetatable(x, debug.getmetatable(Queue)) local ok, e = pcall(function() return x.limit end) print(ok, e, is_type(x))"));
    }

    [Fact]
    public void An_object_of_the_wrong_type_under_the_metatable_is_refused()
    {
        var lua = With(new BoundPlayer());
        lua.Engine.Open(LuaLibraries.Debug);
        Assert.Equal(
            "false\ttest:1: Player expected, got userdata\n10\n",
            lua.Run("local x = newproxy() debug.setmetatable(x, debug.getmetatable(p)) print(pcall(function() return x.health end)) print(p.health)"));
    }

    [Fact]
    public void Items_are_read_and_assigned_by_any_key()
    {
        var lua = new Lua();
        var items = new List<double> { 1, 2 };
        Set(lua, "v", lua.Engine.Binding<ItemsBinding>().ToLua(items));
        Assert.Equal("2\t1\tnil\t5\n", lua.Run("v[1] = 5 print(v.count, 1, v[3], v[1])"));
        Assert.Equal([5, 2], items);
        Assert.Equal("test:1: [1] of Items can't be a string: a number was expected", Assert.Throws<LuaException>(() => lua.Run("v[1] = 'x'")).Message);
        Assert.Equal("test:1: Items has no member 'x'", Assert.Throws<LuaException>(() => lua.Run("v.x = 1")).Message);
        Assert.Equal("test:1: 'count' of Items can't be assigned to", Assert.Throws<LuaException>(() => lua.Run("v.count = 1")).Message);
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
        lua.Engine.RegisterBinding<BoundPlayer, BoundPlayerBinding>();   // and no binding made yet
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
    [InlineData("use inherited members", "return function() for i = 1, 100 do w.health = w.health + 1 w:heal(1) end end")]
    [InlineData("pass a held object as its base", "return function() for i = 1, 100 do local n = witch() end end")]
    public void Members_allocate_nothing_when_warm(string name, string source)
    {
        _ = name;
        var player = new BoundPlayer();
        var lua = With(player);
        var binding = lua.Engine.Binding<BoundPlayerBinding>();
        Set(lua, "again", lua.Engine.CreateFunction("again", (ref c) => c.Return(binding.ToLua(player))));
        var witch = new BoundWitch();
        Set(lua, "w", binding.ToLua(witch));
        Set(lua, "witch", lua.Engine.CreateFunction("witch", (ref c) => c.Return(binding.ToLua(witch))));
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
