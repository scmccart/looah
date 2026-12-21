using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples;

// Samples for the type-coverage spike (openspec/changes/archive/2026-12-21-spike-interop-type-coverage). Each type exercises one
// row of the coverage matrix in RESULTS-coverage.md.

/// <summary>Overloads Lua tells apart by argument count and refined tag (design D1).</summary>
[LuaObject]
public partial class Overloads
{
    [LuaMember("f")] public string F(int x) => "int";

    [LuaMember("f")] public string F(long x) => "long";

    [LuaMember("f")] public string F(double x) => "double";

    [LuaMember("f")] public string F(char c) => "char";

    [LuaMember("f")] public string F(string s) => "string";

    [LuaMember("f")] public string F(bool b) => "bool";

    [LuaMember("f")] public string F(Item item) => "shape";

    [LuaMember("f")] public string F(List<int> list) => "collection";

    [LuaMember("f")] public string F(LuaTable table) => "table";

    [LuaMember("f")] public string F(Player p) => "player";

    [LuaMember("f")] public string F(int a, int b) => "int,int";

    [LuaMember("f")] public string F(string a, double b) => "string,double";

    // Optional and params widen arity: g() and g(x) go to the first, g(x, y, ...) to the second.
    [LuaMember("g")] public string G(int x = 7) => $"opt:{x}";

    [LuaMember("g")] public string G(int x, int y, params int[] rest) => $"params:{x + y + rest.Sum()}";
}

/// <summary>ref/out as extra results, params as varargs, optional parameters as defaults (design D4).</summary>
[LuaObject]
public partial class Shapes
{
    [LuaMember("divmod")]
    public int DivMod(int a, int b, out int remainder)
    {
        remainder = a % b;
        return a / b;
    }

    [LuaMember("tryParse")]
    public bool TryParse(string s, out int value) => int.TryParse(s, out value);

    [LuaMember("bump")]
    public void Bump(ref int x, int by = 1) => x += by;

    [LuaMember("swap")]
    public void Swap(ref string a, ref string b) => (a, b) = (b, a);

    [LuaMember("sum")]
    public double Sum(params double[] xs) => xs.Sum();

    [LuaMember("join")]
    public string Join(string separator, params ReadOnlySpan<string> parts) => string.Join(separator, parts);

    [LuaMember("greet")]
    public string Greet(string name, string greeting = "hello", int times = 1, Color color = Color.Green) =>
        string.Join(" ", Enumerable.Repeat($"{greeting} {name}", times)) + $" ({color})";
}

/// <summary>Spans filled from Lua tables through pooled buffers; <c>Span&lt;T&gt;</c> writes back (design D4).</summary>
[LuaObject]
public partial class Spans
{
    [LuaMember("total")]
    public double Total(ReadOnlySpan<double> xs)
    {
        var t = 0.0;
        foreach (var x in xs) t += x;
        return t;
    }

    [LuaMember("scale")]
    public void Scale(Span<double> xs, double k)
    {
        for (var i = 0; i < xs.Length; i++) xs[i] *= k;
    }

    [LuaMember("sort")]
    public void Sort(Span<int> xs) => xs.Sort();

    [LuaMember("count")]
    public int Count(ReadOnlySpan<string> words, char letter)
    {
        var n = 0;
        foreach (var w in words) n += w.Count(c => c == letter);
        return n;
    }
}

/// <summary>Generic methods closed at build time; Lua names the instantiation (design D2).</summary>
[LuaObject]
public partial class Generics
{
    [LuaMember("parse")]
    [LuaGeneric(typeof(int))]
    [LuaGeneric(typeof(double))]
    [LuaGeneric(typeof(bool))]
    public T Parse<T>(string s)
        where T : IParsable<T> => T.Parse(s, null);

    [LuaMember("pair")]
    [LuaGeneric(typeof(int), typeof(string))]
    [LuaGeneric(typeof(string), typeof(string))]
    public string Pair<TA, TB>(TA a, TB b) => $"{typeof(TA).Name}:{a}/{typeof(TB).Name}:{b}";

    [LuaMember("make")]
    [LuaGeneric(typeof(Vec))]
    [LuaGeneric(typeof(Player))]
    public static T Make<T>()
        where T : new() => new();
}

/// <summary>An enum Lua sees as a table of names: <c>Color.Red</c> (task 3.1).</summary>
[LuaEnum]
public enum Color
{
    Red = 1,
    Green = 2,
    Blue = 4,
}

/// <summary>Constructors, static methods and static properties on a class table (task 3.1).</summary>
[LuaObject]
public partial class Vec
{
    [LuaMember("new")]
    public Vec()
    {
    }

    [LuaMember("new")]
    public Vec(double x, double y)
    {
        X = x;
        Y = y;
    }

    [LuaMember("x")] public double X { get; set; }

    [LuaMember("y")] public double Y { get; set; }

    [LuaMember("zero")] public static Vec Zero => new();

    [LuaMember("count")] public static int Created { get; set; }

    [LuaMember("dot")] public static double Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y;

    [LuaMember("length")] public double Length() => Math.Sqrt(X * X + Y * Y);

    [LuaMember("tint")] public Color Tint { get; set; } = Color.Red;
}

/// <summary>Collections copied (the default) or passed as live views (design D3).</summary>
[LuaObject]
public partial class Inventory
{
    /// <summary>Copied: Lua gets a fresh table each read and writes replace the list.</summary>
    [LuaMember("copy")] public List<string> Copy { get; set; } = ["sword", "shield"];

    /// <summary>A view: Lua indexes the live list.</summary>
    [LuaMember("items"), LuaCollectionView] public List<string> Items { get; } = ["sword", "shield"];

    [LuaMember("counts"), LuaCollectionView] public Dictionary<string, int> Counts { get; } = new() { ["arrows"] = 20 };

    /// <summary>An interface property always crosses as a view: there's no concrete type to copy into.</summary>
    [LuaMember("tags")] public IList<int> Tags { get; } = new List<int> { 1, 2, 3 };

    [LuaMember("total")] public int Total(IDictionary<string, int> counts) => counts.Values.Sum();
}

/// <summary>Delegates and events (task 3.3).</summary>
[LuaObject]
public partial class Emitter
{
    public event Action<string, int>? Damaged;

    [LuaMember("damaged")]
    public event Action<string, int>? DamagedAlias
    {
        add => Damaged += value;
        remove => Damaged -= value;
    }

    [LuaMember("onScore")]
    public Func<int, int>? Scorer { get; set; }

    [LuaMember("hit")]
    public void Hit(string source, int amount) => Damaged?.Invoke(source, amount);

    [LuaMember("score")]
    public int Score(int raw) => Scorer?.Invoke(raw) ?? raw;

    [LuaMember("apply")]
    public int Apply(Func<int, int> f, int x) => f(x);

    [LuaMember("doubler")]
    public Func<int, int> Doubler => x => x * 2;

    public int HandlerCount => Damaged?.GetInvocationList().Length ?? 0;
}

/// <summary>A value-like object that opts out of the identity cache (design D5).</summary>
[LuaObject(Identity = false)]
public partial class Token
{
    [LuaMember("id")] public int Id { get; set; }
}

/// <summary>An object with <c>__gc</c>: the handler runs on the host thread when the queue is pumped (design D5).</summary>
[LuaObject]
public partial class Resource
{
    public static int Collected;

    /// <summary>The thread the last <c>__gc</c> ran on, so a test can check it wasn't the finalizer thread.</summary>
    public static int LastThread;

    [LuaMember("name")] public string Name { get; set; } = "";

    /// <summary>Lets a test build a Lua table &lt;-&gt; .NET object cycle.</summary>
    [LuaMember("data")] public LuaTable? Data { get; set; }

    [LuaMetamethod(LuaMetamethods.Gc)]
    public static void Release(Resource r)
    {
        LastThread = Environment.CurrentManagedThreadId;
        Interlocked.Increment(ref Collected);
    }
}
