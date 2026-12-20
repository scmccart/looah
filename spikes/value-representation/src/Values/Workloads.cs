using System.Runtime.CompilerServices;

namespace Looah.Spikes.Values;

/// <summary>
/// The operations that dominate Lua code, written once and specialised per layout.
/// Benchmarks and the NativeAOT harness both call these, so JIT and AOT time the
/// same code.
/// </summary>
public static class Ops<T>
    where T : struct, IValueOps<T>
{
    /// <summary>A mix of every type: 50% numbers, 10% nil, 10% booleans, 30% references.</summary>
    public static T[] Mixed(int n, int seed)
    {
        var rng = new Random(seed);
        var objs = new object[] { "alpha", "beta", new SpikeTable(), new SpikeFunction(), new SpikeUserdata() };
        var r = new T[n];
        for (var i = 0; i < n; i++)
        {
            var p = rng.Next(100);
            r[i] = p switch
            {
                < 50 => T.FromNumber(rng.Next(-1000, 1000) * 0.5),
                < 60 => T.Nil,
                < 70 => T.FromBool(rng.Next(2) == 0),
                _ => T.FromRef(objs[rng.Next(objs.Length)]),
            };
        }

        return r;
    }

    public static T[] Numbers(int n, int seed)
    {
        var rng = new Random(seed);
        var r = new T[n];
        for (var i = 0; i < n; i++) r[i] = T.FromNumber(rng.Next(-1000, 1000) * 0.25);
        return r;
    }

    /// <summary>Lua <c>ADD</c>: number fast path, else a (never taken here) slow path. Returns a checksum.</summary>
    public static double Arith(T[] regs, int rounds)
    {
        var n = regs.Length;
        for (var round = 0; round < rounds; round++)
        {
            for (var i = 0; i + 2 < n; i++)
            {
                ref readonly var b = ref regs[i + 1];
                ref readonly var c = ref regs[i + 2];
                if (T.IsNumber(b) && T.IsNumber(c))
                    regs[i] = T.FromNumber((T.AsNumber(b) + T.AsNumber(c)) * 0.5);
                else
                    regs[i] = SlowArith(b, c);
            }
        }

        var sum = 0.0;
        foreach (var v in regs) sum += T.IsNumber(v) ? T.AsNumber(v) : 0;
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T SlowArith(in T b, in T c) => T.Nil;

    /// <summary>Lua <c>MOVE</c>: register-to-register copies.</summary>
    public static int Copy(T[] regs, int rounds)
    {
        var n = regs.Length;
        for (var round = 0; round < rounds; round++)
        {
            for (var i = 0; i + 1 < n; i++) regs[i] = regs[i + 1];
            regs[n - 1] = regs[0];
        }

        return T.IsNumber(regs[0]) ? 1 : 0;
    }

    /// <summary>A <c>switch</c> on the type, as the generic paths of every opcode do.</summary>
    public static int Dispatch(T[] values)
    {
        var acc = 0;
        foreach (var v in values)
        {
            acc += T.TypeOf(v) switch
            {
                LuaType.Nil => 1,
                LuaType.Boolean => 2,
                LuaType.Number => 3,
                LuaType.String => 5,
                LuaType.Table => 7,
                LuaType.Function => 11,
                _ => 13,
            };
        }

        return acc;
    }

    /// <summary>Conditional jumps test truthiness constantly.</summary>
    public static int Truthy(T[] values)
    {
        var acc = 0;
        foreach (var v in values)
            if (T.IsTruthy(v)) acc++;
        return acc;
    }

    /// <summary>Store doubles into a value array and read them back (table array parts, register files).</summary>
    public static double StoreLoad(double[] src, T[] dst)
    {
        for (var i = 0; i < src.Length; i++) dst[i] = T.FromNumber(src[i]);
        var sum = 0.0;
        for (var i = 0; i < dst.Length; i++) sum += T.AsNumber(dst[i]);
        return sum;
    }

    /// <summary>Values as hash keys: lookups of number and string keys.</summary>
    public static int Hashing(Dictionary<T, int> table, T[] keys)
    {
        var acc = 0;
        foreach (var k in keys)
            if (table.TryGetValue(k, out var v)) acc += v;
        return acc;
    }

    public static (Dictionary<T, int> Table, T[] Keys) HashSetup(int n, int seed)
    {
        var rng = new Random(seed);
        var table = new Dictionary<T, int>();
        var keys = new T[n];
        for (var i = 0; i < n; i++)
        {
            var k = (i % 2 == 0) ? T.FromNumber(i) : T.FromRef("key" + i);
            table[k] = i;
        }

        for (var i = 0; i < n; i++)
        {
            var j = rng.Next(n * 2); // about half miss
            keys[i] = (j % 2 == 0) ? T.FromNumber(j) : T.FromRef("key" + j);
        }

        return (table, keys);
    }

    /// <summary>
    /// The deciding workload: a 256-register file driven by a fixed op stream,
    /// 60% arithmetic, 20% table-key hashing, 20% string concatenation.
    /// Returns a checksum that must be identical for every layout.
    /// </summary>
    public static long Synthetic(int ops, int seed)
    {
        const int regCount = 256;
        var regs = new T[regCount];
        for (var i = 0; i < regCount; i++) regs[i] = T.FromNumber(i);
        var table = new Dictionary<T, T>();
        var strings = new[] { "a", "bc", "def", "ghij" };
        var rng = new Random(seed);
        long checksum = 0;
        for (var op = 0; op < ops; op++)
        {
            var kind = rng.Next(10);
            var a = rng.Next(regCount);
            var b = rng.Next(regCount);
            var c = rng.Next(regCount);
            if (kind < 6)
            {
                ref readonly var vb = ref regs[b];
                ref readonly var vc = ref regs[c];
                if (T.IsNumber(vb) && T.IsNumber(vc))
                {
                    var r = T.AsNumber(vb) + T.AsNumber(vc);
                    regs[a] = T.FromNumber(r > 1e6 || r < -1e6 ? r * 1e-6 : r);
                }
                else
                {
                    regs[a] = T.FromNumber(a);
                }
            }
            else if (kind < 8)
            {
                // t[k] = v, then read t[k'] — keys are numbers or interned-by-content strings.
                var key = (b % 3 == 0) ? T.FromRef(strings[b & 3]) : T.FromNumber(b & 63);
                table[key] = regs[c];
                var probe = (c % 3 == 0) ? T.FromRef(strings[c & 3]) : T.FromNumber(c & 63);
                if (table.TryGetValue(probe, out var got)) checksum += (long)T.TypeOf(got) + 1;
            }
            else
            {
                // s = s1 .. s2, kept in a register so it survives for a while.
                var s = string.Concat(strings[b & 3], strings[c & 3]);
                regs[a] = T.FromRef(s);
                checksum += s.Length;
            }
        }

        foreach (var v in regs)
            checksum = checksum * 31 + (T.IsNumber(v) ? (long)T.AsNumber(v) : (long)T.TypeOf(v));
        return checksum;
    }
}

/// <summary>String operations, specialised per representation.</summary>
public static class StringOps<TStr>
    where TStr : ILuaStringRep<TStr>
{
    public static TStr[] Corpus(int n)
    {
        var words = new[] { "hello", "wörld", "naïve", "Lua", "ünïcödé", "x", "player_name", "\u00e9t\u00e9" };
        var r = new TStr[n];
        for (var i = 0; i < n; i++) r[i] = TStr.FromDotNet(words[i % words.Length] + (i % 17));
        return r;
    }

    public static int Concat(TStr[] corpus)
    {
        var total = 0;
        for (var i = 0; i + 1 < corpus.Length; i++) total += TStr.Length(TStr.Concat(corpus[i], corpus[i + 1]));
        return total;
    }

    public static int Hash(TStr[] corpus)
    {
        var acc = 0;
        foreach (var s in corpus) acc ^= s.GetHashCode();
        return acc;
    }

    public static int Compare(TStr[] a, TStr[] b)
    {
        var eq = 0;
        for (var i = 0; i < a.Length; i++)
            if (a[i].Equals(b[i])) eq++;
        return eq;
    }

    public static int AsKey(Dictionary<TStr, int> table, TStr[] keys)
    {
        var acc = 0;
        foreach (var k in keys)
            if (table.TryGetValue(k, out var v)) acc += v;
        return acc;
    }

    public static int RoundTripDotNet(string[] texts)
    {
        var acc = 0;
        foreach (var t in texts) acc += TStr.ToDotNet(TStr.FromDotNet(t)).Length;
        return acc;
    }

    /// <summary>The 20%-string share of the synthetic workload, per representation: build, hash, look up.</summary>
    public static long Workload(int ops, int seed)
    {
        var rng = new Random(seed);
        var parts = Corpus(16);
        var table = new Dictionary<TStr, int>();
        var regs = new TStr[64];
        for (var i = 0; i < regs.Length; i++) regs[i] = parts[i % parts.Length];
        long checksum = 0;
        for (var op = 0; op < ops; op++)
        {
            var a = rng.Next(regs.Length);
            var b = rng.Next(parts.Length);
            switch (rng.Next(3))
            {
                case 0:
                    var s = TStr.Concat(parts[b], parts[rng.Next(parts.Length)]);
                    regs[a] = TStr.Length(s) > 40 ? parts[b] : s;
                    break;
                case 1:
                    table[regs[a]] = op;
                    break;
                default:
                    if (table.TryGetValue(regs[a], out var v)) checksum += v & 7;
                    checksum += TStr.Length(regs[a]);
                    break;
            }
        }

        return checksum;
    }
}
