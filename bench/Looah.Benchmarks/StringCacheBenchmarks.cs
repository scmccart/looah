using System.Runtime.InteropServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Looah.Benchmarks;

/// <summary>
/// D-010's open question (add-values-and-strings design D2): the engine's bounded string cache at 1,024 to 16,384
/// recent entries, against a weak intern table that shares every short string and lets the GC release it.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>Field</c>: keys made by concatenation (<c>"field" .. i % 64</c>) looked up in a dictionary keyed by
/// pinned constants, as <c>t[prefix .. i]</c> does.</item>
/// <item><c>Concat</c>: <c>"k" .. i % 1000</c>, a working set of 1,000 distinct strings.</item>
/// <item><c>CreateDrop</c>: 100,000 strings never seen again, then a collection.</item>
/// </list>
/// </remarks>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class StringCacheBenchmarks
{
    private const int Operations = 100_000;

    private IStrings _strings = null!;
    private LuaString _field = null!;
    private LuaString[] _suffixes = [];
    private Dictionary<LuaString, int> _table = [];
    private int _round;

    [Params("Cache1024", "Cache4096", "Cache16384", "WeakIntern")]
    public string Kind { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _strings = Kind switch
        {
            "Cache1024" => new Cached(1024),
            "Cache4096" => new Cached(4096),
            "Cache16384" => new Cached(16384),
            "WeakIntern" => new WeakIntern(),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };
        _field = _strings.Pin("field"u8);
        _suffixes = Enumerable.Range(0, 1000).Select(i => _strings.Get(Encoding.ASCII.GetBytes(i.ToString()))).ToArray();
        _table = [];
        for (var i = 0; i < 64; i++)
        {
            _table[_strings.Pin(Encoding.ASCII.GetBytes("field" + i))] = i;
        }
    }

    [Benchmark, BenchmarkCategory("field")]
    public int Field()
    {
        var sum = 0;
        for (var i = 0; i < Operations; i++)
        {
            sum += _table[_strings.Concat(_field, _suffixes[i & 63])];
        }

        return sum;
    }

    [Benchmark, BenchmarkCategory("concat")]
    public int Concat()
    {
        var k = _strings.Get("k"u8);
        var sum = 0;
        for (var i = 0; i < Operations; i++)
        {
            sum += _strings.Concat(k, _suffixes[i % 1000]).Length;
        }

        return sum;
    }

    [Benchmark, BenchmarkCategory("create-drop")]
    public int CreateDrop()
    {
        Span<byte> buffer = stackalloc byte[16];
        buffer[0] = (byte)'u';
        var sum = 0;
        var round = _round++ * Operations;
        for (var i = 0; i < Operations; i++)
        {
            (round + i).TryFormat(buffer[1..], out var written);
            sum += _strings.Get(buffer[..(written + 1)]).Length;
        }

        GC.Collect();
        return sum;
    }

    private interface IStrings
    {
        LuaString Get(ReadOnlySpan<byte> bytes);

        LuaString Pin(ReadOnlySpan<byte> bytes);

        LuaString Concat(LuaString a, LuaString b);
    }

    private sealed class Cached(int size) : IStrings
    {
        private readonly StringCache _cache = new(size);

        public LuaString Get(ReadOnlySpan<byte> bytes) => _cache.Get(bytes);

        public LuaString Pin(ReadOnlySpan<byte> bytes) => _cache.Pin(bytes, null);

        public LuaString Concat(LuaString a, LuaString b) => _cache.Concat(a, b);
    }

    /// <summary>
    /// Every short string interned through a weak handle, so equal short strings are always one object. Dead entries
    /// are swept when the table would grow. This is the "weak and per-state" table the value spike's comments describe.
    /// </summary>
    private sealed class WeakIntern : IStrings
    {
        private GCHandle[] _handles = new GCHandle[1024];
        private int[] _hashes = new int[1024];
        private int _count;

        public LuaString Pin(ReadOnlySpan<byte> bytes) => Get(bytes);

        public LuaString Concat(LuaString a, LuaString b)
        {
            var length = a.Length + b.Length;
            if (length > LuaString.ShortLength)
            {
                var bytes = new byte[length];
                a.AsSpan().CopyTo(bytes);
                b.AsSpan().CopyTo(bytes.AsSpan(a.Length));
                return LuaString.Create(bytes);
            }

            Span<byte> buffer = stackalloc byte[LuaString.ShortLength];
            a.AsSpan().CopyTo(buffer);
            b.AsSpan().CopyTo(buffer[a.Length..]);
            return Get(buffer[..length]);
        }

        public LuaString Get(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length > LuaString.ShortLength)
            {
                return LuaString.Create(bytes);
            }

            var hash = LuaString.Hash(bytes);
            var mask = _handles.Length - 1;
            var free = -1;
            for (var i = hash & mask; ; i = (i + 1) & mask)
            {
                ref var handle = ref _handles[i];
                if (!handle.IsAllocated)
                {
                    break;
                }

                if (_hashes[i] == hash)
                {
                    if (handle.Target is LuaString s)
                    {
                        if (s.AsSpan().SequenceEqual(bytes))
                        {
                            return s;
                        }
                    }
                    else if (free < 0)
                    {
                        free = i;
                    }
                }
            }

            var created = new LuaString(bytes.ToArray(), hash);
            if (free >= 0)
            {
                _handles[free].Target = created;
                return created;
            }

            if ((_count + 1) * 2 > _handles.Length)
            {
                Rebuild();
            }

            mask = _handles.Length - 1;
            var j = hash & mask;
            while (_handles[j].IsAllocated)
            {
                j = (j + 1) & mask;
            }

            _handles[j] = GCHandle.Alloc(created, GCHandleType.Weak);
            _hashes[j] = hash;
            _count++;
            return created;
        }

        private void Rebuild()
        {
            var old = _handles;
            var oldHashes = _hashes;
            var live = 0;
            foreach (var h in old)
            {
                if (h.IsAllocated && h.Target is not null)
                {
                    live++;
                }
            }

            var size = old.Length;
            while ((live + 1) * 4 > size)
            {
                size *= 2;
            }

            _handles = new GCHandle[size];
            _hashes = new int[size];
            _count = 0;
            var mask = size - 1;
            for (var i = 0; i < old.Length; i++)
            {
                var h = old[i];
                if (!h.IsAllocated)
                {
                    continue;
                }

                if (h.Target is null)
                {
                    h.Free();
                    continue;
                }

                var j = oldHashes[i] & mask;
                while (_handles[j].IsAllocated)
                {
                    j = (j + 1) & mask;
                }

                _handles[j] = h;
                _hashes[j] = oldHashes[i];
                _count++;
            }
        }
    }
}
