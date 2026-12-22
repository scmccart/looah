namespace Looah.Runtime.Tests;

/// <summary>Paths that must not allocate in steady state (engine R5, testing R5).</summary>
public class AllocationTests
{
    [Fact]
    public void Scalars()
    {
        var values = new LuaValue[1_000_000];
        Work(values);   // warm up, so tiering and statics are done before measuring

        var before = GC.GetAllocatedBytesForCurrentThread();
        var equal = Work(values);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(equal > 0);
    }

    [Fact]
    public void Shared_strings_and_number_text()
    {
        var cache = new StringCache();
        var a = cache.Get("pre");
        var b = cache.Get("fix");
        Span<byte> buffer = stackalloc byte[NumberFormatter.MaxLength];
        StringWork(cache, a, b, buffer);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var total = StringWork(cache, a, b, buffer);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(total > 0);
    }

    // lua-tables: a { x = …, y = …, z = … } record takes at most 176 bytes. A constructor presizes its record part.
    [Fact]
    public void Records()
    {
        var tree = new ShapeTree();
        LuaString x = LuaString.FromString("x"), y = LuaString.FromString("y"), z = LuaString.FromString("z");
        const int Count = 1_000_000;
        var keep = new LuaTable[Count];
        Make(tree, keep, x, y, z, 1000);   // warm up, and create the shapes

        var before = GC.GetAllocatedBytesForCurrentThread();
        Make(tree, keep, x, y, z, Count);
        var perTable = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)Count;

        Assert.True(perTable <= 176, $"{perTable:F1} bytes per record");
        Assert.True(keep[Count - 1].IsShaped);
        Assert.Equal(3, keep[Count - 1].Count());

        static void Make(ShapeTree tree, LuaTable[] keep, LuaString x, LuaString y, LuaString z, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var t = new LuaTable(tree, 0, 3);
                t[x] = i;
                t[y] = i + 1;
                t[z] = i + 2;
                keep[i] = t;
            }
        }
    }

    private static int Work(LuaValue[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = (i & 3) switch
            {
                0 => new LuaValue(i * 0.5),
                1 => LuaValue.True,
                2 => LuaValue.Nil,
                _ => new LuaValue(double.NaN),
            };
        }

        var equal = 0;
        for (var i = 1; i < values.Length; i++)
        {
            var v = values[i];
            if (v == values[i - 1] || v.Equals(values[i - 1]) || v.IsTruthy || v.Type == LuaType.Number || v.GetHashCode() == 7)
            {
                equal++;
            }
        }

        return equal;
    }

    private static int StringWork(StringCache cache, LuaString a, LuaString b, Span<byte> buffer)
    {
        var total = 0;
        for (var i = 0; i < 10_000; i++)
        {
            // Already in the cache after the warm-up: a hit allocates nothing.
            total += cache.Concat(a, b).Length;
            total += cache.Get("prefix"u8).Length;
            total += NumberFormatter.Format(i * 0.25, buffer);
            total += LuaString.Empty.TryParseNumber(out _) ? 0 : 1;
            total += a.Equals(b) ? 0 : 1;
        }

        return total;
    }
}
