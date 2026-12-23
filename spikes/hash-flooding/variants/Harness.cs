// Compiled into each variant, so that the same code drives both.
using System.Diagnostics;
using System.Text;

namespace Looah;

/// <summary>What the spike's probes, tests and benchmarks do with one variant of looah.</summary>
public sealed class Harness
{
    private readonly LuaEngine _engine;
    private readonly LuaValue _bench;

    private Harness(LuaEngine engine, LuaValue bench)
    {
        _engine = engine;
        _bench = bench;
    }

    /// <summary>A bench script's global <c>bench</c>, loaded.</summary>
    public static Harness Script(string source)
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Call(((LuaLoadResult.Loaded)engine.Load(source, "=bench")).Function);
        return new Harness(engine, engine.Globals[engine.CreateString("bench")]);
    }

    public double Bench() => _engine.Call(_bench).AsNumber();

    /// <summary>Runs an attack script; returns its result and the milliseconds from its call of START.</summary>
    public static (string Result, double Milliseconds) Attack(string source, int n, string mode, string? attack = null)
    {
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Debug);
        var clock = new Stopwatch();
        engine.Globals[engine.CreateString("N")] = n;
        engine.Globals[engine.CreateString("MODE")] = engine.CreateString(mode);
        if (attack is not null)
        {
            engine.Globals[engine.CreateString("ATTACK")] = engine.CreateString(attack);
        }

        engine.Globals[engine.CreateString("START")] = engine.CreateFunction("START", (ref LuaCallContext _) =>
        {
            clock.Restart();
            return 0;
        });
        var loaded = engine.Load(source, "=attack");
        if (loaded is not LuaLoadResult.Loaded ok)
        {
            return (loaded.ToString()!, 0);
        }

        var result = engine.Call(ok.Function);
        return (result.ToString()!, clock.Elapsed.TotalMilliseconds);
    }

    /// <summary>Compiles and loads a chunk; returns the milliseconds.</summary>
    public static double Compile(string source)
    {
        using var engine = new LuaEngine();
        var clock = Stopwatch.StartNew();
        var loaded = engine.Load(source, "=compile");
        var ms = clock.Elapsed.TotalMilliseconds;
        return loaded is LuaLoadResult.Loaded ? ms : throw new InvalidOperationException(loaded.ToString());
    }

    /// <summary>The keys an ordinary table gives in order, after a run of writes; a null value removes. Checks the bound on the way.</summary>
    public static List<string> Order(IEnumerable<(object Key, double? Value)> writes, bool weak = false)
    {
        var t = new LuaTable();
        if (weak)
        {
            var mode = new LuaTable();
            mode[LuaString.FromString("__mode")] = LuaString.FromString("k");
            t.Metatable = mode;
        }

        foreach (var (key, value) in writes)
        {
            t[ToKey(key)] = value is { } v ? v : LuaValue.Nil;
        }

        return [.. t.Select(e => e.Key.ToString() + "=" + e.Value.ToString())];
    }

    public static object MakeKeys(byte[][] keys) => keys.Select(k => new LuaValue(LuaString.Create(k))).ToArray();

    public static object MakeKeys(double[] keys) => keys.Select(k => new LuaValue(k)).ToArray();

    /// <summary>Inserts every key and looks each up.</summary>
    public static double FillAndRead(object keys)
    {
        var t = new LuaTable();
        var array = (LuaValue[])keys;
        for (var i = 0; i < array.Length; i++)
        {
            t[array[i]] = i;
        }

        double sum = 0;
        foreach (var key in array)
        {
            sum += t.RawGet(key).AsNumber();
        }

        return sum;
    }

    /// <summary>Looks keys up in a table that has them.</summary>
    public static object MakeTable(object keys)
    {
        var t = new LuaTable();
        foreach (var key in (LuaValue[])keys)
        {
            t[key] = 1;
        }

        return t;
    }

    public static double Read(object table, object keys)
    {
        var t = (LuaTable)table;
        double sum = 0;
        foreach (var key in (LuaValue[])keys)
        {
            sum += t.RawGet(key).AsNumber();
        }

        return sum;
    }

    /// <summary>Adds and removes keys in a window of 300, as TableBenchmarks' churn.</summary>
    public static double Churn(object keys)
    {
        var names = (LuaValue[])keys;
        var t = new LuaTable();
        double sum = 0;
        for (var i = 0; i < 100_000; i++)
        {
            t[names[i % names.Length]] = i;
            if (i >= 300)
            {
                t[names[(i - 300) % names.Length]] = LuaValue.Nil;
            }

            sum += t.RawGet(names[i % names.Length]).AsNumber();
        }

        return sum;
    }

    /// <summary>How many of these constants the string cache pins.</summary>
    public static int Pinned(IEnumerable<string> constants)
    {
        var cache = new StringCache();
        var owner = new object();
        foreach (var c in constants)
        {
            cache.Pin(Encoding.UTF8.GetBytes(c), owner);
        }

        GC.KeepAlive(owner);
        return cache.PinnedCount;
    }

    /// <summary>The bytes a string of this length takes.</summary>
    public static long StringSize(int length)
    {
        var bytes = new byte[length];
        LuaString.Create(bytes);
        var before = GC.GetAllocatedBytesForCurrentThread();
        LuaString.Create(bytes);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public static int HashOf(object key) => LuaTable.Hash(ToKey(key));

    

    private static LuaValue ToKey(object key) => key switch
    {
        byte[] b => LuaString.Create(b),
        string s => LuaString.FromString(s),
        double d => d,
        int i => i,
        bool b => b,
        _ => throw new ArgumentException(key.GetType().Name),
    };
}
