// Probes for the weak-chain containment bug (D-081). One probe per process; run through run.sh, which bounds each one.
//   raw <shape> <n> [gen] [extra] [chains]   .NET handles only, no looah; gen 3 is a background collection
//   lua <file> [n]                  a script with every library, then one timed collection
using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using Looah;

switch (args[0])
{
    case "raw":
        Raw(args[1], int.Parse(args[2]), args.Length > 3 ? int.Parse(args[3]) : 2, args.Length > 4 ? int.Parse(args[4]) : 0, args.Length > 5 ? int.Parse(args[5]) : 1);
        break;
    case "lua":
        Lua(args[1], args.Length > 2 ? int.Parse(args[2]) : 0);
        break;
    default:
        throw new ArgumentException("raw or lua");
}

// chains parallel chains of n links each, and extra handles in no chain, which every pass still visits.
static void Raw(string shape, int n, int gen, int extra, int chains)
{
    var root = new Node();
    var handles = new List<DependentHandle>((n * chains) + extra);
    var tables = new ConditionalWeakTable<Node, Node>();
    var ends = Build(shape, n, chains, root, handles, tables);
    for (var i = 0; i < extra; i++)
    {
        var alive = new Node();
        root.Others.Add(alive);
        handles.Add(new DependentHandle(alive, null));
    }

    var name = $"raw {shape} n={n} gen={gen} extra={extra} chains={chains}";
    var best = double.MaxValue;
    for (var i = 0; i < (gen == 2 ? 3 : 1); i++)
    {
        best = Math.Min(best, Measure(name, gen));
    }

    Console.WriteLine($"{name}: best {best:F1} ms, ends alive {ends.Count(e => e.IsAlive)}/{chains}, server={GCSettings.IsServerGC}");
    if (gen is 0 or 1)
    {
        Measure("  once more, after promotion", gen);
        Measure("  a third time", gen);
    }

    GC.KeepAlive(root);
    GC.KeepAlive(handles);
    GC.KeepAlive(tables);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference[] Build(string shape, int n, int chains, Node root, List<DependentHandle> handles, ConditionalWeakTable<Node, Node> tables)
{
    var order = Enumerable.Range(0, n).ToArray();
    if (shape == "backward")
    {
        Array.Reverse(order);
    }
    else if (shape == "random")
    {
        new Random(1).Shuffle(order);
    }

    var all = new Node[chains][];
    for (var c = 0; c < chains; c++)
    {
        all[c] = Enumerable.Range(0, n + 1).Select(_ => new Node()).ToArray();
        root.Others.Add(all[c][0]);
    }

    foreach (var i in order)
    {
        foreach (var nodes in all)
        {
            switch (shape)
            {
                case "cwt":
                    tables.Add(nodes[i], nodes[i + 1]);
                    break;
                case "manycwt":   // a table per link, all held by the root
                    var t = new ConditionalWeakTable<Node, Node>();
                    t.Add(nodes[i], nodes[i + 1]);
                    root.Others.Add(t);
                    break;
                case "flat":   // no value leads to another key
                    handles.Add(new DependentHandle(nodes[i], new Node()));
                    root.Others.Add(nodes[i]);
                    break;
                case "null":   // no dependent, as looah uses for weak references
                    handles.Add(new DependentHandle(nodes[i], null));
                    root.Others.Add(nodes[i]);
                    break;
                case "forward" or "backward" or "random":
                    handles.Add(new DependentHandle(nodes[i], nodes[i + 1]));
                    break;
                default:
                    throw new ArgumentException(shape);
            }
        }
    }

    return all.Select(nodes => new WeakReference(nodes[n])).ToArray();
}

static double Measure(string name, int gen)
{
    var before = GC.GetTotalPauseDuration();
    var clock = Stopwatch.StartNew();
    if (gen == 3)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: false); // background, where concurrent collection is on
        while (GC.GetGCMemoryInfo(GCKind.Background).Index == 0 && clock.ElapsedMilliseconds < 5000)
        {
            Thread.Sleep(5);
        }
    }
    else
    {
        GC.Collect(gen, GCCollectionMode.Forced, blocking: true);
    }

    var wall = clock.Elapsed.TotalMilliseconds;
    var paused = (GC.GetTotalPauseDuration() - before).TotalMilliseconds;
    if (gen != 2)
    {
        Console.WriteLine($"  {name}: wall {wall:F1} ms, paused {paused:F1} ms, background={GC.GetGCMemoryInfo(GCKind.Background).Index != 0}");
    }

    return paused;
}

static void Lua(string file, int n)
{
    using var engine = new LuaEngine(new LuaEngineOptions());
    engine.Open(LuaLibraries.Safe);
    engine.Open(LuaLibraries.Debug);
    engine.Globals[engine.CreateString("N")] = n;
    var pause0 = GC.GetTotalPauseDuration();
    var clock = Stopwatch.StartNew();
    var loaded = engine.Load(File.ReadAllText(file), "=" + Path.GetFileName(file));
    var results = engine.Call(((LuaLoadResult.Loaded)loaded).Function);
    Console.WriteLine($"{Path.GetFileName(file)} n={n}: ran {clock.Elapsed.TotalMilliseconds:F0} ms, of which paused {(GC.GetTotalPauseDuration() - pause0).TotalMilliseconds:F0} ms; result {results}");
    var best = Math.Min(Measure("", 2), Math.Min(Measure("", 2), Measure("", 2)));
    Console.WriteLine($"  a full collection afterwards: best of 3 {best:F1} ms");
    GC.KeepAlive(engine);
}

internal sealed class Node
{
    public List<object> Others = [];
}
