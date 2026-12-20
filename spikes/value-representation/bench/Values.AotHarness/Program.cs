using System.Diagnostics;
using System.Runtime.CompilerServices;
using Looah.Spikes.Values;

// Times the same Ops<T>/StringOps<T> code as the BenchmarkDotNet project with a
// Stopwatch, so it can run both under the JIT (`dotnet run -c Release`) and as a
// NativeAOT binary. Prints a markdown table and a checksum that must match
// between the two builds.

Console.WriteLine($"Runtime: {(System.Runtime.JitInfo.GetCompiledMethodCount() > 0 ? "JIT" : "NativeAOT")}, {Environment.Version}");
Console.WriteLine();
Console.WriteLine("| Benchmark | Candidate | Median µs | Alloc KB | Gen0 |");
Console.WriteLine("| --- | --- | ---: | ---: | ---: |");

long checksum = 0;
checksum = (checksum * 31) + Layout<ValueA>();
checksum = (checksum * 31) + Layout<ValueB>();
checksum = (checksum * 31) + Layout<ValueC>();
checksum = (checksum * 31) + Layout<ValueD>();
checksum = (checksum * 31) + Strings<Latin1String>();
checksum = (checksum * 31) + Strings<ByteString>();
checksum = (checksum * 31) + Strings<InternedString>();
checksum = (checksum * 31) + Strings<HybridString>();
Console.WriteLine();
Console.WriteLine($"Checksum: {checksum}");

static long Layout<T>()
    where T : struct, IValueOps<T>
{
    var numbers = Ops<T>.Numbers(1024, 1);
    var mixed = Ops<T>.Mixed(4096, 2);
    var copy = Ops<T>.Mixed(1024, 3);
    var src = new double[4096];
    for (var i = 0; i < src.Length; i++) src[i] = i * 0.5;
    var dst = new T[4096];
    var (table, keys) = Ops<T>.HashSetup(2048, 4);
    long sum = 0;
    sum += (long)Time("Arith", T.Name, () => (long)Ops<T>.Arith(numbers, 4));
    sum += Time("Copy", T.Name, () => Ops<T>.Copy(copy, 4));
    sum += Time("Dispatch", T.Name, () => Ops<T>.Dispatch(mixed));
    sum += Time("Truthy", T.Name, () => Ops<T>.Truthy(mixed));
    sum += (long)Time("StoreLoad", T.Name, () => (long)Ops<T>.StoreLoad(src, dst));
    sum += Time("Hashing", T.Name, () => Ops<T>.Hashing(table, keys));
    sum += Time("Synthetic", T.Name, () => Ops<T>.Synthetic(200_000, 42), runs: 7);
    return sum;
}

static long Strings<TStr>()
    where TStr : ILuaStringRep<TStr>
{
    var corpus = StringOps<TStr>.Corpus(1024);
    var other = StringOps<TStr>.Corpus(1024);
    var table = new Dictionary<TStr, int>();
    for (var i = 0; i < corpus.Length; i += 2) table[corpus[i]] = i;
    string[] texts = ["hello", "wörld ✓", "player_name_42", "naïve café"];
    long sum = 0;
    sum += Time("S.Concat", TStr.Name, () => StringOps<TStr>.Concat(corpus));
    Time("S.Hash", TStr.Name, () => StringOps<TStr>.Hash(corpus)); // hashes are randomised per process: not in the checksum
    sum += Time("S.Compare", TStr.Name, () => StringOps<TStr>.Compare(corpus, other));
    sum += Time("S.AsKey", TStr.Name, () => StringOps<TStr>.AsKey(table, other));
    sum += Time("S.DotNetRoundTrip", TStr.Name, () => StringOps<TStr>.RoundTripDotNet(texts));
    sum += Time("S.Workload", TStr.Name, () => StringOps<TStr>.Workload(100_000, 9), runs: 7);
    return sum;
}

static long Time(string name, string candidate, Func<long> body, int runs = 31)
{
    long result = 0;
    for (var i = 0; i < 5; i++) result = body(); // warm-up (tiers up under the JIT)
    var samples = new double[runs];
    GC.Collect();
    var gen0 = GC.CollectionCount(0);
    var alloc = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < runs; i++)
    {
        var sw = Stopwatch.StartNew();
        result = body();
        samples[i] = sw.Elapsed.TotalMicroseconds;
    }

    var allocKb = (GC.GetAllocatedBytesForCurrentThread() - alloc) / 1024.0 / runs;
    var gcs = (GC.CollectionCount(0) - gen0) / (double)runs;
    Array.Sort(samples);
    Console.WriteLine($"| {name} | {candidate} | {samples[runs / 2]:F1} | {allocKb:F1} | {gcs:F2} |");
    return result;
}
