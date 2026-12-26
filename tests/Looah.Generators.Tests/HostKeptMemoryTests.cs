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

    [Theory]
    [InlineData("local t = {} return function() for i = 1, 1000 do h.leader = t h:drop(t) end end")]
    [InlineData("local n = h:make() return function() for i = 1, 1000 do h.next = n h:meet(n) end end")]
    [InlineData("local f = function() end return function() for i = 1, 1000 do h.callback = f h.any = 'short' h.any = f end end")]
    public void Passing_what_is_known_allocates_nothing(string source) => _lua.AssertWarmLoopAllocatesNothing(source);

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
    public double[]Numbers { get; set; } = [];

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

[LuaTable]
public partial class KeeperTree
{
    public KeeperTree? Child { get; set; }
}
