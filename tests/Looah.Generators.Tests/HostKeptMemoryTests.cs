using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>What a script has the host keep counts against its memory limit, and what the host drops doesn't (script-containment; D-090).</summary>
public sealed class HostKeptMemoryTests
{
    private const string Refused = "not enough memory";

    private readonly Lua _lua = new(new LuaEngineOptions { MaxMemory = 8 << 20 });

    public HostKeptMemoryTests() => _lua.Engine.Globals[_lua.Engine.CreateString("h")] = _lua.Engine.Binding<Keeper.LuaBinding>().ToLua(new Keeper());

    // The loops would hold at least 100 MB. Each table is held by nothing of Lua's when the next large string is made.
    [Theory]
    [InlineData("for i = 1, 1e5 do local pad = ('x'):rep(1000) .. i h.leader = { prev = h.leader, pad = pad } end")]
    [InlineData("for i = 1, 1e5 do local pad = ('x'):rep(1000) .. i h.any = { prev = h.any, pad = pad } end")]
    [InlineData("for i = 1, 1e5 do local pad, f = ('x'):rep(1000) .. i, h.callback h.callback = function() return pad, f end end")]
    [InlineData("for i = 1, 1e5 do local pad = ('x'):rep(1000) .. i h.unit = { prev = h.unit, pad = pad } end")]
    [InlineData("for i = 1, 1e5 do local pad = ('x'):rep(1000) .. i h.options = { extra = { prev = h.options.extra, pad = pad } } end")]
    [InlineData("for i = 1, 1e5 do local pad = ('x'):rep(1000) .. i h.tables = { { prev = h.tables[1], pad = pad } } end")]
    [InlineData("for i = 1, 1e5 do h:keep({ pad = ('x'):rep(1000) .. i }) end")]
    [InlineData("for i = 1, 1e5 do h:keep_any(('x'):rep(1000) .. i) end")]
    public void Lua_values_the_host_holds_count(string source) => AssertRefused(source);

    [Theory]
    [InlineData("local s = ('x'):rep(1e6) for i = 1, 100 do h:keep_text(s) end")]
    [InlineData("local s, t = ('x'):rep(1e6), {} for i = 1, 100 do t[i] = h:make() t[i].text = s end")]
    [InlineData("local n, t = {}, {} for i = 1, 1e4 do n[i] = i end for i = 1, 2000 do t[i] = h:make() t[i].numbers = n end")]
    [InlineData("local n, t = {}, {} for i = 1, 1e4 do n[i] = i end for i = 1, 2000 do t[i] = h:make() t[i].list = n end")]
    [InlineData("local n, t = {}, {} for i = 1, 1e4 do n['k' .. i] = i end for i = 1, 200 do t[i] = h:make() t[i].prices = n end")]
    [InlineData("local n, t = {}, {} for i = 1, 1e4 do n[i] = i end for i = 1, 2000 do t[i] = h:make() t[i].options = { numbers = n } end")]
    [InlineData("local c, t = {}, {} for i = 1, 150 do c = { child = c } end for i = 1, 1e4 do t[i] = h:make() t[i].tree = c end")]
    [InlineData("local c, t = {}, {} for i = 1, 150 do c = { child = c } end for i = 1, 1e4 do t[i] = h:make() t[i].options = { tree = c } end")]
    public void What_a_conversion_makes_counts(string source) => AssertRefused(source);

    [Fact]
    public void Bound_objects_only_the_host_holds_count() => AssertRefused("for i = 1, 1e6 do local n = h:make() n.next = h.next h.next = n end");

    [Theory]
    [InlineData("for i = 1, 1e5 do h.leader = { pad = ('x'):rep(1000) .. i } end")]
    [InlineData("for i = 1, 1e5 do h:drop({ pad = ('x'):rep(1000) .. i }) end")]
    [InlineData("local s = ('x'):rep(1e5) for i = 1, 2000 do h.text = s end")]
    [InlineData("local n = {} for i = 1, 1000 do n[i] = i end for i = 1, 2e4 do h.numbers = n end")]
    [InlineData("for i = 1, 1e6 do h.next = h:make() end")]
    public void What_the_host_drops_does_not(string source)
    {
        _lua.Run(source);
        Assert.InRange(_lua.Engine.MeasureMemory(), 1, 9 << 20);
    }

    [Fact]
    public void A_refusal_comes_before_the_host_has_the_value()
    {
        _lua.Run("h.text = 'before' s = ('x'):rep(3e6)");
        Assert.Equal("before", _lua.Run("print(h.text)").TrimEnd());
        AssertRefused("for i = 1, 10 do h:keep_text(s) end");
        AssertRefused("h.text = s h.text = s .. ''");
        Assert.Equal("before", _lua.Run("print(h.text)").TrimEnd());
    }

    // Its keys live, and it is reached only once all else has been measured. One call a value, so that no dead slot holds it.
    [Theory]
    [InlineData("h.leader = weak")]
    [InlineData("h.views:insert(weak)")]
    public void Values_of_weak_keys_in_a_table_the_host_holds_count(string give) => AssertRefused($$"""
        keys = {} for i = 1, 100 do keys[i] = {} end
        local function start() local weak = setmetatable({}, { __mode = 'k' }) {{give}} end
        local function wipe() local a, b, c, d, e, f, g, h, i, j, k, l end
        local function put(i) local s, weak = ('x'):rep(1e6) .. i, h.leader or h.views[1] weak[keys[i]] = s end
        start() wipe()
        for i = 1, 100 do put(i) wipe() end
        """);

    [Fact]
    public void What_a_hand_written_function_converts_counts()
    {
        List<object> kept = [];
        _lua.Engine.RegisterMarshaler<KeeperTexts, KeeperTexts.LuaShape>();
        Define("keep", (ref c) =>
        {
            kept.Add(c.Argument<KeeperTexts>(0));
            return 0;
        });
        Define("poll", (ref c) =>
        {
            kept.Add(c.Engine.Invoke<string>(c[0]));
            return 0;
        });
        AssertRefused("local s = ('x'):rep(100) for i = 1, 1e5 do keep({ a = s, b = s, c = s, d = s }) end");
        kept.Clear();
        AssertRefused("local s = ('x'):rep(1e6) for i = 1, 60 do poll(function() return s end) end");
    }

    [Theory]
    [InlineData(6500)]
    [InlineData(7300)]
    public void Garbage_is_collected_when_little_room_is_left(int held)
    {
        _lua.Run($"keep = {{}} for i = 1, {held} do keep[i] = ('x'):rep(1000) .. i end");
        Assert.InRange(_lua.Engine.MeasureMemory(), held * 1000L, 8 << 20);
        _lua.Run("for i = 1, 1e5 do h:drop({ pad = ('x'):rep(1000) .. i }) end");
        for (var i = 0; i < 50; i++)
        {
            _lua.Run("local t = { 1, 2, 3 }");
        }
    }

    // Strings from 85,000 bytes go only with a full collection, which quick ones must not use up.
    [Fact]
    public void Large_garbage_is_collected_after_small()
    {
        _lua.Run("s = ('x'):rep(2.4e5) big = ('y'):rep(1.4e6)");
        for (var small = 0; small < 4000; small += 100)
        {
            _lua.Run($"for i = 1, 9 do h.text = s end for i = 1, {small} do h:drop({{ pad = ('x'):rep(1000) .. i }}) end h.text = big");
        }
    }

    [Fact]
    public void Scripts_go_on_once_the_host_has_let_go()
    {
        var keeper = new Keeper();
        _lua.Engine.Globals[_lua.Engine.CreateString("h")] = _lua.Engine.Binding<Keeper.LuaBinding>().ToLua(keeper);
        for (var round = 0; round < 5; round++)
        {
            AssertRefused("for i = 1, 1e5 do h:keep({ pad = ('x'):rep(1000) .. i }) end");
            keeper.Clear();
            _lua.Run("local t = {} for i = 1, 1000 do t[i] = { i } end");
        }
    }

    [Theory]
    [InlineData("local t = {} return function() for i = 1, 1000 do h.leader = t h:drop(t) end end")]
    [InlineData("local n = h:make() return function() for i = 1, 1000 do h.next = n h:meet(n) end end")]
    [InlineData("local f = function() end return function() for i = 1, 1000 do h.callback = f h.any = 'short' h.any = f end end")]
    public void Passing_what_is_known_allocates_nothing(string source) => _lua.AssertWarmLoopAllocatesNothing(source);

    private void Define(string name, LuaHostFunction body) =>
        _lua.Engine.Globals[_lua.Engine.CreateString(name)] = new LuaValue(_lua.Engine.CreateFunction(name, body));

    private void AssertRefused(string source) => Assert.EndsWith(Refused, Assert.Throws<LuaException>(() => _lua.Run(source)).Message, StringComparison.Ordinal);
}

/// <summary>An object that keeps what scripts give it.</summary>
[LuaObject]
public partial class Keeper
{
    private readonly List<object?> _kept = [];

    [LuaMember]
    public LuaTable? Leader { get; set; }

    [LuaMember]
    public LuaValue Any { get; set; }

    [LuaMember]
    public LuaFunction? Callback { get; set; }

    [LuaMember]
    public UnitView? Unit { get; set; }

    [LuaMember]
    public KeeperOptions Options { get; set; }

    [LuaMember]
    public string Text { get; set; } = "";

#pragma warning disable LUA009 // copies, for the tests of them
    [LuaMember]
    public LuaTable[] Tables { get; set; } = [];

    [LuaMember]
    public double[] Numbers { get; set; } = [];

    [LuaMember]
    public List<int> List { get; set; } = [];

    [LuaMember]
    public Dictionary<string, int> Prices { get; set; } = [];
#pragma warning restore LUA009

    [LuaMember]
    public KeeperTree? Tree { get; set; }

    [LuaMember]
    public Keeper? Next { get; set; }

    [LuaMember]
    public IList<LuaTable> Views { get; } = new List<LuaTable>();

    public void Clear() => _kept.Clear();

    [LuaMember]
    public Keeper Make() => new();

    [LuaMember]
    public void Keep(LuaTable table) => _kept.Add(table);

    [LuaMember]
    public void KeepAny(LuaValue value) => _kept.Add(value);

    [LuaMember]
    public void KeepText(string text) => _kept.Add(text);

    [LuaMember]
    public void Drop(LuaTable table) => _ = table;

    [LuaMember]
    public void Meet(Keeper other) => _ = other;
}

/// <summary>A struct, of which no reference can tell whether the host still has it: what is in it counts.</summary>
[LuaTable]
public partial struct KeeperOptions
{
    public LuaTable? Extra { get; set; }

    public double[]? Numbers { get; set; }

    public KeeperTree? Tree { get; set; }
}

/// <summary>A class whose members are each too small to count by themselves.</summary>
[LuaTable]
public partial class KeeperTexts
{
    public string A { get; set; } = "";

    public string B { get; set; } = "";

    public string C { get; set; } = "";

    public string D { get; set; } = "";
}

[LuaTable]
public partial class KeeperTree
{
    public KeeperTree? Child { get; set; }
}
