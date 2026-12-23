extern alias baseline;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using Base = baseline::Looah.Harness;

namespace HashFlooding;

/// <summary>Measurements that count instead of timing.</summary>
public static class Studies
{
    private const ulong HostSeed = 0x5EED_0F_7E_60D5UL;

    /// <summary>Random strings, the control.</summary>
    public static byte[][] Random(int count, int length = 16)
    {
        var random = new Random(1);
        return [.. Enumerable.Range(0, count).Select(_ =>
        {
            var b = new byte[length];
            random.NextBytes(b);
            return b;
        })];
    }

    public static Key[] Keys(byte[][] bytes, Func<byte[], int> hash) => [.. bytes.Select(b => new Key(b, hash(b)))];

    /// <summary>Keys for (c), under a SipHash seed the attacker knows, or null if it takes too long to find them.</summary>
    public static byte[][] KnownSip(int count, int bits, ulong seed)
    {
        var sip = new SipHash(seed, ~seed);
        var found = new List<byte[]>();
        var bytes = new byte[8];
        for (ulong i = 0; found.Count < count; i++)
        {
            BitConverter.TryWriteBytes(bytes, i);
            if ((sip.Hash32(bytes) & ((1 << bits) - 1)) == 0)
            {
                found.Add([.. bytes]);
            }
        }

        return [.. found];
    }

    public static (long Insert, long Lookup, string Note) Count(Key[] keys, CandidateTable table)
    {
        try
        {
            foreach (var key in keys)
            {
                table.Set(key, 1);
            }
        }
        catch (InvalidOperationException e)
        {
            return (table.Steps, 0, "error: " + e.Message);
        }

        var inserted = table.Steps;
        foreach (var key in keys)
        {
            table.Get(key);
        }

        return (inserted, table.Steps - inserted, table.HasFallen ? "fell back" : "");
    }

    public static void Candidates(int n)
    {
        var bits = BitOperations.Log2((uint)n - 1) + 1;
        var random = Random(n);
        var known = CollidingKeys.KnownSeed(n, 1);
        var any = CollidingKeys.AnySeed(bits)[..n];
        Func<byte[], int> now = b => CollidingKeys.Hash(b);
        Func<byte[], int> seeded = b => CollidingKeys.Hash(b, HostSeed);
        var hostSip = new SipHash(HostSeed, ~HostSeed);
        Func<byte[], int> sip = b => hostSip.Hash32(b);
        var small = Math.Min(n, 4096);

        // (a)'s adaptive attacker: 33 keys to make the table fall back, then keys that collide under the seed it falls back to.
        const ulong tableSeed = 0x0123_4567_89AB_CDEF;
        byte[][] adaptive = [.. known[..40], .. CollidingKeys.KnownSeed(n, 1, tableSeed)];
        byte[][] adaptiveSip = [.. known[..40], .. KnownSip(small, BitOperations.Log2((uint)small - 1) + 1, tableSeed)];

        Console.WriteLine($"Keys compared per key, n = {n} ({small} where SipHash's collisions are searched for)");
        Row("now, random", random, now, Fallback.None);
        Row("now, known seed", known, now, Fallback.None);
        Row("now, any seed", any, now, Fallback.None);
        Row("(a) this hash reseeded, known-seed keys", known, now, Fallback.Reseed);
        Row("(a) this hash reseeded, any-seed keys", any, now, Fallback.Reseed);
        Row("(a) this hash reseeded, adaptive keys", adaptive, now, Fallback.Reseed);
        Row("(a) SipHash, known-seed keys", known, now, Fallback.ReseedSip);
        Row("(a) SipHash, adaptive keys", adaptiveSip, now, Fallback.ReseedSip);
        Row("(b) host seed, keys for the default seed", known, seeded, Fallback.None);
        Row("(b) host seed, any-seed keys", any, seeded, Fallback.None);
        Row("(c) SipHash, host seed secret", known, sip, Fallback.None);
        Row("(c) SipHash, host seed known", KnownSip(small, BitOperations.Log2((uint)small - 1) + 1, HostSeed), sip, Fallback.None);
        Row("(d) error", known, now, Fallback.Error);
        Row("(e) tree, known-seed keys", known, now, Fallback.Tree);
        Row("(e) tree, any-seed keys", any, now, Fallback.Tree);
        Row("(f) insertion order, known-seed keys", known, now, Fallback.InsertionOrder);
        Row("(f) insertion order, any-seed keys", any, now, Fallback.InsertionOrder);
        Row("(f) insertion order, adaptive keys", adaptive, now, Fallback.InsertionOrder);
        Row("(f) random", random, now, Fallback.InsertionOrder);
    }

    /// <summary>How long it takes to find keys for a known SipHash seed.</summary>
    public static void Brute(int bits, int count)
    {
        var clock = Stopwatch.StartNew();
        KnownSip(count, bits, HostSeed);
        Console.WriteLine($"{count} keys sharing {bits} bits: {clock.Elapsed.TotalSeconds:F1} s on one thread, about {count * Math.Pow(2, bits):N0} hashes");
    }

    /// <summary>The most keys at one main position, over honest key sets and sizes. A table's node part is at most full.</summary>
    public static void Chains()
    {
        var words = File.Exists("/usr/share/dict/words") ? File.ReadAllLines("/usr/share/dict/words") : [];
        var random = new Random(7);
        (string Name, Func<int, object> Key)[] sets =
        [
            ("\"key\" .. i", i => "key" + i),
            ("i as a string", i => i.ToString()),
            ("\"entity_%08d\"", i => $"entity_{i:D8}"),
            ("\"x,y\" on a grid 1000 wide", i => $"{i % 1000},{i / 1000}"),
            ("hex ids", i => $"{(uint)(i * 2654435761):x8}"),
            ("8 random bytes", i => { var b = new byte[8]; random.NextBytes(b); return b; }),
            ("path/to/file_i.lua, 60 bytes", i => $"mods/some_mod/scripts/very/long/path/to/some/file_{i:D6}.lua"),
            ("words", i => i < words.Length ? words[i] : ""),
            ("i + 0.25", i => i + 0.25),
            ("i / 7", i => i / 7.0),
            ("i * 0.1", i => i * 0.1),
            ("i / 1024", i => i / 1024.0),
            ("-i", i => -(double)i - 1),
            ("i * 2^20", i => i * 1048576.0),
            ("i * 65536 + i % 100", i => (i * 65536.0) + (i % 100)),
            ("x * 2^32 + y, grid 1000 wide", i => ((i % 1000) * 4294967296.0) + (i / 1000)),
            ("x * 2^26 + y, grid 1000 wide", i => ((i % 1000) * 67108864.0) + (i / 1000)),
            ("x + y / 1000, grid 1000 wide", i => (i % 1000) + ((i / 1000) / 1000.0)),
            ("milliseconds since 1970", i => 1.79e12 + (i * 16.0)),
            ("seconds, 60 a second", i => 1.79e9 + (i / 60.0)),
            ("2^53 - i", i => 9007199254740992.0 - i),
            ("random doubles", i => random.NextDouble()),
            ("sqrt(i)", i => Math.Sqrt(i)),
        ];
        // Numbered names are the worst honest strings, and how bad depends on where the digits fall in the last word.
        Console.WriteLine("| prefix length, then i | " + string.Join(" | ", Enumerable.Range(8, 14).Select(k => "2^" + k)) + " |");
        for (var length = 0; length <= 16; length++)
        {
            var prefix = "player_inventory_"[..length];
            var hashes = Enumerable.Range(0, 1 << 21).Select(i => CollidingKeys.Hash(Encoding.UTF8.GetBytes(prefix + i))).ToArray();
            Console.WriteLine($"| {length} | {string.Join(" | ", Enumerable.Range(8, 14).Select(k => Longest(hashes.AsSpan(0, 1 << k), 1 << k)))} |");
        }

        // Many prefixes: how far the worst of them go, now and with one more multiply at the end of the hash.
        var letters = new Random(3);
        var worst = new List<(int Now, int Finished, string Prefix, int Bits, double Steps, double StepsFinished)>();
        for (var p = 0; p < 600; p++)
        {
            var prefix = string.Concat(Enumerable.Range(0, 1 + (p % 24)).Select(_ => (char)('a' + letters.Next(26))));
            var states = Enumerable.Range(0, 1 << 18).Select(i => CollidingKeys.Hash(Encoding.UTF8.GetBytes(prefix + i))).ToArray();
            var finished = Array.ConvertAll(states, CollidingKeys.Finish);
            for (var k = 6; k <= 18; k++)
            {
                worst.Add((Longest(states.AsSpan(0, 1 << k), 1 << k), Longest(finished.AsSpan(0, 1 << k), 1 << k), prefix, k,
                    MeanSteps(states.AsSpan(0, 1 << k), 1 << k), MeanSteps(finished.AsSpan(0, 1 << k), 1 << k)));
            }
        }

        Console.WriteLine($"600 prefixes, 2^6 to 2^18 names each: {worst.Count(w => w.Now > 16)} of {worst.Count} tables pass 16, {worst.Count(w => w.Now > 32)} pass 32, {worst.Count(w => w.Now > 64)} pass 64");
        foreach (var w in worst.OrderByDescending(w => w.Now).Take(5))
        {
            Console.WriteLine($"  {w.Prefix}i, 2^{w.Bits}: {w.Now}, mean {w.Steps:F2} keys compared per lookup ({w.StepsFinished:F2} finished)");
        }

        Console.WriteLine($"  mean of means {worst.Average(w => w.Steps):F2}; finished {worst.Average(w => w.StepsFinished):F2}, longest finished {worst.Max(w => w.Finished)}");

        int[] sizes = [16, 128, 1024, 8192, 65_536, 104_334, 524_288, 1_048_576, 2_097_152];
        Console.WriteLine("| Keys | " + string.Join(" | ", sizes.Select(s => s.ToString("N0"))) + " |");
        foreach (var (name, make) in sets)
        {
            var hashes = Enumerable.Range(0, sizes[^1]).Select(i => Base.HashOf(make(i))).ToArray();
            var row = sizes.Select(size =>
            {
                if (name == "words" && size > words.Length)
                {
                    return "";
                }

                return Longest(hashes.AsSpan(0, size), (int)BitOperations.RoundUpToPowerOf2((uint)size)).ToString();
            });
            Console.WriteLine($"| {name} | {string.Join(" | ", row)} |");
        }
    }

    // Keys compared by a lookup of each key: a chain of n costs 1 + 2 + ... + n over its keys.
    private static double MeanSteps(ReadOnlySpan<int> hashes, int nodes)
    {
        var counts = new int[nodes];
        long steps = 0;
        foreach (var h in hashes)
        {
            steps += ++counts[h & (nodes - 1)];
        }

        return (double)steps / hashes.Length;
    }

    // Without merged chains, a chain is the keys of one main position.
    private static int Longest(ReadOnlySpan<int> hashes, int nodes)
    {
        var counts = new int[nodes];
        foreach (var h in hashes)
        {
            counts[h & (nodes - 1)]++;
        }

        return counts.Max();
    }

    private static void Row(string name, byte[][] keys, Func<byte[], int> hash, Fallback fallback)
    {
        var table = new CandidateTable(fallback);
        var (insert, lookup, note) = Count(Keys(keys, hash), table);
        Console.WriteLine($"{name,-42} insert {(double)insert / keys.Length,10:F1}  lookup {(double)lookup / keys.Length,10:F1}  {note}");
    }
}

/// <summary>Whether a script could foresee identity hashes, on which weak keys and debug.upvalueid's map rest.</summary>
public static class Identity
{
    public static void Report()
    {
        var hashes = Enumerable.Range(0, 1 << 20).Select(_ => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(new object())).ToArray();
        Console.WriteLine($"{hashes.Length} objects: {hashes.Distinct().Count()} distinct hashes, highest bit {BitOperations.Log2((uint)hashes.Max())}");
        for (var k = 4; k <= 12; k += 4)
        {
            var mask = (1 << k) - 1;
            var period = Enumerable.Range(1, hashes.Length / 2).FirstOrDefault(p => Enumerable.Range(0, 2000).All(i => (hashes[i] & mask) == (hashes[i + p] & mask)));
            Console.WriteLine($"  low {k} bits repeat every {period} objects");
        }
    }
}
