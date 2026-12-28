using BenchmarkDotNet.Attributes;
using Looah.Interop;

namespace Looah.Benchmarks;

/// <summary>A view of a list of numbers as a host would write it by hand: no iterator, no budget, one type.</summary>
public sealed class NumbersBinding : LuaObjectBinding<List<double>>, ILuaBinding<NumbersBinding>
{
    private NumbersBinding(LuaEngine engine)
        : base(engine, "numbers")
    {
        DefineMetamethod("__len", (ref c) => c.Return(Self(ref c).Count));
    }

    public static NumbersBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetItem(List<double> self, LuaValue key) =>
        key.TryGetNumber(out var i) && i >= 1 && i <= self.Count ? self[(int)i - 1] : default(LuaValue);

    protected override void SetItem(List<double> self, LuaValue key, LuaAssignment value) =>
        self[(int)key.AsNumber() - 1] = value.Convert<double>();
}

/// <summary>
/// What scripts do with a host's list of 1,000 numbers and dictionary of 100 entries (D-088): through a view, through a
/// binding by hand, and with an ordinary Lua table of the same content.
/// </summary>
[MemoryDiagnoser]
public class CollectionViewBenchmarks
{
    private const string Sum = "local s = 0 for i = 1, #v do s = s + v[i] end return s";
    private const string Assign = "for i = 1, #v do v[i] = i end";
    private const string Entries = "local s = 0 for i = 1, 100 do s = s + d.rope + d.lamp + d.tent end return s";
    private const string AssignEntry = "for i = 1, 100 do d.rope = i d.lamp = i d.tent = i end";

    private readonly LuaEngine _engine = new();
    private readonly List<double> _numbers = [.. Enumerable.Range(1, 1000).Select(i => i * 0.5)];
    private readonly Dictionary<string, double> _stock = new() { ["rope"] = 1, ["lamp"] = 2, ["tent"] = 3 };
    private LuaValue _view, _byHand, _table, _stockView, _stockTable;
    private LuaFunction _sum = null!, _iterate = null!, _iterateTable = null!, _assign = null!, _append = null!, _appendTable = null!, _entries = null!, _assignEntry = null!;

    [GlobalSetup]
    public void Setup()
    {
        _engine.Open(LuaLibraries.Safe);
        for (var i = 3; i < 100; i++)
        {
            _stock["k" + i] = i;
        }

        _view = LuaListViewMarshaler<List<double>, double, LuaValueMarshaler<double>>.ToLua(_engine, _numbers);
        _byHand = _engine.Binding<NumbersBinding>().ToLua(_numbers);
        _table = LuaListMarshaler<double, LuaValueMarshaler<double>>.ToLua(_engine, _numbers);
        _stockView = LuaDictionaryViewMarshaler<Dictionary<string, double>, string, double, LuaStringMarshaler, LuaValueMarshaler<double>>.ToLua(_engine, _stock);
        _stockTable = LuaDictionaryMarshaler<string, double, LuaStringMarshaler, LuaValueMarshaler<double>>.ToLua(_engine, _stock);
        _sum = Load("v", Sum);
        _iterate = Load("v", "local s = 0 for i, x in v:iter() do s = s + x end return s");
        _iterateTable = Load("v", "local s = 0 for i, x in ipairs(v) do s = s + x end return s");
        _assign = Load("v", Assign);
        _append = Load("v", "for i = 1, 1000 do v[#v + 1] = i end for i = 1, 1000 do v:remove() end");
        _appendTable = Load("v", "local remove = table.remove for i = 1, 1000 do v[#v + 1] = i end for i = 1, 1000 do remove(v) end");
        _entries = Load("d", Entries);
        _assignEntry = Load("d", AssignEntry);
    }

    private LuaFunction Load(string parameter, string source) =>
        ((LuaLoadResult.Loaded)_engine.Load($"local {parameter} = ... {source}", "=bench")).Function;

    private LuaValue Call(LuaFunction function, LuaValue argument) => _engine.Call(function, argument);

    [Benchmark]
    public LuaValue SumView() => Call(_sum, _view);

    [Benchmark]
    public LuaValue SumByHand() => Call(_sum, _byHand);

    [Benchmark]
    public LuaValue SumTable() => Call(_sum, _table);

    [Benchmark]
    public LuaValue IterateView() => Call(_iterate, _view);

    [Benchmark]
    public LuaValue IterateTable() => Call(_iterateTable, _table);

    [Benchmark]
    public LuaValue AssignView() => Call(_assign, _view);

    [Benchmark]
    public LuaValue AssignByHand() => Call(_assign, _byHand);

    [Benchmark]
    public LuaValue AssignTable() => Call(_assign, _table);

    [Benchmark]
    public LuaValue AppendAndRemoveView() => Call(_append, _view);

    [Benchmark]
    public LuaValue AppendAndRemoveTable() => Call(_appendTable, _table);

    [Benchmark]
    public LuaValue ReadEntriesView() => Call(_entries, _stockView);

    [Benchmark]
    public LuaValue ReadEntriesTable() => Call(_entries, _stockTable);

    [Benchmark]
    public LuaValue AssignEntriesView() => Call(_assignEntry, _stockView);

    [Benchmark]
    public LuaValue AssignEntriesTable() => Call(_assignEntry, _stockTable);
}
