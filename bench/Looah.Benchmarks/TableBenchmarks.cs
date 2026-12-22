using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Moon = MoonSharp.Interpreter;
using LuaCs = Lua;
using Spike = MiniVm;

namespace Looah.Benchmarks;

/// <summary>
/// add-tables task 5.1: raw table workloads through each implementation's .NET table API. There is no looah
/// interpreter yet, so this measures the tables alone. Script-level runs against all competitors come with
/// add-interpreter. NLua isn't here: its tables live in native Lua behind P/Invoke, so it has no comparable .NET API.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>array</c>: fill 1..1000, then read it back, 100 times.</item>
/// <item><c>record</c>: create 10,000 <c>{x, y, z}</c> records (presized, as a constructor is), and read them.</item>
/// <item><c>hash_str</c>: set and get 1,000 distinct string keys.</item>
/// <item><c>hash_num</c>: set and get 1,000 fractional number keys.</item>
/// <item><c>method</c>: 100,000 method lookups through a two-level <c>__index</c> chain.</item>
/// <item><c>churn</c>: add and remove string keys in a 300-key window, 100,000 times.</item>
/// </list>
/// looah's <c>method</c> uses the metatable's metamethod cache, which is how its interpreter will look methods up;
/// the others look <c>__index</c> up in the metatable each time, as their raw APIs do.
/// </remarks>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class TableBenchmarks
{
    private Impl _impl = null!;

    [Params("Looah", "LooahNoShapes", "SpikeNode", "SpikeShaped", "MoonSharp", "LuaCSharp")]
    public string Table { get; set; } = "";

    [GlobalSetup]
    public void Setup() => _impl = Table switch
    {
        "Looah" => new LooahImpl(shapes: true),
        "LooahNoShapes" => new LooahImpl(shapes: false),
        "SpikeNode" => new SpikeImpl(Spike.TableLayout.Node),
        "SpikeShaped" => new SpikeImpl(Spike.TableLayout.Shaped),
        "MoonSharp" => new MoonImpl(),
        "LuaCSharp" => new LuaCsImpl(),
        _ => throw new ArgumentOutOfRangeException(nameof(Table)),
    };

    [Benchmark, BenchmarkCategory("array")]
    public double Array() => _impl.Array();

    [Benchmark, BenchmarkCategory("record")]
    public double Record() => _impl.Record();

    [Benchmark, BenchmarkCategory("hash_str")]
    public double HashStr() => _impl.HashStr();

    [Benchmark, BenchmarkCategory("hash_num")]
    public double HashNum() => _impl.HashNum();

    [Benchmark, BenchmarkCategory("method")]
    public double Method() => _impl.Method();

    [Benchmark, BenchmarkCategory("churn")]
    public double Churn() => _impl.Churn();

    private abstract class Impl
    {
        protected static readonly string[] Names = Enumerable.Range(0, 1000).Select(i => "key" + i).ToArray();
        protected static readonly double[] Fractions = Enumerable.Range(0, 1000).Select(i => i + 0.25).ToArray();

        public abstract double Array();

        public abstract double Record();

        public abstract double HashStr();

        public abstract double HashNum();

        public abstract double Method();

        public abstract double Churn();
    }

    private sealed class LooahImpl : Impl
    {
        private readonly ShapeTree? _shapes;
        private readonly LuaString[] _names;
        private readonly LuaString _x = LuaString.FromString("x"), _y = LuaString.FromString("y"), _z = LuaString.FromString("z");
        private readonly LuaString _method = LuaString.FromString("method");
        private readonly LuaTable _instance;

        public LooahImpl(bool shapes)
        {
            _shapes = shapes ? new ShapeTree() : null;
            _names = Names.Select(LuaString.FromString).ToArray();
            var index = MetaCache.Names[(int)MetaMethod.Index];
            var baseClass = new LuaTable(_shapes);
            baseClass[_method] = 1.5;
            var baseMeta = new LuaTable(_shapes);
            baseMeta[index] = baseClass;
            var cls = new LuaTable(_shapes) { Metatable = baseMeta };
            cls[LuaString.FromString("other")] = 1;
            var clsMeta = new LuaTable(_shapes);
            clsMeta[index] = cls;
            _instance = new LuaTable(_shapes) { Metatable = clsMeta };
            _instance[_x] = 1;
        }

        public override double Array()
        {
            double sum = 0;
            for (var round = 0; round < 100; round++)
            {
                var t = new LuaTable(_shapes);
                for (var i = 1; i <= 1000; i++)
                {
                    t[i] = i;
                }

                for (var i = 1; i <= 1000; i++)
                {
                    sum += t.RawGet(i).AsNumber();
                }
            }

            return sum;
        }

        public override double Record()
        {
            double sum = 0;
            for (var i = 0; i < 10_000; i++)
            {
                var t = new LuaTable(_shapes, 0, 3);
                t[_x] = i;
                t[_y] = i;
                t[_z] = i;
                sum += t.RawGet(_x).AsNumber() + t.RawGet(_y).AsNumber() + t.RawGet(_z).AsNumber();
            }

            return sum;
        }

        public override double HashStr()
        {
            var t = new LuaTable(_shapes);
            for (var i = 0; i < _names.Length; i++)
            {
                t[_names[i]] = i;
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var name in _names)
                {
                    sum += t.RawGet(name).AsNumber();
                }
            }

            return sum;
        }

        public override double HashNum()
        {
            var t = new LuaTable(_shapes);
            foreach (var f in Fractions)
            {
                t[f] = f;
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var f in Fractions)
                {
                    sum += t[f].AsNumber();
                }
            }

            return sum;
        }

        public override double Method()
        {
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                var t = _instance;
                var v = t.RawGet(_method);
                while (v.IsNil && t.Metatable is { } mt && mt.GetMetamethod(MetaMethod.Index).TryGetTable(out var next))
                {
                    t = next;
                    v = t.RawGet(_method);
                }

                sum += v.AsNumber();
            }

            return sum;
        }

        public override double Churn()
        {
            var t = new LuaTable(_shapes);
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                t[_names[i % 1000]] = i;
                if (i >= 300)
                {
                    t[_names[(i - 300) % 1000]] = LuaValue.Nil;
                }

                sum += t.RawGet(_names[i % 1000]).AsNumber();
            }

            return sum;
        }
    }

    private sealed class SpikeImpl(Spike.TableLayout layout) : Impl
    {
        private readonly Spike.LuaTable _instance = BuildChain(layout);

        private static Spike.LuaTable BuildChain(Spike.TableLayout layout)
        {
            var baseClass = Spike.LuaTable.Create(layout);
            baseClass.Set("method", 1.5);
            var baseMeta = Spike.LuaTable.Create(layout);
            baseMeta.Set("__index", baseClass);
            var cls = Spike.LuaTable.Create(layout);
            cls.Metatable = baseMeta;
            cls.Set("other", 1);
            var clsMeta = Spike.LuaTable.Create(layout);
            clsMeta.Set("__index", cls);
            var instance = Spike.LuaTable.Create(layout);
            instance.Metatable = clsMeta;
            instance.Set("x", 1);
            return instance;
        }

        public override double Array()
        {
            double sum = 0;
            for (var round = 0; round < 100; round++)
            {
                var t = Spike.LuaTable.Create(layout);
                for (var i = 1; i <= 1000; i++)
                {
                    t.Set(i, i);
                }

                for (var i = 1; i <= 1000; i++)
                {
                    sum += t.Get(i).Number;
                }
            }

            return sum;
        }

        public override double Record()
        {
            double sum = 0;
            for (var i = 0; i < 10_000; i++)
            {
                var t = Spike.LuaTable.Create(layout, 0, 3);
                t.Set("x", i);
                t.Set("y", i);
                t.Set("z", i);
                sum += t.Get("x").Number + t.Get("y").Number + t.Get("z").Number;
            }

            return sum;
        }

        public override double HashStr()
        {
            var t = Spike.LuaTable.Create(layout);
            for (var i = 0; i < Names.Length; i++)
            {
                t.Set(Names[i], i);
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var name in Names)
                {
                    sum += t.Get(name).Number;
                }
            }

            return sum;
        }

        public override double HashNum()
        {
            var t = Spike.LuaTable.Create(layout);
            foreach (var f in Fractions)
            {
                t.Set(f, f);
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var f in Fractions)
                {
                    sum += t.Get(f).Number;
                }
            }

            return sum;
        }

        public override double Method()
        {
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                var t = _instance;
                var v = t.Get("method");
                while (v.IsNil && t.Metatable is { } mt && mt.Get("__index").Ref is Spike.LuaTable next)
                {
                    t = next;
                    v = t.Get("method");
                }

                sum += v.Number;
            }

            return sum;
        }

        public override double Churn()
        {
            var t = Spike.LuaTable.Create(layout);
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                t.Set(Names[i % 1000], i);
                if (i >= 300)
                {
                    t.Set(Names[(i - 300) % 1000], Spike.Value.Nil);
                }

                sum += t.Get(Names[i % 1000]).Number;
            }

            return sum;
        }
    }

    private sealed class MoonImpl : Impl
    {
        private readonly Moon.Script _script = new(Moon.CoreModules.None);
        private readonly Moon.DynValue[] _names = Names.Select(Moon.DynValue.NewString).ToArray();
        private readonly Moon.DynValue _x = Moon.DynValue.NewString("x"), _y = Moon.DynValue.NewString("y"), _z = Moon.DynValue.NewString("z");
        private readonly Moon.DynValue _method = Moon.DynValue.NewString("method");
        private readonly Moon.DynValue _index = Moon.DynValue.NewString("__index");
        private readonly Moon.Table _instance;

        public MoonImpl()
        {
            var baseClass = new Moon.Table(_script);
            baseClass.Set(_method, Moon.DynValue.NewNumber(1.5));
            var baseMeta = new Moon.Table(_script);
            baseMeta.Set(_index, Moon.DynValue.NewTable(baseClass));
            var cls = new Moon.Table(_script) { MetaTable = baseMeta };
            cls.Set("other", Moon.DynValue.NewNumber(1));
            var clsMeta = new Moon.Table(_script);
            clsMeta.Set(_index, Moon.DynValue.NewTable(cls));
            _instance = new Moon.Table(_script) { MetaTable = clsMeta };
            _instance.Set(_x, Moon.DynValue.NewNumber(1));
        }

        public override double Array()
        {
            double sum = 0;
            for (var round = 0; round < 100; round++)
            {
                var t = new Moon.Table(_script);
                for (var i = 1; i <= 1000; i++)
                {
                    t.Set(i, Moon.DynValue.NewNumber(i));
                }

                for (var i = 1; i <= 1000; i++)
                {
                    sum += t.Get(i).Number;
                }
            }

            return sum;
        }

        public override double Record()
        {
            double sum = 0;
            for (var i = 0; i < 10_000; i++)
            {
                var t = new Moon.Table(_script);
                t.Set(_x, Moon.DynValue.NewNumber(i));
                t.Set(_y, Moon.DynValue.NewNumber(i));
                t.Set(_z, Moon.DynValue.NewNumber(i));
                sum += t.Get(_x).Number + t.Get(_y).Number + t.Get(_z).Number;
            }

            return sum;
        }

        public override double HashStr()
        {
            var t = new Moon.Table(_script);
            for (var i = 0; i < _names.Length; i++)
            {
                t.Set(_names[i], Moon.DynValue.NewNumber(i));
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var name in _names)
                {
                    sum += t.Get(name).Number;
                }
            }

            return sum;
        }

        public override double HashNum()
        {
            var t = new Moon.Table(_script);
            foreach (var f in Fractions)
            {
                t.Set(Moon.DynValue.NewNumber(f), Moon.DynValue.NewNumber(f));
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var f in Fractions)
                {
                    sum += t.Get(Moon.DynValue.NewNumber(f)).Number;
                }
            }

            return sum;
        }

        public override double Method()
        {
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                var t = _instance;
                var v = t.Get(_method);
                while (v.IsNil() && t.MetaTable is { } mt && mt.Get(_index) is { Type: Moon.DataType.Table } next)
                {
                    t = next.Table;
                    v = t.Get(_method);
                }

                sum += v.Number;
            }

            return sum;
        }

        public override double Churn()
        {
            var t = new Moon.Table(_script);
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                t.Set(_names[i % 1000], Moon.DynValue.NewNumber(i));
                if (i >= 300)
                {
                    t.Set(_names[(i - 300) % 1000], Moon.DynValue.Nil);
                }

                sum += t.Get(_names[i % 1000]).Number;
            }

            return sum;
        }
    }

    private sealed class LuaCsImpl : Impl
    {
        private readonly LuaCs.LuaValue[] _names = Names.Select(n => (LuaCs.LuaValue)n).ToArray();
        private readonly LuaCs.LuaValue _x = "x", _y = "y", _z = "z", _method = "method", _index = "__index";
        private readonly LuaCs.LuaTable _instance;

        public LuaCsImpl()
        {
            var baseClass = new LuaCs.LuaTable();
            baseClass[_method] = 1.5;
            var baseMeta = new LuaCs.LuaTable();
            baseMeta[_index] = baseClass;
            var cls = new LuaCs.LuaTable { Metatable = baseMeta };
            cls["other"] = 1;
            var clsMeta = new LuaCs.LuaTable();
            clsMeta[_index] = cls;
            _instance = new LuaCs.LuaTable { Metatable = clsMeta };
            _instance[_x] = 1;
        }

        public override double Array()
        {
            double sum = 0;
            for (var round = 0; round < 100; round++)
            {
                var t = new LuaCs.LuaTable();
                for (var i = 1; i <= 1000; i++)
                {
                    t[i] = i;
                }

                for (var i = 1; i <= 1000; i++)
                {
                    sum += t[i].Read<double>();
                }
            }

            return sum;
        }

        public override double Record()
        {
            double sum = 0;
            for (var i = 0; i < 10_000; i++)
            {
                var t = new LuaCs.LuaTable(0, 3);
                t[_x] = i;
                t[_y] = i;
                t[_z] = i;
                sum += t[_x].Read<double>() + t[_y].Read<double>() + t[_z].Read<double>();
            }

            return sum;
        }

        public override double HashStr()
        {
            var t = new LuaCs.LuaTable();
            for (var i = 0; i < _names.Length; i++)
            {
                t[_names[i]] = i;
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var name in _names)
                {
                    sum += t[name].Read<double>();
                }
            }

            return sum;
        }

        public override double HashNum()
        {
            var t = new LuaCs.LuaTable();
            foreach (var f in Fractions)
            {
                t[f] = f;
            }

            double sum = 0;
            for (var round = 0; round < 10; round++)
            {
                foreach (var f in Fractions)
                {
                    sum += t[f].Read<double>();
                }
            }

            return sum;
        }

        public override double Method()
        {
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                var t = _instance;
                var v = t[_method];
                while (v.Type == LuaCs.LuaValueType.Nil && t.Metatable is { } mt && mt[_index].TryRead<LuaCs.LuaTable>(out var next))
                {
                    t = next;
                    v = t[_method];
                }

                sum += v.Read<double>();
            }

            return sum;
        }

        public override double Churn()
        {
            var t = new LuaCs.LuaTable();
            double sum = 0;
            for (var i = 0; i < 100_000; i++)
            {
                t[_names[i % 1000]] = i;
                if (i >= 300)
                {
                    t[_names[(i - 300) % 1000]] = LuaCs.LuaValue.Nil;
                }

                sum += t[_names[i % 1000]].Read<double>();
            }

            return sum;
        }
    }
}
