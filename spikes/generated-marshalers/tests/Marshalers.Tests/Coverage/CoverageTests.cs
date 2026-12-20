using System.Runtime.CompilerServices;
using Looah.Spikes.Interop;
using Looah.Spikes.Samples;

namespace Looah.Spikes.Tests.Coverage;

/// <summary>Calls the way a VM would: <c>obj:method(...)</c> through the metatable, or a function on a class table.</summary>
internal static class Lx
{
    public static LuaValue[] Call(in LuaValue obj, string method, params LuaValue[] args)
    {
        var r = new LuaValue[4];
        var n = LuaOps.Invoke(obj, method, args, r);
        return r[..n];
    }

    public static LuaValue Call1(in LuaValue obj, string method, params LuaValue[] args) => Call(obj, method, args)[0];

    public static LuaValue[] Static(LuaTable cls, string name, params LuaValue[] args)
    {
        var r = new LuaValue[4];
        var n = LuaOps.Call(cls[name], args, r);
        return r[..n];
    }

    public static LuaTable Table(params LuaValue[] items)
    {
        var t = new LuaTable();
        foreach (var x in items) t.Add(x);
        return t;
    }

    public static LuaFunction Fn(Func<LuaValue[], LuaValue> body) => new("test", (a, r) =>
    {
        var v = body(a.ToArray());
        if (r.Length > 0) r[0] = v;
        return 1;
    });

    public static LuaValue Ud(object o) => LuaValue.FromUserData(new LuaUserData(o, null));

    public static long Allocated(Action a, int n = 1000)
    {
        for (var i = 0; i < 100; i++) a();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < n; i++) a();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}

/// <summary>Task 2.1: overloads chosen by argument count, then by refined tag in specificity order (design D1).</summary>
public class OverloadTests
{
    private static readonly LuaValue O = Overloads.ToLua(new Overloads());

    [Theory]
    [InlineData(1.0, "int")]
    [InlineData(-5.0, "int")]
    [InlineData(1099511627776.0, "long")]
    [InlineData(0.5, "double")]
    [InlineData(1e300, "double")]
    public void Numbers_go_to_the_narrowest_type_that_holds_them_exactly(double x, string expected) =>
        Assert.Equal(expected, Lx.Call1(O, "f", x).ToString());

    [Fact]
    public void One_character_strings_prefer_char()
    {
        Assert.Equal("char", Lx.Call1(O, "f", "x").ToString());
        Assert.Equal("string", Lx.Call1(O, "f", "xy").ToString());
        Assert.Equal("string", Lx.Call1(O, "f", "").ToString());
    }

    [Fact]
    public void Tables_try_shape_then_collection_then_LuaTable()
    {
        Assert.Equal("shape", Lx.Call1(O, "f", Item.ToLua(new Item("potion", 2))).ToString());
        Assert.Equal("collection", Lx.Call1(O, "f", Lx.Table(1, 2, 3)).ToString());
        Assert.Equal("table", Lx.Call1(O, "f", Lx.Table(1, "two")).ToString());
        // The list marshaler reads only the array part, so a hash-only table is an empty list (see RESULTS-coverage.md).
        var hash = new LuaTable();
        hash["colour"] = "red";
        Assert.Equal("collection", Lx.Call1(O, "f", hash).ToString());
    }

    [Fact]
    public void Booleans_and_userdata_by_tag()
    {
        Assert.Equal("bool", Lx.Call1(O, "f", true).ToString());
        Assert.Equal("player", Lx.Call1(O, "f", Player.ToLua(new Player())).ToString());
    }

    [Fact]
    public void Argument_count_selects_first()
    {
        Assert.Equal("int,int", Lx.Call1(O, "f", 1, 2).ToString());
        Assert.Equal("string,double", Lx.Call1(O, "f", "a", 1.5).ToString());
    }

    [Fact]
    public void No_match_names_the_argument_types_and_the_candidates()
    {
        var ex = Assert.Throws<LuaRuntimeException>(() => Lx.Call(O, "f", 1, "a"));
        Assert.Contains("no overload takes (number, string)", ex.Message);
        Assert.Contains("f(int, int)", ex.Message);
        Assert.Contains("f(string, double)", ex.Message);
        Assert.Contains("wrong number of arguments", Assert.Throws<LuaRuntimeException>(() => Lx.Call(O, "f")).Message);
    }

    [Fact]
    public void Optional_and_params_widen_arity()
    {
        Assert.Equal("opt:7", Lx.Call1(O, "g").ToString());
        Assert.Equal("opt:3", Lx.Call1(O, "g", 3).ToString());
        Assert.Equal("params:3", Lx.Call1(O, "g", 1, 2).ToString());
        Assert.Equal("params:10", Lx.Call1(O, "g", 1, 2, 3, 4).ToString());
    }

    [Fact]
    public void Dispatch_allocates_nothing()
    {
        var args = new LuaValue[] { 0.5 };
        var results = new LuaValue[1];
        Assert.Equal(0, Lx.Allocated(() => LuaOps.Invoke(O, "f", args, results)));
    }
}

/// <summary>Task 2.2: ref/out as extra results, params as varargs, optional parameters as defaults (design D4).</summary>
public class ParameterShapeTests
{
    private static readonly LuaValue S = Shapes.ToLua(new Shapes());

    [Fact]
    public void Out_parameters_follow_the_return_value()
    {
        var r = Lx.Call(S, "divmod", 7, 2);
        Assert.Equal([3.0, 1.0], r.Select(v => v.AsNumber));
        r = Lx.Call(S, "tryParse", "42");
        Assert.True(r[0].IsTruthy);
        Assert.Equal(42, r[1].AsNumber);
        Assert.False(Lx.Call(S, "tryParse", "x")[0].IsTruthy);
    }

    [Fact]
    public void Ref_parameters_take_an_argument_and_return_its_final_value()
    {
        Assert.Equal(6, Lx.Call1(S, "bump", 5).AsNumber);
        Assert.Equal(15, Lx.Call1(S, "bump", 5, 10).AsNumber);
        var r = Lx.Call(S, "swap", "a", "b");
        Assert.Equal(["b", "a"], r.Select(v => v.ToString()));
    }

    [Fact]
    public void Extra_results_are_dropped_when_the_caller_wants_fewer()
    {
        var one = new LuaValue[1];
        Assert.Equal(2, LuaOps.Invoke(S, "divmod", [7.0, 2.0], one));
        Assert.Equal(3, one[0].AsNumber);
    }

    [Fact]
    public void Params_take_the_remaining_arguments()
    {
        Assert.Equal(0, Lx.Call1(S, "sum").AsNumber);
        Assert.Equal(6, Lx.Call1(S, "sum", 1, 2, 3).AsNumber);
        Assert.Equal("a,b,c", Lx.Call1(S, "join", ",", "a", "b", "c").ToString());
        Assert.Equal("", Lx.Call1(S, "join", "-").ToString());
        var ex = Assert.Throws<LuaRuntimeException>(() => Lx.Call(S, "sum", 1, "x"));
        Assert.Contains("bad argument #2 to 'sum'", ex.Message);
    }

    [Fact]
    public void Missing_or_nil_optional_arguments_get_their_defaults()
    {
        Assert.Equal("hello Ada (Green)", Lx.Call1(S, "greet", "Ada").ToString());
        Assert.Equal("hi Ada (Green)", Lx.Call1(S, "greet", "Ada", "hi").ToString());
        Assert.Equal("hello Ada hello Ada (Green)", Lx.Call1(S, "greet", "Ada", LuaValue.Nil, 2).ToString());
        Assert.Equal("yo Ada (Blue)", Lx.Call1(S, "greet", "Ada", "yo", 1, 4).ToString());
    }
}

/// <summary>Task 2.3: spans from tables through pooled buffers, with copy-back for <c>Span&lt;T&gt;</c>.</summary>
public class SpanTests
{
    private static readonly LuaValue S = Spans.ToLua(new Spans());

    [Fact]
    public void ReadOnlySpan_reads_the_array_part()
    {
        Assert.Equal(6, Lx.Call1(S, "total", Lx.Table(1, 2, 3)).AsNumber);
        Assert.Equal(0, Lx.Call1(S, "total", new LuaTable()).AsNumber);
        Assert.Equal(3, Lx.Call1(S, "count", Lx.Table("aa", "ba"), "a").AsNumber);
    }

    [Fact]
    public void Span_writes_back_into_the_table()
    {
        var t = Lx.Table(1, 2, 3);
        Lx.Call(S, "scale", t, 2);
        Assert.Equal([2.0, 4.0, 6.0], t.ArrayPart.ToArray().Select(v => v.AsNumber));
        var u = Lx.Table(3, 1, 2);
        Lx.Call(S, "sort", u);
        Assert.Equal([1.0, 2.0, 3.0], u.ArrayPart.ToArray().Select(v => v.AsNumber));
    }

    [Fact]
    public void A_bad_element_names_its_index()
    {
        var ex = Assert.Throws<LuaRuntimeException>(() => Lx.Call(S, "total", Lx.Table(1, "x")));
        Assert.Contains("bad argument #1 to 'total': [2]", ex.Message);
        Assert.Contains("expected table", Assert.Throws<LuaRuntimeException>(() => Lx.Call(S, "total", 5)).Message);
    }

    [Fact]
    public void Span_calls_allocate_nothing_in_steady_state()
    {
        var t = Lx.Table(1, 2, 3, 4, 5, 6, 7, 8);
        var results = new LuaValue[1];
        LuaValue[] totalArgs = [t];
        LuaValue[] scaleArgs = [t, 1];
        Assert.Equal(0, Lx.Allocated(() => LuaOps.Invoke(S, "total", totalArgs, results)));
        Assert.Equal(0, Lx.Allocated(() => LuaOps.Invoke(S, "scale", scaleArgs, results)));
    }
}

/// <summary>Task 2.4: registered generic instantiations, selected by a leading type argument (design D2).</summary>
public class GenericTests
{
    private static readonly LuaValue G = Generics.ToLua(new Generics());

    [Fact]
    public void The_type_argument_selects_the_instantiation()
    {
        Assert.Equal(42, Lx.Call1(G, "parse", "int", "42").AsNumber);
        Assert.Equal(1.5, Lx.Call1(G, "parse", "double", "1.5").AsNumber);
        Assert.True(Lx.Call1(G, "parse", "bool", "true").IsTruthy);
        Assert.Equal("Int32:1/String:a", Lx.Call1(G, "pair", "int", "string", 1, "a").ToString());
        Assert.Equal("String:x/String:y", Lx.Call1(G, "pair", "string", "string", "x", "y").ToString());
    }

    [Fact]
    public void A_class_table_names_its_type()
    {
        var v = Lx.Static(Generics.LuaClass, "make", Vec.LuaClass)[0];
        Assert.IsType<Vec>(((LuaUserData)v.RawRef!).Target);
        var p = Lx.Static(Generics.LuaClass, "make", "Player")[0];
        Assert.IsType<Player>(((LuaUserData)p.RawRef!).Target);
    }

    [Fact]
    public void An_unregistered_type_is_an_error_naming_the_candidates()
    {
        var ex = Assert.Throws<LuaRuntimeException>(() => Lx.Call(G, "parse", "long", "1"));
        Assert.Contains("parse(type int, string)", ex.Message);
        Assert.Contains("parse(type bool, string)", ex.Message);
    }
}

/// <summary>Task 3.1: constructors, static members and enums on class tables.</summary>
public class ClassTableTests
{
    [Fact]
    public void Constructors_are_overloaded_by_arity()
    {
        var a = Lx.Static(Vec.LuaClass, "new")[0];
        Assert.Equal(0, LuaOps.Index(a, "x").AsNumber);
        var b = Lx.Static(Vec.LuaClass, "new", 3, 4)[0];
        Assert.Equal(5, Lx.Call1(b, "length").AsNumber);
    }

    [Fact]
    public void Static_methods_and_properties()
    {
        var a = Lx.Static(Vec.LuaClass, "new", 1, 2)[0];
        var b = Lx.Static(Vec.LuaClass, "new", 3, 4)[0];
        Assert.Equal(11, Lx.Static(Vec.LuaClass, "dot", a, b)[0].AsNumber);
        var zero = LuaOps.Index(Vec.LuaClass, "zero");
        Assert.Equal(0, LuaOps.Index(zero, "y").AsNumber);
        LuaOps.NewIndex(Vec.LuaClass, "count", 5);
        Assert.Equal(5, Vec.Created);
        Assert.Equal(5, LuaOps.Index(Vec.LuaClass, "count").AsNumber);
        Assert.Equal("Vec", Vec.LuaClass["__type"].ToString());
        Assert.Throws<LuaRuntimeException>(() => LuaOps.NewIndex(Vec.LuaClass, "zero", 1));
    }

    [Fact]
    public void Enums_are_tables_of_names()
    {
        Assert.Equal(1, ColorLua.LuaClass["Red"].AsNumber);
        Assert.Equal(4, ColorLua.LuaClass["Blue"].AsNumber);
        var v = Vec.ToLua(new Vec());
        Assert.Equal(1, LuaOps.Index(v, "tint").AsNumber);
        LuaOps.NewIndex(v, "tint", ColorLua.LuaClass["Blue"]);
        Assert.Equal(Color.Blue, ((Vec)((LuaUserData)v.RawRef!).Target).Tint);
    }
}

/// <summary>Task 3.2: collections copied by default, or passed as live views (design D3).</summary>
public class CollectionTests
{
    [Fact]
    public void Copies_are_snapshots()
    {
        var inv = new Inventory();
        var lua = Inventory.ToLua(inv);
        var t = LuaOps.Index(lua, "copy");
        Assert.True(t.TryGetTable(out var table));
        table.Add("bow");
        Assert.Equal(2, inv.Copy.Count);
        Assert.NotSame(t.RawRef, LuaOps.Index(lua, "copy").RawRef);
        LuaOps.NewIndex(lua, "copy", table);
        Assert.Equal(["sword", "shield", "bow"], inv.Copy);
    }

    [Fact]
    public void List_views_are_live_and_one_based()
    {
        var inv = new Inventory();
        var items = LuaOps.Index(Inventory.ToLua(inv), "items");
        Assert.Equal(LuaType.Userdata, items.Type);
        Assert.Equal("sword", LuaOps.Index(items, 1).ToString());
        Assert.True(LuaOps.Index(items, 3).IsNil);
        Assert.Equal(2, LuaOps.Len(items).AsNumber);
        LuaOps.NewIndex(items, 3, "bow");
        LuaOps.NewIndex(items, 1, "axe");
        Assert.Equal(["axe", "shield", "bow"], inv.Items);
        Assert.Throws<LuaRuntimeException>(() => LuaOps.NewIndex(items, 9, "x"));
        Assert.Same(items.RawRef, LuaOps.Index(Inventory.ToLua(inv), "items").RawRef);
    }

    [Fact]
    public void List_views_iterate_with_generic_for()
    {
        var items = LuaOps.Index(Inventory.ToLua(new Inventory()), "items");
        var r = Lx.Call(items, "iter");
        var seen = new List<string>();
        LuaInterop.ForIn(r[0], r[1], r[2], (i, v) =>
        {
            seen.Add($"{i.AsNumber}={v}");
            return true;
        });
        Assert.Equal(["1=sword", "2=shield"], seen);
    }

    [Fact]
    public void Dictionary_views_read_write_remove_and_iterate()
    {
        var inv = new Inventory();
        var counts = LuaOps.Index(Inventory.ToLua(inv), "counts");
        Assert.Equal(20, LuaOps.Index(counts, "arrows").AsNumber);
        LuaOps.NewIndex(counts, "bolts", 5);
        Assert.Equal(5, inv.Counts["bolts"]);
        LuaOps.NewIndex(counts, "arrows", LuaValue.Nil);
        Assert.False(inv.Counts.ContainsKey("arrows"));
        var r = Lx.Call(counts, "iter");
        var seen = new List<string>();
        LuaInterop.ForIn(r[0], r[1], r[2], (k, v) =>
        {
            seen.Add($"{k}={v.AsNumber}");
            return true;
        });
        Assert.Equal(["bolts=5"], seen);
    }

    [Fact]
    public void Interface_collections_cross_as_views_both_ways()
    {
        var inv = new Inventory();
        var lua = Inventory.ToLua(inv);
        var tags = LuaOps.Index(lua, "tags");
        LuaOps.NewIndex(tags, 4, 4);
        Assert.Equal([1, 2, 3, 4], inv.Tags);
        Assert.Equal(20, Lx.Call1(lua, "total", LuaOps.Index(lua, "counts")).AsNumber);
        Assert.Throws<LuaRuntimeException>(() => Lx.Call(lua, "total", new LuaTable()));
    }
}

/// <summary>Task 3.3: delegates both ways, and events with subscribe/unsubscribe by the same Lua function.</summary>
public class EventTests
{
    [Fact]
    public void Subscribing_and_unsubscribing_the_same_function()
    {
        var em = new Samples.Emitter();
        var lua = Samples.Emitter.ToLua(em);
        var log = new List<string>();
        var fn = Lx.Fn(a =>
        {
            log.Add($"{a[0]}:{a[1].AsNumber}");
            return default;
        });
        Lx.Call(lua, "add_damaged", fn);
        Lx.Call(lua, "hit", "orc", 3);
        Assert.Equal(["orc:3"], log);
        Lx.Call(lua, "add_damaged", Lx.Fn(_ => default));
        Assert.Equal(2, em.HandlerCount);
        Lx.Call(lua, "remove_damaged", fn);
        Assert.Equal(1, em.HandlerCount);
        Lx.Call(lua, "hit", "elf", 1);
        Assert.Equal(["orc:3"], log);
    }

    [Fact]
    public void Lua_functions_become_delegates()
    {
        var em = new Samples.Emitter();
        var lua = Samples.Emitter.ToLua(em);
        var triple = Lx.Fn(a => a[0].AsNumber * 3);
        LuaOps.NewIndex(lua, "onScore", triple);
        Assert.Equal(30, Lx.Call1(lua, "score", 10).AsNumber);
        Assert.Equal(15, Lx.Call1(lua, "apply", triple, 5).AsNumber);
        Assert.Same(em.Scorer, LuaDelegates<Func<int, int>>.Get(triple, _ => throw new InvalidOperationException()));
    }

    [Fact]
    public void Delegates_become_Lua_functions()
    {
        var lua = Samples.Emitter.ToLua(new Samples.Emitter());
        var doubler = LuaOps.Index(lua, "doubler");
        Assert.Equal(LuaType.Function, doubler.Type);
        var r = new LuaValue[1];
        LuaOps.Call(doubler, [21.0], r);
        Assert.Equal(42, r[0].AsNumber);
        Assert.Contains("bad argument #0", Assert.Throws<LuaRuntimeException>(() => LuaOps.Call(doubler, ["x"], r)).Message);
    }

    [Fact]
    public void A_bad_result_from_a_Lua_callback_is_an_error()
    {
        var lua = Samples.Emitter.ToLua(new Samples.Emitter());
        Assert.Throws<LuaRuntimeException>(() => Lx.Call(lua, "apply", Lx.Fn(_ => "nope"), 1));
    }
}

/// <summary>Task 4.1: one userdata per object, so identity and per-userdata state survive crossings (design D5).</summary>
public class IdentityTests
{
    [Fact]
    public void The_same_object_crosses_as_the_same_userdata()
    {
        var p = new Player();
        var a = Player.ToLua(p);
        var b = Player.ToLua(p);
        Assert.Same(a.RawRef, b.RawRef);
        Assert.Equal(a, b);
    }

    [Fact]
    public void State_on_the_userdata_survives_a_round_trip()
    {
        var p = new Player { Name = "Ada" };
        var custom = new LuaTable();
        custom["__index"] = Player.LuaMetatable["__index"];
        custom["__tag"] = "custom";
        ((LuaUserData)Player.ToLua(p).RawRef!).Metatable = custom;
        Assert.Same(custom, LuaOps.GetMetatable(Player.ToLua(p)));
        Assert.Equal("Ada", LuaOps.Index(Player.ToLua(p), "name").ToString());
    }

    [Fact]
    public void Each_wrapper_has_its_own_cache()
    {
        // One list under two identity-cached wrappers: each must get its own userdata and metatable, or the second
        // wrapper would expose the first one's members.
        var list = new List<string> { "a" };
        var plain = LuaListView<string, StringElem>.ToLua(list);
        var shout = LuaListView<string, ShoutElem>.ToLua(list);
        Assert.Same(LuaListView<string, StringElem>.Metatable, LuaOps.GetMetatable(plain));
        Assert.Same(LuaListView<string, ShoutElem>.Metatable, LuaOps.GetMetatable(shout));
        Assert.Equal("a", LuaOps.Index(plain, 1).ToString());
        Assert.Equal("A", LuaOps.Index(shout, 1).ToString());
        Assert.Same(plain.RawRef, LuaListView<string, StringElem>.ToLua(list).RawRef);
    }

    private readonly struct ShoutElem : ILuaElement<string>
    {
        public static LuaValue ToLua(string value) => value.ToUpperInvariant();

        public static bool TryFromLua(in LuaValue value, out string result, ref MarshalError error) =>
            LuaConvert.TryToString(value, out result, ref error);
    }

    private readonly struct StringElem : ILuaElement<string>
    {
        public static LuaValue ToLua(string value) => value;

        public static bool TryFromLua(in LuaValue value, out string result, ref MarshalError error) =>
            LuaConvert.TryToString(value, out result, ref error);
    }

    [Fact]
    public void Value_like_types_opt_out()
    {
        var t = new Token { Id = 1 };
        Assert.NotSame(Token.ToLua(t).RawRef, Token.ToLua(t).RawRef);
    }

    [Fact]
    public void A_cached_crossing_allocates_nothing()
    {
        var p = new Player();
        Player.ToLua(p);
        Assert.Equal(0, Lx.Allocated(() => Player.ToLua(p)));
    }

    [Fact]
    public void The_cache_does_not_keep_objects_alive()
    {
        var weak = Cross();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Cross()
        {
            var p = new Player();
            Player.ToLua(p);
            return new WeakReference(p);
        }
    }
}

/// <summary>Task 4.2: <c>__gc</c> queued by a finalizer, run on the host thread; cycles through Lua tables collect.</summary>
[Collection("gc")]
public class LifetimeTests
{
    [Fact]
    public void Gc_runs_on_the_host_thread_when_pumped()
    {
        var before = Resource.Collected;
        Drop();
        Collect();
        Assert.True(LuaFinalizers.Count > 0);
        Assert.Equal(before, Resource.Collected);
        Assert.True(LuaFinalizers.Run() > 0);
        Assert.True(Resource.Collected > before);
        Assert.Equal(Environment.CurrentManagedThreadId, Resource.LastThread);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Drop() => Resource.ToLua(new Resource { Name = "file" });
    }

    [Fact]
    public void A_table_object_cycle_is_collected()
    {
        var (weakObject, weakTable) = Cycle();
        Collect();
        LuaFinalizers.Run();
        Collect();
        Assert.False(weakObject.IsAlive);
        Assert.False(weakTable.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (WeakReference, WeakReference) Cycle()
        {
            var r = new Resource();
            var t = new LuaTable();
            t["owner"] = Resource.ToLua(r);
            r.Data = t;
            return (new WeakReference(r), new WeakReference(t));
        }
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
