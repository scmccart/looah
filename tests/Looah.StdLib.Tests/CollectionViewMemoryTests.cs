using System.Collections.ObjectModel;
using Looah.Interop;

namespace Looah.StdLib.Tests;

/// <summary>Ways a script could hold more than its budget through views, or be refused without cause (script-containment; D-088).</summary>
public sealed class CollectionViewMemoryTests
{
    private const string Refused = "not enough memory";

    private static LuaEngineOptions Small => new() { MaxMemory = 8 << 20 };

    // An engine with v, a view of the list, and list(t), which makes a list of a table and gives a view of it.
    private static Lua With<T, TMarshaler>(IList<T> list)
        where TMarshaler : ILuaMarshaler<T>
    {
        var lua = new Lua(Small);
        Set(lua, "v", View(lua.Engine, list));
        Set(lua, "list", new LuaValue(lua.Engine.CreateFunction("list", (ref c) => c.Return(View(c.Engine, c.Argument<IList<T>, LuaListViewMarshaler<IList<T>, T, TMarshaler>>(0))))));
        return lua;

        static LuaValue View(LuaEngine engine, IList<T> list) => LuaListViewMarshaler<IList<T>, T, TMarshaler>.ToLua(engine, list);
    }

    private static Lua WithStrings(IList<string> list) => With<string, LuaStringMarshaler>(list);

    private static Lua WithNested(IList<List<string>> list) => With<List<string>, LuaListMarshaler<string, LuaStringMarshaler>>(list);

    private static void Set(Lua lua, string name, LuaValue value) => lua.Engine.Globals[lua.Engine.CreateString(name)] = value;

    private static string Error(Lua lua, string source) => Assert.Throws<LuaException>(() => lua.Run(source)).Message;

    [Theory]
    [InlineData("local s, keep = ('y'):rep(1e5), {} for i = 1, 1000 do keep[i] = list({ s }) end")]
    [InlineData("local keep = {} for i = 1, 1e6 do keep[i] = list({ 'x' }) end")]
    public void A_list_made_of_a_table_counts_while_a_script_keeps_it(string source) =>
        Assert.Equal(Refused, Error(WithStrings([]), source));

    [Fact]
    public void A_list_made_of_a_table_counts_no_longer_than_that()
    {
        var lua = WithStrings([]);
        lua.Run("local s = ('y'):rep(1e5) for i = 1, 1000 do list({ s }) end");
    }

    [Fact]
    public void Lua_values_in_a_list_made_of_a_table_count()
    {
        const string source = "local keep = {} for n = 1, 1e6 do local t = {} for i = 1, 1000 do t[i] = i end keep[n] = list({ t }) end";
        Assert.Equal(Refused, Error(With<LuaTable, LuaValueMarshaler<LuaTable>>([]), source));
    }

    [Fact]
    public void A_nested_list_counts_after_it_is_replaced()
    {
        var lua = With<IList<string>, LuaListViewMarshaler<IList<string>, string, LuaStringMarshaler>>([[]]);
        lua.Run("local s = ('y'):rep(1e5) for i = 1, 1000 do v[1] = { s } end");
        Assert.Equal(Refused, Error(lua, "local s, keep = ('y'):rep(1e5), {} for i = 1, 1000 do v[1] = { s } keep[i] = v[1] end"));
    }

    [Theory]
    [InlineData("v[2] = {}")]
    [InlineData("v:insert({}) v:remove()")]
    public void Small_elements_do_not_hide_large_ones(string hide)
    {
        var source = $"local s = ('y'):rep(1e5) v[1] = {{}} v[2] = {{}} for i = 3, 1000 do v[i] = {{ s }} for j = 1, 40 do {hide} end end";
        Assert.Equal(Refused, Error(WithNested([]), source));
    }

    [Theory]
    [InlineData("{ t }")]
    [InlineData("{ { t } }")]
    public void Lua_values_deep_in_an_element_count(string element)
    {
        var source = $"while true do local t = {{}} for i = 1, 1000 do t[i] = i end v[#v + 1] = {element} end";
        var lua = element == "{ t }"
            ? With<List<LuaTable>, LuaListMarshaler<LuaTable, LuaValueMarshaler<LuaTable>>>([])
            : With<List<LuaTable[]>, LuaListMarshaler<LuaTable[], LuaArrayMarshaler<LuaTable, LuaValueMarshaler<LuaTable>>>>([]);
        Assert.Equal(Refused, Error(lua, source));
    }

    [Fact]
    public void What_a_copy_of_a_view_shares_with_it_counts()
    {
        var lua = WithNested([]);
        Set(lua, "w", LuaListViewMarshaler<IList<string>, string, LuaStringMarshaler>.ToLua(lua.Engine, []));
        Assert.Equal(Refused, Error(lua, "for i = 1, 1000 do w[1] = ('y'):rep(1e5) v[#v + 1] = w end"));
    }

    [Fact]
    public void Storage_an_emptied_list_keeps_counts()
    {
        var lua = With<IList<int>, LuaListViewMarshaler<IList<int>, int, LuaValueMarshaler<int>>>([]);
        const string source = "for n = 1, 1000 do v[n] = {1} local l = v[n] for i = 1, 20000 do l[i] = i end for i = 1, 20000 do l:remove() end end";
        Assert.Equal(Refused, Error(lua, source));
    }

    // Its size in .NET is by characters, and in Lua by bytes.
    [Fact]
    public void Text_that_is_not_ascii_takes_off_what_it_added()
    {
        var lua = WithStrings([]);
        lua.Run("local s = ('é'):rep(1000) for i = 1, 20000 do v[1] = s v:insert(s) v:remove() end");
        Dictionary<string, int> prices = [];
        lua = new Lua(Small);
        Set(lua, "d", LuaDictionaryViewMarshaler<IDictionary<string, int>, string, int, LuaStringMarshaler, LuaValueMarshaler<int>>.ToLua(lua.Engine, prices));
        lua.Run("local s = ('é'):rep(1000) for i = 1, 20000 do d[s] = 1 d[s] = nil d['é'] = 1 d['é'] = nil end");
        Assert.Empty(prices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_the_host_takes_out_no_longer_counts(bool own)
    {
        IList<string> box = own ? new List<string> { "", "the host's" } : new Collection<string> { "", "the host's" };
        var lua = WithStrings(box);
        var send = lua.Compile(own ? "v[1] = ('y'):rep(1e5)" : "v[1] = ('y'):rep(1e5) v:insert(('y'):rep(1e5))");
        for (var i = 0; i < 200; i++)
        {
            lua.Engine.Call(send);
            if (own)
            {
                box[0] = "";   // as many elements as before
            }
            else
            {
                box.Clear();
                box.Add("");
            }
        }
    }

    [Fact]
    public void A_nil_over_a_large_element_takes_it_off()
    {
        List<List<string>?> list = [];
        var lua = With<List<string>?, LuaOptionalMarshaler<List<string>, LuaListMarshaler<string, LuaStringMarshaler>>>(list);
        lua.Run("local s = ('y'):rep(1e5) for i = 1, 1000 do v[i % 10 + 1 > #v and #v + 1 or i % 10 + 1] = { s } v[#v] = nil end");
        Assert.InRange(list.Count, 1, 10);
    }

    [Fact]
    public void A_struct_with_a_string_counts()
    {
        List<Tag> tags = [];
        var lua = With<Tag, TagMarshaler>(tags);
        lua.Run("local t = { name = ('y'):rep(1000) } v[1] = t for i = 1, 20000 do v[1] = t v:insert(t) v:remove() end");
        Assert.Equal(1000, Assert.Single(tags).Name.Length);
        Assert.Equal(Refused, Error(lua, "local t = { name = ('y'):rep(1e5) } while true do v:insert(t) end"));
        tags.Clear();
        Assert.Contains("a Lua object can't be kept in this collection", Error(lua, "v[1] = { name = '', data = {} }"), StringComparison.Ordinal);
        Assert.Empty(tags);
    }

    // In a list made of a table, and in one with a nil, no size is known to take off.
    [Fact]
    public void Structs_replaced_over_and_over_do_not_add_up()
    {
        const string source = "for i = 1, 200000 do v[1] = { name = 'the same' } end";
        var lua = With<Tag, TagMarshaler>([new("host's", null), new("host's", null)]);
        lua.Run(source);
        lua.Run("v = list({ { name = 'a' }, { name = 'b' } }) " + source);
        With<Tag?, LuaNullableMarshaler<Tag, TagMarshaler>>([new("host's", null)]).Run("v[1] = nil " + source);
    }

    [Fact]
    public void The_key_of_an_entry_counts_after_its_value_is_replaced()
    {
        var lua = With<IDictionary<string, Tag>, LuaDictionaryViewMarshaler<IDictionary<string, Tag>, string, Tag, LuaStringMarshaler, TagMarshaler>>([]);
        const string source = "for i = 1, 1000 do v[i] = {} local k = ('k'):rep(1e5) v[i][k] = { name = '' } v[i][k] = { name = '' } end";
        Assert.Equal(Refused, Error(lua, source));
    }

    [Fact]
    public void Keys_a_hosts_marshaler_makes_count()
    {
        var lua = new Lua(Small);
        Dictionary<Tag, int> tags = [];
        Set(lua, "d", LuaDictionaryViewMarshaler<IDictionary<Tag, int>, Tag, int, TagMarshaler, LuaValueMarshaler<int>>.ToLua(lua.Engine, tags));
        Assert.Contains("a Lua object can't be kept in this collection", Error(lua, "d[{ name = 'x', data = {} }] = 1"), StringComparison.Ordinal);
        Assert.Equal(Refused, Error(lua, "for i = 1, 1000 do d[{ name = i .. ('y'):rep(1e5) }] = 1 end"));
        Assert.InRange(tags.Count, 10, 60);
    }

    [Fact]
    public void A_hosts_own_queue_never_fills_up_if_it_is_drained()
    {
        Collection<string> queue = [];
        var lua = WithStrings(queue);
        var fill = lua.Compile("for i = 1, 10000 do v:insert('') end");
        for (var i = 0; i < 80; i++)
        {
            lua.Engine.Call(fill);
            queue.Clear();
        }
    }

    // A script knows which ones the host takes.
    [Fact]
    public void Small_elements_the_host_takes_out_do_not_take_large_ones_with_them()
    {
        List<Tag> tags = [];
        var lua = With<Tag, TagMarshaler>(tags);
        var fill = lua.Compile("for i = 1, 100 do v:insert(1, { name = '' }) end v:insert({ name = ('y'):rep(1e5) })");
        var error = Assert.Throws<LuaException>(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                lua.Engine.Call(fill);
                tags.RemoveAll(t => t.Name.Length == 0);
            }
        });
        Assert.Equal(Refused, error.Message);
    }

    [Fact]
    public void A_copy_of_a_drained_list_counts_what_is_in_it()
    {
        List<Tag> source = [];
        var lua = With<List<Tag>, LuaListMarshaler<Tag, TagMarshaler>>([]);
        Set(lua, "w", LuaListViewMarshaler<IList<Tag>, Tag, TagMarshaler>.ToLua(lua.Engine, source));
        lua.Run("w[1] = { name = ('y'):rep(1e6) }");
        source.Clear();
        lua.Run("for i = 1, 1000 do v[i] = w end");
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(1000, true)]
    public void A_ring_buffer_counts_what_it_can_hold(int size, bool refused)
    {
        var lua = WithStrings(new Ring(size));
        const string source = "for i = 1, 500 do v:insert(('y'):rep(1e5)) end";
        if (refused)
        {
            Assert.Equal(Refused, Error(lua, source));
        }
        else
        {
            lua.Run(source);
        }
    }

    private sealed class Ring(int size) : Collection<string>
    {
        protected override void InsertItem(int index, string item)
        {
            if (Count == size)
            {
                RemoveAt(0);
                index--;
            }

            base.InsertItem(index, item);
        }
    }

    // Marking them would run the host's code in a measurement.
    [Fact]
    public void Lua_objects_are_kept_only_in_nets_own_collections_under_a_limit()
    {
        Collection<LuaValue> list = [];
        var lua = With<LuaValue, LuaValueMarshaler<LuaValue>>(list);
        lua.Run("v[1] = 1 v[2] = true");
        Assert.Contains("a Lua object can't be kept in this collection", Error(lua, "v[3] = {}"), StringComparison.Ordinal);
        Assert.Equal("false\n", lua.Run("print((pcall(function() v:insert('x') end)))"));
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void An_element_counts_though_the_collection_throws_after_adding_it()
    {
        ObservableCollection<string> list = [];
        list.CollectionChanged += (_, _) => throw new InvalidOperationException("no");
        var source = "for i = 1, 1000 do local ok, e = pcall(v.insert, v, ('y'):rep(1e5)) if tostring(e):find('memory') then error(e, 0) end end";
        Assert.Equal(Refused, Error(WithStrings(list), source));
        Assert.InRange(list.Count, 10, 60);
    }

    [Fact]
    public void A_dictionary_with_its_own_setter_is_asked_for_every_change()
    {
        IDictionary<string, int> prices = new Checked();
        prices["rope"] = 1;
        var lua = new Lua();
        Set(lua, "d", LuaDictionaryViewMarshaler<IDictionary<string, int>, string, int, LuaStringMarshaler, LuaValueMarshaler<int>>.ToLua(lua.Engine, prices));
        Assert.Equal("false\t1\n", lua.Run("print((pcall(function() d.rope = -1 end)), d.rope)"));
    }

    private sealed class Checked : Dictionary<string, int>, IDictionary<string, int>
    {
        int IDictionary<string, int>.this[string key]
        {
            get => this[key];
            set => this[key] = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    private record struct Tag(string Name, LuaTable? Data);

    private readonly struct TagMarshaler : ILuaMarshaler<Tag>
    {
        public static string Expected => "a table";

        public static LuaValue ToLua(LuaEngine engine, Tag value) => engine.CreateString(value.Name);

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Tag result)
        {
            result = default;
            if (!reading.TryEnter(value, out var table)
                || !reading.Read<string, LuaStringMarshaler>(table, reading.Engine.CreateString("name"), out var name)
                || !reading.Read<LuaTable?, LuaOptionalMarshaler<LuaTable, LuaValueMarshaler<LuaTable>>>(table, reading.Engine.CreateString("data"), out var data))
            {
                return false;
            }

            reading.Leave();
            result = new(name, data);
            return true;
        }
    }
}
