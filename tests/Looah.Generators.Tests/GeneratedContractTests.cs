using Looah.Interop;
using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts' tables as the interfaces of ContractSamples.cs (generated-contracts, D-095).</summary>
public sealed class GeneratedContractTests
{
    private const string Class = """
        Plugin = {} Plugin.__index = Plugin
        function Plugin.new(name) return setmetatable({ name = name, speed = 1 }, Plugin) end
        function Plugin:on_load() print('loaded', self.name) end
        function Plugin:score(hp, target) return hp * self.speed + (target and #target or 0) end
        function Plugin:choose(among) return among[#among] end
        function Plugin:say(x) return type(x) .. ' ' .. x end

        """;

    private readonly Lua _lua = new();
    private readonly PluginHost _host = new();

    public GeneratedContractTests() => _lua.Set("host", _lua.Engine.Binding<PluginHost.LuaBinding>().ToLua(_host));

    private IPlugin Plugin(string code)
    {
        _lua.Run($"{Class} p = Plugin.new('orc') {code} host:add(p)");
        return _host.Plugins[^1];
    }

    [Fact]
    public void Methods_call_the_functions_of_a_class()
    {
        var plugin = Plugin("");
        plugin.OnLoad();
        Assert.Equal("loaded\torc\n", _lua.Output);
        Assert.Equal(5, plugin.Score(5));
        Assert.Equal(8, plugin.Score(5, "you"));
        Beacon first = new(), last = new();
        Assert.Same(last, plugin.Choose([first, last]));
        Assert.Null(plugin.Choose([]));
        Assert.Equal("number 1", plugin.Say(1));
        Assert.Equal("string 1", plugin.Say("1"));
    }

    [Fact]
    public void Properties_are_the_tables_entries()
    {
        var plugin = Plugin("");
        Assert.Equal("orc", plugin.Name);
        plugin.Speed *= 3;
        Assert.Null(plugin.Level);
        plugin.Level = 4;
        _lua.AssertGives("3\t4", "p.speed, p.level");
        plugin.Level = null;
        _lua.AssertGives("nil", "p.level");
    }

    [Fact]
    public void A_derived_class_inherits()
    {
        var plugin = Plugin("Boss = setmetatable({}, { __index = Plugin }) Boss.__index = Boss function Boss:score() return -1 end setmetatable(p, Boss)");
        Assert.Equal(-1, plugin.Score(5));
        plugin.OnLoad();
        Assert.Equal("loaded\torc\n", _lua.Output);
    }

    [Fact]
    public void Bodies_run_for_what_the_table_lacks()
    {
        var plugin = Plugin("");
        Assert.Equal("the orc", plugin.Title);
        Assert.Equal(5, plugin.Rank);
        plugin.OnTick(2);
        Assert.Equal(5, plugin.Speed);

        // What a body uses is the table's, once it has it.
        _lua.Run("p.factor = 10");
        plugin.OnTick(1);
        Assert.Equal(15, plugin.Speed);
        plugin.Dispose();
        Assert.Equal(0, plugin.Speed);
        _lua.Run("function p:on_tick(delta) self.last = delta end p.title = 'x' p.rank = 1 function p:dispose() print('gone') end");
        plugin.OnTick(7);
        plugin.Dispose();
        Assert.Equal("gone\n", _lua.Output);
        Assert.Equal(("x", 1, 0), (plugin.Title, plugin.Rank, plugin.Speed));
        _lua.AssertGives("7", "p.last");
    }

    [Fact]
    public void An_optional_property_is_assigned_to_the_table()
    {
        var plugin = Plugin("");
        plugin.Factor = 6;
        Assert.Equal(6, plugin.Factor);
        _lua.AssertGives("6", "p.factor");
    }

    [Fact]
    public void An_ignored_member_is_its_body()
    {
        var plugin = Plugin("function p:raise() print('no') end");
        object? sender = null;
        plugin.Raise((s, _) => sender = s);
        Assert.Equal(sender, plugin);
        Assert.Equal("", _lua.Output);
    }

    [Fact]
    public void This_in_a_body_is_the_contract_to_others()
    {
        var plugin = Plugin("");
        plugin.Join(_host);
        Assert.Equal(plugin, _host.Plugins[1]);
        Assert.Equal(_host.Plugins[1], plugin);
        _lua.AssertGives("true\ttrue\tfalse", "host:remove(p), host:remove(p), host:remove(p)");
    }

    [Fact]
    public void Contracts_are_tables_to_scripts()
    {
        Plugin("q = Plugin.new('elf') host:add_all({ q, p }) host.current = q");
        Assert.Equal(["elf", "orc", "orc"], _host.Plugins.Select(p => p.Name));
        _lua.AssertGives("true\ttrue\tnil", "host.current == q, host:find('orc') == p, host:find('x')");
        _host.Current = null;
        _lua.AssertGives("nil", "host.current");
        _host.Current = _host.Plugins[2];
        _lua.AssertGives("true", "host.current == p");
    }

    [Fact]
    public void Functions_can_go_without_self()
    {
        _lua.Engine.RegisterContract<IFormatter, IFormatterLua>();
        var formatter = _lua.Engine.Invoke<IFormatter>(_lua.Compile("return { fmt = string.upper, next = { fmt = string.reverse } }"));
        Assert.Equal("AB", formatter.Format("ab"));
        Assert.Equal("ba", formatter.Next!.Format("ab"));
        Assert.Null(formatter.Next.Next);
        Assert.Equal("", formatter[1]);
    }

    private INode Node(string code)
    {
        _lua.Engine.RegisterContract<INode, INodeLua>();
        return _lua.Engine.Invoke<INode>(_lua.Compile(code));
    }

    [Fact]
    public void Bodies_that_call_each_other_without_end_are_an_error()
    {
        var node = Node("local t = {} t.next = t return t");
        Assert.Contains("C stack overflow", Assert.Throws<LuaException>(() => node.Depth).Message, StringComparison.Ordinal);

        // What it had entered is left again.
        Assert.Equal(100, Node("local t for i = 1, 100 do t = { next = t } end return t").Depth);
        Assert.Contains("C stack overflow", Assert.Throws<LuaException>(() => node.Depth).Message, StringComparison.Ordinal);
        Assert.Equal(100, Node("local t for i = 1, 100 do t = { next = t } end return t").Depth);
    }

    [Fact]
    public void Bodies_count_toward_the_count_hook()
    {
        var node = Node("return {}");
        var hooks = 0;
        _lua.Set("many", _lua.Engine.CreateFunction("many", (ref LuaCallContext c) =>
        {
            for (var i = 0; i < 1000; i++)
            {
                Assert.Equal(1, node.Depth);
            }

            return 0;
        }));
        _lua.Engine.MainThread.SetHook(_lua.Engine.CreateFunction("hook", (ref _) => ++hooks * 0), LuaHookMask.Count, 100);
        _lua.Run("many() for i = 1, 1000 do end"); // the loop pays off what is owed
        Assert.InRange(hooks, 20, 22);
    }

    [Fact]
    public void Each_overload_has_its_own_body()
    {
        var node = Node("return {}");
        var number = 1;
        Assert.Equal("in", node.Pick(in number));
        Assert.Equal("value", node.Pick(number));
    }

    [Fact]
    public void A_bases_member_can_be_marked_where_it_gets_its_body()
    {
        var node = Node("disposed = false return { dispose = function() disposed = true end }");
        node.Dispose();
        _lua.AssertGives("false", "disposed");
        Assert.Equal("none", node.Label());
        Assert.Equal("orc", Node("return { tag = function() return 'orc' end, label = function() return 'elf' end }").Label());
    }

    [Theory]
    [InlineData("p.score = nil Plugin.score = nil", "'score' of IPlugin is nil where a function was expected")]
    [InlineData("function p:score() return 'x' end", "is a string where a number was expected")]
    [InlineData("function p:score() error('oops', 0) end", "oops")]
    public void Errors_are_the_callers(string code, string expected) =>
        Assert.Contains(expected, Assert.Throws<LuaException>(() => Plugin(code).Score(1)).Message, StringComparison.Ordinal);

    [Fact]
    public void A_property_of_another_type_is_the_callers_error() =>
        Assert.Contains("'IPlugin.speed' is a string: a number was expected", Assert.Throws<LuaException>(() => Plugin("p.speed = 'x'").Speed).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("host:add(1)", "bad argument #1 to 'add' (table expected, got number)")]
    [InlineData("host:add()", "bad argument #1 to 'add' (table expected, got no value)")]
    public void Only_a_table_is_a_contract(string code, string expected) => _lua.AssertFails(expected, code);

    [Fact]
    public void Another_engines_table_is_refused()
    {
        var plugin = Plugin("");
        var other = new Lua();
        Assert.Throws<InvalidOperationException>(() => LuaContractMarshaler<IPlugin, IPluginLua>.ToLua(other.Engine, plugin));
        Assert.Equal(5, new IPluginLua(_lua.Engine, ((IPluginLua)plugin).Table) is IPlugin same ? same.Score(5) : 0);
    }

    [Theory]
    [InlineData("for i = 1, 1e6 do host:add({}) end")]
    [InlineData("local t, all = {}, {} for i = 1, 1e5 do all[i] = t end host:add_all(all)")]
    public void What_the_host_keeps_counts(string code)
    {
        var lua = new Lua(new LuaEngineOptions { MaxMemory = 8 << 20 });
        lua.Set("host", lua.Engine.Binding<PluginHost.LuaBinding>().ToLua(_host));
        Assert.Matches("not enough memory|table too large", Assert.Throws<LuaException>(() => lua.Run(code)).Message);
    }

    [Fact]
    public void Warm_uses_allocate_nothing()
    {
        var plugin = Plugin("function p:on_load() end");
        Use(plugin);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Use(plugin);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Use(IPlugin plugin)
        {
            for (var i = 0; i < 1000; i++)
            {
                plugin.OnLoad();
                plugin.OnTick(1);
                plugin.Speed = plugin.Score(i) - plugin.Rank;
                plugin.Speed = 1;
            }
        }
    }
}
