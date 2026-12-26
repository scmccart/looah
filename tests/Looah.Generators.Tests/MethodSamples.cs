namespace Looah.Generators.Tests;

// Methods of each shape, which GeneratedMethodTests calls from scripts. Each overload says which one it is.

public enum Side : byte
{
    Left,
    Right,
}

public class ToolBase
{
    public virtual string Use(double amount) => "base";

    protected virtual string Guard(double amount) => "base";
}

[LuaObject]
public partial class Tool : ToolBase
{
    public LuaEngine? Engine { get; init; }

    public double Total { get; private set; }

    public string[]? Kept { get; private set; }

    // Declared from the widest to the narrowest, which isn't the order they are tried in.
    [LuaMember]
    public string Kind(LuaValue value) => "value " + value.TypeName;

    [LuaMember]
    public string Kind(LuaTable value) => "table";

    [LuaMember]
    public string Kind(Dictionary<string, int> value) => "dictionary " + value.Count;

    [LuaMember]
    public string Kind(List<int> value) => "list " + value.Count;

    [LuaMember]
    public string Kind(double value) => "double";

    [LuaMember]
    public string Kind(long value) => "long";

    [LuaMember]
    public string Kind(int value) => "int";

    [LuaMember]
    public string Kind(string value) => "string";

    [LuaMember]
    public string Kind(char value) => "char";

    [LuaMember]
    public string Kind(bool value) => "bool";

    [LuaMember]
    public string Kind(Tool value) => "tool";

    [LuaMember]
    public string Kind(PowerTool value) => "power tool";

    [LuaMember]
    public string Kind(LuaFunction value) => "function";

    [LuaMember]
    public string Kind(LuaUserdata value) => "userdata";

    [LuaMember]
    public string Add(string name) => $"{name}";

    [LuaMember]
    public string Add(string name, int count) => $"{name} x{count}";

    [LuaMember]
    public string Add(string name, bool sure) => $"{name} {sure}";

    [LuaMember]
    public string Add(string first, string second, params string[] others) => $"{first}+{second}+{others.Length}";

    [LuaMember]
    public string Pick(int index) => $"index {index}";

    [LuaMember]
    public string Pick(string name) => $"name {name}";

    [LuaMember]
    public string Fill(double amount = 2.5, string unit = "l", Side? side = Side.Right, Tool? into = null) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{amount} {unit} {side?.ToString() ?? "none"} {into is null}");

    [LuaMember]
    public string Defaults(int a = -1, float b = float.NaN, ulong c = ulong.MaxValue, decimal d = 1.5m, char e = '\'', Point f = default, string? g = "\"", ReadOnlySpan<char> h = default, ReadOnlySpan<byte> i = default, ReadOnlySpan<int> j = default) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{a} {b} {c} {d} {e} {f.X} {g} {h.Length} {i.Length} {j.Length}");

    [LuaMember]
    public bool TryGet(string key, out int value, out string? text)
    {
        value = key.Length;
        text = key.Length > 1 ? key : null;
        return value > 1;
    }

    [LuaMember]
    public void Advance(ref int position, in double by, ref string? label)
    {
        position += (int)by;
        label = label is null ? "new" : null;
    }

    [LuaMember]
    public double Sum(params double[] values) => Total = values.Sum();

    [LuaMember]
    public string Join(string separator, params ReadOnlySpan<string?> parts) => string.Join(separator, parts);

    [LuaMember]
    public void Keep(params string[] values) => Kept = values;

    [LuaMember]
    public double Add(ReadOnlySpan<double> values)
    {
        var sum = 0.0;
        foreach (var value in values)
        {
            sum += value;
        }

        return sum;
    }

    [LuaMember]
    public int Scale(Span<double> values, double by)
    {
        for (var i = 0; i < values.Length; i++)
        {
            values[i] *= by;
        }

        return by == 0 ? throw new InvalidOperationException("scaled by zero") : values.Length;
    }

    [LuaMember]
    public int Measure(ReadOnlySpan<char> text, ReadOnlySpan<byte> bytes) => (text.Length * 100) + bytes.Length;

    [LuaMember]
    public string Tags([LuaMarshal(typeof(BracketMarshaler))] ReadOnlySpan<string> tags, [LuaMarshal(typeof(BracketMarshaler))] params string[] more) => string.Join("", tags) + string.Join("", more);

    // Calls Lua while it has a buffer.
    [LuaMember]
    public double Each(Span<double> values, LuaFunction function)
    {
        foreach (ref var value in values)
        {
            value = Engine!.Invoke<double, double>(function, value);
        }

        return values.Length;
    }

    [LuaMember]
    public string SortOf(PocketView value) => "view";

    [LuaMember]
    public string SortOf(Dictionary<string, int> value) => "dictionary";

    [LuaMember]
    public string SortOf(List<int> value) => "list";

    [LuaMember]
    public string Only(int[] value) => "list";

    [LuaMember]
    public string Only(Pocket value) => "pocket";

    // C# prefers this to the marked method below, but for the cast in the binding.
    public string Use(object amount) => "object";

    // It can't prefer this one, for a number.
    public string Guard(string amount) => "string";

    [LuaMember]
    public override string Use(double amount) => "override";

    [LuaMember]
    protected override string Guard(double amount) => "override";

    [LuaMetamethod(LuaMetamethod.Mul)]
    public static string operator *(Tool a, double b) => "tool*number";

    [LuaMetamethod(LuaMetamethod.Mul)]
    public static string operator *(double a, Tool b) => "number*tool";

    [LuaMetamethod(LuaMetamethod.Mul)]
    public static string Times(Tool a, Tool b) => "tool*tool";

    [LuaMetamethod(LuaMetamethod.Call)]
    public static string Run(Tool tool) => "run";

    [LuaMetamethod(LuaMetamethod.Call)]
    public static string Run(Tool tool, string how, out int code)
    {
        code = how.Length;
        return "run " + how;
    }
}

[LuaObject]
public sealed partial class PowerTool : Tool;

[LuaTable]
public readonly partial record struct Pocket(double Depth);

[LuaTableView]
public readonly partial struct PocketView
{
    public partial double Depth { get; }
}

/// <summary>Methods that allocate nothing themselves.</summary>
[LuaObject]
public sealed partial class QuietTool
{
    [LuaMember]
    public int Take(int value) => value;

    [LuaMember]
    public double Take(double value) => value;

    [LuaMember]
    public bool Take(bool value) => value;

    [LuaMember]
    public QuietTool Take(QuietTool value) => value;

    [LuaMember]
    public int Take(int a, int b) => a + b;

    [LuaMember]
    public int Take(int a, bool b) => b ? a : 0;

    [LuaMember]
    public int Take(ReadOnlySpan<double> values) => values.Length;

    // A list is tried as the first, and refused for what is in it.
    [LuaMember]
    public double Choose(Pocket value) => value.Depth;

    [LuaMember]
    public double Choose(ReadOnlySpan<double> values) => values.Length;

    [LuaMember]
    public void Double(Span<double> values, double by = 2)
    {
        foreach (ref var value in values)
        {
            value *= by;
        }
    }

    [LuaMember]
    public int Split(out int half, int value = 3)
    {
        half = value / 2;
        return value;
    }

    [LuaMember]
    public double Sum(params ReadOnlySpan<double> values) => values.Length;

    [LuaMember]
    public double Swap(double a, double b) => b - a;

    [LuaMember]
    public double Swap(double a, double b, double c) => a + b + c;
}

/// <summary>Keeps what scripts give it.</summary>
[LuaObject]
public sealed partial class Hoarder
{
    private readonly List<string> _kept = [];
    private int _depth;

    public LuaEngine? Engine { get; init; }

    /// <summary>The most calls that held a span at once.</summary>
    public int Deepest { get; private set; }

    [LuaMember]
    public IList<string> Names { get; } = new List<string>();

    [LuaMember]
    public double Numbers(ReadOnlySpan<double> values, LuaFunction then)
    {
        Call(then);
        return values[0];
    }

    [LuaMember]
    public string Texts(ReadOnlySpan<string> values, LuaFunction then)
    {
        Call(then);
        return values[0];
    }

    private void Call(LuaFunction function)
    {
        Deepest = Math.Max(Deepest, ++_depth);
        Engine!.Call(function);
        _depth--;
    }

    [LuaMember]
    public void Keep(params string[] values) => _kept.AddRange(values);

    [LuaMember]
    public void KeepRest(params ReadOnlySpan<string> values) => _kept.AddRange(values);

    [LuaMember]
    public void KeepList(ReadOnlySpan<string> values) => _kept.AddRange(values);
}

/// <summary>A class the host doesn't own, with a method in several classes.</summary>
public class Gauge
{
    public virtual string Read(int channel) => "base int";

    public string Read(string name) => "base string";

    public string Reset() => "reset";

    public string Reset(int to) => "reset to";
}

public class FineGauge : Gauge
{
    public override string Read(int channel) => "fine int";

    public string Read(object any) => "object";

    public string Read(bool all) => "fine bool";
}

[LuaBinding(typeof(FineGauge))]
[LuaInclude(nameof(FineGauge.Read), Parameters = new[] { typeof(int) })]
[LuaInclude(nameof(FineGauge.Read), "read", Parameters = new[] { typeof(string) })]
[LuaInclude(nameof(FineGauge.Read), "read_all", Parameters = new[] { typeof(bool) })]
[LuaInclude(nameof(Gauge.Reset))]
public sealed partial class FineGaugeBinding
{
    [LuaMember]
    private static string Name(Gauge gauge) => "gauge";

    [LuaMember("unused")]
    private static string Unmarked(FineGauge gauge) => Name(gauge);

    // C# would call this one for the marked one.
    private static string Name(FineGauge gauge) => "fine gauge";
}
